using UnityEngine;
using UnityEngine.Rendering;
using CellRules;

// Контакт двух материалов без временной записи летящего вокселя в сетку.
// Для пары поддерживаем прямые превращения X/Y, без операций над соседями.
internal static class ShotContact
{
    internal static bool React(MaterialRegistry reg, ref byte body, ref byte effect,
        float mass, ref byte state, uint seed, bool impact)
    {
        if (body == 0 || effect == 0 || body >= reg.n || effect >= reg.n) return false;
        var rule = reg.contacts[body * reg.n + effect];
        if (rule == null || rule.sets.Length == 0) return false;
        bool first = rule.mx == body;
        var a = first ? rule.x : rule.y;
        var b = first ? rule.y : rule.x;
        if (a.spaces.Count != 0 || b.spaces.Count != 0 ||
            !a.Check(mass, state) || !b.Check(reg.kind[effect] == MatKind.Liquid ? 1 : 0, 0)) return false;
        // В полёте вес задаёт вероятность за тик. При единственном ударе
        // выбираем один из ненулевых исходов пропорционально его весу.
        float roll = RuleBook.Roll(seed);
        if (impact) roll *= rule.thresholds[rule.thresholds.Length - 1];
        int k = 0;
        while (k < rule.sets.Length && roll >= rule.thresholds[k]) k++;
        if (k == rule.sets.Length) return false;
        var set = rule.sets[k];
        foreach (var result in set)
            if (result.src.action != ResultAction.SetMaterial ||
                (result.src.target != ResultTarget.X && result.src.target != ResultTarget.Y)) return false;
        byte old = body, oldEffect = effect, oldState = state;
        foreach (var result in set)
        {
            var row = result.src;
            seed = RuleBook.Mix(seed + 1);
            if (RuleBook.Roll(seed) >= row.chance) continue;
            if ((row.target == ResultTarget.X) != first) { effect = result.mat; continue; }
            body = result.mat;
            state = row.stateMode switch
            {
                StateSetMode.Keep => state,
                StateSetMode.Set => (byte)row.stateMin,
                StateSetMode.Random => (byte)(row.stateMin + RuleBook.Mix(seed) % (uint)(1 + row.stateMax - row.stateMin)),
                _ => (byte)0
            };
        }
        return old != body || oldEffect != effect || oldState != state;
    }
}

// Снаряды: физические объекты, летящие по клеткам мира.
// Позиции и скорости в клетках. Вызывать только когда фоновый тик не идёт.
public class Projectiles
{
    struct P
    {
        public Vector3 pos, vel;
        public GunRound round;
        public Vector3 target, side;
        public float age, distance, wave, nextTrail;
        public byte trail, body, effect, state;
        public float nextReaction;
        public int source;
        public bool passed;
        public uint seed;
        public Color color;
    }

    readonly CellOperations ops;
    readonly MaterialLibrary library;
    MaterialPropertyBlock props;
    readonly Vector4[] colors = new Vector4[1023];
    readonly VoxelWorld w;
    readonly MaterialRegistry reg;
    readonly FreeParticles fp;

    P[] a = new P[256];
    int count;
    uint sequence;

    Mesh mesh;
    Material mat;
    readonly Matrix4x4[] buf = new Matrix4x4[1023];

    internal Shotgun owner;
    internal System.Action<float> blocked;
    internal System.Action hitActor;
    public int Count { get { return count; } }

    public Projectiles(VoxelWorld world, MaterialRegistry registry, FreeParticles particles, CellOperations operations, MaterialLibrary lib)
    {
        ops = operations; library = lib; w = world; reg = registry; fp = particles;
    }

    void InitGraphics()
    {
        props = new MaterialPropertyBlock();
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);

