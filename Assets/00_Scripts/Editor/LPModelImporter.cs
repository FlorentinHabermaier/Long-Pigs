using UnityEditor;
using UnityEngine;

/// <summary>
/// Import settings for the stylised Blender models under <c>Assets/Resources/Models/</c> (Pen, Harvestry, Butchery,
/// FeedStore, Dispatchery, ConveyorStraight / Conveyor, ConveyorCurveLeft / ConveyorCurveRight, LongPig, Props) and
/// their painted albedo atlases under <c>Assets/Resources/Models/Textures/&lt;Id&gt;_Albedo.png</c>.
///
/// Models: meshes only (no cameras / lights / colliders / animation), axis conversion baked in, 1 Blender metre =
/// 1 Unity unit, blend shapes on (LongPig: Obese, Starved). Materials come from the FBX material description (URP Lit,
/// embedded in the model asset) and find their texture through the relative path "Textures/&lt;Id&gt;_Albedo.png" the
/// FBX stores, else by name searching up the folders. <see cref="OnPostprocessMaterial"/> then makes them neutral:
/// white base colour (the atlas carries all colour), low smoothness, no specular highlight.
/// If the link still fails, <see cref="ModelLibrary"/> assigns the atlas at runtime (one shared material per asset).
///
/// Textures: sRGB colour, mipmaps, trilinear + light anisotropic filtering, clamp (atlases), max 2048, high-quality
/// compression (BC7 on desktop), so the painted views keep their detail.
///
/// Bump <see cref="GetVersion"/> (or use "Long Pigs/Reimport 3D models") after changing anything here.
/// </summary>
public class LPModelImporter : AssetPostprocessor
{
    private const string Root = "Assets/Resources/Models/";
    private const string TextureRoot = "Assets/Resources/Models/Textures/";

    public override uint GetVersion() => 2;

    private static bool IsModel(string path) =>
        path.StartsWith(Root) && path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase);

    private void OnPreprocessModel()
    {
        string path = assetPath.Replace('\\', '/');
        if (!IsModel(path)) return;

        var mi = assetImporter as ModelImporter;
        if (mi == null) return;

        mi.importCameras = false;
        mi.importLights = false;
        mi.importVisibility = true;
        mi.importAnimation = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.importBlendShapes = true;
        mi.addCollider = false;
        mi.isReadable = false;
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.bakeAxisConversion = true;
        mi.importNormals = ModelImporterNormals.Import;

        // Materials from the FBX description (URP Lit with _BaseMap), kept inside the model asset; textures resolve via
        // the stored relative path first, then by file name in the folders above (Models/Textures is found that way).
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        mi.materialName = ModelImporterMaterialName.BasedOnMaterialName;
        mi.materialSearch = ModelImporterMaterialSearch.RecursiveUp;
    }

    /// <summary>Neutral look for the textured LP_ materials: the atlas is the colour, untinted and matte.</summary>
    private void OnPostprocessMaterial(Material material)
    {
        string path = assetPath.Replace('\\', '/');
        if (!IsModel(path) || material == null) return;
        if (!material.name.StartsWith("LP_")) return;

        bool hasBaseMap = material.HasProperty("_BaseMap");
        Texture tex = hasBaseMap ? material.GetTexture("_BaseMap") : null;
        if (tex == null && hasBaseMap)
        {
            // The description did not resolve the texture: link the atlas by naming convention (if it is imported).
            string id = TextureIdFor(material.name);
            if (id != null)
            {
                string texPath = TextureRoot + id + "_Albedo.png";
                context.DependsOnSourceAsset(texPath);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                if (tex != null) material.SetTexture("_BaseMap", tex);
            }
        }
        if (tex == null) return; // flat-colour material (e.g. the Props floor): leave its authored colour alone

        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", tex);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.1f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        if (material.HasProperty("_SpecularHighlights")) material.SetFloat("_SpecularHighlights", 0f);
        material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        if (material.HasProperty("_EnvironmentReflections")) material.SetFloat("_EnvironmentReflections", 0.5f);
    }

    /// <summary>"LP_Butchery" -> "Butchery"; the long pig's two materials share the LongPig atlas.</summary>
    internal static string TextureIdFor(string materialName)
    {
        if (string.IsNullOrEmpty(materialName) || !materialName.StartsWith("LP_")) return null;
        string id = materialName.Substring(3);
        int cut = id.IndexOfAny(new[] { ' ', '.' });
        if (cut > 0) id = id.Substring(0, cut);
        if (id == "Skin" || id == "LongPig") return "LongPig";
        return id;
    }

    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace('\\', '/');
        if (!path.StartsWith(TextureRoot)) return;

        var ti = assetImporter as TextureImporter;
        if (ti == null) return;

        ti.textureType = TextureImporterType.Default;
        ti.textureShape = TextureImporterShape.Texture2D;
        ti.sRGBTexture = true;
        ti.alphaSource = TextureImporterAlphaSource.None;
        ti.mipmapEnabled = true;
        ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
        ti.streamingMipmaps = false;
        ti.npotScale = TextureImporterNPOTScale.ToNearest;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 4;
        ti.isReadable = false;
        ti.maxTextureSize = 2048;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.crunchedCompression = false;
        ti.compressionQuality = 100;
    }

    [MenuItem("Long Pigs/Reimport 3D models")]
    private static void ReimportModels()
    {
        // Textures first, so the models' material descriptions find them on the same pass.
        AssetDatabase.ImportAsset("Assets/Resources/Models/Textures", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/Resources/Models", ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        Debug.Log("LPModelImporter: reimported Assets/Resources/Models (textures + models).");
    }
}
