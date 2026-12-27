using UnityEngine;
using UnityEngine.Rendering;

public partial class FreeParticles
{
    // Симуляция создаёт только метку. Библиотека и графика используются на главном потоке.
    struct FragmentVisual
    {
        public uint seed;
        public bool scattered, touchedActor, shard, fromMuzzle;
        public float? shotDamage, elasticity;
        public float coating,shotPower;
        public Color32 light;
        public bool payload;
    }
    struct Detail
    {
        public Vector3 position, velocity, size;
        public Color tint;
        public float age, lifetime, gravity, spin;
        public byte material;
        public Color32 light;
        public bool payload;
    }

    FragmentVisual[] visuals;
    readonly Detail[] details = new Detail[4096];
    int detailCount;
    uint serial;
    public int detailBudget = 2048;
    public bool animateFragments = true;
    public int DetailCount => detailCount;
    float Afterglow(int k) => Mathf.Clamp01(1-page[k]/(.34f+.28f*(visuals[k].seed&255)/255f));
    internal Color32 FragmentLight(int k) => Afterglow(k)>0 ? visuals[k].light : default;

    // Ограничиваем число кандидатов независимо от размера физического пула.
    internal void FragmentHalos(Projectiles shots,float unit)
    {
        int remaining=48;
        for(int i=count-1;i>=Mathf.Max(0,count-384) && remaining>0;i--)
        {
            if(visuals[i].light.a==0)continue;
            float fade=Afterglow(i);
            if(fade<=.05f || !w.ContainsXZ((int)px[i],(int)pz[i]))continue;
            shots.Halo(new Vector3(px[i],py[i],pz[i]),unit,visuals[i].light,
                visuals[i].payload?4.6f:3.4f,fade*fade*(visuals[i].payload?.78f:.54f));
            remaining--;
        }
    }
    internal void IlluminateLast(Color color,bool payload=true)
    {
        visuals[count-1].light=color;
        visuals[count-1].payload=payload;
    }

    // Маркируем только частицы, созданные синхронно конкретным воздействием.
    internal void IlluminateDebris(int firstParticle,int firstDetail,Color color)
    {
        for(int i=firstParticle;i<count;i++)visuals[i].light=color;
        for(int i=firstDetail;i<detailCount;i++)details[i].light=color;
    }

    int NewSlot()
    {
        int k = count++;
        visuals[k] = new FragmentVisual { seed = unchecked(++serial * 2654435761u) };
        return k;
    }

    // Не затрагиваем последовательность случайных чисел физики.
    static float Sample(ref uint seed)
    {
        seed = unchecked(seed * 1664525u + 1013904223u);
        return (seed >> 8) * (1f / 16777216f);
    }

    MatDef Definition(int k)
    {
        int id = pmat[k];
        return library != null && id < library.materials.Count ? library.materials[id] : null;
    }

    static FragmentStyle Style(MatDef d)
    {
        if (d == null) return FragmentStyle.Cube;
        if (d.fragmentStyle != FragmentStyle.Auto) return d.fragmentStyle;
        if (d.kind == MatKind.Liquid) return FragmentStyle.Drop;
        if (d.kind == MatKind.Powder) return FragmentStyle.Grain;
        if (d.kind == MatKind.Effect || d.name == "Metal" || d.name == "Iron" || d.name == "Steel")
            return FragmentStyle.Spark;
        if (d.name == "Wood" || d.name == "BurningWood") return FragmentStyle.Splinter;
        return FragmentStyle.Chip;
    }

    int Budget => Mathf.Clamp(detailBudget, 0, details.Length);

    void Flash(Vector3 position, float radius)
    {
        if (!animateFragments || detailCount >= Budget) return;
        details[detailCount++] = new Detail {
            position = position, size = Vector3.one * Mathf.Clamp(radius * .55f, .4f, 3f),
            tint = new Color(1, .72f, .3f, 5), lifetime = .09f
        };
    }

    uint impactSeed;

    internal void BodyImpact(Vector3 center, byte material, Vector3 velocity)
    {
        if (!animateFragments || detailCount >= Budget) return;
        var normal = -velocity.normalized;
        // Выносим вспышку за грань даже при попадании в целый воксель.
        var face = center + normal * .95f;
        Flash(face, 1.65f);
        BodyDebris(face, material, normal, 16, true);
    }

