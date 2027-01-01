using System;
using UnityEditor;
using UnityEngine;

// Предпросмотр без входа в Play Mode и без изменений в открытой сцене.
public sealed class WorldMapWindow : EditorWindow
{
    [SerializeField] int seed=777,occupied=55;
    [SerializeField] bool impact=true;
    WorldMapView map;
    string error;

    [MenuItem("Tools/Cell Automate 3D/Карта мира")]
    static void ShowMap()
    {
        var window=GetWindow<WorldMapWindow>("Карта мира");
        window.FromScene();
        window.Build();
    }

    void OnEnable()
    {
        minSize=new Vector2(660,420);
        wantsMouseMove=true;
    }

    void FromScene()
    {
        var scene=FindAnyObjectByType<WorldController>();
        if (!scene) return;
        seed=scene.seed;
        occupied=scene.occupiedPercent;
        impact=scene.settlement!=SettlementMode.Village;
    }

    void Build()
    {
        map?.Dispose();
        map=null;
        error=null;
        try
        {
            var owner=FindAnyObjectByType<WorldController>();
            var library=owner && owner.library ? owner.library :
                AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
            if (!library) throw new InvalidOperationException("Не найдена библиотека материалов");
            map=WorldMapView.Preview(library,owner ? owner.houseModels : null,seed,impact,
                occupied,owner ? owner.voxelSize : .25f,owner ? owner.playerDiameterCells : 5,
                owner ? owner.powerLines : null,owner?owner.villageCatalog:null,owner?owner.estates:null);
        }
        catch (Exception ex) { error=ex.Message; }
        Repaint();
    }

    void OnDisable() { map?.Dispose(); map=null; }
    void OnInspectorUpdate() => Repaint();
    void Update() { if (map?.Busy==true) Repaint(); }

    void OnGUI()
    {
        if (map==null && error==null) Build();
        GUILayout.BeginHorizontal(EditorStyles.toolbar);
        GUILayout.Label("Деревня    Семя",GUILayout.Width(100));
        EditorGUI.BeginChangeCheck();
        seed=EditorGUILayout.DelayedIntField(seed,GUILayout.Width(105));
        GUILayout.Label("Обжито, %",GUILayout.Width(72));
        occupied=Mathf.Clamp(EditorGUILayout.DelayedIntField(occupied,GUILayout.Width(40)),15,85);
        impact=GUILayout.Toggle(impact,"После падения",EditorStyles.toolbarButton,GUILayout.Width(114));
        bool rebuild=EditorGUI.EndChangeCheck();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Новое семя",EditorStyles.toolbarButton))
        {
            GUI.FocusControl(null);
            seed=Guid.NewGuid().GetHashCode() & int.MaxValue;
            rebuild=true;
        }
        if (GUILayout.Button("Из сцены",EditorStyles.toolbarButton)) { FromScene(); rebuild=true; }
        if (GUILayout.Button("Обновить",EditorStyles.toolbarButton)) rebuild=true;
        GUILayout.EndHorizontal();
        if (rebuild) Build();
        if (error!=null) EditorGUILayout.HelpBox(error,MessageType.Warning);
        else map.Draw(new Rect(0,24,position.width,position.height-24),false);
        if (Event.current.type==EventType.MouseMove || Event.current.type==EventType.Used) Repaint();
    }
}
