using System;
using UnityEngine;

// The order of slot values matches the baked library in bake-unity.mjs.
[Serializable]
public struct ResidentLook
{
    // Сетка моделей и пропорции редактора остаются в исходных шестнадцатых.
    internal const float WorldScale=1.2f;
    internal const int Clearance=16; // (13 + 5/16) × 1,2 с округлением вверх
    internal float HeightCells(int extra=0) => (Height+extra)*(WorldScale/16f);
    // В самом узком проходе семь клеток. Оставляем по 0,1 для шага вдоль стены.
    internal static float DiameterCells(float width) => Mathf.Min(width*WorldScale,6.8f);

    public enum Build { М1, М2, М3, Ж1, Ж2, Ж3 }
    public enum Eyes { Близкая, Средняя, Широкая }
    public enum Nose { Короткий, Прямой, Широкий, Горбинка }
    public enum Ears { Маленькие, Средние, Оттопыренные }
    public enum Jaw { Узкая, Округлая, Широкая }
    public enum Beard { Нет, Усы, Короткая, Окладистая }
    public enum Hair { Короткая, Пробор, Пучок, Каре }
    public enum Tone { Каштановый, Русый, Пепельный, Седой }
    public enum Hat { Нет, Кепка, Косынка }
    public enum Top { Футболка, Рубашка, Куртка }
    public enum Bottom { Брюки, Трико, Юбка }
    public enum Fabric { Синий, Зелёный, Кирпичный, Грифельный, Песочный }
    public enum Pants { Индиго, Коричневый, Графитовый, Оливковый }
    public Build build;
    [Range(-5,5)] public int heightOffset;
    // Independent of the clothing variant. Zero retains the build's proportions.
    [Range(-12,12)] public int shoulders,hips;
    [Range(-15,15)] public int muscle;
    [Range(-30,60)] public int fat;
    public Eyes eyes;
    public Nose nose;
    public Ears ears;
    public Jaw jaw;
    public Beard beard;
    public Hair hair;
    public Tone tone;
    public Hat hat;
    public Top top;
    public Bottom bottom;
    public Fabric upper;
    public Pants lower;
    public int BaseHeight => 16*(11+(int)build%3);
    public int Height => BaseHeight+Mathf.Clamp(heightOffset,-5,5);
    public bool Woman => (int)build>=3;

    // Separate streams keep wardrobe changes from rerolling faces or stature.
    public static ResidentLook Generate(int seed,int id,Build build,int age,string role=null,int variant=0)
    {
        int Pick(int slot,int count)
        {
            uint x=unchecked((uint)seed*0x85ebca6bu ^ (uint)id*0x9e3779b9u ^
                             (uint)slot*0xc2b2ae35u ^ (slot==0?0u:(uint)variant*0x27d4eb2du));
            x^=x>>16; x=unchecked(x*0x7feb352du); x^=x>>15; x=unchecked(x*0x846ca68bu);
            return (int)((x^(x>>16))%(uint)count);
        }
        bool woman=(int)build>=3;
        var look=new ResidentLook {
            build=build,heightOffset=Pick(0,11)-5,
            shoulders=Pick(14,11)-5,hips=Pick(15,9)-4,
            muscle=Mathf.Clamp(Pick(16,15)-6-Math.Max(0,age-48)/6,-15,15),
            fat=Mathf.Clamp(Pick(17,35)-17+Math.Max(0,age-35)/2,-30,60),
            eyes=(Eyes)Pick(1,3), nose=(Nose)Pick(2,4), ears=(Ears)Pick(3,3), jaw=(Jaw)Pick(4,3),
            beard=woman || age<32 && Pick(13,3)!=0 ? Beard.Нет : (Beard)Pick(5,4),
            hair=(Hair)Pick(6,woman?4:2),tone=age>=60 ? (Tone)(2+Pick(7,2)) : (Tone)Pick(7,3),
            hat=Pick(8,4)<(age>=60?2:1)? (woman?Hat.Косынка:Hat.Кепка):Hat.Нет,
            top=(Top)Pick(9,3),bottom=(Bottom)Pick(10,woman?3:2),
            upper=(Fabric)Pick(11,5),lower=(Pants)Pick(12,4)
        };
        if(role is "role.mechanic" or "role.hunter" or "role.fisher") look.top=Top.Куртка;
        if(role=="role.hunter")look.hat=Hat.Кепка;
        return look;
    }

    public void Inherit(ResidentLook parent,int feature)
    {
        switch(feature)
        {
            case 0: nose=parent.nose; break;
            case 1: eyes=parent.eyes; break;
            case 2: ears=parent.ears; break;
            case 3: jaw=parent.jaw; break;
            default: throw new ArgumentOutOfRangeException(nameof(feature));
        }
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Resident
    {
        internal ResidentLook look;
        internal bool hasLook,assigned;
        internal int signature;

        internal void GenerateLook(VillagePlan plan,int size)
        {
            look=ResidentLook.Generate(plan.Seed,id,(ResidentLook.Build)(size+(woman?3:0)),age,role);
            hasLook=true;
            signature=(int)((uint)(plan.Seed^id)%4);
            foreach(var item in plan.data.appearances)
                if(item.Matches(plan.Seed,id,plan.data.controlStreet) && item.look.build==look.build)
                {
                    look=item.look;
                    assigned=true;
                }
        }
    }

    void DressResidents()
    {
        // Parents can be absent, live across the street, or appear later in the census.
        void Dress(Resident r)
        {
            if(r.hasLook)return;
            r.GenerateLook(village,(r.id%3+3)%3);
            Resident a=null,b=null;
            foreach(int id in r.parents)
            {
                if(!residents.TryGetValue(id,out var p)||p==r||p==a||p==b)continue;
                if(a==null || id<a.id){ b=a; a=p; }
                else if(b==null || id<b.id)b=p;
            }
            if(a==null || r.assigned)return;
            Dress(a);
            b??=a;
            Dress(b);
            r.signature=a.signature;
            r.look.Inherit(a.look,a.signature);
            int second=b.signature!=a.signature ? b.signature :
                (a.signature+1+(int)((uint)r.id%3))%4;
            r.look.Inherit(b.look,second);
        }
        foreach(var r in residents.Values)Dress(r);
        foreach(var c in all)
        {
            var r=c.resident;
            if(r==null || r.assigned)continue;
            if(c.tool!=null && c.tool.kind!=ToolKind.Knife)r.look.bottom=ResidentLook.Bottom.Брюки;
            if(!village.data.controlStreet) continue;
            if(r.fullName=="Василий")
            {
                r.look.beard=ResidentLook.Beard.Окладистая;
                r.look.tone=ResidentLook.Tone.Седой;
                r.look.upper=ResidentLook.Fabric.Синий;
                r.look.top=ResidentLook.Top.Куртка;
                r.look.hat=ResidentLook.Hat.Кепка;
                r.look.bottom=ResidentLook.Bottom.Трико;
            }
            if(r.fullName=="Мария")
            {
                r.look.hat=ResidentLook.Hat.Косынка;
                r.look.upper=ResidentLook.Fabric.Синий;
                r.look.top=ResidentLook.Top.Рубашка;
            }
            if(r.fullName=="Анна")r.look.top=ResidentLook.Top.Рубашка;
        }
    }
}
