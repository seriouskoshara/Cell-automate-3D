using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace CellGame.Elements
{
    public enum MatCategory { Solid, Powder, Liquid, Gas, Effect }
    public enum MatLayer { Substrate = 0, Surface = 1, Effect = 2, Liquid = 3, Gas = 4 }
    public enum PatternType { Flat, Noise, Bricks, Planks }
    public enum SupportBehavior { Holds, Absorbs, Pools, Sinks, Vanishes, Converts, Forbidden }
    public enum RuleEvent { Contact, OnSubstrate, Periodic, Damage, Destroyed }
    public enum ActionType { RemoveSelf, RemoveOther, ReplaceSelf, ReplaceOther, ChangeAmountSelf, ChangeAmountOther, SpawnByproduct, IgniteOther, BurnOther, Explode }

    [Serializable]
    public class MaterialDef
    {
        public int id;
        public string name = "Новая материя";
        public MatCategory category = MatCategory.Solid;
        public MatLayer layer = MatLayer.Surface;
        public int hp = 1;
        public int density = 1;
        public float pierceCost = 1f;
        public bool flammable;
        public int burnResultId = -1;
        public int lifetimeTicks = 0;
        [Range(0f, 1f)] public float lifetimeJitter = 0.25f;
        public int lifetimeResultId = -1;
        [Range(2, 30)] public int fluidCapacity = 5;
        [Range(0, 6)] public int fluidTension = 2;
        [Range(0f, 1f)] public float fluidCohesion = 0.5f;
        [Range(0f, 1f)] public float fluidDrainPull = 0.6f;
        [Range(0f, 1f)] public float restitution = 0.2f;
        [Range(0f, 1f)] public float friction = 0.5f;
        public float moveThreshold = 0f;
        public int fragmentResultId = -1;
        public bool walkable = true;
        public bool blocksBullets = true;
        public bool blocksLiquid = true;
        public bool blocksLight;
        public PatternType pattern = PatternType.Noise;
        public Color colorA = Color.gray;
        public Color colorB = new Color(0.4f, 0.4f, 0.4f);
        public float noiseStrength = 0.15f;
        public int patternSize = 4;

        // Облик: палитра и слои паттерна. Пустая палитра = облик собирается из старых полей выше.
        public MaterialLook look = new MaterialLook();
        [NonSerialized] public MaterialLook legacyLook;
    }

    [Serializable]
    public class PhysicsSettings
    {
        public float blastImpulse = 0.08f;
        public float maxSpeed = 2f;
        public float stopSpeed = 0.05f;
        public float frictionScale = 0.25f;
        public float impactDamage = 1f;
        public float gasPush = 0.25f;
        public int maxParticles = 4096;
        public int landRadius = 3;
        public int landWaitTicks = 60;
    }

    [Serializable]
    public class SupportEntry
    {
        [FormerlySerializedAs("substrateId")] public int baseId;
        public int topId;
        public SupportBehavior behavior = SupportBehavior.Holds;
        public int resultId = -1;
        public float rate = 1f;
    }

    [Serializable]
    public class RuleAction
    {
        public ActionType type = ActionType.RemoveSelf;
        public int materialId = -1;
        public int amount = 1;
        public float power = 30f;
    }

    [Serializable]
    public class ElementRule
    {
        public string name = "Новое правило";
        public RuleEvent evt = RuleEvent.Contact;
        public int aId = -1;
        public int bId = -1;
        [Range(0f, 1f)] public float chance = 1f;
        public int delayTicks = 0;
        public int priority = 0;
        public bool stopAfter = false;
        public List<RuleAction> actions = new List<RuleAction>();
    }

    [CreateAssetMenu(fileName = "MainElementSet", menuName = "CellGame/ElementSet")]
    public class ElementSet : ScriptableObject
    {
        public int nextId = 1;
        public SupportBehavior defaultSupport = SupportBehavior.Holds;
        public PhysicsSettings physics = new PhysicsSettings();
        public LookSettings look = new LookSettings();
        public List<MaterialDef> materials = new List<MaterialDef>();
        public List<SupportEntry> support = new List<SupportEntry>();
        public List<ElementRule> rules = new List<ElementRule>();

        public static int LayerOrder(MatLayer l)
        {
            switch (l)
            {
                case MatLayer.Substrate: return 0;
                case MatLayer.Surface: return 1;
                case MatLayer.Liquid: return 2;
                case MatLayer.Gas: return 3;
                default: return 4;
            }
        }

        public MaterialDef Find(int id)
        {
            for (int i = 0; i < materials.Count; i++)
                if (materials[i].id == id) return materials[i];
            return null;
        }

        public string NameOf(int id)
        {
            if (id < 0) return "(любой)";
            var m = Find(id);
            return m != null ? m.name : "<нет #" + id + ">";
        }

        public MaterialDef AddMaterial(string name, MatLayer layer, MatCategory cat)
        {
            var m = new MaterialDef { id = nextId++, name = name, layer = layer, category = cat };
            materials.Add(m);
            return m;
        }

        public SupportEntry FindSupport(int baseId, int topId)
        {
            for (int i = 0; i < support.Count; i++)
                if (support[i].baseId == baseId && support[i].topId == topId) return support[i];
            return null;
        }

        public SupportBehavior GetSupport(int baseId, int topId)
        {
            var e = FindSupport(baseId, topId);
            return e != null ? e.behavior : defaultSupport;
        }

        public int MigrateLayers()
        {
            int n = 0;
            foreach (var m in materials)
            {
                if (m.layer == MatLayer.Surface && m.category == MatCategory.Liquid) { m.layer = MatLayer.Liquid; n++; }
                else if (m.layer == MatLayer.Effect && m.category == MatCategory.Gas) { m.layer = MatLayer.Gas; n++; }
            }
            return n;
        }

        public int CountLinks(int id)
        {
            int n = 0;
            foreach (var s in support) if (s.baseId == id || s.topId == id || s.resultId == id) n++;
            foreach (var m in materials) if (m.burnResultId == id || m.lifetimeResultId == id || m.fragmentResultId == id) n++;
            foreach (var r in rules)
            {
                bool hit = r.aId == id || r.bId == id;
                foreach (var a in r.actions) if (a.materialId == id) hit = true;
                if (hit) n++;
            }
            return n;
        }

        public void RemoveMaterial(int id)
        {
            support.RemoveAll(s => s.baseId == id || s.topId == id);
            foreach (var s in support) if (s.resultId == id) s.resultId = -1;
            foreach (var m in materials)
            {
                if (m.burnResultId == id) m.burnResultId = -1;
                if (m.lifetimeResultId == id) m.lifetimeResultId = -1;
                if (m.fragmentResultId == id) m.fragmentResultId = -1;
            }
            rules.RemoveAll(r => r.aId == id || r.bId == id);
            foreach (var r in rules)
            {
                foreach (var a in r.actions)
                    if (a.type == ActionType.Explode && a.materialId == id) a.materialId = -1;
                r.actions.RemoveAll(a => a.materialId == id);
            }
            materials.RemoveAll(m => m.id == id);
        }

        // Добавить новые материалы и облик тестового набора, не стирая существующие материи.
        [ContextMenu("Добавить новые материалы и облик")]
        public void AddTestLooksAndMaterials()
        {
            if (look == null) look = new LookSettings();
            ElementTestLooks.AddExtraMaterials(this);
            ElementTestLooks.ApplyTestLooks(this, false);
        }

        public void Validate(List<string> errors, List<string> warnings)
        {
            var ids = new HashSet<int>();
            var names = new HashSet<string>();
            foreach (var m in materials)
            {
                if (!ids.Add(m.id)) errors.Add("Повторяется ID " + m.id + " (" + m.name + ")");
                if (string.IsNullOrWhiteSpace(m.name)) errors.Add("Материя #" + m.id + " без имени");
                else if (!names.Add(m.name)) warnings.Add("Повторяется имя: " + m.name);
                if (m.hp < 0) errors.Add(m.name + ": прочность меньше 0");
                if (m.density < 1) errors.Add(m.name + ": масса клетки меньше 1");
                if (m.patternSize < 1) errors.Add(m.name + ": размер паттерна меньше 1");
                if (m.id >= nextId) errors.Add(m.name + ": ID не меньше счётчика nextId");
                if (m.burnResultId >= 0 && Find(m.burnResultId) == null) errors.Add(m.name + ": результат горения не найден");
                if (m.burnResultId >= 0 && !m.flammable) warnings.Add(m.name + ": задан результат горения, но нет галочки 'Горючесть'");
                if (m.lifetimeTicks < 0) errors.Add(m.name + ": время жизни меньше 0");
                if (m.lifetimeResultId >= 0 && Find(m.lifetimeResultId) == null) errors.Add(m.name + ": результат по истечении времени жизни не найден");
                if (m.lifetimeResultId >= 0 && m.lifetimeTicks <= 0) warnings.Add(m.name + ": задан результат по истечении, но время жизни 0");
                if (m.lifetimeResultId == m.id && m.lifetimeResultId >= 0) errors.Add(m.name + ": материя превращается сама в себя по таймеру");
                if (m.layer == MatLayer.Liquid && m.fluidCapacity < 2) errors.Add(m.name + ": средняя глубина жидкости меньше 2");
                if (m.category == MatCategory.Liquid && m.layer == MatLayer.Surface) warnings.Add(m.name + ": жидкость в слое 'Surface' (используйте 'Перенести слои')");
                if (m.category == MatCategory.Gas && m.layer == MatLayer.Effect) warnings.Add(m.name + ": газ в слое 'Effect' (используйте 'Перенести слои')");
                if (m.restitution < 0f || m.restitution > 1f) errors.Add(m.name + ": упругость вне 0..1");
                if (m.friction < 0f || m.friction > 1f) errors.Add(m.name + ": трение вне 0..1");
                if (m.moveThreshold < 0f) errors.Add(m.name + ": порог сдвига меньше 0");
                if (m.fragmentResultId >= 0)
                {
                    var f = Find(m.fragmentResultId);
                    if (f == null) errors.Add(m.name + ": результат раскалывания не найден");
                    else if (f.layer != m.layer) errors.Add(m.name + ": раскалывается в материю другого слоя (" + f.name + ")");
                    if (m.fragmentResultId == m.id) errors.Add(m.name + ": раскалывается сам в себя");
                    if (m.hp <= 0) warnings.Add(m.name + ": задан результат раскалывания, но прочность 0 (не расколется)");
                }
            }

            ValidateLooks(errors, warnings);

            var p = physics;
            if (p == null) errors.Add("Не заданы общие настройки физики");
            else
            {
                if (p.maxSpeed <= 0f || p.maxSpeed > 8f) errors.Add("Физика: макс. скорость должна быть в пределах 0..8 клеток за тик");
                if (p.stopSpeed <= 0f) errors.Add("Физика: скорость остановки должна быть больше 0");
                if (p.frictionScale <= 0f) errors.Add("Физика: масштаб трения должен быть больше 0");
                if (p.maxParticles < 16) errors.Add("Физика: лимит частиц меньше 16");
                if (p.landRadius < 0 || p.landRadius > 8) errors.Add("Физика: радиус поиска места 0..8");
                if (p.landWaitTicks < 1) errors.Add("Физика: ожидание места меньше 1 тика");
            }

            var pairs = new HashSet<long>();
            foreach (var s in support)
            {
                var b = Find(s.baseId);
                var top = Find(s.topId);
                if (b == null) errors.Add("Поддержка: нет основания #" + s.baseId);
                if (top == null) errors.Add("Поддержка: нет материи сверху #" + s.topId);
                if (b != null && top != null && LayerOrder(b.layer) >= LayerOrder(top.layer))
                    errors.Add("Поддержка " + b.name + " / " + top.name + ": основание должно быть слоем ниже");
                if (!pairs.Add(((long)s.baseId << 32) | (uint)s.topId))
                    errors.Add("Поддержка: дубль пары " + NameOf(s.baseId) + " / " + NameOf(s.topId));
                if (s.behavior == SupportBehavior.Converts && Find(s.resultId) == null)
                    errors.Add("Поддержка " + NameOf(s.baseId) + " / " + NameOf(s.topId) + ": Converts без результата");
            }

            foreach (var r in rules)
            {
                string t = "Правило '" + r.name + "': ";
                var ma = Find(r.aId);
                if (ma == null) errors.Add(t + "не задан участник A");
                if (r.bId >= 0 && Find(r.bId) == null) errors.Add(t + "участник B не найден");
                if (r.chance < 0f || r.chance > 1f) errors.Add(t + "вероятность вне 0..1");
                if (r.delayTicks < 0) errors.Add(t + "задержка меньше 0");
                if (r.actions.Count == 0) warnings.Add(t + "нет действий");
                if (ma != null && ma.layer == MatLayer.Substrate) warnings.Add(t + "участник A в подложке: правила для подложки не исполняются");
                if (r.evt == RuleEvent.OnSubstrate && ma != null && r.bId >= 0)
                {
                    var mb = Find(r.bId);
                    if (mb != null && LayerOrder(mb.layer) >= LayerOrder(ma.layer))
                        errors.Add(t + "OnSubstrate: участник B должен быть слоем ниже A");
                }
                if ((r.evt == RuleEvent.Damage || r.evt == RuleEvent.Destroyed) && ma != null && ma.layer != MatLayer.Surface)
                    warnings.Add(t + r.evt + " бывает только у материи поверхности");
                if (r.evt == RuleEvent.Destroyed && r.delayTicks > 0)
                    warnings.Add(t + "Destroyed с задержкой: действия 'Self' применятся к тому, что окажется в клетке к этому моменту");
                foreach (var a in r.actions)
                {
                    bool needMat = a.type == ActionType.ReplaceSelf || a.type == ActionType.ReplaceOther || a.type == ActionType.SpawnByproduct;
                    if (needMat && Find(a.materialId) == null) errors.Add(t + "действие " + a.type + " без материи");
                    bool needB = a.type == ActionType.IgniteOther || a.type == ActionType.BurnOther
                        || a.type == ActionType.RemoveOther || a.type == ActionType.ReplaceOther || a.type == ActionType.ChangeAmountOther;
                    if (needB && r.evt != RuleEvent.Contact && r.evt != RuleEvent.OnSubstrate)
                        warnings.Add(t + "действие " + a.type + " работает только для событий Contact и OnSubstrate");
                    if (a.type == ActionType.Explode)
                    {
                        if (a.amount < 1) errors.Add(t + "взрыв: радиус меньше 1");
                        if (a.amount > 60) warnings.Add(t + "взрыв: радиус больше 60, будет медленно");
                        if (a.power <= 0f) errors.Add(t + "взрыв: сила должна быть больше 0");
                        if (a.materialId >= 0 && Find(a.materialId) == null) errors.Add(t + "взрыв: материя заливки не найдена");
                    }
                }
            }

            var seen = new Dictionary<string, string>();
            foreach (var r in rules)
            {
                string key = r.evt + "|" + r.aId + "|" + r.bId + "|" + r.priority;
                if (seen.ContainsKey(key)) warnings.Add("Одинаковый приоритет у правил '" + seen[key] + "' и '" + r.name + "'");
                else seen[key] = r.name;
            }
        }

        void ValidateLooks(List<string> errors, List<string> warnings)
        {
            foreach (var m in materials)
            {
                var L = m.look;
                if (L == null || !L.IsSet) continue;
                if (L.baseIndex < 0 || L.baseIndex >= L.palette.Count) errors.Add(m.name + ": номер основного цвета вне палитры");
                for (int k = 0; k < L.layers.Count; k++)
                {
                    var ly = L.layers[k];
                    string t = m.name + ", слой " + (k + 1) + ": ";
                    if (ly.size < 1 || ly.sizeB < 1) errors.Add(t + "размер модуля меньше 1");
                    if (ly.seam < 0) errors.Add(t + "ширина шва меньше 0");
                    if (ly.markIndex >= L.palette.Count) errors.Add(t + "номер цвета метки вне палитры");
                    if (ly.seam >= Mathf.Min(ly.size, ly.sizeB) && (ly.pattern == LookPattern.Bricks || ly.pattern == LookPattern.Planks || ly.pattern == LookPattern.Tiles))
                        warnings.Add(t + "шов не меньше модуля, паттерн будет сплошным швом");
                }
            }
            // читаемость: твёрдая непроходимая поверхность не должна сливаться с проходимым полом
            foreach (var w in materials)
            {
                if (w.layer != MatLayer.Surface || w.category != MatCategory.Solid) continue;
                Color cw = ElementLook.BaseColor(w);
                foreach (var f in materials)
                {
                    if (f.layer != MatLayer.Substrate || !f.walkable) continue;
                    Color cf = ElementLook.BaseColor(f);
                    float dl = Mathf.Abs(ElementLook.Luma(cw) - ElementLook.Luma(cf));
                    float dc = Mathf.Abs(cw.r - cf.r) + Mathf.Abs(cw.g - cf.g) + Mathf.Abs(cw.b - cf.b);
                    if (dl < 0.06f && dc < 0.2f) warnings.Add("Читаемость: " + w.name + " почти не отличается от пола " + f.name);
                }
            }
            if (look == null) errors.Add("Не заданы общие настройки облика");
        }

        void Sup(int b, int t, SupportBehavior beh, int res = -1)
        {
            support.Add(new SupportEntry { baseId = b, topId = t, behavior = beh, resultId = res });
        }

        [ContextMenu("Создать тестовый набор")]
        public void CreateTestSet()
        {
            materials.Clear(); support.Clear(); rules.Clear();
            nextId = 1;
            physics = new PhysicsSettings();

            var earthS = AddMaterial("Земля (подложка)", MatLayer.Substrate, MatCategory.Solid);
            earthS.friction = 0.6f;
            earthS.colorA = new Color(0.45f, 0.32f, 0.2f); earthS.colorB = new Color(0.35f, 0.24f, 0.15f);
            var stoneS = AddMaterial("Камень (подложка)", MatLayer.Substrate, MatCategory.Solid);
            stoneS.friction = 0.3f;
            stoneS.colorA = new Color(0.5f, 0.5f, 0.5f); stoneS.colorB = new Color(0.4f, 0.4f, 0.4f);
            var pondS = AddMaterial("Водоём (подложка)", MatLayer.Substrate, MatCategory.Liquid);
            pondS.friction = 0.9f;
            pondS.walkable = false; pondS.blocksLiquid = false; pondS.blocksBullets = false;
            pondS.colorA = new Color(0.1f, 0.3f, 0.6f); pondS.colorB = new Color(0.08f, 0.22f, 0.5f);

            var stone = AddMaterial("Камень", MatLayer.Surface, MatCategory.Solid);
            stone.hp = 30; stone.density = 3; stone.pierceCost = 1f; stone.friction = 0.4f;
            stone.colorA = new Color(0.55f, 0.55f, 0.55f); stone.colorB = new Color(0.42f, 0.42f, 0.42f);
            var grass = AddMaterial("Трава", MatLayer.Surface, MatCategory.Powder);
            grass.hp = 1; grass.pierceCost = 0f; grass.flammable = true; grass.blocksBullets = false; grass.blocksLiquid = false;
            grass.moveThreshold = 1.5f; grass.restitution = 0f;
            grass.colorA = new Color(0.25f, 0.6f, 0.2f); grass.colorB = new Color(0.18f, 0.45f, 0.15f);
            var plank = AddMaterial("Доска", MatLayer.Surface, MatCategory.Solid);
            plank.hp = 3; plank.density = 1; plank.pierceCost = 0.5f; plank.flammable = true; plank.pattern = PatternType.Planks;
            plank.colorA = new Color(0.6f, 0.42f, 0.22f); plank.colorB = new Color(0.5f, 0.34f, 0.17f);
            var rubble = AddMaterial("Щебень", MatLayer.Surface, MatCategory.Powder);
            rubble.hp = 0; rubble.density = 2; rubble.pierceCost = 0f; rubble.blocksBullets = false; rubble.blocksLiquid = false;
            rubble.restitution = 0.1f;
            rubble.colorA = new Color(0.5f, 0.47f, 0.43f); rubble.colorB = new Color(0.38f, 0.36f, 0.33f);
            var stoneChunk = AddMaterial("Обломок камня", MatLayer.Surface, MatCategory.Powder);
            stoneChunk.hp = 1; stoneChunk.density = 3; stoneChunk.pierceCost = 0f; stoneChunk.blocksBullets = false; stoneChunk.blocksLiquid = false;
            stoneChunk.restitution = 0.35f; stoneChunk.fragmentResultId = rubble.id;
            stoneChunk.colorA = new Color(0.62f, 0.62f, 0.6f); stoneChunk.colorB = new Color(0.36f, 0.36f, 0.35f);
            var chips = AddMaterial("Щепа", MatLayer.Surface, MatCategory.Powder);
            chips.hp = 0; chips.density = 1; chips.pierceCost = 0f; chips.flammable = true; chips.blocksBullets = false; chips.blocksLiquid = false;
            chips.restitution = 0.15f;
            chips.colorA = new Color(0.68f, 0.5f, 0.28f); chips.colorB = new Color(0.45f, 0.3f, 0.15f);
            var ash = AddMaterial("Пепел", MatLayer.Surface, MatCategory.Powder);
            ash.hp = 0; ash.pierceCost = 0f; ash.blocksBullets = false; ash.blocksLiquid = false; ash.restitution = 0f;
            ash.colorA = new Color(0.22f, 0.21f, 0.21f); ash.colorB = new Color(0.14f, 0.14f, 0.14f);
            ash.lifetimeTicks = 600; ash.lifetimeJitter = 0.3f;

            var water = AddMaterial("Вода", MatLayer.Liquid, MatCategory.Liquid);
            water.hp = 0; water.pierceCost = 0f; water.blocksBullets = false; water.blocksLiquid = false;
            water.restitution = 0f; water.friction = 0.8f;
            water.colorA = new Color(0.2f, 0.45f, 0.8f); water.colorB = new Color(0.15f, 0.35f, 0.7f);
            water.fluidCapacity = 5; water.fluidTension = 2; water.fluidCohesion = 0.5f; water.fluidDrainPull = 0.6f;

            var steam = AddMaterial("Пар", MatLayer.Gas, MatCategory.Gas);
            steam.hp = 0; steam.pierceCost = 0f; steam.blocksBullets = false; steam.blocksLiquid = false;
            steam.colorA = new Color(0.85f, 0.88f, 0.92f); steam.colorB = new Color(0.75f, 0.8f, 0.85f);
            steam.lifetimeTicks = 90; steam.lifetimeJitter = 0.4f;
            var smoke = AddMaterial("Дым", MatLayer.Gas, MatCategory.Gas);
            smoke.hp = 0; smoke.pierceCost = 0f; smoke.blocksBullets = false; smoke.blocksLiquid = false;
            smoke.colorA = new Color(0.25f, 0.25f, 0.27f); smoke.colorB = new Color(0.15f, 0.15f, 0.17f);
            smoke.lifetimeTicks = 150; smoke.lifetimeJitter = 0.4f;

            var fire = AddMaterial("Огонь", MatLayer.Effect, MatCategory.Effect);
            fire.hp = 0; fire.pierceCost = 0f; fire.blocksBullets = false; fire.blocksLiquid = false;
            fire.colorA = new Color(1f, 0.6f, 0.1f); fire.colorB = new Color(0.9f, 0.25f, 0.05f);

            var barrel = AddMaterial("Бочка с взрывчаткой", MatLayer.Surface, MatCategory.Solid);
            barrel.hp = 2; barrel.density = 1; barrel.pierceCost = 0.5f;
            barrel.pattern = PatternType.Bricks; barrel.patternSize = 2;
            barrel.colorA = new Color(0.75f, 0.15f, 0.1f); barrel.colorB = new Color(0.45f, 0.08f, 0.06f);

            grass.burnResultId = ash.id;
            plank.burnResultId = ash.id;
            chips.burnResultId = ash.id;

            defaultSupport = SupportBehavior.Holds;

            Sup(earthS.id, stone.id, SupportBehavior.Holds);
            Sup(stoneS.id, stone.id, SupportBehavior.Holds);
            Sup(pondS.id, stone.id, SupportBehavior.Sinks);
            Sup(pondS.id, rubble.id, SupportBehavior.Sinks);
            Sup(pondS.id, stoneChunk.id, SupportBehavior.Sinks);
            Sup(pondS.id, ash.id, SupportBehavior.Vanishes);

            Sup(earthS.id, water.id, SupportBehavior.Absorbs);
            Sup(stoneS.id, water.id, SupportBehavior.Pools);
            Sup(pondS.id, water.id, SupportBehavior.Vanishes);
            Sup(stone.id, water.id, SupportBehavior.Vanishes);
            Sup(plank.id, water.id, SupportBehavior.Vanishes);
            Sup(grass.id, water.id, SupportBehavior.Pools);
            Sup(rubble.id, water.id, SupportBehavior.Absorbs);
            Sup(ash.id, water.id, SupportBehavior.Absorbs);

            Sup(pondS.id, fire.id, SupportBehavior.Converts, steam.id);
            Sup(earthS.id, fire.id, SupportBehavior.Holds);
            Sup(stoneS.id, fire.id, SupportBehavior.Holds);

            var r1 = new ElementRule { name = "Вода тушит огонь", evt = RuleEvent.Contact, aId = fire.id, bId = water.id, priority = 10 };
            r1.actions.Add(new RuleAction { type = ActionType.RemoveSelf });
            r1.actions.Add(new RuleAction { type = ActionType.SpawnByproduct, materialId = steam.id });
            rules.Add(r1);

            var r2 = new ElementRule { name = "Камень разрушен: обломок", evt = RuleEvent.Destroyed, aId = stone.id };
            r2.actions.Add(new RuleAction { type = ActionType.ReplaceSelf, materialId = stoneChunk.id });
            rules.Add(r2);

            var r3 = new ElementRule { name = "Доска разрушена: щепа", evt = RuleEvent.Destroyed, aId = plank.id };
            r3.actions.Add(new RuleAction { type = ActionType.ReplaceSelf, materialId = chips.id });
            rules.Add(r3);

            var r5 = new ElementRule { name = "Огонь гаснет", evt = RuleEvent.Periodic, aId = fire.id, chance = 0.08f };
            r5.actions.Add(new RuleAction { type = ActionType.RemoveSelf });
            rules.Add(r5);

            var r6 = new ElementRule { name = "Огонь поджигает соседей", evt = RuleEvent.Contact, aId = fire.id, bId = -1, chance = 0.3f, priority = 0 };
            r6.actions.Add(new RuleAction { type = ActionType.IgniteOther });
            rules.Add(r6);

            var r7 = new ElementRule { name = "Огонь сжигает горючее", evt = RuleEvent.Contact, aId = fire.id, bId = -1, chance = 0.1f, priority = -1 };
            r7.actions.Add(new RuleAction { type = ActionType.BurnOther });
            r7.actions.Add(new RuleAction { type = ActionType.SpawnByproduct, materialId = smoke.id });
            rules.Add(r7);

            var r8 = new ElementRule { name = "Бочка разрушена: взрыв", evt = RuleEvent.Destroyed, aId = barrel.id };
            r8.actions.Add(new RuleAction { type = ActionType.Explode, amount = 12, power = 40f, materialId = fire.id });
            r8.actions.Add(new RuleAction { type = ActionType.ReplaceSelf, materialId = chips.id });
            rules.Add(r8);

            var r9 = new ElementRule { name = "Огонь повреждает бочку", evt = RuleEvent.Contact, aId = fire.id, bId = barrel.id, chance = 0.15f, priority = 5 };
            r9.actions.Add(new RuleAction { type = ActionType.ChangeAmountOther, amount = 1 });
            rules.Add(r9);

            look = new LookSettings();
            ElementTestLooks.AddExtraMaterials(this);
            ElementTestLooks.ApplyTestLooks(this, false);
        }
    }
}
