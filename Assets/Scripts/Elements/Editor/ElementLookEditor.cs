using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CellGame.Elements.EditorTools
{
    // Редактор облика материала (MaterialDef.look) и общих настроек света (ElementSet.look).
    // Превью рисуется тем же ElementView, что и игра, поэтому в превью видно ровно то, что будет на экране.
    public static class ElementLookEditor
    {
        const int PW = 64, PH = 40, PS = 4;   // превью: 64x40 клеток, масштаб 4

        static ElementWorld pw;
        static ElementView pv;
        static ElementSet pvSet;
        static Texture2D ptex;
        static Color32[] ppix;
        static int standFloorId = -1;
        static bool showLight;
        static readonly Dictionary<int, bool> layerFold = new Dictionary<int, bool>();

        // ---------------------------------------------------------------------
        //  Общие настройки света и тени (одни на весь набор)
        // ---------------------------------------------------------------------
        public static void DrawLightSettings(ElementSet set)
        {
            showLight = EditorGUILayout.Foldout(showLight, "Общие настройки облика (свет, тени, кромки)", true);
            if (!showLight) return;
            if (set.look == null) set.look = new LookSettings();
            var L = set.look;
            EditorGUIUtility.labelWidth = 200;
            L.light = (LightDir)EditorGUILayout.EnumPopup("Откуда свет", L.light);
            L.shadowStrength = EditorGUILayout.Slider("Сила тени", L.shadowStrength, 0f, 0.8f);
            L.edgeLight = EditorGUILayout.Slider("Светлая кромка", L.edgeLight, 0f, 0.6f);
            L.edgeDark = EditorGUILayout.Slider("Тёмная кромка", L.edgeDark, 0f, 0.8f);
            L.outlineDark = EditorGUILayout.Slider("Контур", L.outlineDark, 0f, 1f);
            EditorGUIUtility.labelWidth = 0;
            if (GUILayout.Button("Добавить новые материалы и облик"))
            {
                set.AddTestLooksAndMaterials();
                EditorUtility.SetDirty(set);
            }
            EditorGUILayout.LabelField("   Добавляет недостающие материалы по имени и даёт тестовый облик тем, у кого он не задан.",
                EditorStyles.miniLabel);
        }

        // ---------------------------------------------------------------------
        //  Облик одного материала
        // ---------------------------------------------------------------------
        public static void DrawMaterialLook(ElementSet set, MaterialDef cur)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Облик", EditorStyles.boldLabel);
            if (cur.look == null) cur.look = new MaterialLook();
            var look = cur.look;

            DrawPreview(set, cur);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Перевести старый паттерн в облик"))
            {
                cur.look = ElementLook.FromLegacy(cur);
                cur.legacyLook = null;
                look = cur.look;
                GUI.changed = true;
            }
            var test = ElementTestLooks.TestLookFor(cur.name);
            GUI.enabled = test != null;
            if (GUILayout.Button("Тестовый облик по имени"))
            {
                cur.look = test;
                cur.legacyLook = null;
                look = cur.look;
                GUI.changed = true;
            }
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            if (!look.IsSet)
            {
                EditorGUILayout.HelpBox("Облик не задан: материал рисуется по старым полям (паттерн, цвет A/B) ниже. " +
                                        "Нажмите «Перевести старый паттерн в облик» или добавьте цвет в палитру.", MessageType.Info);
                cur.pattern = (PatternType)EditorGUILayout.EnumPopup("Паттерн (старый)", cur.pattern);
                cur.colorA = EditorGUILayout.ColorField("Цвет A (старый)", cur.colorA);
                cur.colorB = EditorGUILayout.ColorField("Цвет B (старый)", cur.colorB);
                cur.noiseStrength = EditorGUILayout.Slider("Сила шума (старый)", cur.noiseStrength, 0f, 1f);
                cur.patternSize = Mathf.Max(1, EditorGUILayout.IntField("Размер модуля (старый)", cur.patternSize));
                if (GUI.changed) cur.legacyLook = null;
            }

            // палитра
            EditorGUILayout.LabelField("Палитра (от тёмного к светлому)", EditorStyles.miniBoldLabel);
            if (look.palette == null) look.palette = new List<Color>();
            int remove = -1;
            for (int i = 0; i < look.palette.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(i == look.baseIndex ? i + " (основной)" : i.ToString(), GUILayout.Width(80));
                var c = EditorGUILayout.ColorField(GUIContent.none, look.palette[i], false, false, false);
                c.a = 1f;
                look.palette[i] = c;
                if (GUILayout.Button("-", GUILayout.Width(22))) remove = i;
                EditorGUILayout.EndHorizontal();
            }
            if (remove >= 0) look.palette.RemoveAt(remove);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ цвет"))
            {
                Color last = look.palette.Count > 0 ? look.palette[look.palette.Count - 1] : ElementLook.BaseColor(cur);
                look.palette.Add(ElementLook.Mul(last, look.palette.Count > 0 ? 1.12f : 1f));
            }
            if (GUILayout.Button("Сортировать по яркости") && look.palette.Count > 1)
                look.palette.Sort((a, b) => ElementLook.Luma(a).CompareTo(ElementLook.Luma(b)));
            EditorGUILayout.EndHorizontal();
            int maxIdx = Mathf.Max(0, look.palette.Count - 1);
            look.baseIndex = EditorGUILayout.IntSlider("Основной цвет (индекс)", look.baseIndex, 0, maxIdx);

            // общие параметры
            look.grain = EditorGUILayout.Slider("Зерно (мелкий шум)", look.grain, 0f, 0.2f);
            look.volume = EditorGUILayout.Toggle("Объём (кромки от света)", look.volume);
            look.outline = EditorGUILayout.Toggle("Контур снаружи", look.outline);
            look.shadowLength = EditorGUILayout.IntSlider("Длина тени (клеток)", look.shadowLength, 0, 4);
            look.cracks = EditorGUILayout.Slider("Трещины от урона", look.cracks, 0f, 1f);
            look.animSpeed = EditorGUILayout.IntSlider("Скорость анимации (0 = нет)", look.animSpeed, 0, 16);

            // слои узора
            EditorGUILayout.LabelField("Слои узора (сверху вниз)", EditorStyles.miniBoldLabel);
            if (look.layers == null) look.layers = new List<LookLayer>();
            int up = -1, down = -1, del = -1;
            for (int i = 0; i < look.layers.Count; i++)
            {
                var L = look.layers[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                L.enabled = EditorGUILayout.Toggle(L.enabled, GUILayout.Width(18));
                L.pattern = (LookPattern)EditorGUILayout.EnumPopup(L.pattern);
                if (GUILayout.Button("▲", GUILayout.Width(24))) up = i;
                if (GUILayout.Button("▼", GUILayout.Width(24))) down = i;
                if (GUILayout.Button("x", GUILayout.Width(22))) del = i;
                EditorGUILayout.EndHorizontal();

                int key = cur.id * 64 + i;
                bool open;
                layerFold.TryGetValue(key, out open);
                open = EditorGUILayout.Foldout(open, "параметры", true);
                layerFold[key] = open;
                if (open) DrawLayer(L, look.palette.Count);
                EditorGUILayout.EndVertical();
            }
            if (up > 0) Swap(look.layers, up, up - 1);
            if (down >= 0 && down < look.layers.Count - 1) Swap(look.layers, down, down + 1);
            if (del >= 0) look.layers.RemoveAt(del);
            if (GUILayout.Button("+ слой")) look.layers.Add(new LookLayer());
        }

        static void DrawLayer(LookLayer L, int paletteCount)
        {
            EditorGUIUtility.labelWidth = 190;
            L.size = Mathf.Max(1, EditorGUILayout.IntField("Размер модуля", L.size));
            if (L.pattern == LookPattern.Bricks || L.pattern == LookPattern.Planks || L.pattern == LookPattern.Tiles ||
                L.pattern == LookPattern.Rivets)
                L.sizeB = Mathf.Max(1, EditorGUILayout.IntField("Второй размер (высота ряда)", L.sizeB));
            if (L.pattern == LookPattern.Bricks || L.pattern == LookPattern.Planks || L.pattern == LookPattern.Stripes)
                L.rowOffset = EditorGUILayout.Slider("Сдвиг рядов", L.rowOffset, 0f, 1f);
            if (L.pattern == LookPattern.Speckle || L.pattern == LookPattern.Grain)
                L.density = EditorGUILayout.Slider("Плотность", L.density, 0f, 1f);
            L.seam = EditorGUILayout.IntSlider("Толщина шва", L.seam, 0, 3);
            L.toneRange = EditorGUILayout.IntSlider("Разброс тона модулей (шаги палитры)", L.toneRange, 0, 3);
            L.markShift = EditorGUILayout.IntSlider("Шов/метка: сдвиг по палитре", L.markShift, -4, 4);
            int mi = EditorGUILayout.IntSlider("Шов/метка: цвет палитры (-1 = сдвиг)", L.markIndex, -1, Mathf.Max(-1, paletteCount - 1));
            L.markIndex = mi;
            L.edgeShift = EditorGUILayout.IntSlider("Фаска модуля (шаги палитры)", L.edgeShift, 0, 2);
            EditorGUIUtility.labelWidth = 0;
        }

        static void Swap(List<LookLayer> l, int a, int b) { var t = l[a]; l[a] = l[b]; l[b] = t; }

        // ---------------------------------------------------------------------
        //  Превью и стенд читаемости
        // ---------------------------------------------------------------------
        static void DrawPreview(ElementSet set, MaterialDef cur)
        {
            if (cur.layer != MatLayer.Substrate)
            {
                if (set.Find(standFloorId) == null || set.Find(standFloorId).layer != MatLayer.Substrate)
                {
                    standFloorId = -1;
                    foreach (var m in set.materials) if (m.layer == MatLayer.Substrate) { standFloorId = m.id; break; }
                }
                var ids = new List<int>();
                var names = new List<string>();
                foreach (var m in set.materials)
                    if (m.layer == MatLayer.Substrate) { ids.Add(m.id); names.Add(m.name); }
                if (ids.Count > 0)
                {
                    int idx = Mathf.Max(0, ids.IndexOf(standFloorId));
                    idx = EditorGUILayout.Popup("Пол для проверки", idx, names.ToArray());
                    standFloorId = ids[idx];
                }
            }

            Rect r = GUILayoutUtility.GetRect(PW * PS, PH * PS, GUILayout.Width(PW * PS), GUILayout.Height(PH * PS));
            if (Event.current.type == EventType.Repaint)
            {
                BuildPreview(set, cur);
                GUI.DrawTexture(r, ptex, ScaleMode.StretchToFill);
            }
            EditorGUILayout.LabelField("   слева целый, справа повреждён на 60%; тонкая стена 2 клетки; свет и тени из общих настроек",
                EditorStyles.miniLabel);
        }

        static void BuildPreview(ElementSet set, MaterialDef cur)
        {
            if (pw == null || pw.width != PW || pw.height != PH) { pw = new ElementWorld(PW, PH, 1); pv = null; }
            for (int l = 0; l < ElementWorld.LAYERS; l++)
                for (int i = 0; i < pw.n; i++) { pw.M[l][i] = 0; pw.A[l][i] = 0; pw.Rot[l][i] = 0; }
            pw.Bake(set);
            if (pv == null || pvSet != set) { pv = new ElementView(pw, set); pvSet = set; }
            pv.Invalidate();
            if (ptex == null || ptex.width != PW || ptex.height != PH)
            {
                ptex = new Texture2D(PW, PH, TextureFormat.RGBA32, false);
                ptex.filterMode = FilterMode.Point;
                ptex.wrapMode = TextureWrapMode.Clamp;
                ptex.hideFlags = HideFlags.HideAndDontSave;
            }
            if (ppix == null || ppix.Length != PW * PH) ppix = new Color32[PW * PH];

            int floor = cur.layer == MatLayer.Substrate ? cur.id : standFloorId;
            int lay = ElementWorld.L_SURF;
            if (cur.layer == MatLayer.Liquid) lay = ElementWorld.L_LIQ;
            else if (cur.layer == MatLayer.Gas) lay = ElementWorld.L_GAS;
            else if (cur.layer == MatLayer.Effect) lay = ElementWorld.L_EFF;

            for (int y = 0; y < PH; y++)
                for (int x = 0; x < PW; x++)
                {
                    int i = y * PW + x;
                    if (floor > 0) pw.M[ElementWorld.L_SUB][i] = (ushort)floor;
                    if (cur.layer == MatLayer.Substrate) continue;

                    bool on;
                    if (cur.layer == MatLayer.Surface)
                    {
                        bool block = x >= 8 && x < 40 && y >= 10 && y < 30;     // крупный блок
                        bool thin = x >= 48 && x < 50 && y >= 6 && y < 34;      // тонкая стена 2 клетки
                        bool dot = (x - 56) * (x - 56) + (y - 20) * (y - 20) <= 6; // мелкий предмет
                        on = block || thin || dot;
                    }
                    else
                    {
                        int dx = x - 28, dy = y - 20;
                        on = dx * dx / 400f + dy * dy / 144f <= 1f;
                    }
                    if (!on) continue;
                    pw.M[lay][i] = (ushort)cur.id;
                    if (lay == ElementWorld.L_LIQ)
                        pw.A[lay][i] = (ushort)Mathf.Clamp(Mathf.Max(2, cur.fluidCapacity) * ElementWorld.FP * (x - 6) / 40, ElementWorld.FP, 60000);
                    else if (lay == ElementWorld.L_GAS)
                        pw.A[lay][i] = (ushort)pw.gasSpawn;
                    else if (lay == ElementWorld.L_SURF && cur.hp > 0 && x >= 24 && x < 40)
                        pw.A[lay][i] = (ushort)Mathf.Clamp(cur.hp * 0.6f, 0, 60000);
                }

            pv.Render(0, 0, PW, PH, ppix, PW, 0, new Color32(13, 13, 13, 255));
            ptex.SetPixels32(ppix);
            ptex.Apply(false);
        }
    }
}
