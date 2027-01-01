using UnityEditor;
using UnityEngine;

public sealed class MutationRangeWindow : EditorWindow
{
    MutationRange range;
    double last;
    [MenuItem("Tools/Cell Automate 3D/Полигон мутаций")]
    static void Open()
    {
        var window=GetWindow<MutationRangeWindow>("Полигон мутаций");
        window.minSize=new Vector2(940,610);
        window.Show();
    }
    void OnGUI()
    {
        range??=new MutationRange(AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/ТОЗ-БМ.asset"),
            AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset"));
        range.Draw(new Rect(0,0,position.width,position.height));
    }
    void Update()
    {
        double now=EditorApplication.timeSinceStartup;
        if(range!=null && now-last>.025)
        {
            bool animate=range.Playing;
            range.Tick(Mathf.Min(.1f,(float)(now-last)));
            if(animate || range.Playing) Repaint();
            last=now;
        }
    }
    void OnDisable(){range?.Dispose();range=null;}
}
