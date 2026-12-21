using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    static readonly string[] PlaneNames = { "YZ", "XZ", "XY" };
    static readonly Color[] AxisColors = { Color.red, Color.green, Color.blue };
    [SerializeField] bool planeOnly, allPlanes;
    Vector3 Layers => new Vector3(layerX, layerY, layerZ);
    char AxisName => "XYZ"[planeAxis];

    void SetPlaneView(int axis)
    {
        if (!anchor.HasValue) planeAxis = axis;
        yaw = axis == 0 ? 90 : 0;
        pitch = axis == 1 ? 90 : 0;
    }

    void SelectPlane(int axis)
    {
        if (planeAxis == axis) return;
        anchor = null;
        planeAxis = axis;
        var forward = Quaternion.Euler(pitch, yaw, 0) * Vector3.forward;
        if (Mathf.Abs(forward[axis]) < .001f) SetPlaneView(axis);
    }

    void PlaneControls()
    {
        GUILayout.Space(6);
        GUILayout.Label("Рабочая плоскость", EditorStyles.boldLabel);
        SelectPlane(GUILayout.Toolbar(planeAxis, PlaneNames));
        GUILayout.BeginHorizontal();
        var layers = Layers;
        layers[planeAxis] = EditorGUILayout.DelayedFloatField($"{AxisName} (клетки мира)", layers[planeAxis]);
        if (GUILayout.Button("−", GUILayout.Width(24))) layers[planeAxis] -= 1f / Grid;
        if (GUILayout.Button("+", GUILayout.Width(24))) layers[planeAxis] += 1f / Grid;
        GUILayout.EndHorizontal();
        if (layers[planeAxis] != Layers[planeAxis])
        {
            anchor = null;
            layerX = layers.x;
            layerY = layers.y;
            layerZ = layers.z;
        }
        planeOnly = EditorGUILayout.ToggleLeft("Только сетка, игнорировать грани", planeOnly);
        allPlanes = EditorGUILayout.ToggleLeft("Показать все три сетки", allPlanes);
    }

    static bool IntersectLayer(Ray ray, int axis, float layer, out float distance)
    {
        distance = 0;
        if (Mathf.Abs(ray.direction[axis]) < .0001f) return false;
        distance = (layer - ray.origin[axis]) / ray.direction[axis];
        return distance >= 0;
    }

    void DrawWorkGrid(Rect rect, float unit, int axis, float layer, bool active)
    {
        float extent = Mathf.Max(1, Mathf.Ceil(zoom * Mathf.Max(1.5f, rect.width / rect.height)));
        float step = Mathf.Max(1f, Mathf.Ceil(extent * Grid / 100f)) / Grid;
        float width = Mathf.Min(unit * (active ? .9f : .45f), step * .12f);
        var col = active ? new Color(.36f,.4f,.46f) : new Color(.21f,.23f,.27f);
        for (int family = 0; family < 2; family++)
        {
            int along = (axis + 1 + family) % 3;
            int across = 3 - axis - along;
            Vector3 center = Vector3.zero;
            center[axis] = layer;
            center[along] = Mathf.Round(pivot[along]);
            Vector3 size = Vector3.one * width;
            size[along] = 2 * extent;
            float mid = Mathf.Round(pivot[across]);
            int first = Mathf.CeilToInt((mid - extent) / step);
            for (int i = 0; i <= 201; i++)
            {
                center[across] = (first + i) * step;
                if (center[across] > mid + extent) break;
                DrawBox(center, size, active && first + i == 0 ? AxisColors[along] : col);
            }
        }
    }
}
