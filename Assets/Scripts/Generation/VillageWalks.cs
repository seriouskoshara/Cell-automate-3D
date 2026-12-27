using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    // Координаты опоры под ногами. Участки пути разделены поворотами,
    // ширина калитки относится только к своему дому, уличная встреча вне ограды.
    internal sealed class Walk
    {
        internal readonly List<Vector3Int> points=new();
        internal int steps;
        internal string denied;
        internal Vector3Int stop;
        internal bool Open=>denied==null;

        internal void Add(Vector3Int p)
        {
            if(points.Count!=0)
            {
                var a=points[points.Count-1];
                var d=p-a;
                int length=Math.Max(Math.Abs(d.x),Math.Abs(d.z));
                if(length==0) return;
                steps+=length;
                if(points.Count>=2)
                {
                    var prev=a-points[points.Count-2];
                    if(Vector3.Cross(prev,d)==Vector3.zero && Vector3.Dot(prev,d)>0)
                    { points[points.Count-1]=p;return; }
                }
            }
            points.Add(p);
        }

        internal IEnumerable<Vector3Int> Cells()
        {
            if(points.Count==0) yield break;
            yield return points[0];
            for(int i=1;i<points.Count;i++)
            {
                var a=points[i-1];
                var d=points[i]-a;
                int n=Math.Max(Math.Abs(d.x),Math.Abs(d.z));
                for(int j=1;j<=n;j++)
                    yield return a+Vector3Int.RoundToInt((Vector3)d*(j/(float)n));
            }
        }

        internal Walk Reject(string reason,Vector3Int at)
        {
            denied=reason;stop=at;
            return this;
        }
    }

    int WalkHeight(int x,int z)
    {
        var site=new Site(this,x,z);
        if(site.asphalt || OnBridge(x,z)) return HighwayY;
        if(Pier(x,z)) return WaterLine+2;
        int h=Elevation(x,z,site,out int surface);
        return site.DirtRoad && surface==0 ? h+TrackSurface(x,z,site,out _,out _,out _) : h;
    }

    internal Walk WalkTo(int home,StreetPlace place,int seat)
    {
        var route=new Walk();
        var p=plots[home];
        var lane=p.lane;
        var gate=yards[home].gate;
        var door=p.house.entry;
        int s=p.Entrance;
        route.Add(new Vector3Int(door.x,Ground,door.z));
        Vector3Int Road(int u)
        {
            int axis=lane.tracks==null?lane.axis[u]:Mathf.RoundToInt(lane.tracks[u-lane.start].center);
            var at=lane.Point(u,axis);
            at.y=WalkHeight(at.x,at.z);
            return at;
        }
        void CrossVerge(int u,Vector3Int from,Vector3Int to)
        {
            int first=lane.T(from.x,from.z), last=lane.T(to.x,to.z);
            for(int t=first;t!=last;t+=Math.Sign(last-first))
            {
                var at=lane.Point(u,t);
                at.y=WalkHeight(at.x,at.z);
                route.Add(at);
            }
            route.Add(to);
        }
        Vector3Int Bend(int u)=>lane.Point(u,lane.axis[u]+p.side*(lane.front+Plot.WalkDepth));
        for(int u=p.Door;u!=s;u+=Math.Sign(s-p.Door)) route.Add(Bend(u));
        route.Add(Bend(s));
        route.Add(gate);
        if(Array.IndexOf(data.closedGates,home)>=0) return route.Reject($"Перекрыта калитка №{home}",gate);
        if(place.pier ? lane!=lanes[1] : yards[home].street!=place.street)
            return route.Reject("Нет пути по этой улице",gate);
        var dest=place.seats[seat]-Vector3Int.up;
        var bank=lanes[6];
        int target=place.pier?bank.axis[bank.start]:lane.S(dest.x,dest.z);
        CrossVerge(s,gate,Road(s));
        int delta=Math.Sign(target-s);
        for(int u=s;u!=target;u+=delta) route.Add(Road(u));
        route.Add(Road(target));
        if(place.pier)
        {
            if(!data.bankAccess) return route.Reject("Спуск к берегу закрыт",Road(target));
            for(int z=bank.start;z<=bank.end;z++)
            {
                int x=bank.axis[z];
                route.Add(new Vector3Int(x,WalkHeight(x,z),z));
            }
            route.Add(new Vector3Int(pierX,place.center.y,dest.z));
        }
        else
        {
            // От дороги к своему ряду. У второго места в ряду проход общий с первым.
            int across=(int)Vector3.Dot(dest-place.center,place.along);
            CrossVerge(target,Road(target),place.Point(across,0,-StreetPlace.HalfStrip));
        }
        route.Add(dest);
        return route;
    }
}
