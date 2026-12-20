using UnityEditor;
using UnityEngine;
using CellRules;

[CustomPropertyDrawer(typeof(FunctionNameAttribute))]
public class FunctionNameDrawer : PropertyDrawer
{
    public override float GetPropertyHeight(SerializedProperty p, GUIContent l)
    {
        return EditorGUIUtility.singleLineHeight * 2f + 4f;
    }

    public override void OnGUI(Rect r, SerializedProperty p, GUIContent l)
    {
        string name = p.stringValue;
        bool empty = string.IsNullOrEmpty(name);
        FuncInfo f = null;
        bool ok = !empty && RuleBook.TryGetFn(name, out f);

        var line = new Rect(r.x, r.y, r.width, EditorGUIUtility.singleLineHeight);
        var old = GUI.backgroundColor;
        if (!empty && !ok) GUI.backgroundColor = new Color(1f, 0.35f, 0.35f);
        EditorGUI.PropertyField(line, p, l);
        GUI.backgroundColor = old;

        var info = new Rect(r.x, r.y + line.height + 2f, r.width, line.height);
        var style = new GUIStyle(EditorStyles.miniLabel);
        string text;
        if (empty) text = "(функция не задана)";
        else if (ok)
        {
            var ps = new string[f.paramNames.Length];
            for (int k = 0; k < ps.Length; k++) ps[k] = f.paramNames[k] + " = " + f.defaults[k];
            text = f.name + "(" + string.Join(", ", ps) + ")";
        }
        else
        {
            text = "Неизвестная функция: " + name;
            style.normal.textColor = new Color(1f, 0.3f, 0.3f);
        }
        EditorGUI.LabelField(info, text, style);
    }
}