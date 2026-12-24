using System;
using System.Collections.Generic;
using UnityEngine;
using CellRules;


public enum FragmentStyle { Auto, Cube, Chip, Splinter, Drop, Grain, Spark }

public enum MatKind { Empty, Gas, Effect, Liquid, Powder, Solid, Plant, Cloth }
public enum SurfacePattern { Plain, Rock, Earth, Sand, Bark, Ice, Ripples, Ember }
public enum PlantAnchor { None, Ground, Wood }

[Serializable]
public class MatDef
{
    [Tooltip("Optional repeating albedo, tinted by material color. Overrides procedural pattern.")]
    public Texture2D surfaceTexture;
    public Texture2D normalMap;
    public SurfacePattern pattern;
    [Range(0, 1)] public float detail = .55f;
    [Range(.25f, 4)] public float patternScale = 1;
    [Range(0, 1)] public float roughness = .9f;
    [Range(0, 1)] public float metallic;
    public PlantAnchor anchor;
    public bool passThrough = true;
    [Range(0,1)] public float parting;
    public MatDef Copy() => (MatDef)MemberwiseClone();
    public int id = -1;
    public string name = "New";
    public MatKind kind = MatKind.Powder;
    public Color color = Color.white;
    [Range(0, 1)] public float colorVariation = 0.3f;
    public float density = 1f;
    [Tooltip("Отклик подвижного материала на течение. 0 отключает снос, 1 — обычный отклик.")]
    [Range(0, 3)] public float currentResponse = 1f;
    [Range(.05f, 1)] public float clothStiffness = .8f;
    [Range(.05f, 3)] public float clothStretch = .75f;
    [Range(0, 4)] public float clothSail = 1f;
    [Range(0, 1)] public float absorbency = .5f;
    [Range(0, 1)] public float flammability = .8f;
    // Объём порции кисти в единицах клетки. В старых JSON нет поля (0 = полная).
    [Range(.25f, 1)] public float brushVolume = 1f;
    public float BrushVolume => brushVolume > 0 ? Mathf.Clamp(Mathf.RoundToInt(brushVolume * 4f), 1, 4) * .25f : 1f;
    [Range(0, 1)] public float viscosity = 0f;
    [Range(0, 1)] public float buoyancy = 0.6f;
    [Range(1, 8)] public int flowRange = 3;
    public float lifetime = 0f;
    public string decayInto = "";
    [Range(0.2f, 1f)] public float size = 1f;
    [Range(0, 3)] public float glow = 0f;
    [Range(0, 1)] public float transmission;
    [Range(0, .2f)] public float bevel;
    public FragmentStyle fragmentStyle;
    [Range(.2f, 1.5f)] public float fragmentSize = .8f;
    [Range(0, 1080)] public float fragmentSpin = 360f;
    [Range(0, 1)] public float fragmentStretch = .35f;
    [Range(0, 5)] public int fragmentExtras = 2;


    // Только для жидкостей; 0 = использовать общее значение из настроек мира
    [Range(0, 0.15f)] public float minMass = 0f;
    [Range(0, 1)] public float flowDamping = 0f;


    [Tooltip("Чувствительность твёрдой поверхности к размыванию. 0 отключает размывание.")]
    [Range(0, 3)] public float erodibility;
    // 0 — прочность по умолчанию для материала.
    public float strength = 0f;
    // Неразрушаем: взрывы и выстрелы не повреждают клетку
    public bool indestructible = false;
    public StateKind stateKind;
    public StateMerge stateMerge;
}


[CreateAssetMenu(menuName = "CA/Material Library", fileName = "MaterialLibrary")]
public class MaterialLibrary : ScriptableObject
{
    public List<MatDef> materials = new List<MatDef>();
    public List<Rule> rules = new List<Rule>();

    [Serializable]
    class Data
    {
        public int version;
        public List<MatDef> materials;
        public List<Rule> rules;
    }

