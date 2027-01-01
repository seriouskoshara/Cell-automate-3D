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
            // Предметы в Resources уже доступны для редактирования по отдельности.
            if (role == BlockModel.HouseRole.None || role>=BlockModel.HouseRole.Cup) continue;
            for (int i=0; i<HouseFurniture.Variants(role); i++)
            {
                var model = HouseFurniture.Create(library,role,i);
                AssetDatabase.CreateAsset(model, folder + "/" + model.name + ".asset");
            }
        }
        AssetDatabase.SaveAssets();
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folder);
    }
}
