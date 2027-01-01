using System;
using System.Collections.Generic;
using UnityEngine;
using CellRules;


public enum FragmentStyle
{
    [InspectorName("Авто")] Auto,
    [InspectorName("Куб")] Cube,
    [InspectorName("Осколок")] Chip,
    [InspectorName("Щепка")] Splinter,
    [InspectorName("Капля")] Drop,
    [InspectorName("Крупинка")] Grain,
    [InspectorName("Искра")] Spark
}

public enum MatKind
{
    [InspectorName("Пустота")] Empty,
    [InspectorName("Газ")] Gas,
    [InspectorName("Эффект")] Effect,
    [InspectorName("Жидкость")] Liquid,
    [InspectorName("Порошок")] Powder,
    [InspectorName("Твёрдое")] Solid,
    [InspectorName("Растение")] Plant,
    [InspectorName("Ткань")] Cloth
}
public enum SurfacePattern
{
    [InspectorName("Без рисунка")] Plain,
    [InspectorName("Камень")] Rock,
    [InspectorName("Земля")] Earth,
    [InspectorName("Песок")] Sand,
    [InspectorName("Кора")] Bark,
    [InspectorName("Лёд")] Ice,
    [InspectorName("Рябь")] Ripples,
    [InspectorName("Угли")] Ember
}
public enum PlantAnchor
{
    [InspectorName("Без опоры")] None,
    [InspectorName("Почва снизу")] Ground,
    [InspectorName("Связь с древесиной")] Wood
}

public enum StainMode
{
    [InspectorName("Авто")] Auto,
    [InspectorName("Выключены")] Off,
    [InspectorName("Мокрость")] Wet,
    [InspectorName("Цвет жидкости")] Liquid,
    [InspectorName("Свой цвет")] Custom
}

[Serializable]
public class MatDef
{
    [Tooltip("Повторяющаяся текстура с оттенком материала. Заменяет процедурный рисунок.")]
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
    public Exposure exposure;
    public Exposure Contact => exposure.custom ? exposure : Exposure.Default(name);
    public MatDef Copy() => (MatDef)MemberwiseClone();
    public int id = -1;
    public string name = "New";
    public MatKind kind = MatKind.Powder;
    public Color color = Color.white;
    [Range(0, 1)] public float colorVariation = 0.3f;
    public float density = 1f;
    public bool customImpact, customElasticity;
    public float impactStrength, elasticity;
    public float ImpactStrength=>customImpact ? Mathf.Max(.01f,impactStrength) :
        Mathf.Clamp(MaterialStrength.Get(name,kind),.25f,1000);
    public float Elasticity=>customElasticity ? Mathf.Clamp01(elasticity) : .3f;
    public bool customShotDamage;
    [Min(0)] public float shotDamage;
    internal const float StoneImpact=100;
    public float ShotDamage=>customShotDamage ? Mathf.Max(0,shotDamage) : name switch
    {
        "Stone"=>StoneImpact,
        "Steel"=>40, "Glass" or "Ice" or "FrozenWater"=>20, "Wood" or "BurningWood"=>15,
        _=>kind switch
        {
            MatKind.Solid=>30, MatKind.Powder=>8, MatKind.Liquid=>3,
            MatKind.Cloth or MatKind.Plant=>5, _=>0
        }
    };
    [Tooltip("Отклик подвижного материала на течение. 0 отключает снос, 1 — обычный отклик.")]
    [Range(0, 3)] public float currentResponse = 1f;
    [Range(.05f, 1)] public float clothStiffness = .8f;
    [Range(.05f, 3)] public float clothStretch = .75f;
    [Range(0, 4)] public float clothSail = 1f;
    [Range(0, 10), Tooltip("Сторона отверстия в кубиках ткани. 0 — сплошное полотно.")]
    public int clothHole;
    [Range(0, 1)] public float absorbency = .5f;
    [Range(0, 1)] public float flammability = .8f;
    // Объём порции кисти в единицах клетки. В старых JSON нет поля (0 = полная).
    [Range(.25f, 1)] public float brushVolume = 1f;
    public float BrushVolume => brushVolume > 0 ? Mathf.Clamp(Mathf.RoundToInt(brushVolume * 4f), 1, 4) * .25f : 1f;
    [Range(0, 1)] public float viscosity = 0f;
    [Tooltip("Следы на стенах и полу. В режиме «Авто» вода не оставляет следов.")]
    public StainMode stainMode;
    [Range(.05f, 1)] public float wetness = .65f;
    [ColorUsage(false)] public Color stainColor = Color.white;
    // В старых сценах и JSON этих полей нет. Авто сохраняет окраску остальных жидкостей.
    public StainMode Stains => stainMode != StainMode.Auto ? stainMode :
        name is "Water" or "LeafWater" ? StainMode.Off : StainMode.Liquid;
    public float Wetness => wetness > 0 ? Mathf.Clamp(wetness,.05f,1) : .65f;
    [Range(0, 1)] public float buoyancy = 0.6f;
    [Range(1, 8)] public int flowRange = 3;
    public float lifetime = 0f;
    public string decayInto = "";
    [Range(0.2f, 1f)] public float size = 1f;
    [Range(0, 3)] public float glow = 0f;
    [Range(0, 1)] public float transmission;
    [Range(0, .2f)] public float bevel;
    // Сохраняем старые поля в сериализованных библиотеках. Обломки всегда кубические.
    [HideInInspector] public FragmentStyle fragmentStyle;
    [HideInInspector] public float fragmentSize = .8f;
    [HideInInspector] public float fragmentStretch = .35f;
    [Range(0, 1080)] public float fragmentSpin = 360f;
    [Range(0, 5)] public int fragmentExtras = 2;


