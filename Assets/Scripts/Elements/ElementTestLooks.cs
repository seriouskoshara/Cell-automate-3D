using System.Collections.Generic;
using UnityEngine;

namespace CellGame.Elements
{
    // Тестовые облики и дополнительные материалы для ElementSet.
    // Это данные для отладки (как CreateTestSet), ядро симуляции имён не использует.
    public static class ElementTestLooks
    {
        static MaterialDef ByName(ElementSet s, string name)
        {
            foreach (var m in s.materials) if (m.name == name) return m;
            return null;
        }

        static LookLayer Lay(LookPattern p, int size, int sizeB = 4, int seam = 1, int tone = 1, int markShift = -1, int edge = 0,
                             float density = 0.3f, float rowOffset = 0.5f, int markIndex = -1)
        {
            return new LookLayer
            {
                pattern = p, size = size, sizeB = sizeB, seam = seam, toneRange = tone, markShift = markShift,
                edgeShift = edge, density = density, rowOffset = rowOffset, markIndex = markIndex
            };
        }

        static MaterialLook Look(int baseIndex, string palette, float grain, bool volume, int shadow, int anim, params LookLayer[] layers)
        {
            var L = new MaterialLook { baseIndex = baseIndex, grain = grain, volume = volume, outline = volume, shadowLength = shadow, animSpeed = anim };
            foreach (var h in palette.Split(' ')) if (h.Length == 6) L.palette.Add(ElementLook.Hex(h));
            L.layers.AddRange(layers);
            return L;
        }

