using System;

public enum GunCard { Empty, Stone, Ice, Water, Oil, Sand, Speed, Gravity, Small, Glow, Power, Contact, Timer, Expiry, Blast, Deposit, Open, Convert, Spray, Generator, Displacer, Absorber, Compressor, Replicator, Reflector, Remote, Immediate, Exchange, Buckshot }
public enum BarrelBlock { Empty, Split, Water, Oil, Fire, Sine, Timer }

// Отрицательные значения хранят индекс материала мира. Именованные карты
// остаются для стартового оружия и готовых программ.
public static class GunMaterial
{
    public static GunCard Body(byte index) => (GunCard)(-index);
    public static BarrelBlock Trail(byte index) => (BarrelBlock)(-index);
    public static bool IsBody(GunCard card) =>
        (int)card < 0 || (card >= GunCard.Stone && card <= GunCard.Sand);
    public static byte Resolve<T>(T value, MaterialLibrary library, MaterialRegistry reg) where T : Enum
    {
        int code = Convert.ToInt32(value);
        if (code == 0) return 0;
        int i = -code;
        if (code > 0)
        {
            string name = value.ToString();
            i = library.materials.FindIndex(m => m.name == name);
        }
        return i > 0 && i < reg.n && i < library.materials.Count ? (byte)i : (byte)0;
    }
}

internal enum GunRelic { None, Sample, Mark, Fork, Exchange }

public struct GunRound
{
    public MatDef material;
    public byte materialId, effect;
    public GunCard body, trigger, payload;
    public BarrelBlock trail;
    internal TrailDose[] trails;
    internal float volume, impulse, fan;
    internal float? baseImpact;
    internal float mass, toughness, elasticity, coating, rate, duration, rotation, delay;
    internal bool hasComputedMass;
    internal float coatingVolume;
    internal float Mass=>hasComputedMass || mass>0 ? mass : 1;
    internal float Coating=>coating>0 ? coating : 1;
    internal float Rate=>rate>0 ? rate : 1;
    internal float Duration=>duration>0 ? duration : 1;
    internal bool ring, mirror, spiral, returning;
    internal int bounces, pierces, impactLimit;
    internal byte seek;
    internal GunStep[] onImpact;
    internal bool Carrier=>payload!=GunCard.Open && payload!=GunCard.Empty;
    internal float TimerSeconds=>.3f*Duration;
    public float speed, gravity, size, power, radius, damage, range, spread;
    internal float tissueMultiplier;
    public bool glow, sine, guided;
    internal uint series;
    internal GunRelic capture;
    internal SpatialExchange exchange;
    internal int side;
    internal float CompressionRadius=>2*radius;
    internal static GunCard DefaultTrigger(GunCard shell)=>shell switch
    {
        GunCard.Open or GunCard.Empty=>GunCard.Empty,
        GunCard.Spray=>GunCard.Immediate,
        _=>GunCard.Contact
    };
    public bool Explodes(GunCard cause) => payload == GunCard.Blast && trigger == cause;
    public float Energy(GunCard cause) => power * (Explodes(cause) ? 2 : 1);
    public float ContactEnergy => payload is GunCard.Convert or GunCard.Open or >=GunCard.Spray and <=GunCard.Exchange || trigger is GunCard.Timer or GunCard.Remote or GunCard.Immediate ? 0 : Energy(GunCard.Contact);
    public float ImpactDamage => payload==GunCard.Exchange ? 0 :
        (baseImpact ?? (body==GunCard.Stone ? MatDef.StoneImpact : 30)) * damage;
    public float BlastDamage => payload == GunCard.Blast ? 40 * damage : 0;
}

public sealed class Shotgun
{
    internal NodeWeapon nodes;
    internal ArtifactRack rack;
    internal GunCard[] shells;
    readonly ShotProgram program=new();
    internal (float energy,float danger) ContactPreview(int index)
    {
        Preview(index);
        return (program.ContactEnergy,program.DangerRadius);
    }
    internal bool longScope, damper;
    internal float CameraPan=>longScope ? 3f : scope ? 2f : 1f;
    internal float FocusTime=>longScope ? .32f : scope ? .2f : 0;
    float recoil;
    uint shotNumber;
    readonly MaterialLibrary library;
    readonly MaterialRegistry registry;
    internal ShotAppearance Appearance(GunRound round) => ShotAppearance.Resolve(round,library,registry);
    public Shotgun(MaterialLibrary library = null, MaterialRegistry registry = null)
    {
        this.library = library;
        this.registry = registry;
    }

