using System.Collections.Generic;

// Прочность материалов. Значения из MatDef (strength, indestructible) заполняются реестром при сборке.
// Если в MatDef прочность не задана (0), берётся значение по имени из таблицы по умолчанию.
// 0 или нет записи у Powder/Liquid: разрушается сразу. Нет записи у Solid: DefaultSolid.
// PositiveInfinity: неразрушаем.
public static class MaterialStrength
{
    public const float DefaultSolid = 10f;

    static readonly Dictionary<string, float> defaults = new Dictionary<string, float>
    {
        { "Dirt", 3f },
        { "Ice", 6f },
        { "FrozenWater", 6f },
        { "Wood", 8f },
        { "Stone", 25f },
        { "Bedrock", float.PositiveInfinity },
    };

    // Значения, заданные в библиотеке (MatDef). Заполняет MaterialRegistry.Build
    static readonly Dictionary<string, float> custom = new Dictionary<string, float>();

    public static void ClearCustom() { custom.Clear(); }

    public static void SetCustom(string name, float value)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (value > 0f) custom[name] = value;
        else custom.Remove(name);
    }

    public static float Get(string name, MatKind kind)
    {
        float v;
        if (!string.IsNullOrEmpty(name))
        {
            if (custom.TryGetValue(name, out v)) return v;
            if (defaults.TryGetValue(name, out v)) return v;
        }
        return kind == MatKind.Solid ? DefaultSolid : 0f;
    }
}