    internal void BodyDebris(Vector3 center, byte material, Vector3 outward, float energy, bool contact = false)
    {
        if (!animateFragments || detailCount >= Budget || library == null ||
            material == 0 || material >= library.materials.Count) return;
        var d = library.materials[material];
        if (d.anchor == PlantAnchor.Wood) return;
        var style = Style(d);
        uint seed = unchecked(++impactSeed * 2654435761u);
        int extras = Mathf.Clamp(d.fragmentExtras, 0, 5);
        int number = contact ? 2 * extras : 1 + extras;
        for (int j = 0; j < number && detailCount < Budget; j++)
        {
            bool large = !contact && j == 0;
            bool spark = style == FragmentStyle.Spark || (contact && style == FragmentStyle.Chip && j % 2 == 0);
            var noise = new Vector3(Sample(ref seed) * 2 - 1, Sample(ref seed) * 1.7f - .5f, Sample(ref seed) * 2 - 1);
            Vector3 direction = (outward.normalized + noise * .95f).normalized;
            float speed = Mathf.Clamp(8 + energy * .4f, 9, 32) * (.65f + Sample(ref seed) * .75f);
            float width = d.fragmentSize * (large ? .57f : .21f + Sample(ref seed) * .18f);
            var size = style == FragmentStyle.Splinter ? new Vector3(.56f, .65f, 2.2f) : new Vector3(1, .74f, 1.2f);
            var color = d.color * (1 + (Sample(ref seed) - .5f) * d.colorVariation);
            // Светлая сердцевина щепок и пыль видны на фоне целой поверхности.
            if (style == FragmentStyle.Splinter)
                color = Color.Lerp(color, new Color(1f, .8f, .48f), large ? .34f : .55f);
            else if (!large) color = Color.Lerp(color, Color.white, .26f);
            color.a = d.glow;
            if (spark)
            {
                color = new Color(1, .65f, .2f, 4);
                size = new Vector3(.65f, .65f, 5);
            }
            details[detailCount++] = new Detail {
                material = material, position = center + direction * .3f, velocity = direction * speed,
                size = size * width, gravity = spark ? 18 : 42,
                lifetime = (large ? .42f : .17f) + .17f * Sample(ref seed), tint = color,
                spin = spark ? 0 : d.fragmentSpin * (.8f + Sample(ref seed))
            };
        }
    }

    void OnFirstFlight(int k)
    {
        if (visuals[k].scattered) return;
        visuals[k].scattered = true;
        Scatter(k, false);
    }

    void Scatter(int k, bool landing)
    {
        if (!animateFragments || detailCount >= Budget) return;
        var d = Definition(k);
        if (d == null || d.anchor == PlantAnchor.Wood || d.fragmentExtras <= 0) return;
        var style = Style(d);
        bool liquid = style == FragmentStyle.Drop;
        uint seed = visuals[k].seed ^ (landing ? 0x91831u : 0x2712u);
        Vector3 velocity = new Vector3(vx[k], vy[k], vz[k]);
        int number = landing ? 1 : Mathf.Min(5, d.fragmentExtras);
        for (int j = 0; j < number && detailCount < Budget; j++)
        {
            bool spark = style == FragmentStyle.Spark ||
                (!liquid && !landing && velocity.sqrMagnitude > 900 && j == 0 && style == FragmentStyle.Chip);
            var scatter = new Vector3(Sample(ref seed) * 2 - 1, .2f + Sample(ref seed), Sample(ref seed) * 2 - 1);
            float width = (.11f + .15f * Sample(ref seed)) * d.fragmentSize;
            Color color = spark ? new Color(1, .68f, .25f, 3) : Color.Lerp(d.color, Color.white, liquid ? .12f : .22f);
            if (!spark) color.a = d.glow;
            details[detailCount++] = new Detail {
                material = pmat[k], position = new Vector3(px[k], py[k], pz[k]) +
                    scatter.normalized * (landing ? .1f : .58f * d.fragmentSize),
                velocity = (landing ? Vector3.zero : velocity * .38f) + scatter * (spark ? 10 : 4),
                gravity = liquid ? 36 : spark ? 24 : 9,
                size = new Vector3(width, width, width * (spark ? 5 : liquid ? 1.8f : 1)),
                lifetime = .16f + .28f * Sample(ref seed), tint = color,
                light = FragmentLight(k), payload = visuals[k].payload
            };
        }
    }

    void StepDetails(float dt)
    {
        detailCount = animateFragments ? Mathf.Min(detailCount, Budget) : 0;
        for (int i = detailCount - 1; i >= 0; i--)
        {
            ref Detail d = ref details[i];
            d.age += dt;
            if (d.age >= d.lifetime)
            {
                d = details[--detailCount];
                continue;
            }
            d.velocity.y -= dt * d.gravity;
            d.velocity = Drift(d.position, d.velocity, d.material, dt);
            d.position += dt * d.velocity;
        }
    }

    readonly Vector4[] fragmentEdges=new Vector4[1023],fragmentCores=new Vector4[1023];

