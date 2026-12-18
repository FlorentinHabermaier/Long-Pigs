using UnityEngine;

/// <summary>
/// Price of a building that gets dearer with every one owned:
/// round(baseCost * (1 + growthPerOwned) ^ max(0, owned - freeOwned) * actFactor[act], roundTo).
/// </summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Building Cost Curve", fileName = "CostCurve")]
public class BuildingCostCurve : ScriptableObject
{
    [Tooltip("Building this curve prices.")]
    public BuildingKind kind = BuildingKind.Pen;
    [Tooltip("Price of the first one (also the catalog's listed cost).")]
    [Min(0)] public int baseCost = 150;
    [Tooltip("Each further one costs (1 + this) times the one before.")]
    [Min(0f)] public float growthPerOwned = 1f;
    [Tooltip("Owned buildings that do not raise the price yet (Pen 1: the second pen still costs the base price).")]
    [Min(0)] public int freeOwned = 1;
    [Tooltip("Price factor per act (index 0 = Act 1).")]
    public float[] actFactors = { 1f, 1.15f, 1.3f };
    [Tooltip("Price is rounded to this many dollars.")]
    [Min(1)] public int roundTo = 5;

    /// <summary>Price of the next building when <paramref name="owned"/> already exist, in a 1-based act.</summary>
    public int Evaluate(int owned, int act)
    {
        float price = baseCost * Mathf.Pow(1f + growthPerOwned, Mathf.Max(0, owned - freeOwned)) * DataUtil.PerAct(actFactors, act, 1f);
        return DataUtil.RoundToInt(price, roundTo);
    }

    /// <summary>A new curve with the current code values (Pen or Butchery); null for kinds without a curve.</summary>
    public static BuildingCostCurve CreateDefault(BuildingKind kind)
    {
        if (kind != BuildingKind.Pen && kind != BuildingKind.Plant) return null;
        var c = CreateInstance<BuildingCostCurve>();
        c.kind = kind;
        if (kind == BuildingKind.Pen)
        {
            c.name = "PenCostCurve";
            c.baseCost = 150; c.growthPerOwned = 1f; c.freeOwned = 1;
        }
        else
        {
            c.name = "ButcheryCostCurve";
            c.baseCost = 250; c.growthPerOwned = 3f; c.freeOwned = 0;
        }
        c.actFactors = new[] { 1f, 1.15f, 1.3f };
        c.roundTo = 5;
        return c;
    }

    private void OnValidate()
    {
        if (actFactors == null || actFactors.Length == 0) actFactors = new[] { 1f };
        for (int i = 0; i < actFactors.Length; i++) actFactors[i] = Mathf.Max(0f, actFactors[i]);
        roundTo = Mathf.Max(1, roundTo);
    }
}
