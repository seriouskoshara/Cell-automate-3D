using System.Collections.Generic;
using UnityEngine;

public partial class Projectiles
{
    readonly List<Vector3Int> affected=new();
    readonly List<(int distance,int cell,float power)> absorption=new();

    // У каждой колонки своё пробитие. Наклонный луч шагает по главной оси
    // ровно на одну клетку за слой, соседние колонки никогда не пересекаются.
    void WorkArea(P p,Vector3Int center)
    {
        var r=p.round;
        bool absorb=r.payload==GunCard.Absorber;
        float radius=r.radius;
        int n=Mathf.CeilToInt(radius);
        Vector3Int axis=Axis(p.vel);
        Vector3Int u=axis.x!=0 ? Vector3Int.forward : Vector3Int.right;
        Vector3Int v=axis.y!=0 ? Vector3Int.forward : Vector3Int.up;
        Vector3 direction=p.vel.sqrMagnitude>0 ? p.vel.normalized : (Vector3)axis;
        Vector3 stride=direction/Vector3.Dot(direction,axis);
        affected.Clear();
        absorption.Clear();
        int width=Mathf.CeilToInt(radius*stride.magnitude);
        for(int pass=0;pass<2;pass++)
        for(int y=-width;y<=width;y++)
        for(int x=-width;x<=width;x++)
        {
            var transverse=x*u+y*v;
            float axial=Vector3.Dot(direction,transverse);
            float radial=Mathf.Max(0,transverse.sqrMagnitude-axial*axial);
            if(radial>radius*radius+.0001f) continue;
            float power=r.power;
            Vector3 mouth=Outlet(p);
            for(int layer=pass;layer<=n;layer++)
            {
                int z=pass==0 ? layer : -layer;
                var d=transverse+Vector3Int.RoundToInt(z*stride);
                if(d.sqrMagnitude>radius*radius) continue;
                var q=center+d;
                if(!Editable(q,out int i)) break;
                byte id=w.g[i];
                if(id==0)
                {
                    mouth=Center(q);
                    continue;
                }
                if(absorb)
                {
                    if(reg.kind[id]!=reg.kind[p.body]) continue;
                    absorption.Add((d.sqrMagnitude,i,power));
                    power-=fp.Resistance(i);
                    if(power<=0) break;
                    continue;
                }
                if(!fp.BreakLayer(i,ref power)) break;
                if(layer==0)
                {
                    var front=q-axis;
                    if(Editable(front,out int j) && w.g[j]==0) mouth=Center(front);
                }
                var outward=((Vector3)transverse/(radius+.5f)-direction+Vector3.up*.15f).normalized;
                if(!fp.Eject(i,mouth,outward*(30*r.impulse))) break;
                fp.IlluminateLast(p.look.Impact,false);
                affected.Add(q);
                if(power<=0) break;
            }
        }
        if(absorb)
        {
            int remaining=Mathf.FloorToInt(16*r.volume);
            absorption.Sort((a,b)=>a.distance.CompareTo(b.distance));
            foreach(var item in absorption)
            {
                if(remaining==0) break;
                float energy=item.power;
                if(!fp.BreakLayer(item.cell,ref energy)) continue;
                w.Coords(item.cell,out int x,out int y,out int z);
                fx.Pull(new Vector3(x+.5f,y+.5f,z+.5f),Center(center),p.look.Impact);
                ops.Clear(item.cell);
                fp.ForgetDamage(item.cell);
                w.TouchAwake(item.cell);
                remaining--;
            }
            if(remaining<Mathf.FloorToInt(16*r.volume))
            {
                fx.Flash(Center(center),p.look.Impact,1.1f,8);
                Pulse(p,Center(center),GunCard.Absorber,-p.vel);
            }
        }
        else
        {
            if(affected.Count>0)Pulse(p,Center(center),GunCard.Displacer,-p.vel);
            affected.Sort((a,b)=>(a-center).sqrMagnitude.CompareTo((b-center).sqrMagnitude));
            Fill(p,r.volume,affected);
        }
    }
}
