using System;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // В месте встречи двух осей нельзя выбирать одну из них для обоих
    // колёс. Строим дуги проезда до разбивки местности на колонки.
    struct TurnCell
    {
        internal float edge, wheel, weight;
    }

    sealed class Turn
    {
        const int Reach=34, Side=2*Reach+1;
        readonly TurnCell[] cells=new TurnCell[Side*Side];
        readonly int x0,z0;

        internal Turn(int x,int z)
        {
            x0=x-Reach;
            z0=z-Reach;
            for (int i=0;i<cells.Length;i++)
            {
                ref var cell=ref cells[i];
                cell.edge=cell.wheel=Side;
                int outer=Math.Max(Math.Abs(i%Side-Reach),Math.Abs(i/Side-Reach));
                cell.weight=Mathf.SmoothStep(0,1,(Reach-outer)/13f);
            }
        }

        internal bool Sample(int x,int z,out TurnCell cell)
        {
            cell=default;
            if ((uint)(x-x0)>=Side || (uint)(z-z0)>=Side) return false;
            cell=cells[(z-z0)*Side+x-x0];
            return cell.weight>0;
        }

        // Два отпечатка на нормали к дуге. Длины касательных берём
        // с подходов, чтобы учесть наклон обеих дорог и сторону поворота.
        internal void Connect(Lane a,int dirA,Lane b,int dirB,int wheel)
        {
            int x=x0+Reach,z=z0+Reach;
            Vector2 End(Lane road,int direction)
            {
                int s=road.S(x,z)+direction*40;
                float t=road.tracks[s-road.start].center;
                return road.vertical ? new Vector2(t-x0,s-z0) : new Vector2(s-x0,t-z0);
            }
            Vector2 first=End(a,dirA),last=End(b,dirB),mid=new(Reach,Reach);
            for (int i=0;i<=160;i++)
            {
                float t=i/160f, f=1-t;
                Vector2 p=f*f*first+2*t*f*mid+t*t*last;
                Vector2 tangent=(f*(mid-first)+t*(last-mid)).normalized;
                Vector2 normal=new(-tangent.y*wheel,tangent.x*wheel);
                float radius=Mathf.Lerp(a.radius,b.radius,t);
                int r=Mathf.CeilToInt(radius)+8;
                for (int v=Math.Max(0,(int)p.y-r);v<=Math.Min(Side-1,(int)p.y+r);v++)
                for (int u=Math.Max(0,(int)p.x-r);u<=Math.Min(Side-1,(int)p.x+r);u++)
                {
                    ref var cell=ref cells[v*Side+u];
                    var delta=new Vector2(u,v)-p;
                    cell.edge=Math.Min(cell.edge,delta.magnitude-radius);
                    cell.wheel=Math.Min(cell.wheel,Math.Min((delta-normal).magnitude,(delta+normal).magnitude));
                }
            }
        }
    }

    Turn[] turns;

    void PlanTurns()
    {
        var result=new System.Collections.Generic.List<Turn>();
        foreach (var junction in junctions)
        {
            var through=lanes[junction.parent];
            if (through==lanes[0]) continue; // На шоссе колея переходит в асфальт.
            var branch=lanes[junction.child];
            var p=junction.point;
            int dir=Math.Sign(branch.to-branch.from)*(junction.closing ? -1 : 1);
            var turn=new Turn(p.x,p.z);
            turn.Connect(through,-1,through,1,playerWidth);
            turn.Connect(through,-1,branch,dir,playerWidth);
            turn.Connect(through,1,branch,dir,playerWidth);
            result.Add(turn);
        }
        turns=result.ToArray();
    }

    TurnCell TurnAt(int x,int z)
    {
        foreach (var turn in turns)
            if (turn.Sample(x,z,out var cell)) return cell;
        return default;
    }
}
