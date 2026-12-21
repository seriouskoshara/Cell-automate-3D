using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public partial class BlockModelWindow
{
    [SerializeField] bool useWedge;
    [SerializeField] Vector3Int wedgeNormal = new Vector3Int(1,1,0);
    Mesh wedgeMesh;

    void BlockGeometryControls()
    {
        EditorGUI.BeginChangeCheck();
        useWedge = GUILayout.Toolbar(useWedge ? 1 : 0, new[] {"Куб", "Клин ½"}) == 1;
        if (useWedge)
        {
            if (wedgeNormal.sqrMagnitude != 2) wedgeNormal = new Vector3Int(1,1,0);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < 3; i++)
                if (GUILayout.Button("XYZ"[i] + " +90°"))
                {
                    var b = new BlockModel.Block { slope = wedgeNormal };
                    b.Turn(i);
                    wedgeNormal = b.slope;
                }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Противоположная половина")) wedgeNormal = -wedgeNormal;
            string direction = "";
            for (int i = 0; i < 3; i++)
                if (wedgeNormal[i] != 0) direction += (wedgeNormal[i] > 0 ? "+" : "−") + "XYZ"[i] + " ";
            GUILayout.Label("Скос наружу: " + direction);
        }
        if (EditorGUI.EndChangeCheck()) anchor = null;
    }

    // Canonical half cube x+y <= 0. Separate faces give hard edges.
    static Mesh CreateWedgeMesh()
    {
        var v = new[] {
            new Vector3(-.5f,-.5f,-.5f), new Vector3(.5f,-.5f,-.5f), new Vector3(-.5f,.5f,-.5f),
            new Vector3(-.5f,-.5f,.5f), new Vector3(.5f,-.5f,.5f), new Vector3(-.5f,.5f,.5f)
        };
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        void Face(params int[] corners)
        {
            int first = vertices.Count;
            foreach (int i in corners) vertices.Add(v[i]);
            for (int k = 2; k < corners.Length; k++)
            {
                triangles.Add(first);
                triangles.Add(first + k - 1);
                triangles.Add(first + k);
            }
        }
        Face(0,2,1);
        Face(3,4,5);
        Face(0,1,4,3);
        Face(0,3,5,2);
        Face(1,2,5,4);
        var mesh = new Mesh { name = "Block wedge", hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Quaternion WedgeRotation(Vector3Int normal)
    {
        int first = normal.x == 0 ? 1 : 0;
        var x = Vector3.zero;
        x[first] = normal[first];
        var y = (Vector3)normal - x;
        return Quaternion.LookRotation(Vector3.Cross(x, y), y);
    }

    void DrawBlock(BlockModel.Block b, Color color, Matrix4x4 pose)
    {
        if (b.IsWedge && !wedgeMesh) wedgeMesh = CreateWedgeMesh();
        var rotation = b.IsWedge ? WedgeRotation(b.slope) : Quaternion.identity;
        props.SetColor("_Color", color);
        preview.DrawMesh(b.IsWedge ? wedgeMesh : cube,
            pose * Matrix4x4.TRS(b.Box.center, rotation, b.Box.size), solid, 0, props);
    }
}