        static Dictionary<string, MaterialLook> Looks()
        {
            var d = new Dictionary<string, MaterialLook>();
            // ---------- подложка: тусклая, малоконтрастная ----------
            d["Земля (подложка)"] = Look(2, "2b2017 31251a 37291d 3d2e21 443425", 0.04f, false, 0, 0,
                Lay(LookPattern.Smooth, 20, tone: 1, density: 0f), Lay(LookPattern.Speckle, 1, tone: 0, markShift: 2, density: 0.05f));
            d["Камень (подложка)"] = Look(2, "2c2e31 34373a 3d4044 474a4f 52565b", 0.03f, false, 0, 0,
                Lay(LookPattern.Cells, 11, seam: 1, tone: 1, markShift: -2));
            d["Водоём (подложка)"] = Look(2, "0f2340 132b4e 18345c 1e3e6a 2a4d7c", 0.02f, false, 0, 0,
                Lay(LookPattern.Smooth, 10, tone: 1, density: 0f));
            d["Дощатый пол"] = Look(2, "2e1e11 382516 432d1b 4e3520 5a3e26", 0.03f, false, 0, 0,
                Lay(LookPattern.Planks, 26, 4, seam: 1, tone: 1, markShift: -2, rowOffset: 1f), Lay(LookPattern.Grain, 6, tone: 0, markShift: -1, density: 0.15f));
            d["Плитка"] = Look(2, "3a3833 43403a 4c4942 56524a 605c53", 0.02f, false, 0, 0,
                Lay(LookPattern.Tiles, 8, 8, seam: 1, tone: 1, markShift: -2, edge: 1));
            d["Булыжная мостовая"] = Look(2, "2f2d2a 393633 43403c 4e4a45 59554f", 0.03f, false, 0, 0,
                Lay(LookPattern.Cells, 6, seam: 1, tone: 1, markShift: -2, edge: 1));
            d["Бетонный пол"] = Look(2, "2e3034 34363a 3b3d41 424449 4a4c51", 0.03f, false, 0, 0,
                Lay(LookPattern.Tiles, 32, 32, seam: 1, tone: 0, markShift: -1), Lay(LookPattern.Smooth, 10, tone: 1, density: 0f),
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: -1, density: 0.04f));
            d["Газон"] = Look(2, "4c5428 545d2c 5c6630 656f35 6e783a", 0.04f, false, 0, 0,
                Lay(LookPattern.Smooth, 9, tone: 1, density: 0f), Lay(LookPattern.Grain, 2, tone: 0, markShift: 1, density: 0.18f),
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: -1, density: 0.08f));
            d["Песок"] = Look(2, "52452e 5c4e34 66573a 706040 7a6a48", 0.04f, false, 0, 0,
                Lay(LookPattern.Smooth, 12, tone: 1, density: 0f), Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, density: 0.08f));
            d["Гравий"] = Look(1, "35332f 3f3c37 49463f 534f48", 0.03f, false, 0, 0,
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, edge: 1, density: 0.35f), Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));

            // ---------- твёрдая поверхность: светлее пола, с объёмом и тенью ----------
            d["Камень"] = Look(2, "4a4d52 5b5f65 6c7077 7e838a 91969d", 0.03f, true, 3, 0,
                Lay(LookPattern.Cells, 9, seam: 1, tone: 1, markShift: -2, edge: 1));
            d["Доска"] = Look(2, "4a2f17 5c3b1d 6e4824 80552b 946436", 0.03f, true, 2, 0,
                Lay(LookPattern.Planks, 22, 3, seam: 1, tone: 1, markShift: -2, edge: 1, rowOffset: 1f), Lay(LookPattern.Grain, 5, tone: 0, markShift: -1, density: 0.2f));
            d["Кирпич"] = Look(2, "5a2418 74301f 8c3b26 a3492f b9a99a", 0.03f, true, 3, 0,
                Lay(LookPattern.Bricks, 8, 4, seam: 1, tone: 1, edge: 1, rowOffset: 0.5f, markIndex: 4));
            d["Бетон"] = Look(2, "5c5f63 6a6d72 787b80 868a8f 95999e", 0.03f, true, 3, 0,
                Lay(LookPattern.Bricks, 16, 8, seam: 1, tone: 1, markShift: -2, edge: 1, rowOffset: 0.5f), Lay(LookPattern.Speckle, 1, tone: 0, markShift: -1, density: 0.06f));
            d["Металл"] = Look(2, "3c434a 4b545c 5b656e 6c7781 8a96a0", 0.02f, true, 3, 0,
                Lay(LookPattern.Tiles, 12, 12, seam: 1, tone: 1, markShift: -2, edge: 1), Lay(LookPattern.Rivets, 12, 12, seam: 1, tone: 0, markIndex: 4));
            d["Стекло"] = Look(2, "4f7f8f 6a9fb0 86bccb a6d6e2 d8f2f8", 0.01f, true, 1, 0,
                Lay(LookPattern.Stripes, 9, seam: 1, tone: 0, rowOffset: 1f, markIndex: 4));
            d["Забор"] = Look(2, "5a4128 6d4f31 80603b 937045 a8834f", 0.03f, true, 2, 0,
                Lay(LookPattern.Planks, 30, 3, seam: 1, tone: 1, markShift: -2, edge: 1, rowOffset: 1f));
            d["Мешки с песком"] = Look(2, "5a4a30 6c5a3b 7e6a46 907a52 a38b60", 0.03f, true, 2, 0,
                Lay(LookPattern.Bricks, 6, 4, seam: 1, tone: 1, markShift: -2, edge: 1, rowOffset: 0.5f));
            d["Кусты"] = Look(2, "1a3314 21401a 2a4f20 345f27 41712f", 0.04f, true, 1, 0,
                Lay(LookPattern.Speckle, 3, tone: 0, markShift: 1, edge: 1, density: 0.55f), Lay(LookPattern.Smooth, 4, tone: 1, density: 0f));
            d["Бочка с взрывчаткой"] = Look(2, "4a0c08 7e1810 a5231a c43226 e0b040", 0.02f, true, 2, 0,
                Lay(LookPattern.Stripes, 4, seam: 1, tone: 0, rowOffset: 0f, markIndex: 0), Lay(LookPattern.Noise, 2, tone: 1, markShift: 0));

            // ---------- сыпучее ----------
            d["Трава"] = Look(2, "5a8628 659630 71a537 7eb340 8cc24a", 0.04f, false, 0, 0,
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, density: 0.3f), Lay(LookPattern.Smooth, 9, tone: 1, density: 0f));
            d["Щебень"] = Look(1, "3b3833 4a4640 59544d 69635b", 0.03f, false, 0, 0,
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, edge: 1, density: 0.4f), Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));
            d["Обломок камня"] = Look(2, "4d5055 5e6268 70747a 83878d", 0.03f, false, 0, 0,
                Lay(LookPattern.Noise, 1, tone: 1, markShift: 0), Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, edge: 1, density: 0.3f));
            d["Щепа"] = Look(1, "5a3b1e 6e4924 82582c 976836", 0.03f, false, 0, 0,
                Lay(LookPattern.Grain, 3, tone: 0, markShift: 1, density: 0.5f), Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));
            d["Пепел"] = Look(1, "1c1b1b 242323 2d2c2c 373535", 0.03f, false, 0, 0,
                Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));
            d["Обломки кирпича"] = Look(2, "5a2418 74301f 8c3b26 a3492f", 0.03f, false, 0, 0,
                Lay(LookPattern.Speckle, 1, tone: 0, markShift: 1, edge: 1, density: 0.4f), Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));
            d["Осколки стекла"] = Look(1, "4f7f8f 6a9fb0 86bccb d8f2f8", 0.01f, false, 0, 0,
                Lay(LookPattern.Speckle, 1, tone: 0, density: 0.3f, markIndex: 3));
            d["Песок (россыпь)"] = Look(1, "66573a 706040 7a6a48 85744f", 0.03f, false, 0, 0,
                Lay(LookPattern.Noise, 1, tone: 1, markShift: 0));

            // ---------- жидкость, газ, эффект ----------
            d["Вода"] = Look(2, "1a3f73 1f4c88 255a9c 2d68ad 3f7fc2", 0.02f, false, 0, 2,
                Lay(LookPattern.Smooth, 7, tone: 1, density: 0f));
            d["Пар"] = Look(2, "b8c0c8 c8d0d8 d6dde4 e4eaf0", 0.02f, false, 0, 3,
                Lay(LookPattern.Smooth, 5, tone: 1, density: 0f));
            d["Дым"] = Look(1, "202124 2a2b2f 34353a 3f4045", 0.02f, false, 0, 2,
                Lay(LookPattern.Smooth, 5, tone: 1, density: 0f));
            d["Огонь"] = Look(2, "7a1a08 b8360c e0620f f59a1e ffd04a", 0.03f, false, 0, 9,
                Lay(LookPattern.Noise, 1, tone: 2, markShift: 0));
            return d;
        }

        // Назначает тестовый облик материалам с совпадающими именами.
        // overwrite = false: только тем, у кого облик ещё не задан (палитра пуста), ручная настройка не теряется.
        public static int ApplyTestLooks(ElementSet s, bool overwrite = false)
        {
            int n = 0;
            foreach (var kv in Looks())
            {
                var m = ByName(s, kv.Key);
                if (m == null) continue;
                if (!overwrite && m.look != null && m.look.IsSet) continue;
                m.look = kv.Value;
                m.legacyLook = null;
                n++;
            }
            return n;
        }

        // Тестовый облик для одного материала по имени (null, если для этого имени облика нет).
        public static MaterialLook TestLookFor(string name)
        {
            MaterialLook l;
            return Looks().TryGetValue(name, out l) ? l : null;
        }

        static MaterialDef Ensure(ElementSet s, string name, MatLayer layer, MatCategory cat, out bool created)
        {
            var m = ByName(s, name);
            created = m == null;
            if (created) m = s.AddMaterial(name, layer, cat);
            return m;
        }

        static void Powder(MaterialDef m)
        {
            m.hp = 0; m.pierceCost = 0f; m.blocksBullets = false; m.blocksLiquid = false; m.restitution = 0.15f;
        }

        static void AddRule(ElementSet s, string name, RuleEvent evt, int aId, ActionType type, int matId)
        {
            foreach (var r in s.rules) if (r.name == name) return;
            var rule = new ElementRule { name = name, evt = evt, aId = aId };
            rule.actions.Add(new RuleAction { type = type, materialId = matId });
            s.rules.Add(rule);
        }

        // Добавляет недостающие материалы (по имени). Существующие материи не меняются.
        public static void AddExtraMaterials(ElementSet s)
        {
            bool c;
            var ash = ByName(s, "Пепел");
            var chips = ByName(s, "Щепа");
            var rubble = ByName(s, "Щебень");
            var water = ByName(s, "Вода");

            // подложка
            var plankFloor = Ensure(s, "Дощатый пол", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { plankFloor.friction = 0.5f; plankFloor.colorA = ElementLook.Hex("4e3520"); plankFloor.colorB = ElementLook.Hex("382516"); }
            var tiles = Ensure(s, "Плитка", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { tiles.friction = 0.3f; tiles.colorA = ElementLook.Hex("56524a"); tiles.colorB = ElementLook.Hex("43403a"); }
            var cobble = Ensure(s, "Булыжная мостовая", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { cobble.friction = 0.4f; cobble.colorA = ElementLook.Hex("4e4a45"); cobble.colorB = ElementLook.Hex("393633"); }
            var concFloor = Ensure(s, "Бетонный пол", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { concFloor.friction = 0.35f; concFloor.colorA = ElementLook.Hex("424449"); concFloor.colorB = ElementLook.Hex("34363a"); }
            var sand = Ensure(s, "Песок", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { sand.friction = 0.8f; sand.colorA = ElementLook.Hex("706040"); sand.colorB = ElementLook.Hex("5c4e34"); }
            var gravel = Ensure(s, "Гравий", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { gravel.friction = 0.6f; gravel.colorA = ElementLook.Hex("49463f"); gravel.colorB = ElementLook.Hex("3f3c37"); }
            var lawn = Ensure(s, "Газон", MatLayer.Substrate, MatCategory.Solid, out c);
            if (c) { lawn.friction = 0.6f; lawn.colorA = ElementLook.Hex("4b582c"); lawn.colorB = ElementLook.Hex("3b4823"); }

            // сыпучие результаты разрушения
            var brickBits = Ensure(s, "Обломки кирпича", MatLayer.Surface, MatCategory.Powder, out c);
            if (c) { Powder(brickBits); brickBits.density = 2; }
            var glassBits = Ensure(s, "Осколки стекла", MatLayer.Surface, MatCategory.Powder, out c);
            if (c) { Powder(glassBits); glassBits.density = 1; }
            var sandBits = Ensure(s, "Песок (россыпь)", MatLayer.Surface, MatCategory.Powder, out c);
            if (c) { Powder(sandBits); sandBits.density = 2; sandBits.restitution = 0f; }

            // твёрдая поверхность
            var brick = Ensure(s, "Кирпич", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { brick.hp = 20; brick.density = 2; brick.pierceCost = 1f; brick.friction = 0.5f; }
            var conc = Ensure(s, "Бетон", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { conc.hp = 40; conc.density = 3; conc.pierceCost = 1.2f; conc.friction = 0.5f; }
            var metal = Ensure(s, "Металл", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { metal.hp = 80; metal.density = 4; metal.pierceCost = 2f; metal.friction = 0.3f; metal.restitution = 0.4f; }
            var glass = Ensure(s, "Стекло", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { glass.hp = 1; glass.density = 1; glass.pierceCost = 0.2f; glass.blocksLight = false; }
            var fence = Ensure(s, "Забор", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { fence.hp = 3; fence.density = 1; fence.pierceCost = 0.5f; fence.flammable = true; if (ash != null) fence.burnResultId = ash.id; }
            var bags = Ensure(s, "Мешки с песком", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { bags.hp = 12; bags.density = 3; bags.pierceCost = 2.5f; bags.friction = 0.7f; }
            var bush = Ensure(s, "Кусты", MatLayer.Surface, MatCategory.Solid, out c);
            if (c) { bush.hp = 2; bush.density = 1; bush.pierceCost = 0.1f; bush.flammable = true; bush.blocksLiquid = false; if (ash != null) bush.burnResultId = ash.id; }

            AddRule(s, "Кирпич разрушен: обломки", RuleEvent.Destroyed, brick.id, ActionType.ReplaceSelf, brickBits.id);
            if (rubble != null) AddRule(s, "Бетон разрушен: щебень", RuleEvent.Destroyed, conc.id, ActionType.ReplaceSelf, rubble.id);
            AddRule(s, "Стекло разрушено: осколки", RuleEvent.Destroyed, glass.id, ActionType.ReplaceSelf, glassBits.id);
            AddRule(s, "Мешки разрушены: песок", RuleEvent.Destroyed, bags.id, ActionType.ReplaceSelf, sandBits.id);
            if (chips != null)
            {
                AddRule(s, "Забор разрушен: щепа", RuleEvent.Destroyed, fence.id, ActionType.ReplaceSelf, chips.id);
                AddRule(s, "Кусты разрушены: щепа", RuleEvent.Destroyed, bush.id, ActionType.ReplaceSelf, chips.id);
            }
            if (water != null && s.FindSupport(sand.id, water.id) == null)
                s.support.Add(new SupportEntry { baseId = sand.id, topId = water.id, behavior = SupportBehavior.Absorbs });
            if (water != null && s.FindSupport(gravel.id, water.id) == null)
                s.support.Add(new SupportEntry { baseId = gravel.id, topId = water.id, behavior = SupportBehavior.Absorbs });
        }
    }
}
