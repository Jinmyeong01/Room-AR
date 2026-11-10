using UnityEditor;
using UnityEngine;
public static class UIAssets
{
    public static void Prepare()
    {
        const string path = "Assets/Resources/FurnitureMaterial.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(path) == null) {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) throw new System.Exception("URP Lit shader unavailable");
            AssetDatabase.CreateAsset(new Material(shader), path);
            AssetDatabase.SaveAssets();
        }
    }
}
