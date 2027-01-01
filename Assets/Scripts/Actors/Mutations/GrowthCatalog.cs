using System;
using System.Collections.Generic;

internal enum GrowthKind { Origin, Extend, Plate, Spike, Armor, Joint, Fork, Teeth, Muscle, Tendon, Shed, Hair, Finger, Hand, Foot, Forearm, Shin, Arm, Leg, Neck, Head, Jaw, Torso, Eye, Ear, Mouth, Tongue, Organ, Sac, Bud, Repair, Regrow, Divide, Tentacle, Wing, Spider, Pincer, Plant }
internal enum GrowthError { None, Position, Invert, Rotate, Curve, Giant, Dwarf, Repeat, Skip, Substitute,
    Branch, Merge, EarlyStop, Overrun, Lag, Weak, Reflex }

internal sealed class GrowthRecipe
{
    internal readonly string id,title,group;
    internal readonly int part,cost;
    internal readonly GrowthKind kind;
    internal readonly bool foreign;
    internal GrowthRecipe(string id,string title,int groupIndex,GrowthKind kind,int part,int cost)
    {
        this.id=id;this.title=title;group=GrowthCatalog.groups[groupIndex];this.kind=kind;
        this.part=part;this.cost=cost;foreign=groupIndex>=8;
    }

    internal const int UnrestrictedH=25;
    internal bool Allowed(bool human,int h)
    {
        if(h<=UnrestrictedH)return true;
        if(id=="CrossHand" || !human && id is "Graft" or "Merge" or "Restore" or "ToolGraft")return false;
        if(!human && kind is GrowthKind.Hand or GrowthKind.Arm or GrowthKind.Finger or GrowthKind.Forearm)return false;
        if(!human && kind is GrowthKind.Head or GrowthKind.Torso)return false;
        return !foreign;
    }
}

