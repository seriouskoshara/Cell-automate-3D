using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Resident
    {
        internal VillageCatalog settings;
        internal string role,temper;
        internal int craft,melee,husbandry;
        internal Skill aim;
        internal readonly HashSet<string> traits=new(),interests=new();
        internal string AgeGroup=>age>=60?"Пожилой":age<35?"Молодой":"Зрелый";
    }
    internal sealed partial class Creature
    {
        internal int alcohol;
        internal float soberIn;
        internal double lastSoberCheck;
        internal string activity;
        internal void Drink(int portions)
        {
            if(portions<=0) return;
            alcohol+=portions;
            soberIn=alcohol*180;
        }
        internal string Condition=>alcohol switch {0=>"Трезв",1=>"Выпил",2=>"Пьян",_=>"Сильно пьян"};
    }

    void Individuality()
    {
        var rng=new SimRandom((uint)village.Seed);
        var data=village.data;
        string[] temper={"Осторожный","Упрямый","Агрессивный","Безрассудный","Пугливый"};
        foreach(var c in all.Where(a=>a.Person))
        {
            var r=c.resident;
            r.settings=data;
            rng.Seed(1610,c.root);
            var role=data.roles[rng.Ri(data.roles.Length)];
            if(c.lot>=0&&c.lot<village.houses.Length&&village.houses[c.lot].estate is EstatePlan estate &&
                village.farms[c.lot].homeCells.Count>0 && UnityEngine.Vector3Int.FloorToInt(r.home/vs)==village.farms[c.lot].homeCells[0]){
                int match=Array.FindIndex(data.roles,v=>v.id==estate.vocation);
                if(match>=0)role=data.roles[match];
            }
            r.role=role.id;
            r.temper=temper[rng.Ri(temper.Length)];
            rng.Seed(1611,c.root);
            r.craft=rng.Ri(4);r.melee=rng.Ri(4);r.husbandry=rng.Ri(4);
            r.aim=(Skill)rng.Ri(3);
            rng.Seed(1612,c.root);
            for(int i=rng.Ri(4);i>0;i--)
            {
                string key=data.traits[rng.Ri(data.traits.Length)].id;
                if(key=="trait.quiet" && r.traits.Contains("trait.social") ||
                   key=="trait.social" && r.traits.Contains("trait.quiet")) continue;
                r.traits.Add(key);
            }
            if(!string.IsNullOrEmpty(role.requires)) r.interests.Add(role.requires);
            for(int i=0;i<data.activities.Length;i++)
            {
                rng.Seed(1620+i,c.root);
                var a=data.activities[i];
                float frequency=a.id switch {"activity.domino"=>.42f,"activity.drink"=>.30f,_=>.22f};
                if(rng.Rf()<frequency*a.weight) r.interests.Add(a.id);
            }
            if(village.data.controlStreet && c.lot<=12)
            {
                r.interests.Clear();
                if(c.lot is 5 or 6 or 8 or 11 && r.fullName is not ("Анна" or "Людмила")) r.interests.Add("activity.domino");
                if(r.fullName is "Пётр" or "Николай")
                    r.interests.UnionWith(new[]{"activity.hunt","activity.drink"});
                if(c.lot==8) { r.role="role.hunter";r.aim=Skill.Hunter;r.interests.Add("activity.hunt"); }
                if(c.lot==6) r.interests.Add("activity.tea");
                if(r.fullName=="Людмила") r.interests.Add("activity.chat");
            }
            if(village.garageTrial && c.lot is >=14 and <=17)
            {
                r.interests.Clear();
                r.interests.Add("activity.domino");
                if(c.lot<17) r.interests.Add("activity.drink");
                if(c.lot<16) { r.interests.Add("activity.fish");r.role="role.fisher"; }
                if(c.lot==17) r.role="role.mechanic";
            }
            c.skill=r.aim;
        }
    }

    void Sober(Creature c)
    {
        if(c.alcohol==0 || clock==null) return;
        float dt=(float)Math.Max(0,clock.elapsed-c.lastSoberCheck);
        c.lastSoberCheck=clock.elapsed;
        c.soberIn=Math.Max(0,c.soberIn-dt);
        c.alcohol=(int)Math.Ceiling(c.soberIn/180);
    }
}
