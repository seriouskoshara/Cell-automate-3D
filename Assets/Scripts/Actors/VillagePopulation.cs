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
            var house=village.houses[f.lot];
            for(int i=f.lot==0?1:0;i<f.people;i++)
            {
                var cell=house.layout.Target(i==0 ? HousePlan.Room.Kitchen : HousePlan.Room.Living);
                Add(Species.Human,house.World(cell.x,1,cell.y),0,f.lot);
            }
            if(f.cat) Add(Species.Cat,house.entry,0,f.lot);
            foreach(var pen in f.pens)
            {
                pack++;
                for(int i=0;i<pen.group.Length;i++) Add(pen.group[i],pen.Place(i),pack,f.lot,pen);
            }
        }
        village.Wildlife((kind,p,group)=>Add(kind,p,group,-1));
        Relations();
        if(Run)
        {
            // Отбор после визитов. Состав семьи и держатель предмета одинаковы по обе стороны удара.
            foreach(var c in all)
                if(!village.InZone(c.position/vs) && c.rifle!=null) c.rifle.holder=-2;
            all.RemoveAll(c=>!village.InZone(c.position/vs));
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
        var drinkers=new List<Creature>();
        var owners=new Dictionary<int,Creature>();
        foreach(var f in village.farms)
        {
            if(f.people==0 || f.lot==0) continue;
            var house=village.houses[f.lot];
            var gun=new Rifle(f.lot,(Vector3)house.entry*vs);
            rifles.Add(gun);
            foreach(var c in all)
            {
                if(!c.Person || c.lot!=f.lot) continue;
                rng.Seed(728,c.root);
                c.skill=house.household==HousePlan.Household.Company ? Skill.Drunk : (Skill)rng.Ri(4);
                if(c.skill==Skill.Drunk) drinkers.Add(c);
                if(owners.TryGetValue(f.lot,out var other))
                {
                    c.spouse=other.root;
                    other.spouse=c.root;
                }
                else
                {
                    owners.Add(f.lot,c);
                    if(rng.Rf()<.58f) { gun.holder=c.id; c.rifle=gun; }
                }
            }
        }
        // Компании собираются у одного из местных. Гость сохраняет свой двор и своё ружьё.
        int company=0;
        while(drinkers.Count>=3)
        {
            var host=drinkers[0];
            host.company=++company;
            drinkers.RemoveAt(0);
            drinkers.Sort((a,b)=>
            {
                int d=(a.position-host.position).sqrMagnitude.CompareTo((b.position-host.position).sqrMagnitude);
                return d!=0 ? d : a.id.CompareTo(b.id);
            });
            int guests=drinkers.Count<=5 ? drinkers.Count : Mathf.Min(3,drinkers.Count-3);
            var house=village.houses[host.lot];
            var room=house.layout.Target(HousePlan.Room.Living);
            for(int j=0;j<guests;j++)
            {
                var guest=drinkers[j];
                guest.company=company;
                if(guest.lot==host.lot) continue;
                guest.visiting=host.lot;
                var cell=house.World(room.x+(j%3-1)*7,1,room.y+(j/3==0?4:-4));
                guest.position=((Vector3)cell+new Vector3(.5f,0,.5f))*vs;
            }
            drinkers.RemoveRange(0,guests);
        }
        foreach(var c in all)
            if(!c.Person && owners.TryGetValue(c.lot,out var owner)) c.owner=owner.root;
    }
}