internal static class GrowthCatalog
{
    internal const int Version=4;
    internal static readonly string[] groups={"Скелет","Мышцы и кожа","Дублирование","Чувства и рот","Органы","Кровь и восстановление","Деление","Эмиттеры","Млекопитающие","Птицы","Членистоногие","Рептилии и рыбы","Беспозвоночные","Растения и грибы","Межвидовые"};
    internal static readonly GrowthRecipe[] all={
        new("Length","Удлинение кости",0,GrowthKind.Extend,11,5),
        new("Dense","Утолщение кости",0,GrowthKind.Plate,11,3),
        new("Spike","Костяной шип",0,GrowthKind.Spike,11,5),
        new("Blade","Костяное лезвие",0,GrowthKind.Spike,11,6),
        new("Ribs","Наружные рёбра",0,GrowthKind.Armor,14,7),
        new("Plate","Костяная пластина",0,GrowthKind.Armor,4,5),
        new("Elbow","Дополнительный сустав",0,GrowthKind.Joint,11,8),
        new("Reverse","Обратный сустав",0,GrowthKind.Joint,7,6),
        new("Loose","Гиперподвижность",0,GrowthKind.Joint,4,4),
        new("Fuse","Срастание костей",0,GrowthKind.Joint,11,5),
        new("Spine","Удлинение позвоночника",0,GrowthKind.Extend,14,9),
        new("SplitSpine","Раздвоение позвоночника",0,GrowthKind.Fork,14,15),
        new("Skull","Наружный череп",0,GrowthKind.Armor,5,7),
        new("Teeth","Зубной рост",0,GrowthKind.Teeth,5,4),
        new("Muscle","Гипертрофия",1,GrowthKind.Muscle,4,3),
        new("Firm","Уплотнение мышц",1,GrowthKind.Muscle,11,2),
        new("Fast","Быстрое сокращение",1,GrowthKind.Muscle,1,4),
        new("Tendon","Разрастание сухожилий",1,GrowthKind.Tendon,6,3),
        new("Strap","Дополнительная мышца",1,GrowthKind.Tendon,3,6),
        new("Exposed","Наружная мускулатура",1,GrowthKind.Muscle,14,7),
        new("Uneven","Асимметричная гипертрофия",1,GrowthKind.Muscle,4,6),
        new("Cramp","Контрактура",1,GrowthKind.Joint,10,5),
        new("Skin","Утолщение кожи",1,GrowthKind.Plate,14,3),
        new("Corn","Ороговение",1,GrowthKind.Plate,4,5),
        new("Fat","Жировая ткань",1,GrowthKind.Muscle,14,2),
        new("Fold","Складки кожи",1,GrowthKind.Tendon,14,4),
        new("Shed","Отслоение кожи",1,GrowthKind.Shed,14,5),
        new("Hair","Рост волос",1,GrowthKind.Hair,5,3),
        new("Nails","Рост ногтей",1,GrowthKind.Teeth,13,3),
        new("Callus","Мозоли",1,GrowthKind.Plate,9,2),
        new("Clear","Прозрачная ткань",1,GrowthKind.Shed,14,4),
        new("Web","Срастание кожи",1,GrowthKind.Tendon,11,6),
        new("Digit","Дополнительный палец",2,GrowthKind.Finger,13,4),
        new("Hand","Дополнительная кисть",2,GrowthKind.Hand,11,8),
        new("Foot","Дополнительная стопа",2,GrowthKind.Foot,7,8),
        new("Forearm","Дополнительное предплечье",2,GrowthKind.Forearm,4,9),
        new("Shin","Дополнительная голень",2,GrowthKind.Shin,2,9),
        new("Arm","Дополнительная рука",2,GrowthKind.Arm,14,12),
        new("Leg","Дополнительная нога",2,GrowthKind.Leg,14,12),
        new("Neck","Дополнительная шея",2,GrowthKind.Neck,14,9),
        new("Head","Вторая голова",2,GrowthKind.Head,14,18),
        new("Jaw","Дополнительная челюсть",2,GrowthKind.Jaw,5,5),
        new("Pelvis","Второй таз",2,GrowthKind.Torso,14,10),
        new("Chest","Вторая грудная клетка",2,GrowthKind.Torso,14,14),
        new("Trunk","Дополнительное туловище",2,GrowthKind.Torso,14,18),
        new("Half","Дублирование половины",2,GrowthKind.Fork,14,20),
        new("Eye","Дополнительный глаз",3,GrowthKind.Eye,5,5),
        new("Eyes","Группа глаз",3,GrowthKind.Eye,5,8),
        new("BigEye","Увеличение глаза",3,GrowthKind.Eye,5,4),
        new("Night","Сумеречное зрение",3,GrowthKind.Eye,5,4),
        new("Look","Подвижный глаз",3,GrowthKind.Eye,5,7),
        new("Ear","Дополнительное ухо",3,GrowthKind.Ear,5,4),
        new("Ears","Увеличенные уши",3,GrowthKind.Ear,5,5),
        new("Nose","Дополнительный нос",3,GrowthKind.Ear,5,5),
        new("Scent","Обоняние",3,GrowthKind.Ear,5,3),
        new("Touch","Чувствительная кожа",3,GrowthKind.Hair,11,3),
        new("Mouth","Дополнительный рот",3,GrowthKind.Mouth,5,7),
        new("Fangs","Ряд зубов",3,GrowthKind.Teeth,5,4),
        new("Cleft","Раздвоение челюсти",3,GrowthKind.Jaw,5,7),
        new("Gap","Раскрытие рта",3,GrowthKind.Mouth,5,4),
        new("Chin","Удлинение челюсти",3,GrowthKind.Jaw,5,6),
        new("Tongue","Дополнительный язык",3,GrowthKind.Tongue,5,5),
        new("Lick","Удлинение языка",3,GrowthKind.Tongue,5,4),
        new("ShiftMouth","Смещение рта",3,GrowthKind.Mouth,5,5),
        new("Voice","Голосовые связки",3,GrowthKind.Tendon,5,3),
        new("Throat","Дополнительная гортань",3,GrowthKind.Neck,5,7),
        new("InnerMouth","Вторая полость рта",3,GrowthKind.Mouth,5,9),
        new("Heart","Дополнительное сердце",4,GrowthKind.Organ,14,8),
        new("Pulse","Увеличение сердца",4,GrowthKind.Organ,14,5),
        new("Lung","Дополнительное лёгкое",4,GrowthKind.Organ,14,8),
        new("Breathe","Увеличение лёгкого",4,GrowthKind.Organ,14,5),
        new("Outside","Наружные лёгкие",4,GrowthKind.Sac,14,9),
        new("Brain","Дополнительный мозг",4,GrowthKind.Organ,14,12),
        new("ShiftBrain","Смещение мозга",4,GrowthKind.Organ,5,7),
        new("Stomach","Дополнительный желудок",4,GrowthKind.Organ,14,8),
        new("Gut","Разрастание кишечника",4,GrowthKind.Organ,14,6),
        new("Liver","Дополнительная печень",4,GrowthKind.Organ,14,7),
        new("Kidney","Развитие почек",4,GrowthKind.Organ,14,5),
        new("Vessel","Дублирование сосудов",4,GrowthKind.Tendon,14,4),
        new("Move","Смещение органов",4,GrowthKind.Organ,14,6),
        new("Extrude","Выход органа наружу",4,GrowthKind.Sac,14,8),
        new("Clot","Быстрое свёртывание",5,GrowthKind.Plate,11,3),
        new("Crust","Кровяная корка",5,GrowthKind.Armor,4,4),
        new("Blood","Избыточное кроветворение",5,GrowthKind.Sac,14,3),
        new("Absorb","Обратное кровотечение",5,GrowthKind.Sac,11,6),
        new("Jet","Реактивное кровотечение",5,GrowthKind.Sac,14,5),
        new("Vein","Наружные сосуды",5,GrowthKind.Tendon,11,4),
        new("Pool","Кровяная полость",5,GrowthKind.Sac,14,6),
        new("Blob","Автономный сгусток",5,GrowthKind.Bud,14,8),
        new("Feed","Поглощение крови",5,GrowthKind.Mouth,13,5),
        new("Heal","Заживление",5,GrowthKind.Repair,4,2),
        new("BoneHeal","Восстановление костей",5,GrowthKind.Repair,11,3),
        new("Restore","Восстановление органа",5,GrowthKind.Repair,14,4),
        new("Regrow","Отрастание конечности",5,GrowthKind.Regrow,13,5),
        new("Over","Избыточное восстановление",5,GrowthKind.Regrow,11,7),
        new("Multi","Множественная регенерация",5,GrowthKind.Regrow,13,8),
        new("Wander","Мигрирующая регенерация",5,GrowthKind.Regrow,13,8),
        new("Rejoin","Приживление",5,GrowthKind.Regrow,13,4),
        new("Graft","Чужое приживление",5,GrowthKind.Regrow,11,8),
        new("Self","Автономное восстановление",5,GrowthKind.Bud,11,8),
        new("Rate","Пролиферация",6,GrowthKind.Bud,14,6),
        new("Partial","Частичный митоз",6,GrowthKind.Fork,4,9),
        new("Twin","Незавершённый митоз",6,GrowthKind.Fork,14,14),
        new("Bud","Почкование",6,GrowthKind.Bud,14,12),
        new("Embryo","Внутреннее почкование",6,GrowthKind.Organ,14,12),
        new("Fragment","Фрагментарное деление",6,GrowthKind.Bud,11,12),
        new("Merge","Слияние",6,GrowthKind.Torso,14,15),
        new("Recursive","Рекурсивное деление",6,GrowthKind.Fork,14,12),
        new("Mitosis","Полный митоз",6,GrowthKind.Divide,14,25),
        new("Acid","Кислотная железа",7,GrowthKind.Sac,5,7),
        new("Oil","Масляный мешок",7,GrowthKind.Sac,14,8),
        new("Gas","Газовая полость",7,GrowthKind.Sac,14,7),
        new("Water","Водяной резервуар",7,GrowthKind.Sac,14,6),
        new("Sand","Песчаный зоб",7,GrowthKind.Sac,5,7),
        new("Fire","Огненная железа",7,GrowthKind.Sac,14,9),
        new("Electric","Электрический орган",7,GrowthKind.Sac,14,8),
        new("Blast","Детонационная полость",7,GrowthKind.Sac,14,10),
        new("Glue","Клейкая железа",7,GrowthKind.Sac,13,7),
        new("Foam","Пенная железа",7,GrowthKind.Sac,14,7),
        new("Horn","Рог",8,GrowthKind.Spike,5,6),
        new("Antler","Ветвистый рог",8,GrowthKind.Spike,5,8),
        new("Hoof","Копыто",8,GrowthKind.Foot,7,6),
        new("Fang","Клыки",8,GrowthKind.Teeth,5,5),
        new("Muzzle","Звериная челюсть",8,GrowthKind.Jaw,5,7),
        new("Paw","Кошачья лапа",8,GrowthKind.Foot,7,6),
        new("Claw","Выдвижные когти",8,GrowthKind.Teeth,13,5),
        new("Tail","Хвост",8,GrowthKind.Tentacle,14,8),
        new("GrabTail","Хватательный хвост",8,GrowthKind.Tentacle,14,8),
        new("Proboscis","Хобот",8,GrowthKind.Tentacle,5,7),
        new("Armadillo","Панцирные пластины",8,GrowthKind.Armor,14,8),
        new("Needles","Иглы дикобраза",8,GrowthKind.Hair,14,7),
        new("Fur","Шерсть",8,GrowthKind.Hair,14,4),
        new("Wing","Крыло",9,GrowthKind.Wing,14,9),
        new("Wings","Дополнительная пара крыльев",9,GrowthKind.Wing,14,9),
        new("Plume","Перья",9,GrowthKind.Hair,14,4),
        new("Beak","Клюв",9,GrowthKind.Jaw,5,5),
        new("BirdFoot","Птичья лапа",9,GrowthKind.Foot,7,6),
        new("Talon","Хватательные когти",9,GrowthKind.Teeth,9,5),
        new("BirdLeg","Птичья нога",9,GrowthKind.Leg,14,8),
        new("Air","Воздушные мешки",9,GrowthKind.Sac,14,6),
        new("Light","Облегчённые кости",9,GrowthKind.Joint,2,6),
        new("BirdNeck","Птичья шея",9,GrowthKind.Neck,14,7),
        new("Chitin","Хитин",10,GrowthKind.Armor,14,6),
        new("Spider","Паучьи ноги",10,GrowthKind.Spider,14,10),
        new("Hook","Лапки с зацепами",10,GrowthKind.Foot,7,5),
        new("Facet","Фасеточные глаза",10,GrowthKind.Eye,5,7),
        new("Mandible","Жвалы",10,GrowthKind.Jaw,5,7),
        new("Abdomen","Сегментированное брюшко",10,GrowthKind.Torso,14,8),
        new("Antenna","Усики",10,GrowthKind.Hair,5,4),
        new("Jump","Прыгательные конечности",10,GrowthKind.Leg,14,8),
        new("Mantis","Хватательные конечности",10,GrowthKind.Arm,14,8),
        new("Silk","Паутинная железа",10,GrowthKind.Sac,14,8),
        new("Sting","Жало",10,GrowthKind.Spike,14,5),
        new("Scorpion","Хвост скорпиона",10,GrowthKind.Tentacle,14,9),
        new("Centipede","Многоножка",10,GrowthKind.Spider,14,10),
        new("Scales","Чешуя",11,GrowthKind.Armor,14,5),
        new("Shell","Панцирь",11,GrowthKind.Armor,14,9),
        new("Snake","Змеиный позвоночник",11,GrowthKind.Tentacle,14,9),
        new("SnakeJaw","Раздвижные челюсти",11,GrowthKind.Jaw,5,6),
        new("Frog","Выбрасываемый язык",11,GrowthKind.Tongue,5,6),
        new("Gill","Жабры",11,GrowthKind.Tendon,5,7),
        new("Fin","Плавник",11,GrowthKind.Wing,14,6),
        new("Membrane","Перепонки",11,GrowthKind.Plate,9,5),
        new("Slime","Слизь",11,GrowthKind.Sac,14,5),
        new("Drop","Отбрасывание части",11,GrowthKind.Shed,11,4),
        new("Chameleon","Независимые глаза",11,GrowthKind.Eye,5,6),
        new("Croc","Крокодилья пасть",11,GrowthKind.Jaw,5,9),
        new("Ray","Электрический разряд",11,GrowthKind.Sac,14,8),
        new("Tentacle","Щупальце",12,GrowthKind.Tentacle,14,8),
        new("Sucker","Присоски",12,GrowthKind.Eye,11,5),
        new("Flexible","Гибкая конечность",12,GrowthKind.Tentacle,14,7),
        new("Squid","Реактивный выброс",12,GrowthKind.Sac,14,8),
        new("Ink","Чернильный мешок",12,GrowthKind.Sac,14,7),
        new("Camo","Смена окраски",12,GrowthKind.Plate,14,6),
        new("Compress","Сжатие тела",12,GrowthKind.Joint,14,8),
        new("Pincer","Клешня",12,GrowthKind.Pincer,11,7),
        new("Radial","Радиальные конечности",12,GrowthKind.Spider,14,10),
        new("OuterGut","Наружный пищеварительный орган",12,GrowthKind.Sac,14,7),
        new("Reflex","Автономная конечность",12,GrowthKind.Joint,11,7),
        new("Star","Восстановление из фрагмента",12,GrowthKind.Bud,11,9),
        new("Root","Корни",13,GrowthKind.Plant,9,6),
        new("Shoot","Побеги",13,GrowthKind.Plant,14,5),
        new("Vine","Лианы",13,GrowthKind.Tentacle,14,6),
        new("Wood","Древесная ткань",13,GrowthKind.Armor,14,5),
        new("Thorn","Шипы растения",13,GrowthKind.Spike,11,5),
        new("Leaf","Листья",13,GrowthKind.Wing,14,5),
        new("Fruit","Плодовые тела",13,GrowthKind.Bud,14,7),
        new("Mycelium","Грибница",13,GrowthKind.Plant,14,5),
        new("Spore","Споровые мешки",13,GrowthKind.Sac,14,8),
        new("Flower","Цветение",13,GrowthKind.Plant,14,6),
        new("CrossHand","Кисть человека у зверя",14,GrowthKind.Hand,1,8),
        new("LashArms","Руки-щупальца",12,GrowthKind.Tentacle,14,14),
        new("MawTail","Хвост-хвататель",12,GrowthKind.Tentacle,14,14),
        new("Giant","Гигантизм ×2",14,GrowthKind.Torso,14,20),
        new("HeartShield","Остеощит сердца",14,GrowthKind.Armor,14,10),
        new("LungShutters","Жаберные щитки лёгких",14,GrowthKind.Armor,14,14),
        new("BrainCrown","Костяной венец мозга",14,GrowthKind.Armor,5,12),
        new("SpitFan","Парные кислотные зобы",14,GrowthKind.Sac,14,14),
        new("PitchMaw","Смоляная пасть",14,GrowthKind.Sac,14,16),
        new("SmokeHood","Дымовой воротник",14,GrowthKind.Sac,14,13),
        new("VaultLegs","Ноги-пружины",10,GrowthKind.Leg,14,16),
        new("BoneStilts","Костяные ходули",10,GrowthKind.Leg,14,14),
        new("WatchBloom","Веер дозорных глаз",12,GrowthKind.Eye,5,12),
        new("RamYoke","Грудной таран",8,GrowthKind.Spike,14,16),
        new("Choir","Хор рёбер",14,GrowthKind.Neck,14,13),
        new("ToolGraft","Живая рукоять",1,GrowthKind.Tendon,13,7),
        new("GroundSpur","Пяточные шпоры",0,GrowthKind.Spike,9,7),
        new("WallHook","Стеновой крюк",0,GrowthKind.Spike,11,7),
        new("CrossHead","Человеческое лицо",14,GrowthKind.Head,14,18),
    };
    internal static readonly string[] errors={"Нет","Смещение","Инверсия","Поворот","Изгиб","Гигантизм",
        "Миниатюризация","Повтор","Пропуск","Подмена ткани","Ветвление","Слияние","Обрыв","Перерост","Отставание тканей","Слабый контроль","Автономность"};
    internal static readonly Dictionary<string,GrowthRecipe> byId=new();
    static GrowthCatalog(){foreach(var r in all)byId.Add(r.id,r);}

