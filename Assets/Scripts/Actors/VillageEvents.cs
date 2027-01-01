using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed class Tie
    {
        internal readonly HashSet<string> reasons=new();
        internal int trust,help,years,sympathy,familiarity,attachment,frequency;
    }

    internal sealed class Company
    {
        internal int id,from,to;
        internal string title;
        internal VillagePlan.StreetPlace place,initial;
        internal readonly Dictionary<int,VillagePlan.Walk> routes=new();
        internal readonly Dictionary<int,int> seats=new();
        internal readonly List<int> members=new();
        internal readonly Dictionary<int,string> roles=new();
        internal readonly List<int> alternatives=new();
        internal bool cancelled,domino,tea,bottle;
        internal int broughtSet,maintainer;
        internal string choice;
        internal double confirmed=-1;
        internal bool Scheduled(int hour)=>hour>=from && hour<to;
        internal bool Active(int hour)=>!cancelled && Scheduled(hour);
    }

    internal readonly HashSet<int> lostSites=new();
    internal readonly Dictionary<(int site,int root),VillagePlan.Walk> deniedWalks=new();

    internal readonly Dictionary<(int from,int to),Tie> ties=new();
    internal readonly List<Company> groups=new();
    internal sealed partial class Creature
    {
        internal VillagePlan.StreetPlace meeting;
        internal int seat=-1;
    }

    void ConnectPeople(Resident from,Resident to,string reason)
    {
        if(from==to) return;
        var key=(from.id,to.id);
        if(!ties.TryGetValue(key,out var link))
        {
            var random=new SimRandom((uint)village.Seed);
            random.Seed(1763+from.id,to.id);
            link=new Tie {years=random.Ri(Math.Min(from.age,to.age)+1),trust=30+random.Ri(60),
                help=random.Ri(101),sympathy=random.Ri(141)-40,familiarity=30+random.Ri(71),
                attachment=random.Ri(101),frequency=random.Ri(101)};
            ties.Add(key,link);
        }
        if(!link.reasons.Add(reason)) return;
        if(reason=="Родня") link.trust=Math.Max(link.trust,75);
        if(reason=="Спор о меже") {link.trust/=3; link.help/=4; link.sympathy=-Math.Abs(link.sympathy);}
    }

    Company Group(string name,VillagePlan.StreetPlace place,IList<Creature> members,int from,int to)
    {
        var g=new Company {id=groups.Count+1,title=name,place=place,initial=place,from=from,to=to};
        foreach(var c in members)
        {
            g.roles[c.root]=g.members.Count==0?"Организатор":"Участник";
            g.seats.Add(c.root,g.members.Count);
            g.routes.Add(c.root,village.WalkTo(c.lot,place,g.members.Count));
            g.members.Add(c.root);
            foreach(var other in members) ConnectPeople(c.resident,other.resident,name);
        }
        g.choice=place.pier?"Свободные мостки":place.alcove==village.data.preferSeclusion ?
            (place.alcove?"Уединение у ограды":"Обзор улицы"):"Свободный стол в пределах своей улицы";
        foreach(var option in village.places.Where(a=>!place.pier && a!=place && a.street==place.street &&
            a.Fits(members.Count,true,village.data.usableTables))
            .OrderBy(a=>(a.center-place.center).sqrMagnitude)) g.alternatives.Add(option.id);
        groups.Add(g);
        return g;
    }

    internal static IEnumerable<VillagePlan.StreetPlace> Preferred(VillagePlan plan) =>
        plan.places.OrderByDescending(a=>a.alcove==plan.data.preferSeclusion).ThenBy(a=>a.id);

    void SocialLife()
    {
        var people=all.Where(a=>a.Person).OrderBy(a=>a.id).ToArray();
        foreach(var r in residents.Values)
            foreach(var relative in Kin(r)) ConnectPeople(r,relative,"Родня");
        foreach(var a in people)
        foreach(var b in people)
        {
            if(a==b) continue;
            var u=a.resident;var v=b.resident;
            if(u.lot==v.lot) ConnectPeople(u,v,"Один дом");
            else if((u.home-v.home).sqrMagnitude<100*100 && village.yards[u.lot].street==village.yards[v.lot].street)
            {
                ConnectPeople(u,v,"Соседи");
                if(VoxelRenderer.Hash(u.id,village.Seed,v.id)<.04f) ConnectPeople(u,v,"Спор о меже");
            }
            if(u.role==v.role && (u.home-v.home).sqrMagnitude<220*220) ConnectPeople(u,v,"Общее дело");
        }
        bool control=village.data.controlStreet;
        if(control)
        {
            Resident Named(string s)=>residents.Values.Single(r=>r.fullName==s);
            ConnectPeople(Named("Василий"),Named("Мария"),"Помощь с дровами");
        }
        var busy=new HashSet<int>();
        foreach(var place in Preferred(village))
        {
            bool test=control && place.near==4;
            if(control && place.near<=12 && !test) continue;
            bool Nearby(Creature c)=>Vector3.Distance(c.resident.home,(Vector3)place.center*vs)<350 &&
                village.yards[c.lot].street==place.street;
            bool Available(Creature c)
            {
                if(Array.IndexOf(village.data.closedGates,c.lot)<0) return true;
                deniedWalks[(place.id,c.root)]=village.WalkTo(c.lot,place,0);
                return false;
            }
            IEnumerable<Creature> Candidates(string id) => people.Where(c=>c.resident.interests.Contains(id) &&
                (test ? c.lot<=12 : place.garage ? c.lot is >=14 and <=17 :
                    (!control || c.lot>12 && (!village.garageTrial || c.lot is <14 or >17)) && Nearby(c)))
                .Where(Available).OrderBy(c=>(c.resident.home-(Vector3)place.center*vs).sqrMagnitude).ThenBy(c=>c.id);

            if(place.garage && village.data.tackle && village.data.usableTables)
            {
                var fishers=Candidates("activity.fish").Take(2).ToList();
                if(fishers.Count==2)
                {
                    Group("Подготовка снастей",place,fishers,6,8);
                    if(village.data.bankAccess)
                    {
                        var pier=new VillagePlan.StreetPlace {id=20017,near=-1,pier=true,
                            center=village.PierEnd,approach=village.PierEnd-Vector3Int.forward*(12*village.riverSide)};
                        foreach(int x in new[]{-4,4})
                            pier.seats.Add(pier.center+new Vector3Int(x,1,-4*village.riverSide));
                        Group("Рыбалка",pier,fishers,9,12);
                    }
                }
            }
            var hunters=Candidates("activity.hunt").Where(c=>!groups.Any(g=>g.from==6 && g.members.Contains(c.root)))
                .Take(place.seats.Count).ToList();
            if(hunters.Count>1) Group("Охота • сбор перед выходом",place,hunters,6,8);
            var team=Candidates("activity.domino").Where(c=>!busy.Contains(c.id)).Take(4).ToList();
            if(team.Count<2 || !place.Fits(team.Count,true,village.data.usableTables)) continue;
            var supplier=test?team.Find(c=>c.name=="Николай"):team[0];
            bool playing=village.data.dominoSet && supplier!=null;
            if(!playing && (!village.data.drinks || !team.Any(a=>a.resident.interests.Contains("activity.tea"))))
                continue;
            var observer=Candidates("activity.chat").FirstOrDefault(c=>!team.Contains(c) && !busy.Contains(c.id));
            if(observer!=null && place.seats.Count>4 && village.data.observerSpace) team.Add(observer);
            var group=Group(playing?"Домино":"Разговор за чаем",place,team,18,22);
            group.domino=playing;
            group.maintainer=(test?team.Find(c=>c.name=="Пётр")??team[0]:team[0]).root;
            if(playing) group.broughtSet=supplier.root;
            group.tea=village.data.drinks && team.Any(a=>a.resident.interests.Contains("activity.tea"));
            group.bottle=playing && village.data.drinks &&
                team.Any(a=>a!=observer && a.resident.interests.Contains("activity.drink"));
            if(observer!=null && team.Contains(observer))
            {
                group.roles[observer.id]="Наблюдатель";
                group.seats[observer.id]=4;
                group.routes[observer.id]=village.WalkTo(observer.lot,place,4);
            }
            foreach(var participant in team) busy.Add(participant.id);
            if(!group.Active(village.data.hour)) continue;
            for(int i=0;i<team.Count;i++)
            {
                var c=team[i];
                c.company=group.id;
                c.meeting=place;
                c.seat=group.seats[c.root];
                c.position=((Vector3)place.seats[c.seat]+new Vector3(.5f,0,.5f))*vs;
                c.facing=Flat(place.Surface*vs-c.position).normalized;
                c.activity=c==observer?"Наблюдает":group.title;
                if(c==observer || !playing) continue;
                if(group.bottle && c.resident.interests.Contains("activity.drink"))
                {
                    c.Drink(test && c.name=="Николай"?2:1);
                    c.activity+=" и выпивка";
                }
                else if(group.tea && c.resident.interests.Contains("activity.tea")) c.activity+=" и чай";
            }
        }
        foreach(var group in groups.Where(g=>g.from<18 && g.Active(village.data.hour)))
        for(int i=0;i<group.members.Count;i++)
        {
            var c=people.Single(a=>a.id==group.members[i]);
            c.company=group.id;c.meeting=group.place;c.seat=i;c.activity=group.title;
            c.position=((Vector3)group.place.seats[i]+new Vector3(.5f,0,.5f))*vs;
        }
    }

    // null означает, что место сейчас за границей загруженных колонок.
    bool? AvailableNow(VillagePlan.StreetPlace place)
    {
        if(world==null) return null;
        var t=place.Top;
        var a=place.approach+Vector3Int.up;
        if(!world.In(t.x,t.y,t.z) || !world.In(a.x,a.y,a.z) ||
            !Loaded((Vector3)t*vs) || !Loaded((Vector3)a*vs)) return null;
        if(!registry.woody[world.g[world.Idx(t.x,t.y,t.z)]]) return false;
        bool Free(Vector3Int p)
        {
            int k=world.Idx(p.x,p.y,p.z);
            return registry.kind[world.g[k]]!=MatKind.Liquid && !registry.BlocksActor(world.g[k],world.state[k]);
        }
        if(!Free(a)) return false;
        if(place.pier || place.seats.Count==0) return true;
        // Кромки и проходы к обоим рядам. Не считаем пустую память непроходимой.
        foreach(int x in new[]{VillagePlan.StreetPlace.LeftSeat,VillagePlan.StreetPlace.RightSeat})
        {
            for(int z=-VillagePlan.StreetPlace.HalfStrip;z<=VillagePlan.StreetPlace.SeatOffset;z++)
            {
                var cell=place.Point(x,1,z);
                if(!Loaded((Vector3)cell*vs)) return null;
                for(int y=2;y<ResidentLook.Clearance;y++)
                    if(!Free(cell+Vector3Int.up*y)) return false;
            }
        }
        return true;
    }

    internal void LostPlace(Company g)
    {
        var old=g.place;
        lostSites.Add(old.id);
        // Забронированный на то же время стол остаётся за первой компанией.
        // Решение не трогает исходную перепись, связи и позиции тел.
        VillagePlan.StreetPlace replacement=null;
        if(!old.pier && g.members.Count!=0)
            foreach(int id in g.alternatives)
            {
                var p=village.places.Find(a=>a.id==id);
                if(p==null || lostSites.Contains(id) || !p.Fits(g.members.Count,true,village.data.usableTables) ||
                   g.seats.Values.Any(i=>i>=p.seats.Count) || !village.InZone(p.center) ||
                   groups.Any(other=>other!=g && !other.cancelled && other.place==p && other.from<g.to && g.from<other.to) ||
                   g.members.Any(root=>!village.WalkTo(residents[root].lot,p,g.seats[root]).Open)) continue;
                if(AvailableNow(p)==false) { lostSites.Add(id);continue; }
                replacement=p;break;
            }
        g.cancelled=replacement==null;
        g.confirmed=-1;
        if(replacement!=null) g.place=replacement;
        g.choice=g.cancelled?"Место недоступно, свободной замены нет":
            $"Место у №{old.near} недоступно, выбран свободный стол у №{replacement.near}";
        foreach(var c in all)
        {
            if(c.company!=g.id || c.meeting!=old) continue;
            c.meeting=replacement;
            if(g.cancelled)
            {
                c.activity=null;c.seat=-1;c.company=0;c.friends=0;
                c.spawn=c.resident?.home??c.position;
            }
            else c.spawn=((Vector3)replacement.seats[c.seat]+new Vector3(.5f,0,.5f))*vs;
            c.walkUntil=0;
            if(c.memory<=0) { c.ClearPath();c.routeDelay=0; }
            debug?.Log(c,g.choice);
        }
    }

    void CheckMeetings()
    {
        foreach(var g in groups)
        {
            if(!g.Active(village.data.hour)) continue;
            var usable=AvailableNow(g.place);
            if(!usable.HasValue) continue;
            if(!usable.Value) LostPlace(g);
            else g.confirmed=clock.elapsed;
        }
    }
}
