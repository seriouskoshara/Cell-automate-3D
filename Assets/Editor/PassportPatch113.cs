using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PassportPatch113
{
    const string SourceName = "Cell-Automate-3D-Implementation (3).md";
    const string TargetName = "Cell-Automate-3D-Implementation-1.13.md";

    const string Block5 = @"### Статус v0.7a на 18 декабря 2026 г. (редакция 1.13)

Решение 18 декабря: Burst, Jobs и NativeArray не используются; данные остаются в обычных массивах C#, потоки идут через System.Threading.Tasks.Parallel.For по чанкам и цветам чанков (раздел 8, «Решения по v0.7a»). Параллельный режим выключен по умолчанию и включается компонентом ParallelSwitch на сцене. Целевой FPS не принят.

| Шаг | Содержание | Статус |
|---|---|---|
| 1 | Генератор случайных чисел по чанку: Seed(salt, chunk) | ✅ |
| 2 | Счётчики массы по чанкам (removed, created, destroyed) | ✅ |
| 3 | Отложенные межчанковые события (deferEvents, маски, ApplyPending) | ✅ |
| 4 | Перенос воды через заявки внутри чанка и буферы граней, применение в фиксированном порядке | ✅ |
| 5а | SimWorkerContext: независимый контекст воркера с тем же seed мира | ✅ F9 PASS 34 |
| 5б | NormalizeMassPhase.RunChunk (нормализация по чанку) и проверка N1 (компонент NormalizeMassPhaseCheck, меню «Проверить N1: NormalizeMass») | ✅ N1 PASS |
| 5в | NormalizeMassChunks и AddCreated: вклад created пишется в счётчик своего чанка | ✅ F9 PASS 34 |
| 5г | Пометки клеток в чужих чанках уходят в очередь чанка-источника (VoxelWorld.MarkDirtyFrom, применение в ApplyPendingFlags); Swap, Transform и Clear учитывают владельца; ReactionSystem передаёт владельца для партнёра реакции | ✅ F9 PASS 34 |
| 5д | LiquidSystem разделён на BeginFlow, FlowChunk(chunk, salt), EndFlow; Flow() вызывает их по порядку | ✅ F9 PASS 34 |
| 6 | Воркеры (свой контекст и свои экземпляры систем), WalkChunk, Parallel.For по чанкам одного цвета, параллельные NormalizeMass и FlowChunk, SimRandom.Fork, ParallelSwitch | 🟡 F9 PASS 34 при включённом режиме; теста точного совпадения режимов нет |

### Параллельный контракт: как он реализован

- **Цвета чанков.** color = (cx & 1) | ((cy & 1) << 1) | ((cz & 1) << 2). Чанки одного цвета не соседствуют ни по грани, ни по ребру, ни по углу. Цвета обрабатываются по очереди (0…7), чанки внутри цвета параллельно.
- **Область записи.** Клетка при обработке пишет себя и соседа на расстоянии одной клетки (r = 1). У двух чанков одного цвета эти области не пересекаются, поэтому записи в g, mass, moved и newMass безопасны.
- **Запись по чанку-источнику.** Всё, что связано с чужим чанком, привязано к чанку, который обрабатывает клетку: маски pendFace и pendWake, liqFace, flowOut и flowJ, список пометок xList, счётчики created и destroyed, буферы граней и заявки. Применяется серийно: ApplyPending, ApplyPendingFlags, ApplyFlow, в фиксированном порядке по номеру чанка и грани. Флаги dirty, event, sleep, quiet идемпотентны, их порядок на результат не влияет.
- **Генератор.** Состояние засевается на каждый чанк через Seed(salt, chunk), поэтому результат не зависит от того, какой воркер получил чанк. У воркера свой SimRandom (Fork), свои stepMul и flowScale (SimWorkerContext.CopySettings перед фазой).
- **Воркеры.** У каждого свой SimContext и свои ReactionSystem, PowderSystem, GasSystem, LiquidSystem. Мир, CellOperations и реестр материалов общие.
- **Переключатель.** SimulationManager.ParallelEnabled (по умолчанию false) и ParallelThreads (0 = автоматически, не более 8).
- **Серийные части.** ApplyPending, ApplyFlow, обход остатков Flow, копия массы (CopyMassForSet) и возврат (CommitMassForSet), расписание и сон чанков.
- **Файлы.** Новые: Simulation/SimWorkerContext.cs, Simulation/NormalizeMassPhase.cs, Core/NormalizeMassPhaseCheck.cs, Core/ParallelSwitch.cs. Изменены: World/VoxelWorld.cs, World/CellOperations.cs, Simulation/SimulationManager.cs, Simulation/LiquidSystem.cs, Simulation/ReactionSystem.cs, Simulation/SimRandom.cs.";

    const string Block6 = @"### Запись прогона: шаг 6, параллельный режим (18 декабря 2026 г.)

Редактор Unity 6000.6.12f1, Ryzen 7 5700G (16 логических потоков), мир 128 × 64 × 128, ParallelThreads = 0 (до 8 потоков). F9: PASS 34, FAIL 0, ошибок 0. C3, S3, A1: масса 2560,000 → 2560,000, отсечено 0,000. Информационные значения: T06 дерево 16→5, пик дыма 17; D2 11604,782 (мир 5911,180 + склад 5693,602).

Время, мс: последовательно (прогон 00:45) → параллельно (прогон 00:49). Замеры в редакторе, итоговые цифры нужно повторить в сборке.

| Замер | Тик | NormalizeMass | Обход клеток | Flow |
|---|---|---|---|---|
| B1 пустой мир | 3,88 → 1,54 | 1,64 → 0,40 | 1,69 → 0,62 | 0,49 → 0,47 |
| B2 рельеф | 8,90 → 3,53 | 1,89 → 0,46 | 4,43 → 1,53 | 2,51 → 1,47 |
| B5 потоп 40 × 20 × 40 | 16,79 → 8,88 | 1,91 → 0,50 | 5,36 → 2,62 | 9,45 → 5,70 |
| B6 потоп, сон и уровни | 14,08 → 8,51 | 1,12 → 0,38 | 3,93 → 2,34 | 8,93 → 5,73 |
| B12 малый объём воды | 6,77 → 3,98 | — | — | 1,67 → 1,09 |

В B5 серийными в Flow остаются остатки (1,05 мс), копия массы (0,33 мс) и возврат (0,37 мс). В B11 адаптивная вода при ускорении делает больше шагов (50,5 против 30,1 шаг/с), поэтому выигрыш тика там меньше (13,05 → 11,30 мс).";

    const string Block8 = @"### Решения по v0.7a (18 декабря 2026 г.)

- **Burst не используется.** Пакеты Burst, Collections и Jobs не подключаются, типы NativeArray, «окна» и плоские таблицы не вводятся. Данные остаются в обычных массивах C#. Потоки: Parallel.For по чанкам и цветам. Основание: решение пользователя; Burst не измерялся.
- **Параллельный режим выключен по умолчанию** и включается компонентом ParallelSwitch (параллельно, число потоков).
- **План v0.7b переопределён:** доводка потоков на обычном C# (распараллеливание серийных частей Flow, подбор числа потоков, тест точного совпадения режимов).
- **Целевой FPS по-прежнему не принят.**

### Открытые вопросы по v0.7a

- **T06 и D2 изменились после шага 5в.** Раньше: T06 16→7, пик дыма 18, D2 11673,714. После замены NormalizeMassPhase на версию с таблицами в stackalloc: 16→5, 17, 11604,782; значения стабильны с тех пор, в том числе в параллельном режиме. По тексту кода логика прохода не отличается, причина не установлена, откат не проверялся. Тесты сохранения массы проходят.
- **Нет теста точного совпадения** последовательного и параллельного режимов (побитное сравнение двух миров за сотни тиков). Пока подтверждено только совпадением T06, D2 и масс в F9. Редкие гонки не исключены, нужны повторные прогоны F9.
- **Всплеск A1.** В одном прогоне (00:47) в A1 была невязка −0,0002 при частоте воды 19,1…60,0 шаг/с, в других 0,0000. A1 адаптивный: число шагов воды зависит от измеренного времени. Причина отклонения не подтверждена.
- **Parallel.For создаёт мусор** на каждый вызов, поле gen0 в замерах может показывать единицы сборок.
- **Число потоков не подобрано:** проверен только вариант «авто» (до 8). Варианты 4, 8, 16 не измерялись.
- **Замеры только в редакторе,** итоговые цифры нужно повторить в сборке.";

    const string Block9 = @"**18 декабря 2026 г., редакция 1.13.** Зафиксирован отказ от Burst. Выполнены шаги 5а–5д и 6 версии v0.7a: подготовка потокобезопасности (воркеры, очереди пометок по чанку-источнику, разделение Flow на BeginFlow, FlowChunk, EndFlow) и параллельный режим на Parallel.For по цветам чанков, по умолчанию выключен. F9: PASS 34, FAIL 0, ошибок 0; ускорение тика в редакторе в 1,9–2,5 раза (B5: 16,79 → 8,88 мс). Открыто: причина смены T06 и D2 после шага 5в, тест точного совпадения режимов, подбор числа потоков, серийные части Flow.";

    [MenuItem("Tools/Паспорт: создать редакцию 1.13")]
    public static void Apply()
    {
        string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Паспорт");
        string src = Path.Combine(dir, SourceName);
        string dst = Path.Combine(dir, TargetName);
        if (!File.Exists(src))
        {
            Debug.LogError("Паспорт: не найден файл " + src);
            return;
        }

        string raw = File.ReadAllText(src, Encoding.UTF8);
        if (raw.Contains("Редакция 1.13"))
        {
            Debug.LogWarning("Паспорт: в файле уже есть редакция 1.13, изменения не вносились.");
            return;
        }

        string nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = new List<string>(raw.Replace("\r\n", "\n").Split('\n'));
        int ok = 0, miss = 0;

        Check(ReplaceText(lines,
            "**Редакция 1.12 · 17 декабря 2026 г. · Unity 6.6 · C#**",
            "**Редакция 1.13 · 18 декабря 2026 г. · Unity 6.6 (6000.6.12f1) · C#**"), "строка редакции", ref ok, ref miss);

        Check(ReplaceText(lines,
            "**Следующая версия:** v0.7a Parallel-ready core (решение 17 декабря: сначала подготовка ядра и потоки, затем физика на параллельном контракте, раздел 5).",
            "**В работе:** v0.7a Parallel-ready core, шаги 1–6 выполнены (раздел 5, «Статус v0.7a»); параллельный режим на обычном C# внедрён и по умолчанию выключен. **Следующая версия:** v0.7b (доводка потоков на обычном C# без Burst: серийные части Flow, подбор числа потоков, тест совпадения режимов), затем v0.7c."), "абзац «Следующая версия»", ref ok, ref miss);

        Check(ReplaceText(lines,
            "v0.7b (Burst и Jobs по фазам)",
            "v0.7b (доводка потоков на обычном C# без Burst: серийные части Flow, подбор числа потоков, тест совпадения режимов)"), "абзац «Ближайшее решение»", ref ok, ref miss);

        Check(ReplaceText(lines,
            "| p | системные рабочие потоки Unity Job System | Число потоков, доступных заданиям | определяется оборудованием |",
            "| p | ParallelThreads (SimulationManager), потоки .NET через Parallel.For | Число рабочих потоков симуляции; 0 = авто, не более 8 | 0 (авто), режим выключен по умолчанию |"), "строка параметра p", ref ok, ref miss);

        // Вставки с конца документа к началу, чтобы индексы не сдвигались
        Check(InsertAtSectionEnd(lines, "## 9", Block9), "журнал (раздел 9)", ref ok, ref miss);
        Check(InsertBeforeHeading(lines, "## 9", Block8), "решения (раздел 8)", ref ok, ref miss);
        Check(InsertBeforeHeading(lines, "## 7", Block6), "запись прогона (раздел 6)", ref ok, ref miss);
        Check(InsertBeforeHeading(lines, "## 6", Block5), "статус v0.7a (раздел 5)", ref ok, ref miss);

        File.WriteAllText(dst, string.Join(nl, lines), new UTF8Encoding(false));
        Debug.Log("Паспорт 1.13 создан: " + dst + ". Выполнено правок: " + ok + ", не найдено мест: " + miss + ".");
        AssetDatabase.Refresh();
    }

    static void Check(bool found, string what, ref int ok, ref int miss)
    {
        if (found) { ok++; return; }
        miss++;
        Debug.LogWarning("Паспорт: не найдено место для правки: " + what);
    }

    static bool ReplaceText(List<string> lines, string oldText, string newText)
    {
        bool found = false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Contains(oldText))
            {
                lines[i] = lines[i].Replace(oldText, newText);
                found = true;
            }
        }
        return found;
    }

    static string[] ToLines(string block)
    {
        return block.Replace("\r\n", "\n").Split('\n');
    }

    // Вставить блок перед первым заголовком второго уровня, начинающимся с prefix
    static bool InsertBeforeHeading(List<string> lines, string prefix, string block)
    {
        int idx = FindHeading(lines, prefix);
        if (idx < 0) return false;
        InsertBlock(lines, idx, block);
        return true;
    }

    // Вставить блок в конец раздела: перед следующим заголовком второго уровня или в конец файла
    static bool InsertAtSectionEnd(List<string> lines, string prefix, string block)
    {
        int idx = FindHeading(lines, prefix);
        if (idx < 0) return false;
        int next = lines.Count;
        for (int i = idx + 1; i < lines.Count; i++)
        {
            if (lines[i].StartsWith("## ")) { next = i; break; }
        }
        if (next == lines.Count)
        {
            while (next > idx + 1 && lines[next - 1].Trim().Length == 0) next--;
        }
        InsertBlock(lines, next, block);
        return true;
    }

    static int FindHeading(List<string> lines, string prefix)
    {
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].StartsWith(prefix)) return i;
        return -1;
    }

    static void InsertBlock(List<string> lines, int idx, string block)
    {
        var ins = new List<string>();
        ins.Add("");
        ins.AddRange(ToLines(block));
        ins.Add("");
        lines.InsertRange(idx, ins);
    }
}