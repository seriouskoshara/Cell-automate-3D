using System;
using System.Collections.Generic;
using UnityEngine;
using Room = HousePlan.Room;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

[Serializable]
public sealed class EstateSettings
{
    [InspectorName("Хозяйства ГХ")] public bool enabled=true;
    [InspectorName("Тип дома")] public EstateType architecture;
    [InspectorName("Застройка")] public int construction;
    [InspectorName("Семья")] public int family;
    [InspectorName("Отделка")] public int finish;
    [InspectorName("Двор")] public int yard;
    [InspectorName("Обстановка")] public int furniture;
    [InspectorName("Запустение")] public int decay;
    [InspectorName("Растительность")] public int garden;
    [Range(0,4), InspectorName("Период (4 — наши дни)")] public int era=4;
}

public enum EstateType
{
    [InspectorName("По истории улицы")] Auto,
    [InspectorName("Изба")] Hut, [InspectorName("Пятистенок")] Five,
    [InspectorName("Шестистенок")] Six, [InspectorName("Крытый двор")] Covered,
    [InspectorName("Сруб с прирубом")] Wing, [InspectorName("Типовой деревянный")] Timber,
    [InspectorName("Типовой кирпичный")] Brick, [InspectorName("Две семьи")] Duplex,
    [InspectorName("Дача")] Summer, [InspectorName("Самострой")] Tower,
    [InspectorName("Недострой")] Unfinished, [InspectorName("Два поколения")] Generations
}

// Идентификаторы локальны для исторического адреса. Нумерация не зависит от окна.
internal sealed partial class EstatePlan
{
    internal const int Version=1, Wall=2, Storey=27, RoofSpace=24;
    internal const int DoubleStandHeight=4+2*Storey+RoofSpace;
    internal static readonly string[] Names={"По улице","Изба","Пятистенок","Шестистенок","Крытый двор",
        "Сруб с прирубом","Колхозный деревянный","Колхозный кирпичный","На две семьи",
        "Дача","Самострой","Недострой","Два поколения"};
    internal static readonly string[] Periods={"Старая улица","Колхоз","Девяностые","Отъезд детей","Наши дни"};
    internal static readonly string[] Roofs={"Вдоль дома","Поперёк дома","Вальмовая","Полувальмовая","Ломаная",
        "Со смещением","Два конька","Односкатная","Низкая шиферная","Высокая двухскатная"};
    internal static readonly string[] Uses={"Огород","Баня","Птица","Мастерская","Летний двор","Сад",
        "Пасека","Скотный двор","Дровяной двор","У воды","Два двора","Теплицы","Старый фундамент","Сеновал"};
    internal readonly int address,seed,structure,decor,stock,damage,yard,plants,era;
    internal readonly EstateType type;
    internal readonly HousePlan.Condition condition;
    internal readonly HousePlan.Household household;
    internal readonly int people,former,repair,order,income,years,roof,pattern;
    internal readonly string vocation;
    internal readonly bool masonry;
    internal readonly List<(int period,string change)> events=new();
    internal readonly List<Space> rooms=new();
    internal readonly List<Opening> openings=new();
    internal readonly List<string> issues=new();
    internal int width,depth,levels=1;
    internal RectInt core,stairs;
    internal bool Double=>levels>1;
    internal string Title=>Names[(int)type];
    internal int Area { get { int a=0;foreach(var room in rooms) a+=room.rect.width*room.rect.height;return a; } }

    internal sealed class Space
    {
        internal int id,floor;
        internal Room role;
        internal string title;
        internal RectInt rect;
        internal bool cold,extension;
        internal Vector2Int target;
        internal float Area=>rect.width*rect.height*HouseLayout.CellArea;
    }
    // normal направлена от a к b. Координата at находится на первом слое стены со стороны a.
    internal sealed class Opening
    {
        internal int id;
        internal Space a,b;
        internal Vector2Int at,normal;
        internal bool window,boarded,leaf;
        internal Vector2Int Across=>new(-normal.y,normal.x);
    }
    internal Opening Front=>openings[0];
    internal Space First(Room r)=>rooms.Find(t=>t.role==r);
    internal Space At(int x,int z,int floor=0)
    {
        foreach(var room in rooms)
            if(room.floor==floor && room.rect.Contains(new Vector2Int(x,z))) return room;
        return null;
    }
    internal static int Roll(int value,int stream,int count)
    {
        var r=new SimRandom((uint)value);r.Seed(stream,Version);
        return r.Ri(count);
    }
    static int Key(int seed,int stream,int salt)=>Roll(unchecked(seed+salt*1009),stream,int.MaxValue);

