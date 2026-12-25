using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomPropertyDrawer(typeof(PowerLineSettings))]
public sealed class PowerLineSettingsDrawer : PropertyDrawer
{
    static float Row => EditorGUIUtility.singleLineHeight+EditorGUIUtility.standardVerticalSpacing;
    public override float GetPropertyHeight(SerializedProperty property,GUIContent label) =>
        (property.isExpanded ? 12 : 1)*Row-EditorGUIUtility.standardVerticalSpacing;

    public override void OnGUI(Rect rect,SerializedProperty property,GUIContent label)
    {
        var line=new Rect(rect.x,rect.y,rect.width,EditorGUIUtility.singleLineHeight);
        label=new GUIContent("Линии электропередачи",property.tooltip);
        property.isExpanded=EditorGUI.Foldout(line,property.isExpanded,label,true);
        if (!property.isExpanded) return;
        var library=property.serializedObject.FindProperty(nameof(WorldController.library)).objectReferenceValue as MaterialLibrary;
        using var indent=new EditorGUI.IndentLevelScope();
        var enabled=Field(nameof(PowerLineSettings.enabled),"Строить ЛЭП");
        using var disabled=new EditorGUI.DisabledScope(!enabled.boolValue && !enabled.hasMultipleDifferentValues);
        Field(nameof(PowerLineSettings.height),"Высота опоры, кл.");
        var follow=Field(nameof(PowerLineSettings.followPlots),"По границам участков");
        using (new EditorGUI.DisabledScope(follow.boolValue && !follow.hasMultipleDifferentValues))
            Field(nameof(PowerLineSettings.step),"Шаг опор, кл.");
        var count=Field(nameof(PowerLineSettings.count),"Проводов на опоре");
        using (new EditorGUI.DisabledScope(count.intValue==1 && !count.hasMultipleDifferentValues))
            Field(nameof(PowerLineSettings.spacing),"Между проводами, кл.");
        Field(nameof(PowerLineSettings.minSag),"Мин. провис, %");
        Field(nameof(PowerLineSettings.maxSag),"Макс. провис, %");
        Material(nameof(PowerLineSettings.wireId),"Провод",MatKind.Cloth);
        Material(nameof(PowerLineSettings.poleId),"Опора и поперечина",MatKind.Solid);
        Material(nameof(PowerLineSettings.insulatorId),"Изолятор",MatKind.Solid);

        SerializedProperty Field(string name,string title)
        {
            var field=property.FindPropertyRelative(name);
            line.y+=Row;
            EditorGUI.PropertyField(line,field,new GUIContent(title,field.tooltip));
            return field;
        }

        void Material(string name,string title,MatKind kind)
        {
            var field=property.FindPropertyRelative(name);
            var ids=new List<int>();
            var names=new List<GUIContent>();
            if (library)
                for (int id=1;id<library.materials.Count;id++)
                    if (PowerLineSettings.Matches(library,id,kind))
                    {
                        ids.Add(id);
                        names.Add(new GUIContent($"{library.materials[id].name}  (#{id})"));
                    }
            if (!ids.Contains(field.intValue))
            {
                ids.Insert(0,field.intValue);
                names.Insert(0,new GUIContent($"Недоступен материал #{field.intValue}"));
            }
            line.y+=Row;
            EditorGUI.IntPopup(line,field,names.ToArray(),ids.ToArray(),new GUIContent(title));
        }
    }
}
