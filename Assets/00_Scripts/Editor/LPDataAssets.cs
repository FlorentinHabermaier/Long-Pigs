using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Creates the balance assets under Assets/04_Data and Assets/Resources/GameConfig.asset with the code defaults.
/// Never overwrites an existing asset; only fills empty references. Runs once per editor session by itself.
/// </summary>
[InitializeOnLoad]
public static class LPDataAssets
{
    private const string Root = "Assets/04_Data";
    private const string GameConfigPath = "Assets/Resources/GameConfig.asset";
    private const string SessionKey = "LongPigs.LPDataAssets.Ran";

    static LPDataAssets()
    {
        EditorApplication.delayCall += AutoRun;
    }

    private static void AutoRun()
    {
        if (SessionState.GetBool(SessionKey, false)) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += AutoRun;
            return;
        }
        SessionState.SetBool(SessionKey, true);
        CreateMissing(false);
    }

    [MenuItem("Long Pigs/Data/Create Missing Config Assets", priority = 20)]
    private static void Menu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Long Pigs", "Stop play mode first.", "OK");
            return;
        }
        CreateMissing(true);
    }

    /// <summary>Creates every missing config asset and wires GameConfig. Returns the number of assets created.</summary>
    public static int CreateMissing(bool verbose)
    {
        var created = new List<string>();
        foreach (string sub in new[] { "Pigs", "Feed", "Products", "Economy", "Buildings" }) EnsureFolder(Root + "/" + sub);
        EnsureFolder("Assets/Resources");

        var pigBalance = Single<PigBalanceConfig>(Root + "/Pigs/PigBalanceConfig.asset", created);
        var penSimulation = Single<PenSimulationConfig>(Root + "/Pigs/PenSimulationConfig.asset", created);
        var pigEconomy = Single<PigEconomyConfig>(Root + "/Pigs/PigEconomyConfig.asset", created);

        var feeds = BuildFeedCatalog(created);
        var butchery = BuildButchery(created);

        var harvestry = Single<HarvestryConfig>(Root + "/Buildings/HarvestryConfig.asset", created);
        var automation = Single<AutomationConfig>(Root + "/Economy/AutomationConfig.asset", created);
        var penCurve = Curve(BuildingKind.Pen, Root + "/Buildings/PenCostCurve.asset", created);
        var butcheryCurve = Curve(BuildingKind.Plant, Root + "/Buildings/ButcheryCostCurve.asset", created);

        var economy = Single<EconomyConfig>(Root + "/Economy/EconomyConfig.asset", created);
        var orderBalance = Single<OrderBalanceConfig>(Root + "/Economy/OrderBalanceConfig.asset", created);
        var runSchedule = Single<RunScheduleConfig>(Root + "/Economy/RunScheduleConfig.asset", created);
        var runRules = Single<RunRulesConfig>(Root + "/Economy/RunRulesConfig.asset", created);

        var game = AssetDatabase.LoadAssetAtPath<GameConfig>(GameConfigPath);
        if (game == null)
        {
            game = ScriptableObject.CreateInstance<GameConfig>();
            AssetDatabase.CreateAsset(game, GameConfigPath);
            created.Add(GameConfigPath);
        }
        bool wired = game.FillMissing(pigBalance, penSimulation, pigEconomy, feeds, butchery, harvestry, automation,
                                      penCurve, butcheryCurve, economy, orderBalance, runSchedule, runRules);
        if (wired) EditorUtility.SetDirty(game);

        if (created.Count > 0 || wired)
        {
            AssetDatabase.SaveAssets();
            Debug.Log($"[LPDataAssets] Created {created.Count} config asset(s){(wired ? ", wired GameConfig" : "")}:\n" +
                      string.Join("\n", created), game);
        }
        else if (verbose)
        {
            Debug.Log("[LPDataAssets] All config assets exist; nothing to do.", game);
        }
        return created.Count;
    }

    // ------------------------------------------------------------------ catalogs

    private static FeedCatalog BuildFeedCatalog(List<string> created)
    {
        string catalogPath = Root + "/Feed/FeedCatalog.asset";
        FeedCatalog catalog = Find<FeedCatalog>(catalogPath);
        bool fill = catalog == null || catalog.feeds == null || catalog.feeds.Count == 0;
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<FeedCatalog>();
            AssetDatabase.CreateAsset(catalog, catalogPath);
            created.Add(catalogPath);
        }
        if (!fill) return catalog;

        catalog.feeds ??= new List<FeedDefinition>();
        foreach (FeedType type in new[] { FeedType.Standard, FeedType.GrowMax, FeedType.Cheap })
        {
            FeedDefinition template = FeedDefinition.CreateDefault(type);
            string path = Root + "/Feed/" + template.name + ".asset";
            FeedDefinition def = AssetDatabase.LoadAssetAtPath<FeedDefinition>(path);
            if (def == null)
            {
                AssetDatabase.CreateAsset(template, path);
                created.Add(path);
                def = template;
            }
            else
            {
                Object.DestroyImmediate(template);
            }
            catalog.feeds.Add(def);
        }
        EditorUtility.SetDirty(catalog);
        return catalog;
    }

    private static ButcheryConfig BuildButchery(List<string> created)
    {
        string configPath = Root + "/Products/ButcheryConfig.asset";
        ButcheryConfig config = Find<ButcheryConfig>(configPath);
        bool fill = config == null || config.products == null || config.products.Count == 0;
        if (config == null)
        {
            config = ScriptableObject.CreateInstance<ButcheryConfig>();
            AssetDatabase.CreateAsset(config, configPath);
            created.Add(configPath);
        }
        if (!fill) return config;

        config.products ??= new List<ProductDefinition>();
        foreach (ResourceType type in ButcheryConfig.DefaultOrder)
        {
            ProductDefinition template = ProductDefinition.CreateDefault(type);
            string path = Root + "/Products/" + template.name + ".asset";
            ProductDefinition def = AssetDatabase.LoadAssetAtPath<ProductDefinition>(path);
            if (def == null)
            {
                AssetDatabase.CreateAsset(template, path);
                created.Add(path);
                def = template;
            }
            else
            {
                Object.DestroyImmediate(template);
            }
            config.products.Add(def);
        }
        EditorUtility.SetDirty(config);
        return config;
    }

    private static BuildingCostCurve Curve(BuildingKind kind, string path, List<string> created)
    {
        BuildingCostCurve curve = AssetDatabase.LoadAssetAtPath<BuildingCostCurve>(path);
        if (curve != null) return curve;
        foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(BuildingCostCurve)))
        {
            var other = AssetDatabase.LoadAssetAtPath<BuildingCostCurve>(AssetDatabase.GUIDToAssetPath(guid));
            if (other != null && other.kind == kind) return other;
        }
        curve = BuildingCostCurve.CreateDefault(kind);
        AssetDatabase.CreateAsset(curve, path);
        created.Add(path);
        return curve;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The asset at <paramref name="path"/>, else the first asset of that type anywhere, else a new one with code defaults.</summary>
    private static T Single<T>(string path, List<string> created) where T : ScriptableObject
    {
        T asset = Find<T>(path);
        if (asset != null) return asset;
        asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, path);
        created.Add(path);
        return asset;
    }

    private static T Find<T>(string path) where T : ScriptableObject
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null) return asset;
        foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(T).Name))
        {
            asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
            if (asset != null) return asset;
        }
        return null;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }
}
