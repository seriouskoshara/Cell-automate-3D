using UnityEditor;
using UnityEngine;

public static class HouseExamples
{
    [MenuItem("Tools/Cell Automate 3D/Создать образцы мебели")]
    static void Create()
    {
        var library = AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/Мебель");
        string folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(path)));
        foreach (BlockModel.HouseRole role in System.Enum.GetValues(typeof(BlockModel.HouseRole)))
        {
            if (role == BlockModel.HouseRole.None) continue;
            for (int i=0; i<2; i++)
            {
                var model = HouseFurniture.Create(library,role,i);
                AssetDatabase.CreateAsset(model, folder + "/" + model.name + ".asset");
            }
        }
        AssetDatabase.SaveAssets();
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
    }
}