    // Random streams belong to the event, never to the renderer or the order of the population.
    internal static int Seed(int seed,int actor,int cycle,int stream)
    {
        unchecked{
            uint x=(uint)seed^(uint)actor*0x85ebca6bu^(uint)cycle*0xc2b2ae35u^(uint)stream*0x9e3779b9u;
            x=(x^(x>>16))*0x7feb352du;
            x=(x^(x>>15))*0x846ca68bu;
            return (int)((x^(x>>16))&0x7fffffff);
        }
    }
}

[Serializable]
internal sealed class GrowthEvent
{
    public int seed,actor,cycle,part,before,after,tick,side;
    public string recipe;
    public GrowthError error;
    public int length,damage,revision,anchor,childA,childB;
    public bool forced,divided;
    public bool failed;
    public int direction,angle,branches,control=-1,offsetX,offsetY,digits;
    public int fit=100,thigh=21,siteAttempt;
    public string intent;
    public bool heritable,freeSite;
    internal bool ForeignTissues=>before<=(freeSite?GrowthRecipe.UnrestrictedH:0);
    public int[] cuts;
    public int donor,donorRoot;
    public string tissue;
    public int[] stateParts;
    public float[] controls,injuries,contents;
    public long reward;
    public double minute;
    internal void Record(GrowthBody body)
    {
        int count=body.nodes.Count;
        stateParts=new int[count];controls=new float[count];injuries=new float[count];contents=new float[count];
        int i=0;
        foreach(var n in body.nodes.Values)
        {
            stateParts[i]=n.id;controls[i]=n.control;injuries[i]=n.injury;contents[i]=n.fill;i++;
        }
    }
    internal void Load(GrowthBody body)
    {
        if(stateParts==null)return;
        for(int i=0;i<stateParts.Length;i++)
            if(body.nodes.TryGetValue(stateParts[i],out var n))
            {n.control=controls[i];n.injury=injuries[i];n.fill=contents[i];}
    }
    public string result;
    internal GrowthRecipe Rule=>GrowthCatalog.byId[recipe];
    internal static GrowthEvent Signal(string program,int seed,int actor,int cycle,int h,int target=0,GrowthError? forced=null,
        GrowthTuning tuning=null)
    {
        tuning??=GrowthTuning.Default;
        var r=GrowthCatalog.byId[program];
        var after=Math.Max(0,h-r.cost);
        var random=new Random(GrowthCatalog.Seed(seed,actor,cycle,2));
        double risk=Math.Pow(1-after*.01,2);
        double chance=tuning.highH+(tuning.lowH-tuning.highH)*risk;
        GrowthError error=forced??(random.NextDouble()*100<chance?Deviation(r,random,tuning):GrowthError.None);
        if(error==GrowthError.Substitute && !GrowthRun.CanSubstitute(r.id))error=GrowthError.None;
        return new GrowthEvent{freeSite=true,recipe=program,seed=seed,cycle=cycle,actor=actor,before=h,after=after,
            fit=tuning.fit,thigh=tuning.thigh,
            error=error,part=target,forced=forced.HasValue,revision=GrowthCatalog.Version,divided=r.kind==GrowthKind.Divide};
    }

