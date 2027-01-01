using UnityEngine;

public partial class Projectiles
{
    // Радиус конуса задан в плоскости на расстоянии восьми клеток от источника.
    // Это только масштаб угла. Ограничения на дальность частиц нет.
    void Release(P p,bool burst,bool spray=false)
    {
        if(p.body==0 || p.body>=reg.n) return;
        var r=p.round;
        float volume=r.volume>0 ? r.volume : 1;
        bool liquid=ops.IsLiquid(p.body);
        bool gas=reg.kind[p.body] is MatKind.Effect or MatKind.Gas;
        int n=Mathf.Clamp(Mathf.CeilToInt(volume*(liquid && (burst || spray) ? 4 : 1)),1,256);
        Vector3 origin=Outlet(p);
        if(spray || r.payload==GunCard.Open)
        {
            fx.Flash(origin,p.look.core,1.2f);
            Pulse(p,origin,r.payload,p.vel);
        }
        Vector3 forward=p.vel.sqrMagnitude>0 ? p.vel.normalized : Vector3.forward;
        Vector3 side=p.side.sqrMagnitude>.001f ? p.side : Vector3.right;
        Vector3 up=Vector3.Cross(forward,side).normalized;
        float speed=Mathf.Clamp(p.vel.magnitude*r.impulse,1,960);
        float remaining=volume;
        for(int i=0;i<n;i++)
        {
            float t=(i+.5f)/n;
            var radial=side*Mathf.Cos(2.399963f*i)+up*Mathf.Sin(2.399963f*i);
            Vector3 velocity;
            if(burst)
            {
                float h=1-2*t;
                velocity=(forward*h+radial*Mathf.Sqrt(1-h*h))*Mathf.Min(960,40*r.impulse);
            }
            else if(spray && n>1) velocity=(forward+radial*(Mathf.Sqrt(t)*r.radius/8)).normalized*speed;
            else velocity=forward*speed;
            if(gas)
            {
                // Газ передаётся сетке вдоль лучей короткого конуса без прохода сквозь стены.
                var q=Vector3Int.FloorToInt(origin);
                if(burst || spray)
                {
                    var dir=velocity.normalized;
                    float length=spray ? 8*(.25f+.75f*t) : r.radius;
                    for(float d=.25f;d<=length;d+=.25f)
                    {
                        var next=Vector3Int.FloorToInt(origin+dir*d);
                        if(!Editable(next,out int at) || w.g[at]!=0 && w.g[at]!=p.body) break;
                        q=next;
                    }
                }
                PutPortion(q,p.body,ref remaining,p.look.core);
            }
            else
            {
                bool weapon=burst || spray || r.payload==GunCard.Open;
                if(fp.TryAddTrail(origin,p.body,velocity,liquid ? volume/n : 1,
                    weapon ? r.ImpactDamage/n : null,!burst,r.Coating,r.elasticity,
                    spray || r.payload==GunCard.Open ? r.power/n : 0))
                {
                    fp.IlluminateLast(p.look.core);
                    remaining-=volume/n;
                }
            }
        }
        if(remaining>.0001f) Fill(p,remaining);
    }
}
