using UnityEngine;

// Два расходящихся пучка от среза стволов. Дальность — вдоль оси,
// размеры окон и боковой отступ заданы на дальней плоскости в метрах.
internal sealed class XenoProjector
{
    internal const float HalfWidth=1.28f,HalfHeight=.87f;
    internal readonly struct Beam
    {
        internal readonly Vector3 origin,axis,right,up;
        internal readonly float reach,offset;

        internal Beam(Vector3 tip,Vector3 direction,Vector3 lateral,RenderOptions options)
        {
            origin=tip;
            axis=direction.normalized;
            var across=Vector3.Cross(Vector3.up,axis);
            right=across.sqrMagnitude>.001f ? across.normalized : Vector3.ProjectOnPlane(lateral,axis).normalized;
            up=Vector3.Cross(axis,right);
            reach=Mathf.Clamp(options.panelReach,RenderOptions.MinPanelReach,RenderOptions.MaxPanelReach);
            offset=Mathf.Clamp(options.panelDistance,RenderOptions.MinPanelDistance,RenderOptions.MaxPanelDistance);
        }

        internal Vector3 RayVector(int side,float x,float y) =>
            reach*axis+(side*offset+x*HalfWidth)*right+y*HalfHeight*up;
    }

    // На каждой пробе храним плоскость первой преграды, а не цвет или
    // расстояние до центра клетки. Это сохраняет прямые линии на косой стене.
    internal static Color Stop(VoxelWorld world,MaterialRegistry registry,float vs,Vector3 origin,Vector3 delta)
    {
        if(SightLine.Clear(world,registry,vs,origin,origin+delta,out int cell,includeBodies:true))
            return new Color(0,0,0,1);
        if(cell<0) return Color.clear;
        var ray=new Ray(origin,delta);
        AimSurface face;
        if(world.panes?.At(cell) is WindowPanes.Pane pane)
        {
            var b=pane.VisibleBounds(world.sy);
            face=AimSurface.Box(ray,new Bounds(b.center*vs,b.size*vs));
        }
        else if(!BodyManager.AimFace(world,cell,ray,out face))
        {
            world.Coords(cell,out int x,out int y,out int z);
            var center=(new Vector3(x,y,z)+Vector3.one*.5f)*vs;
            face=AimSurface.Box(ray,new Bounds(center,Vector3.one*vs));
        }
        var n=face.normal;
        if(n==Vector3.zero) return Color.clear;
        return new Color(n.x,n.y,n.z,Vector3.Dot(n,face.point-origin));
    }

    const int Columns=28,Rows=14;
    readonly Color[] planes=new Color[Columns*2*Rows];
    Texture2D stops;
    RenderTexture image;
    Material light;
    float refreshAt,drawnHP;
    int drawnLoad;
    bool drawnAlert,drawnRisk,drawnBlocked;
    internal Beam pose { get; private set; }

    internal Material Prepare(Beam beam,VoxelWorld world,MaterialRegistry registry,float vs,RenderOptions options,
        XenoHud hud,ActorLife life,Shotgun gun,XenoHud.Readout data)
    {
        pose=beam;
        if(options.panelTransparency>=100) return null;
        if(!light)
        {
            light=new Material(Resources.Load<Shader>("XenoLight")){hideFlags=HideFlags.HideAndDontSave};
            stops=new Texture2D(Columns*2,Rows,TextureFormat.RGBAHalf,false,true) {
                name="Xeno stops", filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,
                hideFlags=HideFlags.HideAndDontSave
            };
            image=new RenderTexture(1280,440,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear) {
                name="Xeno projection",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,
                useMipMap=true,autoGenerateMips=false,hideFlags=HideFlags.HideAndDontSave
            };
            light.SetTexture("_XenoStops",stops);
            light.SetTexture("_XenoImage",image);
        }
        for(int y=0;y<Rows;y++)
        for(int x=0;x<Columns*2;x++)
        {
            Vector3 ray=beam.RayVector(x<Columns?-1:1,2*(x%Columns+.5f)/Columns-1,2*(y+.5f)/Rows-1);
            planes[y*Columns*2+x]=Stop(world,registry,vs,beam.origin,ray);
        }
        stops.SetPixels(planes);
        stops.Apply(false);
        // Геометрия обновляется на каждом кадре. Надписи можно обновлять
        // реже, но попадание, выстрел и предупреждения показываем сразу.
        if(!image.IsCreated() || Time.unscaledTime>=refreshAt || life.HP!=drawnHP ||
            gun.Loaded!=drawnLoad || data.alert!=drawnAlert || data.risk!=drawnRisk || data.blocked!=drawnBlocked)
        {
            var previous=RenderTexture.active;
            bool srgb=GL.sRGBWrite;
            try
            {
                RenderTexture.active=image;
                GL.sRGBWrite=false;
                GL.Clear(false,true,Color.clear);
                hud.DrawImage(image,options,life,gun,data);
            }
            finally
            {
                RenderTexture.active=previous;
                GL.sRGBWrite=srgb;
            }
            image.GenerateMips();
            refreshAt=Time.unscaledTime+1f/15;
            drawnHP=life.HP;
            drawnLoad=gun.Loaded;
            drawnAlert=data.alert;
            drawnRisk=data.risk;
            drawnBlocked=data.blocked;
        }
        light.SetVector("_Origin",beam.origin);
        light.SetVector("_Axis",beam.axis);
        light.SetVector("_Across",beam.right);
        light.SetVector("_Up",beam.up);
        light.SetVector("_Size",new Vector4(HalfWidth,HalfHeight,beam.offset,beam.reach));
        light.SetFloat("_Opacity",(1-options.panelTransparency*.01f)*(1-data.open));
        light.SetVector("_Fill",new Vector4(data.fraction,life.HP/life.Max,gun.HasRound(0)?1:0,gun.HasRound(1)?1:0));
        light.SetColor("_Pulse",data.alert?XenoHud.Alert:XenoHud.Amber);
        light.SetColor("_Health",life.HP<=life.Max*.25f?XenoHud.Alert:XenoHud.Mint);
        light.SetColor("_Goal",XenoHud.Ice);
        light.SetColor("_Charge",data.risk || data.blocked?XenoHud.Alert:XenoHud.Copper);
        return light;
    }

    internal void Dispose()
    {
        if(light) Object.Destroy(light);
        if(stops) Object.Destroy(stops);
        if(image) { image.Release(); Object.Destroy(image); }
    }
}