    internal float runDamage=1;
    internal GunRelic relic;
    internal int bypassRound = -1, bypassBlock = -1;
    internal bool coldGrip, brace, reserve;
    internal bool moving;
    internal float ReloadDuration { get; private set; }
    internal float BaseReload => fastReload ? .75f : 1.6f;
    internal bool BoostPending { get; private set; }
    float reserveWait;
    uint series = 1;
    internal byte sample;
    internal SpatialExchange pendingExchange;
    internal SpatialExchange lastExchange;
    internal string LastSwapStatus=>lastExchange?.result ??
        (lastExchange?.first!=null ? "Первый отмечен" : "Отметьте область");
    internal UnityEngine.Vector3? mark;

    internal void Wounded(DamageType type)
    {
        if (reserve && reserveWait <= 0) BoostPending = true;
    }

    internal void Forget()
    {
        series++;
        pendingExchange=null;
        mark = null;
        sample = 0;
    }

    // Не принимать запоздалый контакт из предыдущей пары или чужой выстрел.
    internal void Contact(GunRound round, UnityEngine.Vector3 point, byte material)
    {
        if (round.series != series || round.capture != relic || !(Manual ? secondSide>=0 : Next==1)) return;
        if (relic == GunRelic.Mark) mark ??= point;
        if (relic == GunRelic.Sample && sample == 0 && material > 0 && material < library.materials.Count
            && library.materials[material].name is "Water" or "Sand" or "Oil") sample = material;
    }

