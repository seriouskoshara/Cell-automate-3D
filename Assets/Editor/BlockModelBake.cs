using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    readonly Dictionary<int, Mesh> baked = new Dictionary<int, Mesh>();
    Material surfaceMaterial;
    int originalCount, bakedCount, bakedVertices;
    bool meshReady, compareOriginal;
    int bakedVersion, paletteVersion;

    bool FastResidentPreview()
    {
        if(!model.residentGrid || cutMode!=0 || studio>=6 || tool==3 || (studio==3 && compareOriginal))
            return false;
        int version=EditorUtility.GetDirtyCount(model);
        int palette=model.library ? EditorUtility.GetDirtyCount(model.library) : 0;
        if(!meshReady || version!=bakedVersion || palette!=paletteVersion)
        {
            BakePreview();
            bakedVersion=version;
            paletteVersion=palette;
        }
        return surfaceMaterial;
    }
    Vector2 meshScroll;

    void ReleaseMeshes()
    {
        foreach (var mesh in baked.Values) if (mesh) DestroyImmediate(mesh);
        baked.Clear();
        if (surfaceMaterial) DestroyImmediate(surfaceMaterial);
        meshReady = false;
    }

    void BakePreview()
    {
        ReleaseMeshes();
        var shader = model.residentGrid ? Shader.Find("Hidden/ResidentPortrait") : Resources.Load<Shader>("BlockSurface");
        if (shader) surfaceMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        originalCount = bakedCount = bakedVertices = 0;
        var ids = new HashSet<int>();
        foreach (var b in model.blocks) ids.Add(b.partId);
        foreach (int id in ids)
        {
            var mesh = BlockModelMesh.Build(model, id, out int triangles);
            if (!mesh) continue;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            baked[id] = mesh;
            originalCount += triangles;
            bakedCount += (int)mesh.GetIndexCount(0) / 3;
            bakedVertices += mesh.vertexCount;
        }
        meshReady = true;
    }

    void MeshControls()
    {
        meshScroll = GUILayout.BeginScrollView(meshScroll);
        if (GUILayout.Button("Пересобрать меши") || !meshReady) BakePreview();
        GUILayout.Label("Основная модель", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Мешей", baked.Count.ToString());
        EditorGUILayout.LabelField("Вершин", bakedVertices.ToString());
        EditorGUILayout.LabelField("Треугольников", $"{originalCount} → {bakedCount}");
        if (!surfaceMaterial) EditorGUILayout.HelpBox("Не найден шейдер BlockSurface.", MessageType.Warning);
        compareOriginal = EditorGUILayout.ToggleLeft("Сравнить с исходными блоками", compareOriginal);
        foreach (var pair in baked)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(model.GetPart(pair.Key)?.name ?? "Основа");
            GUILayout.Label((pair.Value.GetIndexCount(0)/3) + " тр.");
            if (GUILayout.Button("Экспорт", GUILayout.Width(75)))
            {
                string path = EditorUtility.SaveFilePanelInProject("Копия меша", model.name + "_" + pair.Key, "asset", "");
                if (!string.IsNullOrEmpty(path))
                {
                    var copy = Instantiate(pair.Value);
                    copy.hideFlags = HideFlags.None;
                    AssetDatabase.CreateAsset(copy, AssetDatabase.GenerateUniqueAssetPath(path));
                }
            }
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
    }

    void DrawBaked()
    {
        foreach (var pair in baked)
            if (PartVisible(pair.Key))
                preview.DrawMesh(pair.Value, poses.TryGetValue(pair.Key, out var matrix) ? matrix : Matrix4x4.identity,
                    surfaceMaterial, 0);
    }
}
