using System;

public enum GunCard { Empty, Stone, Ice, Water, Oil, Sand, Speed, Gravity, Small, Glow, Power, Contact, Timer, Expiry, Blast, Deposit }
public enum BarrelBlock { Empty, Split, Water, Oil, Fire, Sine }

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

public struct GunRound
{
    public MatDef material;
    public byte materialId, effect;
    public GunCard body, trigger, payload;
    public BarrelBlock trail;
    public float speed, gravity, size, power, radius, damage, range, spread;
    public bool glow, sine, guided;
    public float ImpactDamage => 30 * damage;
    public float BlastDamage => payload == GunCard.Blast ? 40 * damage : 0;
}

public sealed class Shotgun
{
    readonly MaterialLibrary library;
    readonly MaterialRegistry registry;
    public Shotgun(MaterialLibrary library = null, MaterialRegistry registry = null)
    {
        this.library = library;
        this.registry = registry;
    }

    public bool volley;
    public const int Limit = 32;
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
    public float Remaining { get; private set; }
    float cooldown;

    public void Resize(int capacity, int slots)
    {
        if (capacity < 1 || slots < 1) throw new ArgumentOutOfRangeException();
        Array.Resize(ref programs, capacity);
        Array.Resize(ref effects, capacity);
        for (int i = 0; i < capacity; i++) Array.Resize(ref programs[i], slots);
        if (Next >= capacity) Reload();
    }

    public void Tick(float dt, float reloadRate = 1)
    {
        cooldown = Math.Max(0, cooldown - dt);
        Remaining = Math.Max(0, Remaining - dt * reloadRate);
    }

    public void Reload()
    {
        Next = 0;
        if (Remaining <= 0) Remaining = fastReload ? .75f : 1.6f;
    }

    public bool Fire(out Shot shot)
    {
        shot = null;
        if (Remaining > 0 || cooldown > 0) return false;
        shot = Build(Next);
        cooldown = .22f;
        if (++Next == programs.Length) Reload();
        return true;
    }

    // Все блоки применяются ко всей группе. Копии получают независимое
    // состояние полёта при вылете, включая таймер и шаг следа.
    public sealed class Shot
    {
        public GunRound round;
        public int muzzles, copies, firstMuzzle;
        public int Muzzle(int i) => firstMuzzle + i % muzzles;
        public int Count => Math.Min(Limit, muzzles * copies);

        // Смещение от оси на единицу дальности. Считаем отдельно для
        // каждого дула, в том числе при отсечении залпа лимитом.
        public (float x, float y) SplitOffset(int i)
        {
            int total = 1 + (Count - 1 - i % muzzles) / muzzles;
            if (total == 1) return (0, 0);
            int copy = i / muzzles;
            int columns = total <= 16 ? 4 : 8;
            int rows = (total + columns - 1) / columns;
            int row = copy / columns;
            int width = Math.Min(columns, total - row * columns);
            float x = (copy % columns - (width - 1) * .5f) * (columns == 4 ? .1f : .06f);
            float y = (row - (rows - 1) * .5f) * .075f;
            return (x, y);
        }
        public bool shield;
        public GunCard[] cards;
        public BarrelBlock[] blocks;
    }

    GunRound Assemble(GunCard[] cards)
    {
        var r = new GunRound { body = GunCard.Stone, speed = 160, gravity = 8, size = .5f,
            power = 32, radius = 1.6f, damage = 1, range = scope ? 220 : 110,
            spread = precision ? .2f : 1.2f, guided = guidance };
        int first = Array.FindIndex(cards, GunMaterial.IsBody);
        if (first >= 0) r.body = cards[Array.FindLastIndex(cards, GunMaterial.IsBody)];
        if (!ReferenceEquals(library, null) && registry != null)
        {
            r.materialId = GunMaterial.Resolve(r.body, library, registry);
            if (r.materialId != 0)
            {
                r.material = library.materials[r.materialId].Copy();
                r.size *= Math.Clamp(r.material.size, .2f, 1f);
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
                case GunCard.Small: r.size = Math.Min(r.size, .25f); break;
                case GunCard.Glow: r.glow = true; break;
                case GunCard.Power: r.power *= 1.5f; break;
                case GunCard.Contact:
                case GunCard.Timer:
                case GunCard.Expiry:
                    if (pending == GunCard.Empty) pending = card;
                    break;
                case GunCard.Blast:
                case GunCard.Deposit:
                    r.trigger = pending == GunCard.Empty ? GunCard.Contact : pending;
                    r.payload = card;
                    pending = GunCard.Empty;
                    break;
            }
        }
        return r;
    }

    public Shot Build(int index, Action<int, GunRound, int> preview = null)
    {
        var shot = new Shot { cards = (GunCard[])programs[index].Clone(),
            blocks = (BarrelBlock[])blocks.Clone(), shield = Shield, copies = 1,
            muzzles = volley ? Muzzles : 1, firstMuzzle = volley ? 0 : index % Muzzles };
        var r = Assemble(shot.cards);
        r.effect = effects[index];
        preview?.Invoke(-1, r, shot.Count);
        for (int i = 0; i < shot.blocks.Length; i++)
        {
            var block = shot.blocks[i];
            switch (block)
            {
                case BarrelBlock.Split:
                    shot.copies = Math.Min(Limit, shot.copies * 4);
                    r.damage *= .25f;
                    break;
                case BarrelBlock.Sine: r.sine = true; break;
                case BarrelBlock.Empty: break;
                default: r.trail = block; break;
            }
            preview?.Invoke(i, r, shot.Count);
        }
        shot.round = r;
        return shot;
    }
}
