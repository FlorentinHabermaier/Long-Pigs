using UnityEditor;
using UnityEngine;

/// <summary>
/// UI 1.0: imports every texture under <c>Assets/Resources/UI/</c> as a single UI sprite (no mipmaps, no NPOT rescale,
/// clamp, uncompressed, alpha is transparency) and gives the 9-slice sprites their borders: art from the
/// <see cref="LPSprites"/> table, generated sprites (<c>UI/Generated/</c>) from
/// <see cref="LPGeneratedSprites.Border"/>.
/// Bump <see cref="GetVersion"/> to force a reimport of every UI texture, or use the menu
/// "Long Pigs/UI/Reimport UI sprites".
/// </summary>
public class LPSpriteImporter : AssetPostprocessor
{
    private const string Root = "Assets/Resources/UI/";

    public override uint GetVersion() => 1;

    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace('\\', '/');
        if (!path.StartsWith(Root)) return;

        var ti = assetImporter as TextureImporter;
        if (ti == null) return;

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.mipmapEnabled = false;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Bilinear;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = true;
        ti.sRGBTexture = true;
        ti.isReadable = false;
        ti.maxTextureSize = 2048;
        ti.textureCompression = TextureImporterCompression.Uncompressed;

        // Full-rect meshes: required for clean 9-slicing, and cheap for these few quads.
        var settings = new TextureImporterSettings();
        ti.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        settings.spriteAlignment = (int)SpriteAlignment.Center;
        ti.SetTextureSettings(settings);

        ti.spriteBorder = BorderFor(path);
    }

    /// <summary>(L, B, R, T) native px of the texture at <paramref name="path"/> (zero = drawn Simple).</summary>
    private static Vector4 BorderFor(string path)
    {
        string rel = path.Substring(Root.Length);
        int dot = rel.LastIndexOf('.');
        if (dot >= 0) rel = rel.Substring(0, dot);
        const string generated = LPGeneratedSprites.ResourcesFolder + "/";
        string uiRel = "UI/" + rel;
        return uiRel.StartsWith(generated) ? LPGeneratedSprites.Border(uiRel.Substring(generated.Length)) : LPSprites.Border(rel);
    }

    [MenuItem("Long Pigs/UI/Reimport UI sprites")]
    private static void ReimportAll()
    {
        AssetDatabase.ImportAsset("Assets/Resources/UI", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        Debug.Log("[LPSpriteImporter] Reimported Assets/Resources/UI");
    }
}
