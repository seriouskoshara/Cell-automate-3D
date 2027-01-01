using UnityEngine;
using UnityEngine.Rendering;

public partial class Projectiles
{
    // Один пакет для струй у среза, трасс и фронтов волн. Координаты в клетках.
    const int MaxStreaks=768;
    readonly Matrix4x4[] strokes=new Matrix4x4[MaxStreaks];
    readonly Vector4[] ink=new Vector4[MaxStreaks], flames=new Vector4[MaxStreaks];
    int strokeCount;
    float strokeUnit;
    Material streakMaterial;
    MaterialPropertyBlock streakProperties;

    void Streak(Vector3 from,Vector3 to,float width,Color tint,float energy,Vector4 flame=default)
    {
        var d=to-from;
        if(strokeCount>=MaxStreaks || Mathf.Abs(energy)<.035f || d.sqrMagnitude<.0001f)return;
        ink[strokeCount]=Radiance(tint,energy);
        flames[strokeCount]=flame;
        strokes[strokeCount++]=Matrix4x4.TRS((from+to)*(.5f*strokeUnit),
            Quaternion.FromToRotation(Vector3.right,d),new Vector3(d.magnitude,width,width)*strokeUnit);
    }

    void DrawStreaks()
    {
        if(strokeCount==0)return;
        if(!streakMaterial)
        {
            streakMaterial=new Material(Shader.Find("Hidden/ShotStreak")) {enableInstancing=true};
            if(!haloMesh)haloMesh=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            streakProperties=new MaterialPropertyBlock();
        }
        streakProperties.SetFloat("_Range",rangeCamera?1:0);
        streakProperties.SetVectorArray("_Streak",ink);
        streakProperties.SetVectorArray("_Flame",flames);
        Graphics.DrawMeshInstanced(haloMesh,0,streakMaterial,strokes,strokeCount,streakProperties,
            ShadowCastingMode.Off,false,EffectLayer,rangeCamera);
    }

    static Vector3 Radial(Quaternion frame,float angle) =>
        frame*new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);

    void Wave(Vector3 p,Quaternion frame,int sides,float angle,float radius,float gap,Color tint,float energy)
    {
        var start=Radial(frame,angle);
        for(int i=1;i<=sides;i++)
        {
            var end=Radial(frame,angle+2*Mathf.PI*i/sides);
            Streak(p+start*radius,p+Vector3.Lerp(end,start,gap)*radius,.67f,tint,-energy);
            start=end;
        }
    }

    void DrawMuzzle(Flash f,float t,Vector3 mouth)
    {
        var axis=f.rotation*Vector3.forward;
        float fade=1-t, pressure=fade*fade;
        float length=(f.resident?3.5f:8.4f*f.pressure)*(.78f+.22f*Mathf.Clamp01(t*6))*(1-.44f*t);
        float width=(f.resident?1.42f:3.25f*Mathf.Sqrt(f.pressure))*(.65f+.35f*fade);
        bool close=fromEyes && !f.resident;
        if(close){length*=.31f;width*=.27f;}
        var core=f.look.core;
        var edge=f.look.edge;
        var rim=Color.Lerp(edge,new Color(1,.21f,.026f),.46f);
        // Белое горло и неровная корона из языков разной длины и наклона.
        float phase=1+f.phase+14*t;
        Streak(mouth,mouth+axis*length,width,core,3.8f*pressure,Radiance(rim,phase));
        int jets=f.resident || close ? 4 : 9;
        for(int i=0;i<jets;i++)
        {
            var radial=Radial(f.rotation,f.phase+i*2.399963f);
            float s=Mathf.Repeat(i*.377f+f.phase,1);
            var dir=axis*(.25f+.57f*s)+radial*((.14f+.24f*(1-s))*(.76f+t));
            var end=mouth+dir*length;
            Streak(mouth+axis*(length*.08f),end,width*(.26f+.17f*s),core,
                (1.45f+.55f*s)*pressure,Radiance(i%3==0?edge:rim,phase+i*3.1f));
            if(!f.resident && !close)
            {
                var p=end+dir*(t*9)+radial*(t*2);
                Streak(p-dir*(3.6f*fade),p,.27f+s*.31f,i%3==0?core:edge,3.1f*fade);
            }
        }
        if(f.resident || close)return;
        Wave(f.tip+axis*(1+4*t),f.rotation,12,f.phase+.45f*t,1+2.7f*(1-pressure),
            .12f+.65f*t,edge,pressure*1.14f);
    }

    // Только подтверждённое срабатывание. Никаких запросов к физическому ГСЧ.
    void Pulse(P shot,Vector3 at,GunCard shell,Vector3 axis)
    {
        if(!shot.Neon)return;
        var tint=shell is GunCard.Spray or GunCard.Open ? shot.look.core : shot.look.Impact;
        fx.Burst(at,axis,tint,shell,shot.round.radius,(shot.seed&1023)*(.006135923f));
        w.sound?.Shell(at*w.sound.Scale,shell,shot.round.radius);
    }

    void DrawPulses()
    {
        // Оставляем место всем 512 отрезкам следа даже в плотном залпе.
        for(int i=fx.pulseCount-1;i>=0 && strokeCount<MaxStreaks-fx.trails.Length;i--)
        {
            ref var b=ref fx.pulses[i];
            var p=b.position;
            var q=Vector3Int.FloorToInt(p);
            if(!w.In(q.x,q.y,q.z) || !w.chunkLoaded[w.ChunkOf(w.Idx(q.x,q.y,q.z))])continue;
            float t=b.age/b.lifetime;
            float r=Mathf.Clamp(b.radius,1.4f,10);
            var frame=Quaternion.FromToRotation(Vector3.forward,b.axis);
            bool pull=b.shell is GunCard.Compressor or GunCard.Absorber;
            float phase=b.phase;
            if(b.shell==GunCard.Contact)
            {
                // Короткий отблеск в конце трассы. Осыпь в одной точке
                // оставляет один блик, без волны деформации по персонажу.
                float fade=(1-t)*(1-t);
                var at=p+b.axis*.21f;
                Halo(at,strokeUnit,b.color,4.6f*b.radius,1.52f*fade);
                for(int j=0;j<5;j++)
                {
                    var ray=Radial(frame,phase+j*2.399963f)+b.axis*.32f;
                    float length=b.radius*(.95f+.23f*(j%3));
                    Streak(at+ray*(length*(1.15f-.42f*fade)),at+ray*(length*(1-fade)),
                        .45f,b.color,3.8f*fade);
                }
            }
            else if(pull)
            {
                // Схождение и короткая вспышка в момент смыкания, через 230 мс.
                float close=Mathf.Clamp01(t/.72f);
                float pinch=Mathf.Max(0,1-Mathf.Abs(t-.72f)*4);
                Halo(p,strokeUnit,b.color,4+7*pinch,2.5f*pinch);
                float radius=r*(b.shell==GunCard.Compressor?2:1.38f)*(1-close*close);
                int sides=b.shell==GunCard.Compressor?6:14;
                Wave(p,frame,sides,phase+close,radius,.14f,b.color,.6f+close);
                if(b.shell==GunCard.Compressor)
                    Wave(p,frame*Quaternion.Euler(65,0,0),6,phase-close,radius,.15f,b.color,1.25f);
            }
            // Контакт с поверхностью рисует ImpactWaves. В воздухе остаётся
            // лишь короткая волна у выходного отверстия струи.
            else if(b.shell is GunCard.Spray or GunCard.Open)
                Wave(p,frame,16,phase,Mathf.Min(r,4)*t,.12f,b.color,1-t);
        }
    }
}