    internal EstatePlan(int seed,int address,EstateSettings cfg,HousePlan.Condition state,
        HousePlan.Household profile,bool control=false,bool oldStreet=true,bool hero=false,bool allowTower=true)
    {
        this.seed=seed;this.address=address;condition=state;era=cfg.era;
        structure=Key(seed,451,cfg.construction);decor=Key(seed,452,cfg.finish);
        stock=Key(seed,453,cfg.furniture);damage=Key(seed,454,cfg.decay);
        yard=Key(seed,455,cfg.yard);plants=Key(seed,456,cfg.garden);
        int family=Key(seed,457,cfg.family);
        int F(int key,int count)=>Roll(family,key,count);
        bool inUse=state==HousePlan.Condition.InUse;
        household=hero ? HousePlan.Household.Single : profile;
        former=3+F(0,5); repair=F(1,4);order=F(2,4);income=F(3,4);
        people=!inUse ? 0 : hero ? 1 : control && address<=12 ? address is 5 or 11 ? 2 : 1 :
            control && address is >=14 and <=17 ? 1 : profile switch {
                HousePlan.Household.Single=>1, HousePlan.Household.Couple=>2,
                HousePlan.Household.Company=>2+F(4,3), _=>1+F(4,2) };
        years=control && address==7 ? 8 : state switch {
            HousePlan.Condition.InUse=>0, HousePlan.Condition.Empty=>1+Roll(damage,1,3),
            HousePlan.Condition.Abandoned=>4+Roll(damage,1,12), _=>14+Roll(damage,1,31)};
        vocation=control && address==1 ? "role.pensioner" : control && address==8 ? "role.hunter" :
            control && address is 11 or 17 || profile==HousePlan.Household.Workshop ? "role.mechanic" :
            F(5,10) switch {0=>"role.hunter",1=>"role.fisher",2=>"role.driver",3=>"role.nurse",
                4 or 5=>"role.farmer",6=>"role.mechanic",_=>"role.pensioner"};
        int pick=Roll(structure,2,100);
        type=cfg.architecture!=EstateType.Auto ? cfg.architecture :
            control && address==1 ? EstateType.Hut : control && address==8 ? EstateType.Five :
            control && address==11 ? EstateType.Brick :
            pick<6 && allowTower ? EstateType.Tower : pick<9 && !inUse && allowTower ? EstateType.Unfinished :
            pick<14 ? EstateType.Generations : pick<22 ? EstateType.Duplex :
            profile==HousePlan.Household.Summer ? EstateType.Summer :
            oldStreet ? pick switch { <41=>EstateType.Five,<54=>EstateType.Hut,<64=>EstateType.Covered,
                <76=>EstateType.Six,<92=>EstateType.Wing,_=>EstateType.Timber } :
                pick<50 ? EstateType.Timber : pick<89 ? EstateType.Brick : EstateType.Five;
        masonry=type is EstateType.Brick or EstateType.Tower or EstateType.Unfinished;
        roof=type switch {
            EstateType.Hut=>0, EstateType.Covered=>9, EstateType.Unfinished=>7,
            EstateType.Duplex=>6, EstateType.Tower=>4, EstateType.Summer=>5,
            EstateType.Brick=>Roll(structure,3,2)==0?2:8, _=>Roll(structure,3,4) };
        pattern=vocation=="role.mechanic" ? 3 : type==EstateType.Duplex ? 10 :
            type==EstateType.Summer ? 4 : Roll(yard,1,Uses.Length);
        BuildRooms();
        History();
    }
}
