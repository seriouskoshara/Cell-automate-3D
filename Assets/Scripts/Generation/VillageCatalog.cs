using System;
using System.Collections.Generic;
using UnityEngine;

public enum ToolKind { Fists=0, Rifle=1, Knife=2, Fork=3, Axe=4, Rake=5, Shovel=6, Scythe=7 }

[Serializable]
public sealed class VillageCatalog
{
    [InspectorName("Находки в забеге")] public LootCatalog loot=new();
    [Tooltip("Проверочная улица из двенадцати адресов. Обычная генерация использует семя мира.")]
    public bool controlStreet;
    [Tooltip("Облики, закреплённые через вкладку «Персонаж» для определённой деревни.")]
    public ResidentAssignment[] appearances=Array.Empty<ResidentAssignment>();
    [Range(0,23)] public int hour=19;
    public bool dominoSet=true,drinks=true,usableTables=true,observerSpace=true;
    [Tooltip("При выборе свободного стола отдавать предпочтение закутку у ограды.")]
    public bool preferSeclusion;
    [Tooltip("Есть снасти и свободен подход к мосткам. Для подготовки снастей берег не требуется.")]
    public bool tackle=true,bankAccess=true;
    [Tooltip("Номера дворов с заваленным выходом до начала встреч. Общая полоса перед ними доступна.")]
    public int[] closedGates=Array.Empty<int>();
    [InspectorName("Скорость заражённых, м/с"), Tooltip("X — худой, Y — средний, Z — крупный. До влияния оружия и мутаций.")]
    public Vector3 pace=new(4.16f,3.76f,3.36f);
    public Vector3 acceleration=new(26,21,17), braking=new(32,28,24), turnDegrees=new(740,620,510);
    internal static float ByBuild(Vector3 values,int root)=>values[root%3];
    [Range(0,1)] public float tableChance=.12f;
    [Tooltip("Доля жилых дворов с ружьём, без дома игрока. Включает оружие на земле.")]
    [Range(0,1)] public float rifleShare=.15f;
    [Tooltip("Вероятность совместной жизни с родителем в доме на нескольких взрослых без заданной супружеской пары.")]
    [Range(0,1)] public float parentHouseholdChance=.35f;
    [Serializable]
    public struct Tool
    {
        public ToolKind id;
        public string title;
        public float speed,damage,windup,period,reach,inner,arc,push;
        internal Tool(ToolKind id,string title,float speed,float damage,float windup,float period,
            float reach,float inner,float arc,float push)
        {
            this.id=id;this.title=title;this.speed=speed;this.damage=damage;this.windup=windup;
            this.period=period;this.reach=reach;this.inner=inner;this.arc=arc;this.push=push;
        }
    }

    [Serializable]
    public struct Entry
    {
        public string id,label,requires;
        public float weight;
        internal Entry(string id,string label,string requires="",float weight=1)
        {
            this.id=id;this.label=label;this.requires=requires;this.weight=weight;
        }
    }

    static Entry[] Entries(Type type,string prefix) =>
        Array.ConvertAll(Enum.GetNames(type),id=>new Entry(prefix+"."+id,id));
    public Entry[] species=Entries(typeof(Species),"species");
    public Entry[] mutations=Entries(typeof(Mutation),"mutation");
    public Entry[] traits={
        new("trait.keen","Зоркость"),new("trait.limp","Хромота"),new("trait.bold","Смелость"),
        new("trait.social","Общительность"),new("trait.quiet","Замкнутость")};
    public Entry[] roles={
        new("role.hunter","Охотник","activity.hunt"),new("role.farmer","Хозяин огорода","activity.garden"),
        new("role.mechanic","Механик","activity.repair"),new("role.pensioner","Пенсионер"),
        new("role.driver","Водитель"),new("role.nurse","Фельдшер"),new("role.fisher","Рыбак","activity.fish")};
    public Entry[] activities={
        new("activity.domino","Домино","place.table"),new("activity.drink","Выпивка","place.table"),
        new("activity.tea","Чай","place.table"),new("activity.repair","Ремонт","place.shed"),
        new("activity.garden","Огород","place.garden"),new("activity.hunt","Охота","place.edge"),
        new("activity.fish","Рыбалка","place.bank"),new("activity.chat","Разговор","place.street")};
    public Entry[] places={
        new("place.table","Общий стол","place.street"),new("place.shed","Сарай"),new("place.garden","Грядки"),
        new("place.edge","Опушка"),new("place.bank","Берег"),new("place.street","Обочина")};
    public string tableAccess="С улицы", tableSigns="Вытоптано, остались кружки",
        tableRepair="Доски на козлах у старого забора";
    public Tool[] weapons={
        new(ToolKind.Fists,"Кулаки",1,10,.32f,1.2f,.25f,0,98,3),
        new(ToolKind.Rifle,"Дедово ружьё",.95f,10,.32f,1.2f,.25f,0,98,3),
        new(ToolKind.Knife,"Нож",1.05f,40,.30f,.85f,.48f,0,60,2),
        new(ToolKind.Fork,"Вилы",.97f,100,.52f,1.55f,1.42f,.34f,32,5),
        new(ToolKind.Axe,"Топор",.98f,100,.74f,2,.81f,0,58,4),
        new(ToolKind.Rake,"Грабли",.96f,35,.62f,1.80f,1.25f,.25f,64,-4),
        new(ToolKind.Shovel,"Лопата",.95f,50,.56f,1.55f,.99f,0,110,7),
        new(ToolKind.Scythe,"Коса",.93f,100,.82f,2.2f,1.45f,.48f,152,4)};

