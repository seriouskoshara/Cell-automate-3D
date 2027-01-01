using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Родитель — сквозная дорога, дочерняя улица начинается на её оси.
    // Второе примыкание замыкает путь, но не образует кольца в сети ЛЭП.
    readonly struct Junction
    {
        internal readonly int parent,child;
        internal readonly Vector3Int point;
        internal readonly bool closing;
        internal Junction(int parent,int child,Vector3Int point,bool closing=false)
        {
            this.parent=parent;
            this.child=child;
            this.point=point;
            this.closing=closing;
        }
    }
    readonly List<Junction> junctions=new();
    bool BothBanks => VoxelRenderer.Hash(seed,37,99)<.7f;

    // Растим проезды от уже доступных дорог. На каждом шаге выбираем
    // направление с меньшим объёмом подсыпки, плавно меняя наклон оси.
    void GrowRoads(List<Lane> roads,Lane bank,Lane pond)
    {
        var rnd=new SimRandom((uint)seed);
        rnd.Seed(103,0);
        const int pitch=96, minLength=560, junctionGap=360;
        int remaining=3400+rnd.Ri(8500);
        var curve=new float[Size];

        bool Reserved(int x,int z)
        {
            int dx=x-Middle,dz=z-Middle;
            if (dx*dx+dz*dz>3270*3270 || Math.Abs(dx)<195 && Math.Abs(dz)<440) return true;
            if (Math.Abs(z-channel[x])<banks[x]+130 || PondRadiusSquared(x,z)<2.7f) return true;
            if (bank.Edge(x,z)<80 || pond.Edge(x,z)<80) return true;
            return x>FarmX-70 && x<FarmX+350 && z>FarmZ-70 && z<FarmZ+630;
        }

        bool CanJoin(Lane road,int s)
        {
            if (s<road.start+160 || s>road.end-160) return false;
            var p=road.Point(s,road.axis[s]);
            if (Reserved(p.x,p.z) || !BothBanks && (p.z-channel[p.x])*riverSide>0) return false;
            // У контрольных адресов остаются оба непрерывных ряда.
            if (data.controlStreet && Math.Abs(p.z-Road)<540) return false;
            foreach (var j in junctions)
                if ((j.point-p).sqrMagnitude<junctionGap*junctionGap) return false;
            return true;
        }

        // Дистанцию до параллельной улицы оставляем хотя бы на один двор.
        // У поперечной можно закончить улицу точно на оси или отступить.
        int Trace(int source,int along,int dir,int target,out int join)
        {
            var parent=roads[source];
            int start=parent.axis[along],end=start;
            curve[start]=along;
            join=-1;
            float slope=0,drift=rnd.Rf()*.46f-.23f;
            for (int step=0;step<target;step+=pitch)
            {
                int s=start+step*dir;
                float center=curve[s],best=float.MaxValue,next=slope;
                drift=Math.Clamp(drift+.32f*(rnd.Rf()-.5f),-.32f,.32f);
                for (int i=-1;i<=1;i++)
                {
                    float trial=Math.Clamp(slope+i*.13f,-.35f,.35f);
                    var p=parent.Point(Mathf.RoundToInt(center+pitch*(slope+trial)*.5f),s+dir*pitch);
                    if (Reserved(p.x,p.z)) continue;
                    float cost=Math.Abs(NaturalRise(p.x,p.z))+Math.Abs(trial-drift)*9+rnd.Rf()*1.5f;
                    if (cost<best) { best=cost; next=trial; }
                }
                if (best==float.MaxValue) break;
                for (int i=1;i<=pitch;i++)
                {
                    int u=s+dir*i;
                    curve[u]=center+i*(slope+(next-slope)*i/(2*pitch));
                    int v=Mathf.RoundToInt(curve[u]);
                    var p=parent.Point(v,u);
                    if (Reserved(p.x,p.z) || data.controlStreet && Math.Abs(p.z-Road)<520) return end;
                    bool clear=true;
                    for (int r=0;r<roads.Count;r++)
                    {
                        if (r==source) continue;
                        var other=roads[r];
                        int gap=other.Edge(p.x,p.z);
                        if (other.vertical!=parent.vertical)
                        {
                            if (gap<390) return end;
                            continue;
                        }
                        if (gap>160) continue;
                        if (r==3 || !CanJoin(other,v)) return end;
                        clear=false;
                        if (dir*(u-other.axis[v])>=0)
                        {
                            join=r;
                            return u;
                        }
                    }
                    if (clear) end=u;
                }
                slope=next;
            }
            return end;
        }

        // Ограничены общая длина сети и число попыток на тесной карте.
        for (int attempts=0;remaining>=minLength && attempts<140;attempts++)
        {
            int source=rnd.Ri(roads.Count);
            if (source==3) continue; // Проезд фермы зарезервирован для техники.
            var parent=roads[source];
            int along=parent.start+rnd.Ri(parent.end-parent.start);
            if (!CanJoin(parent,along)) continue;
            int start=parent.axis[along],dir=rnd.Ri(2)*2-1;
            int end=Trace(source,along,dir,Math.Min(remaining,770+rnd.Ri(1670)),out int join);
            int length=Math.Abs(end-start);
            if (length<minLength) continue;
            int id=roads.Count;
            var lane=new Lane(!parent.vertical,start,end,playerWidth+3+rnd.Ri(3),s=>curve[s],true);
            roads.Add(lane);
            junctions.Add(new Junction(source,id,lane.Point(start,along)));
            if (join>=0) junctions.Add(new Junction(join,id,lane.Point(end,lane.axis[end]),true));
            remaining-=length;
        }
    }
}
