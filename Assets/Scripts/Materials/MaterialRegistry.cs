using System.Collections.Generic;
using UnityEngine;

public class MaterialRegistry
{
    internal SurfaceCatalog surfaces;
    internal byte glass, transparentGlass, blood;
    internal readonly StainStyle[] stainStyles = new StainStyle[256];
    public int n;
    public float StepsPerSecond { get; private set; }
    public MatKind[] kind;
    public PlantAnchor[] anchors;
    public bool[] blockingPlant;
    public bool Walkable(int id) => kind[id] == MatKind.Solid || kind[id] == MatKind.Powder || blockingPlant[id];
    internal bool IsShrub(byte id, byte state) => state == TreeGenerator.ShrubState &&
        stateKind[id] == StateKind.None && (woody[id] || anchors[id] == PlantAnchor.Wood);
    internal bool BlocksActor(byte id, byte state) => Walkable(id) && !IsShrub(id,state);
    public bool[] woody;
    public float[] dens, visc, buoy, lifeCh, size, vari;
    public float[] minMassOf, dampOf, brushVolume;
    public int[] flow;
    public byte[] decay;
    public bool[] hasRule;
    public StateKind[] stateKind;
    public StateMerge[] stateMerge;
    public float[] strength, erodibility;
    float[] currentResponse;
    // Минимальные реестры без библиотеки используют стандартный отклик.
    internal float CurrentResponse(byte id) => currentResponse == null ? 1f : currentResponse[id];
    internal CellRules.CompiledRule[] contacts, tickRules;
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

    // Меняется и во время игры. Обновляем вероятности после завершения фонового тика.
    internal void SetStepRate(MaterialLibrary library, float stepsPerSecond)
    {
        StepsPerSecond = stepsPerSecond;
        for (int i = 0; i < n; i++)
        {
            float seconds = library.materials[i].lifetime;
            lifeCh[i] = seconds > 0f ? 1f / (seconds * stepsPerSecond) : 0f;
        }
    }

    public void Build(MaterialLibrary library, float stepsPerSecond)
    {
        warnings.Clear();
        var mt = library.materials;

        if (mt.Count > 255)
            warnings.Add("Материалов " + mt.Count + ": используются только первые 255.");
        n = Mathf.Min(mt.Count, 255);

        kind = new MatKind[n];
        blockingPlant = new bool[256];
        anchors = new PlantAnchor[n]; woody = new bool[n];
        currentResponse = new float[n];
        dens = new float[n]; visc = new float[n]; buoy = new float[n];
        lifeCh = new float[n]; size = new float[n]; vari = new float[n];
        SetStepRate(library, stepsPerSecond);
        minMassOf = new float[n]; dampOf = new float[n];
        brushVolume = new float[n];
        flow = new int[n]; decay = new byte[n];
        hasRule = new bool[n];
        stateKind = new StateKind[n];
        stateMerge = new StateMerge[n];
        strength = new float[n];
        erodibility = new float[n];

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
        glass=ids.TryGetValue("Glass",out int pane) && mt[pane].kind==MatKind.Solid ? (byte)pane : (byte)0;
        transparentGlass=glass!=0 && mt[glass].transmission>0 ? glass : (byte)0;
        blood=ids.TryGetValue("Blood",out int fluid) && mt[fluid].kind==MatKind.Liquid ? (byte)fluid : (byte)0;
        MaterialStrength.ClearCustom();

        for (int i = 0; i < n; i++)
        {
            var d = mt[i];
            kind[i] = d.kind;
            stainStyles[i] = new StainStyle(d);
            blockingPlant[i] = d.kind == MatKind.Plant && !d.passThrough;
            anchors[i] = d.kind == MatKind.Plant ? d.anchor : PlantAnchor.None;
            woody[i] = d.kind == MatKind.Solid && (d.name == "Wood" || d.name == "Branch" || d.name == "BurningWood");
            dens[i] = d.density;
            currentResponse[i] = Mathf.Clamp(d.currentResponse, 0, 3);
            brushVolume[i] = d.BrushVolume;
            visc[i] = d.viscosity;
            buoy[i] = d.buoyancy;
            flow[i] = Mathf.Max(1, d.flowRange);
            size[i] = Mathf.Clamp(d.size, 0.2f, 1f);
            vari[i] = d.colorVariation;
            minMassOf[i] = Mathf.Max(0f, d.minMass);
            dampOf[i] = Mathf.Clamp01(d.flowDamping);

            // [прочность]
            MaterialStrength.SetCustom(d.name, d.indestructible ? float.PositiveInfinity : d.strength);
            strength[i] = MaterialStrength.Get(d.name, d.kind);
            erodibility[i] = Mathf.Clamp(d.erodibility, 0, 3);
            stateKind[i] = d.stateKind;
            stateMerge[i] = d.stateMerge;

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

        CellRules.RuleBook.Build(library, this, ids);
        surfaces = new SurfaceCatalog(library,this);
    }
}
