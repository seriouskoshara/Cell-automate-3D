using System.Collections.Generic;
using UnityEngine;

public class MaterialRegistry
{
    public int n;
    public MatKind[] kind;
    public float[] dens, visc, buoy, lifeCh, size, vari;
    public float[] minMassOf, dampOf;
    public int[] flow;
    public byte[] decay;
    public bool[] hasRule;
    public List<RuleDef>[] table;
    public readonly List<string> warnings = new List<string>();

    // Гарантирует наличие библиотеки, Air в позиции 0 и корректные постоянные ID
    public static MaterialLibrary Prepare(MaterialLibrary lib)
    {
        if (lib == null)
        {
            lib = ScriptableObject.CreateInstance<MaterialLibrary>();
            lib.FillDefaults();
        }
        else if (lib.materials.Count == 0)
        {
            lib.FillDefaults();
        }
        if (lib.materials[0].name != "Air")
            lib.materials.Insert(0, new MatDef { name = "Air", kind = MatKind.Empty });
        EnsureIds(lib);
        return lib;
    }

    // Если у какого-то материала ID не задан или повторяется, все ID берутся из позиции в списке
    static void EnsureIds(MaterialLibrary lib)
    {
        var mt = lib.materials;
        var seen = new HashSet<int>();
        bool bad = false;
        for (int i = 0; i < mt.Count; i++)
            if (mt[i].id < 0 || !seen.Add(mt[i].id)) { bad = true; break; }
        if (bad)
            for (int i = 0; i < mt.Count; i++) mt[i].id = i;
    }

    static int Look(Dictionary<string, int> ids, string s)
    {
        int v;
        return (s != null && ids.TryGetValue(s, out v)) ? v : -1;
    }

    public void Build(MaterialLibrary library, float stepsPerSecond)
    {
        warnings.Clear();
        var mt = library.materials;

        if (mt.Count > 255)
            warnings.Add("Материалов " + mt.Count + ": используются только первые 255.");
        n = Mathf.Min(mt.Count, 255);

        kind = new MatKind[n];
        dens = new float[n]; visc = new float[n]; buoy = new float[n];
        lifeCh = new float[n]; size = new float[n]; vari = new float[n];
        minMassOf = new float[n]; dampOf = new float[n];
        flow = new int[n]; decay = new byte[n];
        hasRule = new bool[n];
        table = new List<RuleDef>[n * n];

        var ids = new Dictionary<string, int>();
        for (int i = 0; i < n; i++)
        {
            if (mt[i].id != i)
                warnings.Add("Материал \"" + mt[i].name + "\" (#" + i + "): сохранённый ID " + mt[i].id
                    + " не совпадает с позицией. Для сохранений мира (v0.11) порядок списка менять нельзя.");

            string nm = mt[i].name;
            if (string.IsNullOrEmpty(nm))
            {
                warnings.Add("Материал #" + i + ": пустое имя, на него нельзя сослаться.");
                continue;
            }
            if (ids.ContainsKey(nm))
            {
                warnings.Add("Повтор имени \"" + nm + "\" (#" + i + "): ссылки ведут на #" + ids[nm] + ".");
                continue;
            }
            ids[nm] = i;
        }

        // [прочность] значения из MatDef перекрывают таблицу по умолчанию
        MaterialStrength.ClearCustom();

        for (int i = 0; i < n; i++)
        {
            var d = mt[i];
            kind[i] = d.kind;
            dens[i] = d.density;
            visc[i] = d.viscosity;
            buoy[i] = d.buoyancy;
            flow[i] = Mathf.Max(1, d.flowRange);
            size[i] = Mathf.Clamp(d.size, 0.2f, 1f);
            vari[i] = d.colorVariation;
            lifeCh[i] = d.lifetime > 0f ? 1f / (d.lifetime * stepsPerSecond) : 0f;
            minMassOf[i] = Mathf.Max(0f, d.minMass);
            dampOf[i] = Mathf.Clamp01(d.flowDamping);

            // [прочность]
            MaterialStrength.SetCustom(d.name, d.indestructible ? float.PositiveInfinity : d.strength);

            if (d.kind != MatKind.Liquid && (d.minMass > 0f || d.flowDamping > 0f))
                warnings.Add("\"" + d.name + "\": параметры жидкости заданы у нежидкого материала, они игнорируются.");

            int dv;
            if (!string.IsNullOrEmpty(d.decayInto))
            {
                if (ids.TryGetValue(d.decayInto, out dv)) decay[i] = (byte)dv;
                else
                {
                    decay[i] = 0;
                    warnings.Add("\"" + d.name + "\": распад в неизвестный \"" + d.decayInto + "\" (станет Air).");
                }
            }
            if (d.lifetime > 0f && string.IsNullOrEmpty(d.decayInto))
                warnings.Add("\"" + d.name + "\": задано время жизни, продукт распада пуст (станет Air).");
        }

        for (int ri = 0; ri < library.rules.Count; ri++)
        {
            var r = library.rules[ri];
            r.ia = Look(ids, r.a);
            r.ib = Look(ids, r.b);
            r.ra = string.IsNullOrEmpty(r.resultA) ? -1 : Look(ids, r.resultA);
            r.rb = string.IsNullOrEmpty(r.resultB) ? -1 : Look(ids, r.resultB);

            string tag = "Правило #" + ri + " (" + r.a + " + " + r.b + "): ";
            if (r.ia < 0 || r.ib < 0)
            {
                warnings.Add(tag + "неизвестный входной материал, правило пропущено.");
                continue;
            }
            if (!string.IsNullOrEmpty(r.resultA) && r.ra < 0)
                warnings.Add(tag + "неизвестный результат A \"" + r.resultA + "\", A не изменится.");
            if (!string.IsNullOrEmpty(r.resultB) && r.rb < 0)
                warnings.Add(tag + "неизвестный результат B \"" + r.resultB + "\", B не изменится.");

            int k = r.ia * n + r.ib;
            if (table[k] == null) table[k] = new List<RuleDef>();
            table[k].Add(r);
            hasRule[r.ia] = true;
        }
    }
}