    // Только для жидкостей; 0 = использовать общее значение из настроек мира
    [Range(0, 0.15f)] public float minMass = 0f;
    [Range(0, 1)] public float flowDamping = 0f;


    [Tooltip("Чувствительность твёрдой поверхности к размыванию. 0 отключает размывание.")]
    [Range(0, 3)] public float erodibility;
    // 0 — прочность по умолчанию для материала.
    public float strength = 0f;
    [Min(0)] public float damageThreshold;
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
    // У мирового ассета хранятся только правки. Палитры моделей получают
    // готовую таблицу без копирования настроек на каждого жителя.
    [SerializeField] internal List<BodyMaterials.Setting> bodyMaterials = new();
    [NonSerialized] internal BodyMaterials bodyPalette;
    internal BodyMaterials BodySnapshot()=>bodyMaterials.Count==0?BodyMaterials.Default:new BodyMaterials(bodyMaterials);

    [Serializable]
    class Data
    {
        public int version;
        public List<MatDef> materials;
        public List<Rule> rules;
        public List<BodyMaterials.Setting> bodyMaterials;
    }

    public string ExportJson() => JsonUtility.ToJson(new Data { version = 1, materials = materials, rules = rules,
        bodyMaterials = bodyMaterials }, true);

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
        if (data.materials.Count == 22 && materials.Count >= 24 && data.materials[21]?.name == "Asphalt" &&
            materials[22].name == "Gravel" && materials[23].name == "RoadPaint")
        {
            data.materials.Add(materials[22].Copy());
            data.materials.Add(materials[23].Copy());
        }
        if (data.materials.Count == 24 && materials.Count >= 25 && data.materials[23]?.name == "RoadPaint" &&
            materials[24].name == ChainLink.Name)
            data.materials.Add(materials[24].Copy());
        if (data.materials.Count == 25 && materials.Count >= 26 && data.materials[24]?.name == ChainLink.Name &&
            materials[25].kind == MatKind.Cloth)
            data.materials.Add(materials[25].Copy());
        if (data.materials.Count == 26 && materials.Count >= 27 && data.materials[25]?.kind == MatKind.Cloth &&
            materials[26].name == "Clay")
            data.materials.Add(materials[26].Copy());
        // В старой библиотеке место 27 уже мог занять пользовательский клон.
        if (data.materials.Count>=27 && data.materials.Count<255 && materials.Count>=28 &&
            data.materials[26]?.name=="Clay" && materials[27].name=="Glass" &&
            !data.materials.Exists(m=>m?.name=="Glass"))
        {
            var glass=materials[27].Copy();
            glass.id=data.materials.Count;
            data.materials.Add(glass);
        }
        foreach(var name in new[]{"Acid","Hull","Steel","Blood"})
        {
            if(data.materials.Count>=255)break;
            var extra=materials.Find(m=>m.name==name);
            if(extra==null || data.materials.Count<28 || data.materials.Exists(m=>m?.name==name)) continue;
            var copy=extra.Copy();
            copy.id=data.materials.Count;
            data.materials.Add(copy);
            if(name=="Acid" && !data.rules.Exists(r=>r?.materialX==name))
                data.rules.AddRange(rules.FindAll(r=>r.materialX==name));
        }
        if (data.materials.Count>24 && data.materials[24]?.name==ChainLink.Name && data.materials[24].kind==MatKind.Solid)
            ChainLink.Configure(data.materials[24]);
        if (data.materials.Count < materials.Count)
            throw new FormatException("В сохранении нет всех ID текущего мира");
        var names = new HashSet<string>();
        for (int i = 0; i < data.materials.Count; i++)
        {
            var m = data.materials[i];
            if (m == null || m.id != i || string.IsNullOrWhiteSpace(m.name) || !names.Add(m.name) ||
                (i == 0 && (m.name != "Air" || m.kind != MatKind.Empty)))
                throw new FormatException("Ошибка материала #" + i);
            var e = m.exposure;
            if (e.custom && ((uint)e.role > (uint)SurfaceRole.Heat || (uint)e.type > (uint)DamageType.Suffocation ||
                !(e.gain >= 0 && e.gain <= 10 && e.dry >= 0 && e.dry <= 10 && e.dps >= 0 && e.dps <= 100 &&
                  e.slow >= 0 && e.slow <= 1 && e.jumpLoss >= 0 && e.jumpLoss <= 1 &&
                  e.reloadLoss >= 0 && e.reloadLoss <= 1 && e.transfer >= 0 && e.transfer <= 2)))
                throw new FormatException("Ошибка воздействия на персонажа #" + i);
            if ((uint)m.kind > (uint)MatKind.Cloth || (uint)m.pattern > (uint)SurfacePattern.Ember ||
                (uint)m.stainMode > (uint)StainMode.Custom || !(m.wetness >= 0 && m.wetness <= 1) ||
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
        BodyMaterials.Validate(data.bodyMaterials);
        bodyMaterials = data.bodyMaterials ?? new();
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
        bodyMaterials.Clear();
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
        Card("Wood", "Fire", 2.5f, Ignite());
        Card("Oil", "Fire", 30, Change("Fire", ResultTarget.X, MassMode.Destroy));
        Card("Fire", "Water", 60, Change("Air", ResultTarget.X, MassMode.Destroy), Change("Steam", ResultTarget.Y));
        Card("WetSand", "Fire", 20, Change("Steam", ResultTarget.Y, MassMode.Move), Change("Sand"));
        Card("Mud", "Fire", 20, Change("Steam", ResultTarget.Y, MassMode.Move), Change("Dirt"));
        Card("Ice", "Fire", 30, Change("Water"), Change("Air", ResultTarget.Y, MassMode.Destroy));
        Card("Water", "Ice", 15, Change("FrozenWater"));
        Card("Steam", "Ice", 30, Change("Water"));
        Card("Wood", "BurningWood", 0.45f, Ignite());
        Card("BurningWood", "Water", 100, Change("Wood"), Change("Steam", ResultTarget.Y));
        Card("BurningWood", null, 100,
            new RuleResult { action = ResultAction.AddState, stateMin = -1 },
            new RuleResult { action = ResultAction.Call, function = "Spawn", material = "Fire", chance = 0.018f },
            new RuleResult { action = ResultAction.Call, function = "TransformAtZero", material = "Ash" });
        Card("Grass", "Fire", 12, Change("Fire"));
        Card("Leaves", "Fire", 10, Change("Fire"));
        M("Хлопок", MatKind.Cloth, new Color(.78f, .32f, .21f), .5f);
        materials[20].strength = 8f;
        materials[20].size = .25f;
        M("Asphalt", MatKind.Solid, new Color(.22f,.23f,.25f), 9f, vari: .14f);
        materials[21].pattern = SurfacePattern.Rock;
        materials[21].detail = .36f;
        materials[21].patternScale = .5f;
        M("Gravel", MatKind.Solid, new Color(.56f,.50f,.41f), 7f, vari: .32f);
        materials[22].pattern = SurfacePattern.Earth;
        materials[22].detail = .94f;
        materials[22].patternScale = .5f;
        M("RoadPaint", MatKind.Solid, new Color(.86f,.84f,.73f), 9f, vari: .12f);
        materials[23].pattern = SurfacePattern.Rock;
        materials[23].detail = .26f;
        materials[23].patternScale = .5f;
        M(ChainLink.Name, MatKind.Cloth, new Color(.46f,.52f,.52f), .45f, vari: .12f);
        ChainLink.Configure(materials[24]);
        materials[24].strength = 5;
        materials[24].bevel = 0;
        materials[24].metallic = .55f;
        materials[24].roughness = .58f;
        M("Провод", MatKind.Cloth, new Color(.13f,.145f,.16f), 2.5f, size: .25f, vari: .1f);
        materials[25].strength = 12;
        materials[25].clothStiffness = .98f;
        materials[25].clothStretch = .14f;
        materials[25].clothSail = .04f;
        materials[25].absorbency = materials[25].flammability = 0;
        M("Clay", MatKind.Solid, new Color(.56f,.31f,.19f), 6f, vari: .24f);
        materials[26].pattern = SurfacePattern.Earth;
        materials[26].detail = .38f;
        materials[26].roughness = .87f;
        materials[26].erodibility = .35f;
        materials[26].strength = 5;
        M("Glass",MatKind.Solid,new Color(.62f,.82f,.9f),2.5f,vari:.04f);
        var glass=materials[27];
        glass.roughness=.12f;
        glass.transmission=.78f;
        glass.bevel=0;
        glass.strength=.8f;
        glass.fragmentStyle=FragmentStyle.Chip;
        glass.fragmentSize=.48f;
        glass.fragmentSpin=720;
        glass.fragmentExtras=4;
        M("Acid",MatKind.Liquid,new Color(.55f,.94f,.16f),3.2f,flow:5);
        M("Hull",MatKind.Solid,new Color(.19f,.32f,.39f),14,vari:.09f);
        materials[29].strength=250;
        materials[29].damageThreshold=100;
        M("Steel",MatKind.Solid,new Color(.36f,.42f,.44f),7.8f,vari:.12f);
        materials[30].metallic=.78f;
        materials[30].roughness=.46f;
        materials[30].strength=36;
        materials[30].flammability=0;
        M("Blood",MatKind.Liquid,new Color(.57f,.018f,.035f),2.1f,visc:.18f,vari:.16f,flow:2);
        var blood=materials[31];
        blood.roughness=.24f;
        blood.transmission=.16f;
        blood.fragmentSize=1;
        blood.fragmentStretch=1;
        blood.fragmentExtras=0;
        blood.customShotDamage=true;
        foreach(var target in new[]{"Wood","Stone","Clay"})
            Card("Acid",target,14,Change("Water"),Change("Air",ResultTarget.Y,MassMode.Destroy));
        Card("Хлопок", "Fire", 100, Change("Fire"));
        Card("Хлопок", "Water", 100, Change("Хлопок", ResultTarget.X, MassMode.Move));
        Card("Leaves", "Water", 100, Change("Air", ResultTarget.X, MassMode.Destroy), Change("LeafWater", ResultTarget.Y));
    }
}
