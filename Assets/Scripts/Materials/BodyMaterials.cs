using System;
using System.Collections.Generic;
using UnityEngine;

// Номера относятся к палитре модели. Первые 16 у животных имеют другое
// назначение. В JSON их ключи отделены от человеческих старшим разрядом.
internal sealed class BodyMaterials
{
    [Serializable]
    internal sealed class Setting
    {
        public int key;
        public float density, strength;
        public int blood;
        public bool recolor;
        public Color color;
        internal Setting Copy() => (Setting)MemberwiseClone();
    }

    internal readonly struct Kind
    {
        internal readonly string name;
        internal readonly int first,last;
        internal readonly Setting initial;
        internal bool Animal=>initial.key>=256;
        internal string Range=>first==last?first.ToString():$"{first}–{last}";
        internal Kind(int id,string name,int rgb,float density,float strength=1,int blood=0,int last=0,bool animal=false)
        {
            first=id;this.last=last==0?id:last;this.name=name;
            initial=new Setting{key=id+(animal?256:0),density=density,strength=strength,blood=blood,
                color=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255)};
        }
    }

    // У оттенков одной одежды или кожи общая физика. Цвет палитры остаётся
    // индивидуальным, пока пользователь явно не выбрал замену.
    internal static readonly Kind[] All={
        new(1,"Кожа",0xc08161,1,1,1,8),
        new(9,"Глаза",0x4a514b,1,last:11),
        new(12,"Волосы",0x513e2e,.12f,.45f,last:18),
        new(19,"Верхняя одежда",0x505d6b,.35f,.45f,last:25),
        new(26,"Головной убор",0x5c4d40,.35f,.45f,last:31),
        new(32,"Брюки",0x3a4351,.4f,.45f,last:38),
        new(39,"Обувь",0x3c3a35,.75f,.45f,last:45),
        new(46,"Хлопок",0xd6c9ac,.25f,.45f,last:50),
        new(51,"Пуговицы",0x9c7345,1.1f,.45f,last:54),
        new(1,"Покров животного",0xb47944,.65f,last:5,animal:true),
        new(6,"Нос",0x201e26,1,animal:true),
        new(7,"Глаз животного",0x100f19,1,animal:true),
        new(8,"Клюв и лапы",0xf6a527,1.2f,animal:true),
        new(9,"Кожа животного",0xcb716b,1,animal:true),
        new(10,"Рога животного",0xdac29a,1.35f,animal:true),
        new(11,"Гребень",0xc93225,1,animal:true),
        new(12,"Янтарный покров",0xe3ad43,.65f,.45f,animal:true),
        new(13,"Зелёные перья",0x20625a,.14f,.45f,animal:true),
        new(14,"Белок глаза",0xfff9ec,1,.45f,animal:true),
        new(15,"Сизые перья",0x505568,.14f,.45f,animal:true),
        new(16,"Бурый покров",0x73432a,.65f,.45f,animal:true),
        new(55,"Мягкие ткани",0x955551,1),
        new(56,"Кости",0xe3ce9c,1.85f,2.4f),
        new(57,"Мозг",0xaf91d0,1.04f,1,5),
        new(58,"Левое лёгкое",0x52aab9,.4f,1,5),
        new(59,"Правое лёгкое",0x52aab9,.4f,1,5),
        new(60,"Сердце",0xec6c4a,1.06f,1,10),
        new(61,"Печень",0xd3984f,1.05f,1,10),
        new(62,"Желудок",0x86b378,1,1,5),
        new(63,"Кишечник",0xb69172,1,1,5),
        new(64,"Позвоночник",0xe3ce9c,1.85f,2.4f),
        new(65,"Таз",0xe3ce9c,1.85f,2.4f),
        new(66,"Новая ткань",0x995a4d,1),
        new(80,"Мышца",0x8f2b2f,1.06f,1,10),
        new(81,"Молодая кожа",0xc48b7d,1,1,1),
        new(82,"Кость",0xe4d3ac,1.85f,2.4f),
        new(83,"Слизистая",0x7b2c3a,1),
        new(84,"Жир",0xe0af86,.9f),
        new(85,"Кератин",0x312725,1.3f),
        new(86,"Чешуя",0x778655,1.25f),
        new(87,"Охра",0xc67e29,1),
        new(88,"Белок",0xe2ddca,1),
        new(89,"Сгусток",0x53121d,1.05f),
        new(90,"Древесина",0x8b6c42,.7f),
        new(91,"Перепонка",0x52777c,.65f),
        new(92,"Губчатая кость",0xad8a67,.8f),
        new(93,"Эмаль",0xf7ebca,2.6f,3),
        new(94,"Сухожилие",0xd8b19a,1.12f),
        new(95,"Свежая кровь",0xae1320,1.05f,1,10),
        new(96,"Открытая мышца",0xc94947,1.06f),
        new(97,"Рог",0x79573d,1.35f,3),
        new(98,"Хитин",0x3b323b,1.4f,3),
        new(99,"Десна",0xac4351,1),
        new(100,"Зрачок",0x170d16,1),
        new(101,"Радужка",0xbf732b,1),
        new(102,"Оперение",0x5e5a62,.14f),
        new(103,"Собачья шерсть",0xb47944,.22f),
        new(104,"Подшёрсток",0x683f28,.16f),
        new(105,"Остевой волос",0xefc992,.2f)
    };

    // Не передаём воркерам изменяемую библиотеку Unity. Масса в тысячных
    // долях для точного суммирования независимо от укрупнения блоков.
    internal readonly struct Cell
    {
        internal readonly int mass,blood;
        internal readonly float strength;
        internal readonly Color color;
        internal readonly bool recolor;
        internal Cell(Setting s)
        {
            mass=Mathf.RoundToInt(s.density*1000);blood=s.blood;strength=s.strength;
            color=s.color;recolor=s.recolor;
        }
    }
    readonly Cell[] person=new Cell[256],animal=new Cell[256];
    internal static readonly BodyMaterials Default=new(null);
    internal BodyMaterials(List<Setting> settings)
    {
        var fallback=new Cell(new Setting{density=1,strength=1});
        Array.Fill(person,fallback);Array.Fill(animal,fallback);
        foreach(var kind in All)
        {
            var s=settings?.Find(e=>e.key==kind.initial.key)??kind.initial;
            var cell=new Cell(s);
            for(int i=kind.first;i<=kind.last;i++)
            {
                if(!kind.Animal)person[i]=cell;
                if(kind.Animal || i>=55)animal[i]=cell;
            }
        }
    }
    internal Cell Get(int id,bool human)=>(human?person:animal)[(uint)id<256?id:0];

    internal static void Validate(List<Setting> settings)
    {
        if(settings==null)return;
        var keys=new HashSet<int>();
        static bool Unit(float v)=>v>=0 && v<=1;
        foreach(var s in settings)
            if(s==null || !keys.Add(s.key) || !Array.Exists(All,k=>k.initial.key==s.key) ||
                !(s.density>=.01f && s.density<=10 && s.strength>=.01f && s.strength<=20) ||
                (uint)s.blood>10 || !Unit(s.color.r) || !Unit(s.color.g) || !Unit(s.color.b) || s.color.a!=1)
                throw new FormatException("Ошибка материала тела");
    }

    internal void Apply(MaterialLibrary palette,bool human)
    {
        palette.bodyPalette=this;
        foreach(var mat in palette.materials)
        {
            if(mat==null || mat.id<=0)continue;
            var cell=Get(mat.id,human);
            mat.density=cell.mass*.001f;
            if(cell.recolor)mat.color=cell.color;
        }
    }
}