    public bool volley;
    public const int Limit = 32;
    internal const int Pellets=9;
    internal const float BuckshotImpact=1.62f;
    internal const float ConeSlope=.113f; // Полуугол 6,45°. На 20 клетках внешний радиус 2,26.
    // Нулевой элемент программы — тело, остальные — карты свойств.
    public byte[] effects = new byte[2];
    public GunCard[][] programs = {
        new[] { GunCard.Stone, GunCard.Empty, GunCard.Empty },
        new[] { GunCard.Stone, GunCard.Empty, GunCard.Empty }
    };
    public BarrelBlock[] blocks = new BarrelBlock[3];
    public bool triple, scope, precision, fastReload;
    public bool guidance, shield;
    public bool Shield => triple || shield; // Встроен в тройной ствол
    public int Muzzles => triple ? 3 : 2;
    public int Next { get; private set; }
    // Два спуска для двустволки. Произвольные очереди редактора используют Fire(out).
    internal bool handControl;
    internal bool Manual => handControl && programs.Length==2 && !volley && !triple;
    internal const int Left=1, Right=2, Both=Left|Right;
    internal int Loaded { get; private set; }=Both;
    internal int Spent { get; private set; }
    internal bool HasRound(int side) => (Loaded & (1<<side))!=0;
    internal int secondSide=-1;
    int pendingTriggers;
    // Маска пустых стволов, для которых уже нажали R.
    internal int PendingLoad { get; private set; }
    const float FirstSeat=.46f, SecondSeat=.72f;
    internal float TimeToClose=>PendingLoad!=0 && !loadingSecond && PendingLoad!=Both
        ? Math.Max(0,Remaining-ReloadDuration*(SecondSeat-FirstSeat)) : Remaining;
    bool loadingSecond;
    int firstSide;
    internal int InsertSide => loadingSecond && ReloadProgress>=(FirstSeat+SecondSeat)*.5f ? 1:firstSide;
    internal float InsertWeight
    {
        get
        {
            if(nodes!=null || !Manual)return -1;
            if(Remaining<=0 || PendingLoad==0 && !HasRound(InsertSide))return 0;
            if(loadingSecond)return Math.Max(SeatWeight(FirstSeat),SeatWeight(SecondSeat));
            // При зарядке одного патрона таймер пропускает второй захват. Сохраняем
            // позу кисти в момент досылания и плавно возвращаем её на цевьё.
            return SeatWeight(PendingLoad!=0 ? FirstSeat : SecondSeat);
        }
    }
    float SeatWeight(float at)=>UnityEngine.Mathf.SmoothStep(1,0,Math.Abs(ReloadProgress-at)/.115f);
    public float Remaining { get; private set; }
    float cooldown;
    internal const float FireInterval = .22f;
    internal float Recovery => cooldown / FireInterval;
    internal float ReloadProgress => nodes?.Progress ?? (Remaining > 0 ? 1 - Remaining / ReloadDuration : 1);
    internal const float InsertAt = .62f;
    internal float OpenAmount => OpenAt(ReloadProgress);
    internal static float OpenAt(float progress)
    {
        float t = Math.Clamp(Math.Min((progress - .12f) / .2f, (.96f - progress) / .19f), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // Один фронт нажатия, только в конце текущего действия. Не меняет темп Fire.
    const float TriggerWindow = .09f;
    bool queued;
    internal bool TriggerQueued => queued || pendingTriggers!=0;
    internal void CancelTrigger() { queued=false; pendingTriggers=0; }
    internal bool Trigger(bool pressed, float reloadRate)
    {
        if (Remaining <= 0 && cooldown <= 0)
        {
            bool fire = pressed || queued;
            queued = false;
            return fire;
        }
        bool nearReady = cooldown <= TriggerWindow &&
            (Remaining <= 0 || Remaining <= TriggerWindow * reloadRate);
        queued = nearReady && (pressed || queued);
        return false;
    }

    public void Resize(int capacity, int slots)
    {
        if (capacity < 1 || slots < 1) throw new ArgumentOutOfRangeException();
        Array.Resize(ref programs, capacity);
        Array.Resize(ref effects, capacity);
        for (int i = 0; i < capacity; i++) Array.Resize(ref programs[i], slots);
        if(!Manual) { Loaded=Both; Spent=0; secondSide=-1; PendingLoad=0; }
        if (Next >= capacity) Reload();
    }

    public void Tick(float dt, float reloadRate = 1)
    {
        recoil=Math.Max(0,recoil-dt*3);
        reserveWait = Math.Max(0, reserveWait - dt);
        cooldown = Math.Max(0, cooldown - dt);
        bool cycling=Remaining>0;
        Remaining = Math.Max(0, Remaining - dt * reloadRate);
        if(cycling && ReloadProgress>=.32f) Spent=0;
        if(PendingLoad==0 || dt<=0 || reloadRate<=0) return;
        if(!loadingSecond && ReloadProgress>=FirstSeat)
        {
            Loaded|=1<<firstSide;
            PendingLoad&=~Loaded;
            Next=0;
            loadingSecond=PendingLoad!=0;
            if(!loadingSecond) Remaining=Math.Max(0,Remaining-ReloadDuration*(SecondSeat-FirstSeat));
        }
        if(loadingSecond && ReloadProgress>=SecondSeat)
        {
            Loaded|=PendingLoad;
            PendingLoad=0;
        }
    }

    public void Reload()
    {
        if(Next!=0) lastExchange=null;
        CancelTrigger();
        PendingLoad=0;
        loadingSecond=false;
        Loaded=Both;
        Spent=0;
        secondSide=-1;
        Next = 0;
        Forget();
        if (Remaining > 0) return;
        BeginReload();
    }

    void BeginReload()
    {
        ReloadDuration = BaseReload;
        if (reserve && BoostPending)
        {
            ReloadDuration -= .3f;
            BoostPending = false;
            reserveWait = 8;
        }
        Remaining = ReloadDuration;
    }

    // true означает новый перелом для звука. Второй патрон добавляется
    // в текущий цикл, без повторного выброса гильз.
    internal bool LoadChamber()
    {
        if(!Manual || (Loaded|PendingLoad)==Both) return false;
        if(Remaining>0)
        {
            if(TriggerQueued) return false;
            PendingLoad=Both & ~Loaded;
            if(Loaded==0) return false;
            // Первое досылание уже прошло. Возобновляем подачу, сохраняя
            // положение кисти либо угол уже закрывающегося шарнира.
            float t=ReloadProgress;
            loadingSecond=t<=.77f;
            if(loadingSecond) Remaining+=ReloadDuration*(SecondSeat-FirstSeat);
            else
            {
                firstSide=HasRound(0) ? 1 : 0;
                float open=Math.Clamp((.96f-t)/.19f,0,1);
                Remaining=ReloadDuration*(1-(.12f+.2f*open));
            }
            return false;
        }
        CancelTrigger();
        Forget();
        secondSide=-1;
        lastExchange=null;
        loadingSecond=false;
        PendingLoad=HasRound(0) ? Right : Left;
        firstSide=PendingLoad==Left ? 0 : 1;
        BeginReload();
        return true;
    }

    void CloseGun()
    {
        PendingLoad=0;
        Remaining=Math.Min(Remaining,ReloadDuration*(1-SecondSeat));
    }

    // Сохраняем именно нажатый спуск, даже если оружие ещё закрывается.
    internal int Triggers(int pressed,float rate,bool chord=false)
    {
        int ready=pressed & Loaded;
        // Сведение двух спусков в дуплет без задержки первого клика.
        if(chord && ready!=0 && Remaining<=0 && cooldown>=FireInterval-.065f) cooldown=0;
        if(Remaining>0 || cooldown>0)
        {
            if(ready!=0 && Remaining>0 && Loaded!=0)
            {
                CloseGun();
                pendingTriggers|=ready;
            }
            else if(cooldown<=TriggerWindow && Remaining<=TriggerWindow*rate)
                pendingTriggers|=ready;
            return 0;
        }
        int fire=(ready|pendingTriggers)&Loaded;
        pendingTriggers=0;
        return fire;
    }

    internal bool FireBarrels(int mask,out Shot left,out Shot right)
    {
        left=right=null;
        mask&=Loaded;
        if(!Manual || Remaining>0 || cooldown>0 || mask==0) return false;
        if((mask&Left)!=0) left=Discharge(0);
        if((mask&Right)!=0) right=Discharge(1);
        if(shells!=null) recoil=damper ? .25f : 1.65f;
        CancelTrigger();
        cooldown=FireInterval;
        Next=Loaded==Right ? 1 : 0;
        return true;
    }

    Shot Discharge(int side)
    {
        bool first=secondSide<0;
        var shot=Build(side);
        if(relic==GunRelic.Exchange)
        {
            if(first) lastExchange=pendingExchange=new SpatialExchange();
            foreach(ref var branch in shot.branches.AsSpan())
            {
                branch.side=first ? 0 : 1;
                branch.exchange=pendingExchange;
            }
            shot.round=shot.branches[0];
        }
        Loaded&=~(1<<side);
        Spent|=1<<side;
        secondSide=first && Loaded!=0 ? 1-side : -1;
        shotNumber++;
        if(secondSide<0) Forget();
        return shot;
    }

    internal void SelectForRange(int side)=>Next=side;

    // На стенде заряжаем заново. Копируем программу и пластины, оставляя
    // отдачу, таймеры, метки, боезапас и пару обменника у владельца.
    internal Shotgun RangeCopy(int first)
    {
        var copy=new Shotgun(library,registry) {
            programs=new GunCard[programs.Length][], effects=(byte[])effects.Clone(),
            blocks=(BarrelBlock[])blocks.Clone(), shells=(GunCard[])shells?.Clone(),
            rack=rack?.Copy(), volley=volley, triple=triple, handControl=handControl,
            precision=precision, fastReload=fastReload, scope=scope, longScope=longScope,
            guidance=guidance, shield=shield, coldGrip=coldGrip, brace=brace,
            reserve=reserve, damper=damper, relic=relic, runDamage=runDamage,
            bypassRound=bypassRound, bypassBlock=bypassBlock
        };
        for(int i=0;i<programs.Length;i++)copy.programs[i]=(GunCard[])programs[i].Clone();
        copy.Next=Math.Clamp(first,0,programs.Length-1);
        return copy;
    }

    public bool Fire(out Shot shot)
    {
        shot = null;
        if (Remaining > 0 || cooldown > 0) return false;
        shot = Build(Next);
        if(relic==GunRelic.Exchange)
        {
            if(Next==0) lastExchange=pendingExchange=new SpatialExchange();
            foreach(ref var branch in shot.branches.AsSpan()) branch.exchange=pendingExchange;
            shot.round=shot.branches[0];
        }
        shotNumber++;
        if(shells!=null) recoil=damper ? .25f : 1.65f;
        CancelTrigger();
        cooldown = FireInterval;
        if (++Next == programs.Length) { Next=0;Reload(); }
        return true;
    }

    // У выстрела свой снимок всех ветвей, у предпросмотра переиспользуемый буфер.
    public sealed class Shot
    {
        public GunRound round;
        internal ImpactWaves.Group wave;
        internal GunRound[] branches;
        internal GunRound Branch(int i)=>branches[i/muzzles];
        public int muzzles, copies, firstMuzzle;
        public int Muzzle(int i) => firstMuzzle + i % muzzles;
        public int Count => Math.Min(Limit, muzzles * copies);

        // Смещение от оси на единицу дальности. Считаем отдельно для
        // каждого дула, в том числе при отсечении залпа лимитом.
        public (float x, float y) SplitOffset(int i) =>
            SplitOffset(i / muzzles, 1 + (Count - 1 - i % muzzles) / muzzles, branches[i / muzzles]);

        internal static (float x, float y) SplitOffset(int copy, int total, in GunRound r)
        {
            if (total == 1) return (0, 0);
            int columns = total <= 16 ? 4 : 8;
            int rows = (total + columns - 1) / columns;
            int row = copy / columns;
            int width = Math.Min(columns, total - row * columns);
            float x = (copy % columns - (width - 1) * .5f) * (columns == 4 ? .1f : .06f);
            float y = (row - (rows - 1) * .5f) * .075f;
            if(r.payload==GunCard.Buckshot && !r.ring)
            {
                // У нечётного заряда есть центр. Остальные дробины выходят противоположными
                // парами на разных радиусах, поэтому среднее направление совпадает с осью.
                int j=copy-(total&1);
                if(j<0) return (0,0);
                int pair=j/2;
                float angle=pair*2.3999632f+.17f;
                float radius=ConeSlope*MathF.Sqrt((pair+1f)/(total/2))*(j%2==0?1:-1);
                x=radius*MathF.Cos(angle);
                y=radius*MathF.Sin(angle);
            }
            if(r.ring)
            {
                float angle=2*MathF.PI*copy/total;
                x=.15f*MathF.Cos(angle);
                y=.15f*MathF.Sin(angle);
            }
            if(r.mirror) x=-x;
            float sin=MathF.Sin(r.rotation),cos=MathF.Cos(r.rotation);
            return ((x*cos-y*sin)*r.fan,(x*sin+y*cos)*r.fan);
        }
        public bool shield;
        public GunCard[] cards;
        public BarrelBlock[] blocks;
    }

    static readonly Predicate<GunCard> BodyCard=GunMaterial.IsBody;

    GunRound Assemble(int index,GunCard[] cards,bool snapshot)
    {
        byte imprint=index==SampleSide ? sample : (byte)0;
        bool small=false;
        var r = new GunRound { body = GunCard.Stone, speed = 160, gravity = 8,
            size = .5f, tissueMultiplier=runDamage, side=index,
            power = 32, radius = 1.6f, damage = runDamage, range = 110, volume=1, impulse=1, fan=1,
            mass=1,toughness=25,elasticity=.3f,coating=1,rate=1,duration=1,
            spread = (precision && !moving ? .2f : damper ? .8f : 1.2f)+recoil, guided = guidance };
        int first = Array.FindIndex(cards, BodyCard);
        if (first >= 0) r.body = cards[Array.FindLastIndex(cards, BodyCard)];
        if (imprint != 0) r.body = GunMaterial.Body(imprint);
        if (!ReferenceEquals(library, null) && registry != null)
        {
            r.materialId = GunMaterial.Resolve(r.body, library, registry);
            if (r.materialId != 0)
            {
                var material=library.materials[r.materialId];
                if(snapshot) r.material=material.Copy();
                r.baseImpact=material.ShotDamage;
                r.mass=Math.Clamp(material.density/10f,.05f,4);
                r.elasticity=material.Elasticity;
                r.toughness=material.ImpactStrength;
                r.size *= Math.Clamp(material.size, .2f, 1f);
            }
        }
        GunCard pending = GunCard.Empty;
        for (int i = first < 0 ? cards.Length : first + 1; i < cards.Length; i++)
        {
            var card = cards[i];
            switch (card)
            {
                case GunCard.Speed: r.speed *= 1.3f; break;
                case GunCard.Gravity: r.gravity *= 2; break;
                case GunCard.Small: small=true; break;
                case GunCard.Glow: r.glow = true; break;
                case GunCard.Power: r.power *= 1.5f; break;
                case GunCard.Contact:
                case GunCard.Timer:
                case GunCard.Immediate:
                case GunCard.Remote:
                case GunCard.Expiry:
                    pending = card;
                    break;
                case GunCard.Blast:
                case GunCard.Deposit:
                case GunCard.Buckshot:
                case GunCard.Open:
                case >=GunCard.Spray and <=GunCard.Reflector:
                case GunCard.Convert:
                    r.trigger = pending == GunCard.Empty ? GunRound.DefaultTrigger(card) : pending;
                    r.payload = card;
                    pending = GunCard.Empty;
                    break;
            }
        }

        if(shells!=null && index<shells.Length)
        {
            r.payload=shells[index];
            r.trigger=GunRound.DefaultTrigger(r.payload);
        }
        if(relic==GunRelic.Exchange)
        {
            r.payload=GunCard.Exchange;
            r.trigger=GunCard.Contact;
        }
        // Каменная дробина ТОЗ занимает целую клетку. Материал, карта
        // уменьшения и артефакты меняют сам куб, видимый в полёте.
        if(r.payload==GunCard.Buckshot)r.size*=2;
        if(small)r.size=Math.Min(r.size,.25f);
        return r;
    }

    bool Bypass(int index, int block) => relic == GunRelic.Fork && index == bypassRound && block == bypassBlock;

    // HUD и мастерская читают те же шаги, без копирования MatDef и массивов каждый кадр.
    internal (GunRound round, int Count) Preview(int index, Action<int,GunRound,int> preview = null)
    {
        var round = Compile(index,programs[index],blocks,false,preview,out int copies);
        return (round,Math.Min(Limit,(volley ? Muzzles : 1)*copies));
    }

    internal static float Deviation(in GunRound round,bool focused) => focused ? .2f : round.spread;

    // Радиус сечения на единицу пути от дула. Отклонение всего заряда
    // прибавляется к углу крайней дробины, случайное число здесь не выбираем.
    internal float AimSlope(int index,bool focused,int barrel=0)
    {
        var (round,count)=Preview(index);
        int total=volley ? 1+(count-1-barrel)/Muzzles : count;
        float fan=program.OuterSlope(total);
        float error=MathF.Tan(Deviation(round,focused)*(MathF.PI/180));
        return (fan+error)/(1-fan*error);
    }

    GunRound Compile(int index, GunCard[] cards, BarrelBlock[] path, bool snapshot,
        Action<int,GunRound,int> preview, out int copies)
    {
        var r = Assemble(index,cards,snapshot);
        if(r.payload is GunCard.Blast or GunCard.Convert or >= GunCard.Spray and <= GunCard.Exchange) r.radius=4;
        if(r.payload==GunCard.Open) r.trigger=GunCard.Empty;
        r.effect = effects[index];
        r.series = series;
        if (Manual ? secondSide<0 : index==0) r.capture = relic;
        program.Begin(r,rack,index,snapshot);
        int n = volley ? Muzzles : 1;
        preview?.Invoke(-1,program.First,n);
        for (int i = 0; i < path.Length; i++)
        {
            var block = Bypass(index,i) ? BarrelBlock.Empty : path[i];
            switch (block)
            {
                case BarrelBlock.Split: program.Apply(new GunStep(GunOp.Split,4)); break;
                case BarrelBlock.Sine: program.Apply(new GunStep(GunOp.Wave)); break;
                case BarrelBlock.Timer: program.Apply(new GunStep(GunOp.Timer)); break;
                case BarrelBlock.Empty: break;
                default: program.Trail(block); break;
            }
            preview?.Invoke(i,program.First,Math.Min(Limit,n*program.Count));
        }
        program.Barrel(rack,index,relic==GunRelic.Fork && index==bypassRound ? bypassBlock : -1,shotNumber);
        copies=program.Count;
        return program.First;
    }

    int SampleSide => secondSide>=0 ? secondSide : 1;

    public Shot Build(int index, Action<int, GunRound, int> preview = null)
    {
        var shot = new Shot { cards = (GunCard[])programs[index].Clone(),
            blocks = (BarrelBlock[])blocks.Clone(), shield = Shield,
            muzzles = volley ? Muzzles : 1, firstMuzzle = volley ? 0 : index % Muzzles };
        if (index == SampleSide && sample != 0) shot.cards[0] = GunMaterial.Body(sample);
        if (bypassBlock >= 0 && bypassBlock < blocks.Length && Bypass(index,bypassBlock))
            shot.blocks[bypassBlock] = BarrelBlock.Empty;
        shot.round = Compile(index,shot.cards,shot.blocks,true,preview,out shot.copies);
        shot.branches=program.Snapshot();
        return shot;
    }
}
