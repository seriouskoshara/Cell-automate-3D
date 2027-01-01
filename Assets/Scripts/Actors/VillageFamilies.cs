using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Resident
    {
        internal int id,lot,age,years,spouse;
        internal string fullName,origin;
        internal bool woman,present;
        internal readonly List<int> parents=new();
        internal Vector3 home;
    }
    internal readonly Dictionary<int,Resident> residents=new();
    internal sealed partial class Creature { internal Resident resident; }

    internal IEnumerable<Resident> Kin(Resident r) => residents.Values.Where(a=>a!=r &&
        (r.spouse!=0 && a.id==r.spouse || a.parents.Contains(r.id) || r.parents.Contains(a.id) ||
        r.parents.Any(parent=>a.parents.Contains(parent))));

    static readonly string[] men={"Алексей","Григорий","Виктор","Николай","Леонид","Василий","Сергей","Валерий","Иван","Андрей"};
    static readonly string[] women={"Надежда","Валентина","Анна","Людмила","Мария","Вера","Елена","Нина","Ольга","Татьяна"};
    static readonly string[] surnames={"Орлов","Белов","Фомин","Тихонов","Кузнецов","Игнатов","Соколов","Воронов","Ершов","Морозов"};

    // У двора 0 есть житель в переписи, но его телом управляет только игрок.
    // Тот же житель нужен до падения при выключенных NPC.
    internal static Resident PlayerResident(VillagePlan plan,float scale)
    {
        var rng=new SimRandom((uint)plan.Seed);
        rng.Seed(1511,0);
        string surname=surnames[rng.Ri(surnames.Length)];
        bool woman=rng.Ri(2)==0;
        var r=new Resident {id=0,lot=0,woman=woman,present=true,origin="Местный",
            home=(Vector3)plan.spawn*scale,settings=plan.data,
            fullName=(woman?women:men)[rng.Ri(men.Length)]+" "+surname+(woman?"а":"")};
        rng.Seed(1610,0);
        r.role=plan.data.roles[rng.Ri(plan.data.roles.Length)].id;
        r.years=r.age=r.role=="role.pensioner" ? 60+rng.Ri(20) : 25+rng.Ri(35);
        if(plan.home.estate is EstatePlan estate && Array.Exists(plan.data.roles,role=>role.id==estate.vocation)){
            r.role=estate.vocation;r.years=r.age=estate.age;
        }
        r.GenerateLook(plan,plan.PlayerWidth-4);
        return r;
    }

    void Families()
    {
        var rng=new SimRandom((uint)village.Seed);
        residents.Add(0,PlayerResident(village,vs));
        foreach(var f in village.farms)
        {
            if(f.people==0 || f.lot==0) continue;
            var family=all.Where(c=>c.Person && c.lot==f.lot).ToArray();
            rng.Seed(1511,f.lot);
            string surname=surnames[rng.Ri(surnames.Length)];
            bool woman=rng.Ri(2)==0;
            int age=family.Length>2 || family.Length>1 && !f.pair?58+rng.Ri(20):rng.Rf()<.5f?60+rng.Ri(24):25+rng.Ri(35);
            for(int i=0;i<family.Length;i++)
            {
                var c=family[i];
                if(i==0 && village.houses[f.lot].estate is EstatePlan estate)
                    age=family.Length>2||family.Length>1&&!f.pair?Math.Max(estate.age,42):estate.age;
                rng.Seed(1512+i,f.lot);
                var r=c.resident=new Resident {id=c.root,lot=c.lot,present=true,home=c.position,
                    woman=i==0?woman:i==1 && f.pair?!woman:rng.Ri(2)==0,
                    age=i==0?age:i==1 && f.pair?age+rng.Ri(11)-5:18+rng.Ri(Math.Max(1,age-36)),
                    origin=village.houses[f.lot].household==HousePlan.Household.Summer?"Дачник":
                        rng.Ri(5) switch {0=>"Вернулся",1=>"Переселенец",_=>"Местный"}};
                if(village.data.controlStreet)
                {
                    (string name,int years,bool female)=f.lot switch
                    {
                        1=>("Мария",82,true),3=>("Егор",61,false),5 when i==0=>("Пётр",57,false),
                        5=>("Людмила",54,true),6=>("Андрей",31,false),8=>("Василий",64,false),
                        11 when i==0=>("Анна",51,true),11=>("Николай",55,false),_=>("",0,false)
                    };
                    if(years>0) { r.fullName=name;r.age=years;r.woman=female; }
                }
                r.fullName??=(r.woman?women:men)[rng.Ri(men.Length)]+" "+surname+(r.woman?"а":"");
                r.years=r.origin=="Местный"?r.age:1+rng.Ri(r.age);
                c.name=r.fullName;
                residents.Add(r.id,r);
                if(i==1 && f.pair)
                {
                    var partner=family[0];
                    partner.spouse=partner.resident.spouse=r.id;
                    c.spouse=r.spouse=partner.root;
                }
                if((i>1 || i==1 && !f.pair) && r.age+18<=family[0].resident.age)
                {
                    r.parents.Add(family[0].root);
                    if(f.pair && family[1].resident.age>=r.age+18) r.parents.Add(family[1].root);
                }
            }
            if(f.lot%4==1 && family[0].resident.age>=45)
            {
                // Уехавший взрослый ребёнок живёт в городе. Отрицательные ID не занимают номера тел.
                var child=new Resident {id=-f.lot,lot=-1,age=22,origin="Уехал в город",
                    fullName=men[rng.Ri(men.Length)]+" "+surname};
                child.parents.Add(family[0].root);
                residents.Add(child.id,child);
            }
        }
        if(village.data.controlStreet)
        {
            Resident Named(string name)=>residents.Values.Single(r=>r.fullName==name);
            var peter=Named("Пётр");
            peter.parents.Add(Named("Мария").id);
            Named("Анна").parents.Add(Named("Мария").id);
            Named("Андрей").parents.AddRange(new[]{peter.id,Named("Людмила").id});
        }
        else
        {
            var elders=residents.Values.Where(r=>r.age>=58 && r.id>0).OrderBy(r=>r.id).ToArray();
            foreach(var r in residents.Values.Where(r=>r.id>0 && r.age<42 && r.parents.Count==0 && r.spouse==0))
            {
                var parent=elders.Where(a=>a.lot!=r.lot && a.age>=r.age+19 && a.age<=r.age+43 &&
                    (a.home-r.home).sqrMagnitude<160*160).OrderBy(a=>(a.home-r.home).sqrMagnitude).FirstOrDefault();
                if(parent!=null) r.parents.Add(parent.id);
            }
        }
    }
}