    void LightFragment(int slot, Color32 light,bool payload,float fade)
    {
        if(light.a==0 || fade<=0)
        {
            fragmentEdges[slot]=fragmentCores[slot]=default;
            return;
        }
        Color c=light;
        fragmentEdges[slot]=new Vector4(c.r,c.g,c.b,fade*(payload?3.5f:2.8f));
        fragmentCores[slot]=new Vector4(c.r,c.g,c.b,fade*(payload?1.55f:.18f));
    }

    void Flush(int n)
    {
        properties.SetVectorArray("_Tint", colors);
        properties.SetVectorArray("_ShotEdge",fragmentEdges);
        properties.SetVectorArray("_ShotCore",fragmentCores);
        Graphics.DrawMeshInstanced(mesh, 0, particleMaterial, buf, n, properties, ShadowCastingMode.Off, true);
    }

    public void Render(float vs)
    {
        detailCount = animateFragments ? Mathf.Min(detailCount, Budget) : 0;
        if (count == 0 && detailCount == 0) return;
        if (particleMaterial == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.Destroy(tmp);
            particleMaterial = new Material(Shader.Find("Hidden/ShotVoxel")) { enableInstancing = true };
            properties = new MaterialPropertyBlock();
        }
        int n = 0;
        for (int k = 0; k < count; k++)
        {
            if (w.Windowed && !w.ContainsXZ((int)px[k],(int)pz[k])) continue;
            var d = Definition(k);
            var color = d?.color ?? Color.white;
            var scale = Vector3.one * .8f;
            var rotation = Quaternion.identity;
            float glow = d?.glow ?? 0;
            OnFirstFlight(k);
            if (animateFragments && d != null)
            {
                uint seed = visuals[k].seed;
                var style = Style(d);
                var v = new Vector3(vx[k], vy[k], vz[k]);
                float speed = v.magnitude;
                color *= 1 + (Sample(ref seed) - .5f) * d.colorVariation;
                scale = Vector3.one * d.fragmentSize;
                switch (style)
                {
                    case FragmentStyle.Chip: scale = new Vector3(.56f + .38f * Sample(ref seed), .62f, 1.05f) * d.fragmentSize; break;
                    case FragmentStyle.Splinter: scale = new Vector3(.32f,.42f,1.35f) * d.fragmentSize; break;
                    case FragmentStyle.Drop: scale *= .68f; break;
                    case FragmentStyle.Grain: scale *= .52f; break;
                    case FragmentStyle.Spark: scale = new Vector3(.18f,.18f,1) * d.fragmentSize; glow = Mathf.Max(2, glow); break;
                }
                float stretch = 1 + d.fragmentStretch * Mathf.Min(2, speed / 60f);
                float spin = page[k] * d.fragmentSpin * (.7f + Sample(ref seed) * .6f);
                if (style == FragmentStyle.Drop || style == FragmentStyle.Spark)
                {
                    if (speed > .01f) rotation = Quaternion.LookRotation(v, Mathf.Abs(v.y) > speed * .99f ? Vector3.right : Vector3.up);
                    rotation *= Quaternion.AngleAxis(spin, Vector3.forward);
                }
                else if (d.fragmentSpin > 0)
                    rotation = Quaternion.Euler(spin, Sample(ref seed) * 360 + spin * .67f, spin * .4f);
                scale.z *= stretch;
                float width = 1f / Mathf.Sqrt(stretch);
                scale.x *= width;
                scale.y *= width;
            }
            float fade=Afterglow(k);
            LightFragment(n,visuals[k].light,visuals[k].payload,fade);
            color.a = visuals[k].light.a>0 && fade>0 ? (d?.glow??0) : glow;
            colors[n] = color;
            buf[n++] = Matrix4x4.TRS(new Vector3(px[k], py[k], pz[k]) * vs, rotation, scale * vs);
            if (n == buf.Length) { Flush(n); n = 0; }
        }
        for (int i = 0; i < detailCount; i++)
        {
            ref Detail d = ref details[i];
            float shrink = 1 - d.age / d.lifetime;
            var rotation = d.velocity.sqrMagnitude > .001f ? Quaternion.FromToRotation(Vector3.forward, d.velocity) : Quaternion.identity;
            if (d.spin != 0) rotation *= Quaternion.Euler(d.age * d.spin, 0, d.age * d.spin * .55f);
            LightFragment(n,d.light,d.payload,shrink);
            colors[n] = d.tint;
            if(d.light.a>0) colors[n].w=0;
            buf[n++] = Matrix4x4.TRS(d.position * vs, rotation, d.size * (vs * shrink));
            if (n == buf.Length) { Flush(n); n = 0; }
        }
        if (n > 0) Flush(n);
    }
}
