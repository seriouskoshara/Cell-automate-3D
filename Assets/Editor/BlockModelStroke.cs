using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    int strokeControl, strokeAxis;
    Plane strokePlane;
    float strokeMin;
    Ray lastRay;
    bool connected, recorded;
    readonly List<BlockModel.Block> original = new List<BlockModel.Block>();
    readonly HashSet<int> touched = new HashSet<int>();

    void OnLostFocus() => EndStroke();

    void EndStroke()
    {
        if (strokeControl == 0) return;
        if (GUIUtility.hotControl == strokeControl) GUIUtility.hotControl = 0;
        strokeControl = 0;
        original.Clear();
        touched.Clear();
        Repaint();
    }

    void RecordStroke()
    {
        if (recorded) return;
        Undo.RegisterCompleteObjectUndo(model, tool == 0 ? "Штрих кисти" : tool == 1 ? "Покраска" : "Ластик");
        recorded = true;
    }

    void BeginStroke(int id, Ray ray, int axis, Vector3 contact, BlockModel.Block first)
    {
        GUI.FocusControl(null);
        GUIUtility.hotControl = strokeControl = id;
        recorded = false;
        connected = false;
        strokeAxis = axis;
        strokeMin = first.min[axis];
        var normal = Vector3.zero;
        normal[axis] = 1;
        strokePlane = new Plane(normal, contact);
        if (tool == 0) Stamp(first);
        else
        {
            original.AddRange(model.blocks);
            SampleSurface(ray);
            CommitSurface();
        }
        lastRay = ray;
        connected = true;
        Event.current.Use();
        Repaint();
    }

    bool ContinueStroke(Ray ray, bool inside, float unit)
    {
        if (strokeControl == 0) return false;
        var e = Event.current;
        if (GUIUtility.hotControl != strokeControl || e.type == EventType.Ignore)
        {
            EndStroke();
            return false;
        }
        if (e.button != 0 || (e.type != EventType.MouseDrag && e.type != EventType.MouseUp)) return false;
        if (inside && (!connected || ray.origin != lastRay.origin))
        {
            if (!connected) lastRay = ray;
            if (tool == 0)
            {
                if (strokePlane.Raycast(lastRay, out float a) && strokePlane.Raycast(ray, out float b))
                    PaintSegment(lastRay.GetPoint(a), ray.GetPoint(b));
            }
            else
            {
                int before = touched.Count;
                int count = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(lastRay.origin, ray.origin) / unit), 1, 4096);
                for (int i = 1; i <= count; i++)
                    SampleSurface(new Ray(Vector3.Lerp(lastRay.origin, ray.origin, (float)i / count), ray.direction));
                if (before != touched.Count) CommitSurface();
            }
            lastRay = ray;
        }
        connected = inside;
        if (e.type == EventType.MouseUp) EndStroke();
        e.Use();
        Repaint();
        return true;
    }

    void PaintSegment(Vector3 from, Vector3 to)
    {
        var delta = (to - from) * Grid;
        int count = Mathf.Clamp(Mathf.CeilToInt(delta.magnitude), 1, BlockShapes.Limit);
        for (int i = 1; i <= count; i++)
        {
            var b = BlockModel.At(Vector3.Lerp(from, to, (float)i / count), Grid, brush, materialId);
            b.min[strokeAxis] = strokeMin;
            Stamp(b);
        }
    }

    void Stamp(BlockModel.Block b)
    {
        b.partId = activePart;
        b.houseFinish=PropColor;
        b.slope = useWedge ? wedgeNormal : Vector3Int.zero;
        var twin = mirror == 0 ? b : b.Reflected(mirror - 1, mirrorPlane);
        if (!Visible(b) || !Visible(twin)) return;
        if (mirror == 0 ? !model.CanPlace(b) : !model.CanPlacePair(b, twin, mirror - 1)) return;
        RecordStroke();
        model.blocks.Add(b);
        if (!b.SameVolume(twin)) model.blocks.Add(twin);
        EditorUtility.SetDirty(model);
    }

    // Hit-test the original surface so repeated samples never drill through a layer.
    void SampleSurface(Ray ray)
    {
        int hit = -1;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < original.Count; i++)
            if (Visible(original[i]) && original[i].Hit(ray, out float d) && d < nearest)
            { nearest = d; hit = i; }
        if (hit < 0 || !touched.Add(hit) || mirror == 0) return;
        var twin = original[hit].Reflected(mirror - 1, mirrorPlane);
        for (int i = 0; i < original.Count; i++)
            if (Visible(original[i]) && original[i].SameVolume(twin)) { touched.Add(i); break; }
    }

    void CommitSurface()
    {
        if (touched.Count == 0) return;
        RecordStroke();
        model.blocks.Clear();
        for (int i = 0; i < original.Count; i++)
        {
            var b = original[i];
            if (touched.Contains(i))
            {
                if (tool == 2) continue;
                b.materialId = materialId;
                b.houseFinish=PropColor;
            }
            model.blocks.Add(b);
        }
        EditorUtility.SetDirty(model);
    }
}



