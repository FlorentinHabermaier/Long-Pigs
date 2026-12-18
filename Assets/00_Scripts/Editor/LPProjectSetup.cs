using UnityEditor;
using UnityEngine;

/// <summary>
/// One-click asset refresh: force-reimports the models (<see cref="LPModelImporter"/>) and the UI sprites
/// (<see cref="LPSpriteImporter"/>). The UI itself is not touched: it lives in the prefabs under Assets/03_Prefabs/UI and
/// in Game.unity and is edited in the Unity editor.
/// </summary>
public static class LPProjectSetup
{
    [MenuItem("Long Pigs/Setup Project (reimport assets)", priority = 0)]
    private static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Long Pigs", "Stop play mode first.", "OK");
            return;
        }
        Debug.Log("[LPProjectSetup] Reimporting models and UI sprites...");
        AssetDatabase.ImportAsset("Assets/Resources/Models/Textures", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/Resources/Models", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/Resources/UI", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        Debug.Log("[LPProjectSetup] Done.");
    }
}