    public string ExportJson() => JsonUtility.ToJson(new Data { version = 1, materials = materials, rules = rules }, true);

    public void ImportJson(string json)
    {
        var data = JsonUtility.FromJson<Data>(json);
        if (data == null || data.version != 1 || data.materials == null || data.rules == null ||
            data.materials.Count == 0 || data.materials.Count > 255)
            throw new FormatException("Неверный формат библиотеки");
        // До появления растений стандартная библиотека заканчивалась на Ash (16).
        if (data.materials.Count == 17 && materials.Count >= 20 &&
            materials[17].name == "Grass" && materials[18].name == "Leaves" && materials[19].name == "LeafWater")
        {
            for (int i = 17; i < 20; i++) data.materials.Add(materials[i].Copy());
        }
        if (data.materials.Count == 20 && materials.Count >= 21 && materials[20].name == "Хлопок" &&
            data.materials[19]?.name == "LeafWater")
        {
            data.materials.Add(materials[20].Copy());
            foreach (var rule in rules)
                if (rule?.materialX == "Хлопок") data.rules.Add(rule);
        }
        if (data.materials.Count == 21 && materials.Count >= 22 && materials[21].name == "Asphalt" &&
            data.materials[20]?.name == "Хлопок")
            data.materials.Add(materials[21].Copy());
        if (data.materials.Count < materials.Count)
            throw new FormatException("В сохранении нет всех ID текущего мира");
        var names = new HashSet<string>();
        for (int i = 0; i < data.materials.Count; i++)
        {
            var m = data.materials[i];
            if (m == null || m.id != i || string.IsNullOrWhiteSpace(m.name) || !names.Add(m.name) ||
                (i == 0 && (m.name != "Air" || m.kind != MatKind.Empty)))
                throw new FormatException("Ошибка материала #" + i);
            if ((uint)m.kind > (uint)MatKind.Cloth || (uint)m.pattern > (uint)SurfacePattern.Ember ||
                (uint)m.anchor > (uint)PlantAnchor.Wood || !(m.parting >= 0 && m.parting <= 1))
                throw new FormatException("Ошибка визуала #" + i);
        }
        // Не публикуем частично прочитанные данные. Ошибки ссылок в черновиках
        // карточек допустимы: их покажет конструктор, а реестр пропустит.
        foreach (var card in data.rules)
        {
            if (card?.sets == null || card.condX?.spaces == null || card.condY?.spaces == null ||
                card.condX.spaces.Contains(null) || card.condY.spaces.Contains(null))
                throw new FormatException("Повреждена карточка");
            foreach (var set in card.sets)
                if (set?.results == null || set.results.Contains(null))
                    throw new FormatException("Повреждён набор");
        }
        materials = data.materials;
        rules = data.rules;
    }

    public void CascadeRules(string oldName, string newName)
    {
        if (string.IsNullOrEmpty(oldName) || oldName == newName) return;
        foreach (var r in rules)
        {
            if (r.materialX == oldName) r.materialX = newName;
            if (r.materialY == oldName) r.materialY = newName;
            foreach (var set in r.sets)
                foreach (var row in set.results)
                    if (row.material == oldName) row.material = newName;
        }
    }


    void M(string n, MatKind k, Color c, float dens, float visc = 0f, float life = 0f,
           string decay = "", float buoy = 0.6f, float size = 1f, float glow = 0f,
           float vari = 0.3f, int flow = 3)
    {
        materials.Add(new MatDef
        {
            id = materials.Count,
            name = n, kind = k, color = c, density = dens, viscosity = visc,
            lifetime = life, decayInto = decay, buoyancy = buoy, size = size,
            transmission = n switch {
                "Water" or "LeafWater" => .74f, "Ice" or "FrozenWater" => .48f,
                "Smoke" => .45f, "Steam" => .72f, _ => 0f },
            bevel = k == MatKind.Solid ? .045f : 0f,
            glow = glow, colorVariation = vari, flowRange = flow
        });
    }