    Dictionary<string,Entry> index;
    internal Entry Get(string id)=>index[id];
    internal Tool Weapon(ToolKind id)=>weapons[(int)id];

    internal VillageCatalog Snapshot(int materialCount=256)
    {
        if(!(tableChance>=0 && tableChance<=1)) throw new ArgumentException("Частота столов");
        if(!(rifleShare>=0 && rifleShare<=1)) throw new ArgumentException("Доля дворов с ружьём");
        if(!(parentHouseholdChance>=0 && parentHouseholdChance<=1)) throw new ArgumentException("Состав семьи");
        if(hour<0 || hour>23) throw new ArgumentException("Час встречи");
        foreach(var value in new[]{pace,acceleration,braking,turnDegrees})
            for(int i=0;i<3;i++) if(!(value[i]>0) || !float.IsFinite(value[i]))
                throw new ArgumentException("Параметры движения");
        var result=(VillageCatalog)MemberwiseClone();
        result.loot=(loot??new LootCatalog()).Snapshot(materialCount);
        result.appearances=(ResidentAssignment[])(appearances??Array.Empty<ResidentAssignment>()).Clone();
        result.closedGates=(int[])(closedGates??Array.Empty<int>()).Clone();
        result.index=new Dictionary<string,Entry>(StringComparer.Ordinal);
        Entry[] Copy(Entry[] input,string prefix)
        {
            if(input==null || input.Length==0) throw new ArgumentException("Нет записей "+prefix);
            var data=(Entry[])input.Clone();
            foreach(var e in data)
                if(string.IsNullOrWhiteSpace(e.id) || !e.id.StartsWith(prefix+".",StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(e.label) || !(e.weight>=0) || float.IsInfinity(e.weight) ||
                    !result.index.TryAdd(e.id,e)) throw new ArgumentException("Запись каталога "+e.id);
            Array.Sort(data,(a,b)=>string.CompareOrdinal(a.id,b.id));
            return data;
        }
        result.species=Copy(species,"species");
        result.mutations=Copy(mutations,"mutation");
        result.traits=Copy(traits,"trait");
        result.roles=Copy(roles,"role");
        result.activities=Copy(activities,"activity");
        result.places=Copy(places,"place");
        foreach(var e in result.index.Values)
            if(!string.IsNullOrEmpty(e.requires) && !result.index.ContainsKey(e.requires))
                throw new ArgumentException("Не найдена ссылка "+e.requires);
        foreach(var e in Entries(typeof(Species),"species"))
            if(!result.index.ContainsKey(e.id)) throw new ArgumentException(e.id);
        foreach(var e in Entries(typeof(Mutation),"mutation"))
            if(!result.index.ContainsKey(e.id)) throw new ArgumentException(e.id);
        if(weapons==null || weapons.Length!=Enum.GetNames(typeof(ToolKind)).Length)
            throw new ArgumentException("Неполный каталог оружия");
        result.weapons=(Tool[])weapons.Clone();
        Array.Sort(result.weapons,(a,b)=>a.id.CompareTo(b.id));
        for(int i=0;i<result.weapons.Length;i++)
        {
            var t=result.weapons[i];
            if((int)t.id!=i || string.IsNullOrWhiteSpace(t.title) ||
               !(t.period>t.windup && t.windup>0 && t.speed>0 && t.damage>0 && t.reach>t.inner &&
                 t.inner>=0 && t.arc>0 && t.arc<=360) || !float.IsFinite(t.push) ||
               !float.IsFinite(t.period+t.speed+t.damage+t.reach))
                throw new ArgumentException("Оружие "+t.id);
        }
        return result;
    }
}
