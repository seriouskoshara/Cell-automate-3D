using System.Collections.Generic;
using UnityEngine;

// Внешний вид створки сохраняет мелкие блоки модели. После разрушения тело рисуется вокселями.
public sealed class FurnitureDoorVisual : MonoBehaviour
{
    readonly List<Mesh> meshes = new List<Mesh>();
    Material material;

    public bool Build(BlockModel model)
    {
        var shader = Resources.Load<Shader>("BlockSurface");
        if (shader == null) return false;
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        var parts = new HashSet<int>();
        foreach (var b in model.blocks) parts.Add(b.partId);
        foreach (int id in parts)
        {
            var mesh = BlockModelMesh.Build(model, id, out _);
            if (mesh == null) continue;
            mesh.hideFlags = HideFlags.HideAndDontSave;
            meshes.Add(mesh);
            var child = new GameObject("Геометрия створки");
            child.transform.SetParent(transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
        }
        return meshes.Count > 0;
    }

    void OnDestroy()
    {
        foreach (var mesh in meshes) if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
    }
}