    // Keep a good chance of a readable silhouette even at zero humanity.
    // Inversion and fusion remain deliberate experiments in the range.
    static GrowthError Deviation(GrowthRecipe r,Random random,GrowthTuning tuning)
    {
        if(r.kind is GrowthKind.Divide or GrowthKind.Repair or GrowthKind.Joint or GrowthKind.Shed ||
            r.id is "Giant" or "Graft" or "Merge" or "Pulse" or "Breathe" or "Move" or "Extrude" or "ShiftBrain")return GrowthError.None;
        if(r.kind==GrowthKind.Regrow)return r.id=="Regrow"?GrowthError.Position:GrowthError.None;
        if(r.kind==GrowthKind.Extend)return random.Next(2)==0?GrowthError.Giant:GrowthError.Dwarf;
        if(GrowthRun.CanSubstitute(r.id) && random.Next(100)<tuning.substitution)return GrowthError.Substitute;
        if(random.Next(100)<tuning.position)return GrowthError.Position;
        int roll=random.Next(2,10);
        if(roll==2 && GrowthRun.CanBranch(r.id))return GrowthError.Branch;
        if(roll==3 && r.kind is GrowthKind.Arm or GrowthKind.Leg)return GrowthError.Skip;
        if(r.kind==GrowthKind.Organ)return roll<6?GrowthError.Dwarf:GrowthError.Giant;
        return roll switch
        {
            2 or 3=>GrowthError.Curve,4=>GrowthError.Weak,5=>GrowthError.Reflex,
            6=>GrowthError.EarlyStop,7=>GrowthError.Dwarf,8=>GrowthError.Giant,_=>GrowthError.Overrun
        };
    }
    internal GrowthEvent Copy()=>(GrowthEvent)MemberwiseClone();
}
