using System;
using UnityEngine;

/// <summary>
/// Root of all balance data. Lives at Assets/Resources/GameConfig.asset (created by Long Pigs/Data/Create Missing
/// Config Assets). Access through <see cref="Instance"/>; every getter falls back to code defaults when a reference is
/// missing, so the game always runs.
/// </summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Game Config", fileName = "GameConfig")]
public class GameConfig : ScriptableObject
{
    public const string ResourcePath = "GameConfig";

    [Header("Pigs")]
    [SerializeField] private PigBalanceConfig pigBalance;
    [SerializeField] private PenSimulationConfig penSimulation;
    [SerializeField] private PigEconomyConfig pigEconomy;

    [Header("Feed and products")]
    [SerializeField] private FeedCatalog feeds;
    [SerializeField] private ButcheryConfig butchery;

    [Header("Buildings")]
    [SerializeField] private HarvestryConfig harvestry;
    [SerializeField] private AutomationConfig automation;
    [SerializeField] private BuildingCostCurve penCostCurve;
    [SerializeField] private BuildingCostCurve butcheryCostCurve;

    [Header("Economy and run")]
    [SerializeField] private EconomyConfig economy;
    [SerializeField] private OrderBalanceConfig orderBalance;
    [SerializeField] private RunScheduleConfig runSchedule;
    [SerializeField] private RunRulesConfig runRules;

    // Runtime defaults for missing references (never serialized).
    [NonSerialized] private PigBalanceConfig pigBalanceFb;
    [NonSerialized] private PenSimulationConfig penSimulationFb;
    [NonSerialized] private PigEconomyConfig pigEconomyFb;
    [NonSerialized] private FeedCatalog feedsFb;
    [NonSerialized] private ButcheryConfig butcheryFb;
    [NonSerialized] private HarvestryConfig harvestryFb;
    [NonSerialized] private AutomationConfig automationFb;
    [NonSerialized] private BuildingCostCurve penCostCurveFb;
    [NonSerialized] private BuildingCostCurve butcheryCostCurveFb;
    [NonSerialized] private EconomyConfig economyFb;
    [NonSerialized] private OrderBalanceConfig orderBalanceFb;
    [NonSerialized] private RunScheduleConfig runScheduleFb;
    [NonSerialized] private RunRulesConfig runRulesFb;

