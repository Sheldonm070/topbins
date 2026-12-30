#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

// Sets the TopBins icon as the game's icon (replaces the Unity default). Runs once on its own,
// and any time from the menu: SpotKick > Apply TopBins Icon.
public static class ApplyTopBinsIcon
{
    const string IconPath = "Assets/Textures/TopBins_Icon.png";
    const string DoneKey = "TopBins.IconApplied";

    [InitializeOnLoadMethod]
    static void Auto()
    {
        if (EditorPrefs.GetBool(DoneKey, false)) return;
        EditorApplication.delayCall += () => { if (Apply()) EditorPrefs.SetBool(DoneKey, true); };
    }

    [MenuItem("SpotKick/Apply TopBins Icon")]
    static void Menu()
    {
        if (Apply()) Debug.Log("TopBins: game icon set.");
    }

    static bool Apply()
    {
        TextureImporter imp = AssetImporter.GetAtPath(IconPath) as TextureImporter;
        if (imp == null) { Debug.LogWarning("TopBins: icon not found at " + IconPath); return false; }
        if (imp.textureType != TextureImporterType.Default || !imp.alphaIsTransparency)
        {
            imp.textureType = TextureImporterType.Default;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
        }
        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(IconPath);
        if (tex == null) return false;
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { tex }, IconKind.Application);   // the default icon for every platform
        AssetDatabase.SaveAssets();
        return true;
    }
}
#endif
