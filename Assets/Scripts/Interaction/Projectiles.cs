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
public partial class Projectiles
{
    struct P
    {
        public Vector3 pos, vel;
        public GunRound round;
        public Vector3 target, side;
        public float age, distance, wave, nextTrail;
        public byte trail, body, effect, state;
        public float nextReaction,nextSeek, spiral;
        public Vector3 barrel;
        public Vector3? lastFree;
        public bool tracking,launched;
        public int samples;
        public int source;
        public bool passed,waiting;
        public uint seed;
        public ShotAppearance look;
        public float nextLight;
    }

    readonly CellOperations ops;
    readonly MaterialLibrary library;
    MaterialPropertyBlock props;
    readonly Vector4[] colors = new Vector4[1023];
    readonly Vector4[] cores = new Vector4[1023], edges = new Vector4[1023], coats = new Vector4[1023];
    readonly ShotEffects fx = new();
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
        public int muzzle;
        public ShotAppearance look;
    }
    readonly System.Collections.Generic.List<Flash> flashes = new();
    internal int FlashCount => flashes.Count;

    internal void MuzzleFlash(Vector3 tip, Vector3 direction,GunRound round=default,int muzzle=-1)
    {
        flashes.Add(new Flash { tip = tip, rotation = Quaternion.LookRotation(direction),
            muzzle=muzzle,look=ShotAppearance.Resolve(round,library,reg) });
    }

    internal void RenderEffects(VoxelRenderer renderer, float dt)
    {
        haloCount=0;
        for (int i = 0; i < count; i++)
            if(a[i].launched)
            {
                ref var p=ref a[i];
                renderer.WeaponLight(p.pos,p.look.core,p.look.intensity*1.6f);
                Halo(p.pos,renderer.voxelSize,p.look.core,5+p.round.size,.64f*p.look.intensity);
            }

        // Рисуем после выстрелов обеих сторон, даже если снаряд уже попал в цель.
        int n = 0;
        for (int i = flashes.Count-1; i >= 0; i--)
        {
            var f = flashes[i];
            float t = 1 - f.age / FlashDuration;
            float scale = (.4f + .6f*t) * renderer.voxelSize;
            Vector3 axis = f.rotation * Vector3.forward;
            Vector3 tip = f.tip * renderer.voxelSize;
            renderer.WeaponLight(f.tip + axis,f.look.core,12*t*t);
            Halo(f.tip+axis,renderer.voxelSize,f.look.core,6,1.3f*t*t);
            if (n + 4 > buf.Length) { Draw(n,true); n = 0; }
            void Flame(float offset,Vector3 size,Color tint)
            {
                colors[n] = tint;
                buf[n++] = Matrix4x4.TRS(tip + axis * (offset*scale),f.rotation,size*scale);
            }
            var core=Color.Lerp(f.look.core,Color.white,.33f);
            core.a=5*t;
            Flame(.85f,new Vector3(1.3f,1.3f,2.5f),core);
            var pulse=f.look.edge;
            pulse.a=3*t;
            Flame(2.8f,new Vector3(.65f,.65f,1.5f),pulse);
            Flame(1.2f,new Vector3(2.6f,.5f,.7f),pulse);
            Flame(1.2f,new Vector3(.5f,2.6f,.7f),pulse);
            f.age += dt;
            if (f.age >= FlashDuration) flashes.RemoveAt(i);
            else flashes[i] = f;
        }
        DrawEffects(renderer,ref n);
        if (n > 0) Draw(n,true);
        DrawHalos();
    }

    public void Clear() { count = 0; flashes.Clear(); emitters.Clear(); fx.Clear(); ops.weaponResidue=null; }

    public void Dispose() { if (mat != null) Object.Destroy(mat); if(haloMaterial) Object.Destroy(haloMaterial); if(w.rangeBodies) w.rangeBodies.CloseRange(); }

    public void Spawn(Vector3 start, Vector3 velocity, Vector3 target, GunRound round, Vector3 barrel = default,int source=0)
    {
        // Старые программы песочницы и персонажей передают только тип заряда.
        if(round.volume<=0) round.volume=1;
        if(round.impulse<=0) round.impulse=1;
        if (count == a.Length) System.Array.Resize(ref a, count * 2);
        byte body = round.material != null ? round.materialId : GunMaterial.Resolve(round.body, library, reg);
        var p = new P {
            pos = start, vel = velocity, target = target, round = round, body = body, source=source,
            effect = round.effect, seed = RuleBook.Mix(++sequence),
            side = Vector3.Cross(Vector3.up, velocity).normalized,
            look = ShotAppearance.Resolve(round,library,reg),
            nextLight = .65f,
            trail = GunMaterial.Resolve(round.trail, library, reg),
            nextTrail = 3/round.Rate
        };
        if(round.delay>0)
        {
            p.barrel=barrel;
            Enqueue(p);
            return;
        }
        p.launched=true;
        // Если ствол упирается в стену, попадание происходит перед срезом.
        bool open=round.payload==GunCard.Open;
        bool instant=round.trigger==GunCard.Immediate;
        int steps = Mathf.CeilToInt(barrel.magnitude * 4);
        for (int i = 1; i <= steps; i++)
        {
            BodyManager.ShootCloth(w, p.pos, barrel / steps, p.vel.magnitude);
            var before=p.pos;
            p.pos = start + barrel * ((float)i / steps);
            var c = Vector3Int.FloorToInt(p.pos);
            if (w.In(c.x,c.y,c.z) &&
                Blocked(c,p))
            {
                p.lastFree=before;
                if(open) { p.pos=before;Release(p,false); }
                else if(instant) Finish(p,GunCard.Immediate);
                else if(!ContactStage(p,before))
                {
                    if(Deflect(ref p,c,before)) Enqueue(p);
                    else Finish(p,GunCard.Contact);
                }
                return;
            }
            if (!open && !instant && HitActor(p,before)) return;
        }
        if(open) {Release(p,false);return;}
        if(instant) {Finish(p,GunCard.Immediate);return;}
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
        if (p.body == 0)
        {
            fx.Flash(p.pos,p.look.core,.63f,3);
            return true;
        }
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
        }
        if(p.body!=body || p.effect!=effect)
            p.look=Appearance(p);
        return false;
    }

    void Deposit(Vector3 pos, byte id, byte state = 0,float amount=1,Color tint=default)
    {
        if (id == 0) return;
        var c = Vector3Int.FloorToInt(pos);
        if (!w.In(c.x,c.y,c.z) || BodyManager.IsBodyCell(w,c.x,c.y,c.z)) return;
        int i = w.Idx(c.x,c.y,c.z);
        if (!w.chunkLoaded[w.ChunkOf(i)] || w.g[i] != 0 || w.PaneAt(i)) return;
        ops.Create(i,id,amount);
        w.state[i] = state;
        if (ops.IsLiquid(id)) ops.AddCreated(i >> VoxelWorld.ChunkShift, amount);
        if(tint.a==0)tint=ShotAppearance.Neon(library.materials[id].color,Color.cyan);
        if(reg.kind[id] is MatKind.Liquid or MatKind.Gas or MatKind.Effect)
            ops.TrackShot(i,id,tint);
        fx.Cell(Center(c),tint,.21f,1.045f);
    }

    void ConvertCells(Vector3Int center,byte material,float radius,Color color)
    {
        if(material==0 || material>=reg.n) return;
        fp.combat?.Convert((Vector3)center+Vector3.one*.5f,radius,material,library);
        int reach=Mathf.CeilToInt(radius);
        for(int y=-reach;y<=reach;y++)
        for(int z=-reach;z<=reach;z++)
        for(int x=-reach;x<=reach;x++)
        {
            if(x*x+y*y+z*z>radius*radius) continue;
            var q=center+new Vector3Int(x,y,z);
            if(q.y<=0 || !w.In(q.x,q.y,q.z)) continue;
            int i=w.Idx(q.x,q.y,q.z);
            if(!w.chunkLoaded[w.ChunkOf(i)]) continue;
            if(w.PaneAt(i) && reg.glass!=0 && material!=reg.glass)
            {
                // Цельный лист заменяется клетками стекла. Меняется только зона попадания.
                var pane=w.panes.At(i);
                w.panes.Break(pane,null,default);
                foreach(var cell in pane.area.allPositionsWithin)
                {
                    if(!w.In(cell.x,cell.y,cell.z)) continue;
                    int at=w.Idx(cell.x,cell.y,cell.z);
                    if(w.g[at]==0 && w.chunkLoaded[w.ChunkOf(at)]) ops.Create(at,reg.glass);
                }
            }
            if(BodyManager.IsBodyCell(w,q.x,q.y,q.z))
            {
                if(BodyManager.ConvertBody(w,i,material,fp.hull))
                {
                    if(w.g[i]==0)Deposit(Center(q),material,tint:color);
                    else fx.Cell(Center(q),color);
                }
                continue;
            }
            byte old=w.g[i];
            if(old==0 || old==material || old==fp.hull || float.IsInfinity(reg.strength[old]) || w.PaneAt(i)) continue;
            ops.Transform(i,material);
            fx.Cell(Center(q),color,.22f,1.035f,(q-center).magnitude*.014f);
            fp.ForgetDamage(i);
            w.TouchAwake(i);
        }
        BodyManager.FinishConversion(w);
    }

    void Trace(Vector3 pos,byte id,float amount,int step)
    {
        if(id==0 || id>=reg.n) return;
        bool liquid=ops.IsLiquid(id);
        // Остаток малых доз накапливается вдоль пути. Минимальный поток жидкости — ¼ клетки.
        float quantum=liquid ? .25f : 1;
        float dose=(Mathf.Floor(step*amount/quantum)-Mathf.Floor((step-1)*amount/quantum))*quantum;
        if(dose<=0) return;
        if(reg.kind[id] is MatKind.Gas or MatKind.Effect) Deposit(pos,id);
        else if(fp?.TryAddTrail(pos,id,default,dose)==true)
            fp.IlluminateLast(ShotAppearance.Neon(library.materials[id].color,Color.cyan));
    }

    bool Blocked(Vector3Int p,P shot)
    {
        int i=w.Idx(p.x,p.y,p.z);
        return (shot.round.payload==GunCard.Absorber && w.g[i]!=0 && reg.kind[w.g[i]]==reg.kind[shot.body]) ||
            !Passable(reg,w.g[i],shot.effect) || w.PaneAt(i) || BodyManager.IsBodyCell(w,p.x,p.y,p.z);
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
        fx.Step(dt);
        ops.DrainShots(fx,dt);
        if(w.rangeBodies) w.rangeBodies.StepRange(dt);
        TickEmitters(dt);
        // Заряд на таймере, добавленный в Finish, должен получить следующий шаг ровно один раз.
        for(int k=count-1;k>=0;k--) if(Advance(k,dt)) Remove(k);
    }

    bool HitActor(P p,Vector3 before)
    {
        if(p.round.onImpact!=null && fp?.combat!=null && fp.combat.HasTarget(p.pos,p.source))
            return ContactStage(p,before);
        if((p.round.payload is GunCard.Exchange or GunCard.Compressor) && fp?.combat!=null && fp.combat.HasTarget(p.pos,p.source))
        {
            Finish(p,GunCard.Contact,true);
            return true;
        }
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
        var face=p.lastFree??p.pos;
        if(cause==GunCard.Contact && !blast) fx.Flash(face,p.look.core,.68f,3);
        if(blast) fx.Flash(face,p.look.Impact,Mathf.Clamp(r.radius*.55f,1,3),17);
        if (p.source == 0 && cause == GunCard.Contact && owner != null)
        {
            if (actor && r.payload!=GunCard.Compressor) hitActor?.Invoke();
            int at = w.Idx(c.x,c.y,c.z);
            byte target = actor || BodyManager.IsBodyCell(w,c.x,c.y,c.z) || w.IsMixed(at) ? (byte)0 :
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
            w.sound?.Blast(p.pos*w.sound.Scale,r.radius);
            fp.combat?.Blast(p.pos,r.radius,r.BlastDamage);
        }
        else if(cause==GunCard.Contact) w.sound?.Hit(p.pos*w.sound.Scale,actor);
        if((r.trigger is GunCard.Timer or GunCard.Remote or GunCard.Expiry) && cause==GunCard.Contact)
        {
            // Снаряд остаётся у препятствия до срабатывания. Не наносить удар повторно.
            if(count==a.Length) System.Array.Resize(ref a,count*2);
            p.waiting=true;
            a[count++]=p;
            return;
        }
        if(payload && Special(p,c)) return;
        if(payload && r.payload is GunCard.Deposit or GunCard.Reflector)
            fx.Flash(face,p.look.Impact,1.17f);
        if(!actor && cause==GunCard.Contact && fp!=null && fp.Breach(c,p.vel,r.ContactEnergy))
        {
            if(blast) Release(p,true);
            else if(payload && r.payload==GunCard.Deposit && reg.kind[p.body]!=MatKind.Solid)
                Deposit(p.pos-p.vel.normalized,p.body,0,r.volume,p.look.core);
            return;
        }
        bool reacted = actor;
        if (!actor && cause == GunCard.Contact)
        {
            int i = w.Idx(c.x,c.y,c.z);
            byte target = w.g[i], state = w.state[i];
            byte source = p.effect != 0 ? p.effect : p.body;
            if (BodyManager.IsBodyCell(w,c.x,c.y,c.z))
            {
                int first=fp.count,detail=fp.DetailCount;
                reacted = BodyManager.ReactToShot(w, i, source, p.seed, fp, p.vel);
                fp.IlluminateDebris(first,detail,p.look.Impact);
            }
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
            fp.Explode(c.x,c.y,c.z,r.radius, r.Energy(cause), .6f, p.vel,fx,p.look.Impact);
        if(blast) Release(p,true);
        if(payload && r.payload is GunCard.Deposit or GunCard.Reflector) Fill(p,r.volume);
    }

    bool Advance(int k, float dt)
    {
        P p = a[k];
        GunRound r = p.round;
        if(r.delay>0)
        {
            p.round.delay=Mathf.Max(0,r.delay-dt);
            if(p.round.delay==0 && !p.launched)
            {
                Spawn(p.pos,p.vel,p.target,p.round,p.barrel,p.source);
                return true;
            }
            a[k]=p;
            return false;
        }
        if(p.waiting)
        {
            if(r.trigger==GunCard.Remote) return false;
            p.age+=dt;
            if(p.age>=(r.trigger==GunCard.Expiry?1:r.TimerSeconds)-1e-6f) { Finish(p,r.trigger);return true; }
            a[k]=p;
            return false;
        }
        if(r.seek!=0 && p.age>=p.nextSeek) Seek(ref p);
        Vector3 to = p.target - p.pos;
        if(r.returning && p.age>=.22f*r.Duration)
        {
            to=ownerPosition-p.pos;
            if(to.sqrMagnitude<=2) return true;
            p.vel=to.normalized*r.speed;
        }
        else if(p.tracking) p.vel=to.normalized*r.speed;
        else if (r.guided && Vector3.Dot(to,p.vel) > 0)
            p.vel = Vector3.RotateTowards(p.vel,to.normalized * r.speed,dt * 4,0);
        // Заканчиваем шаг точно на таймере. Ускорение действует вдоль всей
        // дуги, иначе при низком FPS пуля систематически проходит ниже прицела.
        bool timer = r.trigger == GunCard.Timer && p.age + dt >= r.TimerSeconds - .000001f;
        if (timer) dt = Mathf.Max(0,r.TimerSeconds-p.age);
        int n = Mathf.Max(1, Mathf.CeilToInt((p.vel.magnitude + r.gravity*dt + 24) * dt * 2));
        for (int s = 0; s < n; s++)
        {
            float h = dt / n;
            p.age += h;
            float wave = r.sine ? Mathf.Sin(p.age * 24) : 0;
            Vector3 step = p.vel * h + p.side * (wave - p.wave);
            if(r.spiral)
            {
                float vertical=Mathf.Cos(p.age*20)-1;
                step+=Vector3.up*(vertical-p.spiral)+p.side*(Mathf.Sin(p.age*20)-Mathf.Sin((p.age-h)*20));
                p.spiral=vertical;
            }
            step.y -= .5f * r.gravity * h * h;
            p.vel.y -= r.gravity * h;
            p.wave = wave;
            p.distance += step.magnitude;
            BodyManager.ShootCloth(w, p.pos, step, p.vel.magnitude);
            var before=p.pos;
            p.pos += step;
            if(r.returning && p.age>=.22f*r.Duration && (p.pos-ownerPosition).sqrMagnitude<2) return true;
            var c = Vector3Int.FloorToInt(p.pos);
            if (!w.ContainsXZ(c.x,c.z) || c.y < 0) return true;
            if (p.distance>=p.nextLight)
            {
                fx.Trail(before,p.look.core,r.size);
                p.nextLight=p.distance+Mathf.Max(.72f,p.vel.magnitude*.012f);
            }
            if (c.y < w.sy && Blocked(c,p))
            {
                p.lastFree=before;
                if(ContactStage(p,before)) return true;
                if(Deflect(ref p,c,before)) {a[k]=p;return false;}
                Finish(p,GunCard.Contact);
                return true;
            }
            if(HitActor(p,before) || ReactInFlight(ref p)) return true;
            while (p.trail != 0 && p.distance >= p.nextTrail)
            {
                Vector3 pos = p.pos - p.vel.normalized * 2;
                int sample=++p.samples;
                if(r.trails==null) Trace(pos,p.trail,1,sample);
                else foreach(var t in r.trails)
                    TrailAt(p,t,sample,pos);
                p.nextTrail += 3/r.Rate;
            }
            if(p.source!=0 && p.distance>=r.range) return true;
        }
        if(p.source!=0 && !p.passed) w.sound?.Pass(p.pos*w.sound.Scale,ref p.passed);
        if (timer && p.age >= r.TimerSeconds - .000001f) Finish(p,GunCard.Timer);
        else if (r.trigger==GunCard.Expiry && p.age>=1) Finish(p,GunCard.Expiry);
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
        props.SetVectorArray("_ShotCore",cores);
        props.SetVectorArray("_ShotEdge",edges);
        props.SetVectorArray("_ShotCoat",coats);
        Graphics.DrawMeshInstanced(mesh, 0, mat, buf, n, props, ShadowCastingMode.Off, false);
        System.Array.Clear(cores,0,n);
        System.Array.Clear(edges,0,n);
        System.Array.Clear(coats,0,n);
    }

    public void DrawAttachments(WeaponMount mount, Shotgun gun)
    {
        int n = 0;
        var axis = mount.Left.rotation;
        var tip = (mount.Left.position + mount.Right.position) * .5f;
        float unit = mount.Scale;
        if ((gun.precision || gun.damper) && mount.Handle)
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
        if(gun.rack!=null)
        {
            for(int side=0;side<2;side++)
            for(int slot=0;slot<ArtifactRack.Slots;slot++)
            for(int node=0;node<2;node++)
            {
                int id=gun.rack.At((GunNode)node,side,slot);
                if(id<0) continue;
                var tint=node==0 ? new Color(.93f,.57f,.17f) : new Color(.24f,.83f,.77f);
                if(gun.rack.Reversed(id)) tint=Color.Lerp(tint,Color.white,.45f);
                var local=new Vector3((side-.5f)*.65f,.34f,(node==0 ? -4.7f : -2.35f)+slot*.56f);
                Box(tip+axis*local*unit,new Vector3(.44f,.24f,.38f),tint);
            }
        }
        if (gun.fastReload) Box(tip + axis * new Vector3(0,-.55f,-4f)*unit, new Vector3(.65f,.4f,.9f), Color.yellow);
        if (gun.relic != GunRelic.None)
            Box(tip + axis * new Vector3(.5f,.5f,-4f)*unit, new Vector3(.4f,.6f,.8f),
                gun.relic == GunRelic.Fork ? Color.cyan : gun.relic == GunRelic.Mark ? Color.red : Color.green);
        if (gun.Shield) Box(tip - axis * Vector3.forward * (.4f * unit),new Vector3(1.5f,1,.25f),Color.cyan);
        for(int side=0;side<gun.Muzzles;side++)
        {
            var origin=mount.Muzzle(side);
            int slot=gun.Next;
            if(!gun.volley) while(slot<gun.programs.Length && slot%gun.Muzzles!=side)slot++;
            bool loaded=slot<gun.programs.Length && (gun.Remaining<=0 || gun.ReloadProgress>=Shotgun.InsertAt);
            if(loaded)
            {
                var look=ShotAppearance.Resolve(gun.Preview(slot).round,library,reg);
                cores[n]=Radiance(look.core,1.9f);
                Box(origin+axis*new Vector3(0,.27f,-3.9f)*unit,new Vector3(.32f,.16f,.74f),look.core);
            }
            foreach(var flash in flashes) if(flash.muzzle==side)
            {
                float t=flash.age/FlashDuration;
                cores[n]=Radiance(flash.look.core,4*(1-t));
                Box(origin+axis*new Vector3(0,.3f,-4f*(1-t))*unit,new Vector3(.44f,.14f,.8f),flash.look.core);
            }
        }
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
            if(!a[k].launched) continue;
            Vector3 v = a[k].vel;
            Quaternion rot = v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : Quaternion.identity;
            float sz = a[k].round.size * vs;
            var look = a[k].look;
            Color tint = look.surface;
            tint.a = 0;
            cores[n]=Radiance(look.core,look.intensity);
            edges[n]=Radiance(look.edge,3.8f);
            if(look.Coated) coats[n]=look.coat;
            colors[n] = tint;
            buf[n++] = Matrix4x4.TRS(a[k].pos * vs, rot, Vector3.one*sz);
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