    private static GameConfig instance;
    private static bool instanceIsDefault; // runtime defaults; edit mode retries the load (asset may be created later)
    private static bool missingLogged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        instanceIsDefault = false;
        missingLogged = false;
    }

    /// <summary>The GameConfig asset from Resources, or a runtime instance with code defaults (error logged once).</summary>
    public static GameConfig Instance
    {
        get
        {
            if (instance != null && !(instanceIsDefault && !Application.isPlaying)) return instance;
            GameConfig loaded = Resources.Load<GameConfig>(ResourcePath);
            if (loaded != null) { instance = loaded; instanceIsDefault = false; return instance; }
            if (instance == null)
            {
                if (!missingLogged)
                {
                    missingLogged = true;
                    Debug.LogError("[GameConfig] Resources/" + ResourcePath + ".asset is missing; using code defaults. " +
                                   "Run 'Long Pigs/Data/Create Missing Config Assets'.");
                }
                instance = CreateInstance<GameConfig>();
                instance.name = "GameConfig (runtime defaults)";
                instance.hideFlags = HideFlags.DontSave;
                instanceIsDefault = true;
            }
            return instance;
        }
    }

    public PigBalanceConfig PigBalance => Pick(pigBalance, ref pigBalanceFb, CreateInstance<PigBalanceConfig>);
    public PenSimulationConfig PenSimulation => Pick(penSimulation, ref penSimulationFb, CreateInstance<PenSimulationConfig>);
    public PigEconomyConfig PigEconomy => Pick(pigEconomy, ref pigEconomyFb, CreateInstance<PigEconomyConfig>);
    public FeedCatalog Feeds => Pick(feeds, ref feedsFb, FeedCatalog.CreateDefault);
    public ButcheryConfig Butchery => Pick(butchery, ref butcheryFb, ButcheryConfig.CreateDefault);
    public HarvestryConfig Harvestry => Pick(harvestry, ref harvestryFb, CreateInstance<HarvestryConfig>);
    public AutomationConfig Automation => Pick(automation, ref automationFb, CreateInstance<AutomationConfig>);
    public BuildingCostCurve PenCostCurve => Pick(penCostCurve, ref penCostCurveFb, () => BuildingCostCurve.CreateDefault(BuildingKind.Pen));
    public BuildingCostCurve ButcheryCostCurve => Pick(butcheryCostCurve, ref butcheryCostCurveFb, () => BuildingCostCurve.CreateDefault(BuildingKind.Plant));
    public EconomyConfig Economy => Pick(economy, ref economyFb, CreateInstance<EconomyConfig>);
    public OrderBalanceConfig OrderBalance => Pick(orderBalance, ref orderBalanceFb, CreateInstance<OrderBalanceConfig>);
    public RunScheduleConfig RunSchedule => Pick(runSchedule, ref runScheduleFb, CreateInstance<RunScheduleConfig>);
    public RunRulesConfig RunRules => Pick(runRules, ref runRulesFb, CreateInstance<RunRulesConfig>);

    /// <summary>Cost curve of a building kind (Pen, Plant), or null for kinds with a flat price.</summary>
    public BuildingCostCurve CostCurveFor(BuildingKind kind) =>
        kind == BuildingKind.Pen ? PenCostCurve : kind == BuildingKind.Plant ? ButcheryCostCurve : null;

    private T Pick<T>(T assigned, ref T fallback, Func<T> make) where T : ScriptableObject
    {
        if (assigned != null) return assigned;
        if (fallback == null)
        {
            if (!instanceIsDefault || this != instance) // the missing asset was already reported once
                Debug.LogWarning($"[GameConfig] {name}: no {typeof(T).Name} assigned, using code defaults.", this);
            fallback = make();
            fallback.hideFlags = HideFlags.DontSave;
        }
        return fallback;
    }

#if UNITY_EDITOR
    /// <summary>Editor only (LPDataAssets): fills empty references, never replaces assigned ones. True when anything changed.</summary>
    public bool FillMissing(PigBalanceConfig pigBalanceAsset, PenSimulationConfig penSimulationAsset, PigEconomyConfig pigEconomyAsset,
                            FeedCatalog feedsAsset, ButcheryConfig butcheryAsset, HarvestryConfig harvestryAsset,
                            AutomationConfig automationAsset, BuildingCostCurve penCurveAsset, BuildingCostCurve butcheryCurveAsset,
                            EconomyConfig economyAsset, OrderBalanceConfig orderBalanceAsset, RunScheduleConfig runScheduleAsset,
                            RunRulesConfig runRulesAsset)
    {
        bool changed = false;
        Fill(ref pigBalance, pigBalanceAsset, ref changed);
        Fill(ref penSimulation, penSimulationAsset, ref changed);
        Fill(ref pigEconomy, pigEconomyAsset, ref changed);
        Fill(ref feeds, feedsAsset, ref changed);
        Fill(ref butchery, butcheryAsset, ref changed);
        Fill(ref harvestry, harvestryAsset, ref changed);
        Fill(ref automation, automationAsset, ref changed);
        Fill(ref penCostCurve, penCurveAsset, ref changed);
        Fill(ref butcheryCostCurve, butcheryCurveAsset, ref changed);
        Fill(ref economy, economyAsset, ref changed);
        Fill(ref orderBalance, orderBalanceAsset, ref changed);
        Fill(ref runSchedule, runScheduleAsset, ref changed);
        Fill(ref runRules, runRulesAsset, ref changed);
        return changed;
    }

    private static void Fill<T>(ref T field, T value, ref bool changed) where T : ScriptableObject
    {
        if (field != null || value == null) return;
        field = value;
        changed = true;
    }
#endif
}