        mat = new Material(Shader.Find("Hidden/ShotVoxel"));
        mat.enableInstancing = true;
    }

    const float FlashDuration = .115f;
    struct Flash
    {
        public Vector3 tip;
        public Quaternion rotation;
        public float age;
    }
    readonly System.Collections.Generic.List<Flash> flashes = new();
    internal int FlashCount => flashes.Count;

    internal void MuzzleFlash(Vector3 tip, Vector3 direction)
    {
        flashes.Add(new Flash { tip = tip, rotation = Quaternion.LookRotation(direction) });
    }

    internal void RenderEffects(VoxelRenderer renderer, float dt)
    {
        for (int i = 0; i < count; i++)
            renderer.ProjectileLight(a[i].pos, a[i].body, a[i].effect);

        // Рисуем после выстрелов обеих сторон, даже если снаряд уже попал в цель.
        int n = 0;
        for (int i = flashes.Count-1; i >= 0; i--)
        {
            var f = flashes[i];
            float t = 1 - f.age / FlashDuration;
            float scale = (.4f + .6f*t) * renderer.voxelSize;
            Vector3 axis = f.rotation * Vector3.forward;
            Vector3 tip = f.tip * renderer.voxelSize;
            renderer.MuzzleLight(f.tip + axis,t*t);
            if (n + 4 > buf.Length) { Draw(n,true); n = 0; }
            void Flame(float offset,Vector3 size,Color tint)
            {
                colors[n] = tint;
                buf[n++] = Matrix4x4.TRS(tip + axis * (offset*scale),f.rotation,size*scale);
            }
            Flame(.85f,new Vector3(1.3f,1.3f,2.5f),new Color(1,.82f,.34f,5*t));
            var orange = new Color(1,.33f,.035f,3*t);
            Flame(2.8f,new Vector3(.65f,.65f,1.5f),orange);
            Flame(1.2f,new Vector3(2.6f,.5f,.7f),orange);
            Flame(1.2f,new Vector3(.5f,2.6f,.7f),orange);
            f.age += dt;
            if (f.age >= FlashDuration) flashes.RemoveAt(i);
            else flashes[i] = f;
        }
        if (n > 0) Draw(n,true);
    }

    public void Clear() { count = 0; flashes.Clear(); }

    public void Dispose() { if (mat != null) Object.Destroy(mat); }

    public void Spawn(Vector3 start, Vector3 velocity, Vector3 target, GunRound round, Vector3 barrel = default,int source=0)
    {
        if (count == a.Length) System.Array.Resize(ref a, count * 2);
        byte body = round.material != null ? round.materialId : GunMaterial.Resolve(round.body, library, reg);
        var p = new P {
            pos = start, vel = velocity, target = target, round = round, body = body, source=source,
            effect = round.effect, seed = RuleBook.Mix(++sequence),
            side = Vector3.Cross(Vector3.up, velocity).normalized,
            color = round.material?.color ?? (body == 0 ? Color.white : library.materials[body].color),
            trail = GunMaterial.Resolve(round.trail, library, reg),
            nextTrail = 3
        };
        // Если ствол упирается в стену, попадание происходит перед срезом.
        int steps = Mathf.CeilToInt(barrel.magnitude * 4);
        for (int i = 1; i <= steps; i++)
        {
            BodyManager.ShootCloth(w, p.pos, barrel / steps, p.vel.magnitude);
            p.pos = start + barrel * ((float)i / steps);
            var c = Vector3Int.FloorToInt(p.pos);
            if (w.In(c.x,c.y,c.z) &&
                Blocked(c,p.effect))
            {
                Finish(p,GunCard.Contact);
                return;
            }
            if (HitActor(p)) return;
        }
        if (!ReactInFlight(ref p)) a[count++] = p;
    }

    bool ReactInFlight(ref P p)
    {
        if (p.effect == 0 || p.age < p.nextReaction) return false;
        p.nextReaction += 1f / Mathf.Max(1, reg.StepsPerSecond);
        byte effect = p.effect, body = p.body;
        p.seed = RuleBook.Mix(p.seed + 1);
        if (!ShotContact.React(reg, ref p.body, ref p.effect, ops.IsLiquid(body) ? 1 : 0,
            ref p.state, p.seed, false)) return false;
        if (p.body == 0) return true;
        if (p.body != body)
        {
            // Например, Oil + Fire: порция топлива сгорела, огонь остаётся в мире.
            if (p.body == effect || reg.kind[p.body] == MatKind.Effect || reg.kind[p.body] == MatKind.Gas)
            {
                Deposit(p.pos, p.body, p.state);
                return true;
            }
            p.round.material = library.materials[p.body].Copy();
            p.round.materialId = p.body;
            p.color = p.round.material.color;
        }
        return false;
    }

    void Deposit(Vector3 pos, byte id, byte state = 0)
    {
        if (id == 0) return;
        var c = Vector3Int.FloorToInt(pos);
        if (!w.In(c.x,c.y,c.z) || BodyManager.IsBodyCell(c.x,c.y,c.z)) return;
        int i = w.Idx(c.x,c.y,c.z);
        if (w.g[i] != 0 || w.PaneAt(i)) return;
        ops.Create(i,id);
        w.state[i] = state;
        if (ops.IsLiquid(id)) ops.AddCreated(i >> VoxelWorld.ChunkShift, 1);
    }

    bool Blocked(Vector3Int p,byte effect)
    {
        int i=w.Idx(p.x,p.y,p.z);
        return !Passable(reg,w.g[i],effect) || w.PaneAt(i) || BodyManager.IsBodyCell(p.x,p.y,p.z);
    }

    internal static bool Passable(MaterialRegistry reg,byte id,byte effect)
    {
        if (id == 0) return true;
        return id < reg.n && (reg.kind[id] == MatKind.Gas || (reg.kind[id] == MatKind.Plant && !reg.blockingPlant[id]) ||
            (id == effect && reg.kind[id] == MatKind.Effect));
    }

    void Remove(int k)
    {
        a[k] = a[count - 1];
        count--;
    }

    public void Step(float dt)
    {
        dt = Mathf.Min(dt, 0.05f);
        int k = 0;
        while (k < count)
        {
            if (Advance(k, dt)) Remove(k);
            else k++;
        }
    }

    bool HitActor(P p)
    {
        if (fp?.combat == null || !fp.combat.Projectile(p.pos,p.vel,p.round,p.body,p.effect,p.source)) return false;
        Finish(p,GunCard.Contact,true);
        return true;
    }

    void Finish(P p, GunCard cause, bool actor = false)
    {
        GunRound r = p.round;
        bool payload = r.trigger == cause;
        var c = Vector3Int.FloorToInt(p.pos);
        if (!w.In(c.x,c.y,c.z)) return;
        bool blast = r.Explodes(cause);
        if (p.source == 0 && cause == GunCard.Contact && owner != null)
        {
            if (actor) hitActor?.Invoke();
            int at = w.Idx(c.x,c.y,c.z);
            byte target = actor || BodyManager.IsBodyCell(c.x,c.y,c.z) || w.IsMixed(at) ? (byte)0 :
                w.PaneAt(at) ? reg.glass : w.g[at];
            owner.Contact(r,p.pos,target);
            if (fp != null && target != 0 && target == fp.hull && r.ContactEnergy < fp.HullThreshold)
            {
                blocked?.Invoke(fp.HullThreshold-r.ContactEnergy);
                w.sound?.Play("Latch",SoundBus.Weapon,p.pos*w.sound.Scale,.52f,10,local:true);
            }
        }
        if (blast)
        {
            w.sound?.Blast(p.pos*w.sound.Scale,4);
            fp.combat?.Blast(p.pos,4,r.BlastDamage);
        }
        else if(cause==GunCard.Contact) w.sound?.Hit(p.pos*w.sound.Scale,actor);
        if(!actor && cause==GunCard.Contact && fp!=null && fp.Breach(c,p.vel,r.ContactEnergy)) return;
        bool reacted = actor;
        if (!actor && cause == GunCard.Contact)
        {
            int i = w.Idx(c.x,c.y,c.z);
            byte target = w.g[i], state = w.state[i];
            byte source = p.effect != 0 ? p.effect : p.body;
            if (BodyManager.IsBodyCell(c.x,c.y,c.z))
                reacted = BodyManager.ReactToShot(w, i, source, p.seed, fp, p.vel);
            else if (!w.IsMixed(i) && ShotContact.React(reg, ref target, ref source, w.mass[i], ref state, p.seed, true)
                && (target != w.g[i] || state != w.state[i]))
            {
                ops.Transform(i, target);
                w.state[i] = state;
                w.TouchAwake(i);
                reacted = true;
            }
        }
        if ((cause == GunCard.Contact && !reacted) || blast)
            fp.Explode(c.x,c.y,c.z, blast ? 4 : r.radius, r.Energy(cause), .6f, p.vel);
        if (payload && r.payload == GunCard.Deposit) Deposit(p.pos,p.body);
    }

    bool Advance(int k, float dt)
    {
        P p = a[k];
        GunRound r = p.round;
        Vector3 to = p.target - p.pos;
        if (r.guided && Vector3.Dot(to,p.vel) > 0)
            p.vel = Vector3.RotateTowards(p.vel,to.normalized * r.speed,dt * 4,0);
        // Заканчиваем шаг точно на таймере. Ускорение действует вдоль всей
        // дуги, иначе при низком FPS пуля систематически проходит ниже прицела.
        bool timer = r.trigger == GunCard.Timer && p.age + dt >= .3f - .000001f;
        if (timer) dt = Mathf.Max(0,.3f-p.age);
        int n = Mathf.Max(1, Mathf.CeilToInt((p.vel.magnitude + r.gravity*dt + 24) * dt * 2));
        for (int s = 0; s < n; s++)
        {
            float h = dt / n;
            p.age += h;
            float wave = r.sine ? Mathf.Sin(p.age * 24) : 0;
            Vector3 step = p.vel * h + p.side * (wave - p.wave);
            step.y -= .5f * r.gravity * h * h;
            p.vel.y -= r.gravity * h;
            p.wave = wave;
            p.distance += step.magnitude;
            BodyManager.ShootCloth(w, p.pos, step, p.vel.magnitude);
            p.pos += step;
            var c = Vector3Int.FloorToInt(p.pos);
            if (!w.ContainsXZ(c.x,c.z) || c.y < 0) return true;
            if (c.y < w.sy && Blocked(c,p.effect))
            {
                Finish(p,GunCard.Contact);
                return true;
            }
            if (HitActor(p) || ReactInFlight(ref p)) return true;
            if (p.trail != 0 && p.distance >= p.nextTrail)
            {
                Vector3 pos = p.pos - p.vel.normalized * 2;
                var kind = reg.kind[p.trail];
                if (kind == MatKind.Gas || kind == MatKind.Effect) Deposit(pos, p.trail);
                else fp?.TryAddTrail(pos, p.trail);
                p.nextTrail += 3;
            }
            if (p.distance >= r.range || p.age >= r.range / r.speed) break;
        }
        if(p.source!=0 && !p.passed) w.sound?.Pass(p.pos*w.sound.Scale,ref p.passed);
        if (timer && p.age >= .3f - .000001f) Finish(p,GunCard.Timer);
        else if (p.distance >= r.range || p.age >= r.range / r.speed) Finish(p,GunCard.Expiry);
        else { a[k] = p; return false; }
        return true;
    }

    void Draw(int n, bool projectile = false)
    {
        if (props == null) InitGraphics();
        // У деталей оружия альфа — непрозрачность, у снарядов — свечение.
        if (!projectile) for (int i = 0; i < n; i++) colors[i].w = 0;
        props.SetFloat("_KeepInView",projectile ? 0 : 1);
        props.SetVectorArray("_Tint", colors);
        Graphics.DrawMeshInstanced(mesh, 0, mat, buf, n, props, ShadowCastingMode.Off, false);
    }

    public void DrawAttachments(WeaponMount mount, Shotgun gun)
    {
        int n = 0;
        var axis = mount.Left.rotation;
        var tip = (mount.Left.position + mount.Right.position) * .5f;
        float unit = mount.Scale;
        if (gun.precision && mount.Handle)
        {
            var grip = mount.Handle;
            colors[n] = new Color(.22f,.43f,.48f);
            buf[n++] = Matrix4x4.TRS(grip.position + grip.rotation * new Vector3(-.25f,.5f,-1.8f) * unit, grip.rotation,
                new Vector3(1.15f,1.65f,.5f) * unit);
        }
        void Box(Vector3 center, Vector3 size, Color tint)
        {
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(center, axis, size * unit);
        }
        if (gun.triple)
            Box(mount.Muzzle(2) - axis * Vector3.forward * unit, new Vector3(.5f,.5f,2),new Color(.1f,.14f,.19f));
        if (gun.scope || gun.guidance)
            Box(tip + axis * new Vector3(0,.5f,-3.3f) * unit, new Vector3(.5f,.5f,1.3f),
                gun.guidance ? Color.green : Color.gray);
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            var b = gun.blocks[i];
            if (b == BarrelBlock.Empty) continue;
            Box(tip + axis * new Vector3(0,.25f,i-2.7f) * unit, new Vector3(1.2f,.4f,.5f), BlockTint(b));
        }
        if (gun.fastReload) Box(tip + axis * new Vector3(0,-.55f,-4f)*unit, new Vector3(.65f,.4f,.9f), Color.yellow);
        if (gun.relic != GunRelic.None)
            Box(tip + axis * new Vector3(.5f,.5f,-4f)*unit, new Vector3(.4f,.6f,.8f),
                gun.relic == GunRelic.Fork ? Color.cyan : gun.relic == GunRelic.Mark ? Color.red : Color.green);
        if (gun.Shield) Box(tip - axis * Vector3.forward * (.4f * unit),new Vector3(1.5f,1,.25f),Color.cyan);
        if (n > 0) Draw(n);
    }

    Color BlockTint(BarrelBlock b)
    {
        if (b == BarrelBlock.Split) return Color.yellow;
        if (b == BarrelBlock.Sine) return Color.magenta;
        byte id = GunMaterial.Resolve(b, library, reg);
        return id == 0 ? Color.white : library.materials[id].color;
    }

    public void DrawGun(Vector3 origin, Quaternion aim, float vs, Shotgun gun)
    {
        int n = 0;
        var wood = new Color(.42f,.16f,.05f);
        var steel = new Color(.1f,.14f,.19f);
        Quaternion hinge = Quaternion.Euler(32 * gun.OpenAmount,0,0);
        void Box(Vector3 center, Vector3 size, Color tint, bool front = false)
        {
            Quaternion rotation = front ? aim * hinge : aim;
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS((origin + rotation * center) * vs, rotation, size * vs);
        }
        Box(new Vector3(0,-.3f,-1.7f),new Vector3(.9f,1,2.6f),gun.precision ? steel : wood);
        Box(Vector3.zero,new Vector3(1.4f,1,1.3f),Color.gray);
        Box(new Vector3(0,.65f,0),gun.scope ? new Vector3(.5f,.5f,1.6f) : Vector3.one * .25f,
            gun.guidance ? Color.green : steel);
        Box(new Vector3(0,-.4f,1.75f),new Vector3(1.2f,.4f,2),wood,true);
        for (int i = 0; i < gun.Muzzles; i++)
        {
            float x = (i - (gun.Muzzles-1)*.5f)*.65f;
            Box(new Vector3(x,0,2.5f),new Vector3(.6f,.6f,5),steel,true);
            Box(new Vector3(x,0,5),new Vector3(.5f,.5f,.04f),Color.black,true);
        }
        for (int i = 0; i < gun.blocks.Length; i++)
        {
            BarrelBlock b = gun.blocks[i];
            if (b == BarrelBlock.Empty) continue;
            Color tint = BlockTint(b);
            Box(new Vector3(0,.3f,1.4f+i),new Vector3(.7f*gun.Muzzles,.35f,.5f),tint,true);
        }
        if (gun.Shield) Box(new Vector3(0,0,4.2f),new Vector3(2.2f,1,.25f),Color.cyan,true);
        Draw(n);
    }

    public void Render(float vs)
    {
        if (count == 0) return;
        int n = 0;
        for (int k = 0; k < count; k++)
        {
            Vector3 v = a[k].vel;
            Quaternion rot = v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;
            float sz = a[k].round.size * vs;
            var round = a[k].round;
            Color tint = a[k].color;
            tint.a = round.glow ? 3f : (round.material?.glow ?? 0);
            byte effect = a[k].effect;
            if (effect != 0 && effect < reg.n)
            {
                var coating = library.materials[effect];
                var overlay = coating.color;
                overlay.a = coating.glow;
                tint = Color.Lerp(tint, overlay, .5f);
            }
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(a[k].pos * vs, rot, new Vector3(sz, sz, sz * 3f));
            if (n == buf.Length)
            {
                Draw(n, true);
                n = 0;
            }
        }
        if (n > 0)
            Draw(n, true);
    }
}
