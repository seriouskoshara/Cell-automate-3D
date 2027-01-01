using System;
using System.Collections.Generic;
using UnityEngine;
using Role=BlockModel.HouseRole;
using Room=HousePlan.Room;

// Комплект задаётся прямо в моделях. Роль определяет занятие, поле «Назначение»
// связывает вещи одной сцены. Порядок задаётся номерами вариантов, а не порядком импорта.
internal sealed class EstateCompositions
{
    internal sealed class Set
    {
        internal readonly string title;
        internal readonly List<BlockModel> items=new();
        internal int since, height;
        readonly List<Vector3Int> sizes=new();
        readonly Dictionary<Vector2Int,Spot[]> layouts=new();
        internal Set(string title)=>this.title=title;
        internal void Add(BlockModel m)
        {
            items.Add(m);
            var size=HousePlan.Dimensions(m);
            sizes.Add(size);
            since=Math.Max(since,m.furnishing.since);
            height=Math.Max(height,size.y);
        }

        // Для каждой формы столешницы ищем раскладку один раз на каталог.
        // Сначала оставляем промежуток для рук. Если тесно, разрешаем соседние клетки.
        internal Spot[] Layout(int w,int d)
        {
            var key=new Vector2Int(w,d);
            if(layouts.TryGetValue(key,out var result))return result;
            if(items.Count<2||items.Count>6)return layouts[key]=null;
            var spots=new Spot[items.Count];
            int budget=12000;
            bool Fill(int i,int gap)
            {
                if(i==items.Count)return true;
                var s=sizes[i];
                for(int turn=0;turn<(s.x==s.z?1:2);turn++){
                    int a=turn==0?s.x:s.z,b=turn==0?s.z:s.x;
                    for(int z=0;z<=d-b;z++)for(int x=0;x<=w-a;x++){
                        if(--budget<0)return false;
                        var padded=new RectInt(x-gap,z-gap,a+2*gap,b+2*gap);
                        int j=0;
                        while(j<i&&!spots[j].area.Overlaps(padded))j++;
                        if(j<i)continue;
                        spots[i]=new Spot(new RectInt(x,z,a,b),turn,s);
                        if(Fill(i+1,gap))return true;
                    }
                }
                return false;
            }
            if(!Fill(0,1)&&!Fill(0,0))return layouts[key]=null;
            int right=0,back=0;
            foreach(var spot in spots){
                right=Math.Max(right,spot.area.xMax);
                back=Math.Max(back,spot.area.yMax);
            }
            for(int i=0;i<spots.Length;i++){
                var spot=spots[i];
                var rect=spot.area;
                rect.position+=new Vector2Int((w-right)/2,(d-back)/2);
                spots[i]=new Spot(rect,spot.turn,spot.size);
            }
            return layouts[key]=spots;
        }
    }

    internal readonly struct Spot
    {
        internal readonly RectInt area;
        internal readonly int turn;
        internal readonly Vector3Int size;
        internal Spot(RectInt area,int turn,Vector3Int size){this.area=area;this.turn=turn;this.size=size;}
    }

    readonly Dictionary<Role,List<Set>> byRole=new();
    internal EstateCompositions(Dictionary<Role,List<BlockModel>> models)
    {
        for(Role r=Role.TeaThings;r<Role.BedroomStorage;r++){
            var groups=byRole[r]=new List<Set>();
            foreach(var m in models[r]){
                var title=m.furnishing.purpose;
                if(string.IsNullOrWhiteSpace(title)||m.furnishing.support==BlockModel.Furnishing.Support.Floor)continue;
                var group=groups.Find(g=>g.title==title);
                if(group==null){group=new Set(title);groups.Add(group);}
                group.Add(m);
            }
        }
    }

    // Веса меняют частоту занятия, сохраняя шанс встретить его в другом дворе.
    static int Weight(EstatePlan e,Room room,Role role)
    {
        if(!e.occupied&&role is Role.IndoorPlants or Role.Garden or Role.Husbandry or Role.Fishing)return 0;
        bool family=e.people>1||e.household==HousePlan.Household.Summer;
        return room switch{
            Room.Kitchen=>role switch{
                Role.TeaThings=>e.vocation=="role.pensioner"?8:4,
                Role.Supper=>e.household==HousePlan.Household.Company?8:4,
                Role.Dairy or Role.Harvest=>e.vocation=="role.farmer"?5:2,
                Role.Cooking or Role.Baking or Role.Canning=>3,
                _=>0},
            Room.Bedroom=>role switch{
                Role.Care=>e.vocation is "role.nurse" or "role.pensioner"?7:2,
                Role.Reading or Role.Grooming=>3,
                Role.Linen or Role.SewingKit or Role.Travel=>2,
                Role.Children=>family?2:0,
                _=>0},
            Room.Living=>role switch{
                Role.Children=>family?4:1,
                Role.Leisure or Role.Paperwork or Role.Reading or Role.SewingKit or Role.IndoorPlants or Role.Electronics=>3,
                Role.Care or Role.Linen or Role.Travel=>1,
                Role.Fishing=>e.vocation is "role.fisher" or "role.hunter"?6:1,
                _=>0},
            Room.Store=>role switch{
                Role.Carpentry or Role.Repair=>e.vocation=="role.mechanic"?7:3,
                Role.Motor=>e.vocation is "role.mechanic" or "role.driver"?6:2,
                Role.Garden or Role.Husbandry=>e.vocation=="role.farmer"?6:3,
                Role.Fishing=>e.vocation is "role.fisher" or "role.hunter"?6:2,
                _=>0},
            _=>0
        };
    }

    internal Set Choose(EstatePlan e,Room room,int key,Vector3Int size,int headroom,int capacity,
        List<(int space,string title)> placed)
    {
        int total=0;
        for(Role r=Role.TeaThings;r<Role.BedroomStorage;r++)total+=Weight(e,room,r);
        if(total==0)return null;
        int choice=EstatePlan.Roll(e.stock,key,total);
        for(Role r=Role.TeaThings;r<Role.BedroomStorage;r++){
            choice-=Weight(e,room,r);
            if(choice>=0)continue;
            var sets=byRole[r];
            if(sets.Count==0)return null;
            int first=EstatePlan.Roll(e.stock,key+1,sets.Count);
            for(int i=0;i<sets.Count;i++){
                var set=sets[(first+i)%sets.Count];
                if(set.since>e.era||set.height>headroom||capacity>0&&set.items.Count>capacity)continue;
                bool used=false;
                foreach(var scene in placed)if(scene.title==set.title){used=true;break;}
                if(!used&&set.Layout(size.x,size.z)!=null)return set;
            }
            return null;
        }
        return null;
    }
}