    void Card(string x, string y, float weight, params RuleResult[] rows)
    {
        rules.Add(new Rule
        {
            materialX = x, materialY = y, trigger = y == null ? RuleTrigger.Tick : RuleTrigger.Contact,
            sets = { new ResultSet { weight = weight, results = new List<RuleResult>(rows) } }
        });
    }

    static RuleResult Change(string material, ResultTarget target = ResultTarget.X, MassMode mass = MassMode.Keep)
        => new RuleResult { material = material, target = target, mass = mass, amount = mass == MassMode.Move ? 0 : 1 };

    static RuleResult Ignite() => new RuleResult
    {
        material = "BurningWood", stateMode = StateSetMode.Random, stateMin = 60, stateMax = 150
    };

    [ContextMenu("Fill Defaults")]
    public void FillDefaults()
    {
        materials.Clear();
        rules.Clear();


        M("Air",     MatKind.Empty,  Color.black, 0f);
        M("Stone",   MatKind.Solid,  new Color(0.45f, 0.45f, 0.48f), 10f, vari: 0.5f);
        M("Dirt",    MatKind.Solid,  new Color(0.42f, 0.27f, 0.14f), 5f, vari: 0.5f);
        materials[materials.Count-1].erodibility = 1;
        M("Sand",    MatKind.Powder, new Color(0.89f, 0.78f, 0.45f), 3f, vari: 0.5f);
        M("WetSand", MatKind.Powder, new Color(0.62f, 0.52f, 0.28f), 3.5f, visc: 0.6f, vari: 0.4f);
        M("Mud",     MatKind.Powder, new Color(0.28f, 0.19f, 0.1f), 3.2f, visc: 0.85f, vari: 0.3f);
        M("Water",   MatKind.Liquid, new Color(0.2f, 0.45f, 0.95f), 2f, vari: 0.15f, flow: 4);
        M("Oil",     MatKind.Liquid, new Color(0.12f, 0.1f, 0.08f), 1.5f, visc: 0.3f, vari: 0.1f, flow: 3);
        M("Wood",    MatKind.Solid,  new Color(0.5f, 0.32f, 0.15f), 1f, vari: 0.4f);
        M("Ice",     MatKind.Solid,  new Color(0.7f, 0.9f, 1f), 1.8f, vari: 0.2f);
        M("Fire",    MatKind.Effect, new Color(1f, 0.45f, 0.08f), 0.02f, life: 1.2f, decay: "Smoke",
          buoy: 0.5f, size: 0.8f, glow: 1.5f, vari: 0.8f);
        M("Smoke",   MatKind.Gas,    new Color(0.3f, 0.3f, 0.33f), 0.08f, life: 5f, decay: "",
          buoy: 0.6f, size: 0.6f, vari: 0.4f);
        M("Steam",   MatKind.Gas,    new Color(0.85f, 0.9f, 0.95f), 0.05f, life: 10f, decay: "Water",
          buoy: 0.7f, size: 0.6f, vari: 0.2f);


        M("FrozenWater", MatKind.Solid, new Color(0.85f, 0.9f, 0.95f), 1.8f, life: 10f, decay: "Water");
        M("Bedrock", MatKind.Solid, new Color(0.12f, 0.12f, 0.14f), 12f);
        materials[materials.Count - 1].indestructible = true;
        M("BurningWood", MatKind.Solid, new Color(0.82f, 0.23f, 0.05f), 1f, glow: 0.8f);
        materials[materials.Count - 1].stateKind = StateKind.Timer;
        M("Ash", MatKind.Powder, new Color(0.27f, 0.25f, 0.24f), 0.7f);

        M("Grass", MatKind.Plant, new Color(.39f, .67f, .18f), .18f);
        materials[17].parting = .75f;
        materials[17].anchor = PlantAnchor.Ground;
        M("Leaves", MatKind.Plant, new Color(.26f, .56f, .16f), .14f);
        materials[18].anchor = PlantAnchor.Wood;
        M("LeafWater", MatKind.Liquid, materials[6].color, 2f, vari: .15f, flow: 4);

        void Surface(int id, SurfacePattern pattern, float roughness, float detail)
        {
            materials[id].pattern = pattern;
            materials[id].roughness = roughness;
            materials[id].detail = detail;
        }
        Surface(1, SurfacePattern.Rock, .84f, .52f);
        Surface(2, SurfacePattern.Earth, .96f, .48f);
        Surface(3, SurfacePattern.Sand, .86f, .48f);
        Surface(4, SurfacePattern.Sand, .52f, .46f);
        Surface(5, SurfacePattern.Earth, .44f, .55f);
        Surface(6, SurfacePattern.Ripples, .24f, .48f);
        Surface(7, SurfacePattern.Ripples, .14f, .32f);
        Surface(8, SurfacePattern.Bark, .86f, .68f);
        Surface(9, SurfacePattern.Ice, .2f, .72f);
        Surface(13, SurfacePattern.Ice, .31f, .5f);
        Surface(14, SurfacePattern.Rock, .9f, .74f);
        Surface(15, SurfacePattern.Ember, .86f, .86f);
        Surface(16, SurfacePattern.Sand, .98f, .65f);
        Surface(19, SurfacePattern.Ripples, .24f, .48f);

        Card("Sand", "Water", 25, Change("WetSand", ResultTarget.X, MassMode.Move));
        Card("Dirt", "Water", 4, Change("Mud", ResultTarget.X, MassMode.Move));
        Card("Wood", "Fire", 8, Ignite());
        Card("Oil", "Fire", 30, Change("Fire", ResultTarget.X, MassMode.Destroy));
        Card("Fire", "Water", 60, Change("Air", ResultTarget.X, MassMode.Destroy), Change("Steam", ResultTarget.Y));
        Card("WetSand", "Fire", 20, Change("Steam", ResultTarget.Y, MassMode.Move), Change("Sand"));
        Card("Mud", "Fire", 20, Change("Steam", ResultTarget.Y, MassMode.Move), Change("Dirt"));
        Card("Ice", "Fire", 30, Change("Water"), Change("Air", ResultTarget.Y, MassMode.Destroy));
        Card("Water", "Ice", 15, Change("FrozenWater"));
        Card("Steam", "Ice", 30, Change("Water"));
        Card("Wood", "BurningWood", 3, Ignite());
        Card("BurningWood", "Water", 100, Change("Wood"), Change("Steam", ResultTarget.Y));
        Card("BurningWood", null, 100,
            new RuleResult { action = ResultAction.AddState, stateMin = -1 },
            new RuleResult { action = ResultAction.Call, function = "Spawn", material = "Fire", chance = 0.08f },
            new RuleResult { action = ResultAction.Call, function = "TransformAtZero", material = "Ash" });
        Card("Grass", "Fire", 65, Change("Fire"));
        Card("Leaves", "Fire", 50, Change("Fire"));
        M("Хлопок", MatKind.Cloth, new Color(.78f, .32f, .21f), .5f);
        materials[20].strength = 8f;
        materials[20].size = .25f;
        M("Asphalt", MatKind.Solid, new Color(.22f,.23f,.25f), 9f, vari: .14f);
        materials[21].pattern = SurfacePattern.Rock;
        materials[21].detail = .36f;
        materials[21].patternScale = .5f;
        Card("Хлопок", "Fire", 100, Change("Fire"));
        Card("Хлопок", "Water", 100, Change("Хлопок", ResultTarget.X, MassMode.Move));
        Card("Leaves", "Water", 100, Change("Air", ResultTarget.X, MassMode.Destroy), Change("LeafWater", ResultTarget.Y));
    }
}
