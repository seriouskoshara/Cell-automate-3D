using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePlan
{
    internal int Seed => seed;
    internal bool ImpactMode => after;
    internal bool InZone(Vector3 point) => !after ||
        new Vector2(point.x-impact.x,point.z-impact.z).sqrMagnitude < InsideRadius*InsideRadius;

    internal void Wildlife(Action<Species,Vector3Int,int> place)
    {
        void Pack(Species kind,float chance,int min,int max)
        {
            var rng=new SimRandom((uint)seed);
            rng.Seed(720,(int)kind);
            if(rng.Rf()>chance) return;
            int n=min+rng.Ri(max-min+1);
            for(int i=0;i<2000;i++)
            {
                int x=Middle-1650+rng.Ri(3300), z=Middle-1650+rng.Ri(3300);
                if(!InZone(new Vector3(x,0,z))) continue;
                var site=new Site(this,x,z);
                if(site.plot!=null || site.clearance<18 || kind==Species.Wolf && !Forest(x,z,site)) continue;
                int h=Elevation(x,z,site,out int surface);
                if(surface>0) continue;
                for(int j=0;j<n;j++)
                {
                    int u=x+(j%4)*10,v=z+j/4*10;
                    var other=new Site(this,u,v);
                    int y=Elevation(u,v,other,out int level);
                    if(level==0 && other.plot==null)
                        place(kind,new Vector3Int(u,y+1+(kind==Species.Crow?20:0),v),-(int)kind);
                }
                return;
            }
        }
        Pack(Species.Wolf,.3f,2,5);
        Pack(Species.Boar,.6f,1,6);
        Pack(Species.Fox,.75f,1,3);
        Pack(Species.Crow,1,8,25);
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int id,root,parent,generation,lot,pack;
        internal Species kind;
        internal Vector3 position;
        internal VillagePlan.Pen pen;
        internal bool retired;
        internal bool Person => kind==Species.Human;
    }
    readonly VillagePlan village;
    internal readonly List<Creature> archive=new();
    readonly float vs;
    internal readonly List<Creature> all=new();
    int serial;
    internal VillagePopulation(VillagePlan village,float vs)
    {
        this.village=village;
        this.vs=vs;
        int pack=0;
        foreach(var f in village.farms)
        {
            if(f.people==0) continue;
            for(int i=f.lot==0?1:0;i<f.people;i++)
                Add(Species.Human,f.homeCells[i],0,f.lot);
            if(f.cat) Add(Species.Cat,village.houses[f.lot].entry,0,f.lot);
            foreach(var pen in f.pens)
            {
                pack++;
                for(int i=0;i<pen.group.Length;i++) Add(pen.group[i],pen.Place(i),pack,f.lot,pen);
            }
        }
        village.Wildlife((kind,p,group)=>Add(kind,p,group,-1));
        Families();
        Individuality();
        Relations();
        PlaceTools();
        DressResidents();
        if(Run)
        {
            // Отбор после визитов. Состав семьи и держатель предмета одинаковы по обе стороны удара.
            foreach(var c in all)
                if(!village.InZone(c.position/vs) && c.rifle!=null) c.rifle.holder=-2;
            foreach(var c in all)
                if(!village.InZone(c.position/vs))
                {
                    Size(c);
                    c.excluded=true;
                    if(c.tool!=null) c.tool.holder=-2;
                    archive.Add(c);
                }
            all.RemoveAll(c=>c.excluded);
            Components();
        }
        foreach(var c in all) { Size(c); Observe(c); c.spawn=c.waypoint=c.position; }
    }

    void Add(Species species,Vector3Int point,int pack,int lot,VillagePlan.Pen pen=null)
    {
        int id=++serial;
        all.Add(new Creature { id=id,root=id,pack=pack,pen=pen,lot=lot,kind=species,
            position=((Vector3)point+new Vector3(.5f,0,.5f))*vs });
    }
}

internal sealed partial class VillagePopulation
{
    internal enum Skill { Hunter, Farmer, Novice, Drunk }
    internal sealed class Rifle
    {
        internal readonly int lot;
        internal int holder,rounds=2;
        internal float reload;
        internal Vector3 position;
        internal Rifle(int lot,Vector3 position) { this.lot=lot;this.position=position; }
    }
    internal sealed partial class Creature
    {
        internal int spouse,company,owner,visiting=-1;
        internal Skill skill;
        internal Rifle rifle;
    }
    internal readonly List<Rifle> rifles=new();
    void Relations()
    {
        var rng=new SimRandom((uint)village.Seed);
        var owners=new Dictionary<int,Creature>();
        var candidates=new List<(float rank,Creature owner)>();
        foreach(var c in all)
        {
            if(!c.Person || c.lot==0 || !owners.TryAdd(c.lot,c)) continue;
            rng.Seed(729,c.lot);
            candidates.Add((rng.Rf()*(c.resident.role=="role.hunter" ? .5f : 1),c));
        }
        // Лимит общий для ружей в руках и у дверей. Владельцы животных есть и в безоружных дворах.
        candidates.Sort((a,b)=>a.rank!=b.rank ? a.rank.CompareTo(b.rank) : a.owner.lot.CompareTo(b.owner.lot));
        int count=Mathf.RoundToInt(candidates.Count*village.data.rifleShare);
        for(int i=0;i<count;i++)
        {
            var c=candidates[i].owner;
            var gun=new Rifle(c.lot,(Vector3)village.houses[c.lot].entry*vs);
            rifles.Add(gun);
            rng.Seed(728,c.root);
            if(rng.Rf()<.58f) { gun.holder=c.id; c.rifle=gun; }
        }
        SocialLife();
        foreach(var c in all)
            if(!c.Person && owners.TryGetValue(c.lot,out var owner)) c.owner=owner.root;
    }
}
