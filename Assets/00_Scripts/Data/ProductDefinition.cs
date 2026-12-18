using UnityEngine;

/// <summary>One sellable good (Fresh Cut or a Butchery product): recipe, order price and per-act order weights.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Product Definition", fileName = "Product")]
public class ProductDefinition : ScriptableObject
{
    [Header("Identity")]
    public ResourceType resource = ResourceType.Mince;
    [Tooltip("Name shown to the player.")]
    public string displayName = "Mince";
    [Tooltip("Sprite path under Resources/UI (LPSprites).")]
    public string iconPath = LPSprites.Mince;

    [Header("Butchery recipe")]
    [Tooltip("Made in the Butchery (false = Fresh Cut from the Harvestry).")]
    public bool isProcessed = true;
    [Tooltip("Fresh Cut one unit costs.")]
    [Min(0)] public int freshCutCost = 2;
    [Tooltip("Seconds one unit takes at building level 1.")]
    [Min(0f)] public float baseSeconds = 4f;

    [Header("Orders")]
    [Tooltip("Units per order line before the act's target multiplier.")]
    [Min(1)] public int orderBaseAmount = 2;
    [Tooltip("Order pay per unit before the act's pay factor.")]
    [Min(1)] public int orderPricePerUnit = 100;
    [Tooltip("Order spawn weight per act (index 0 = Act 1). 0 = not ordered in that act.")]
    public float[] orderActWeights = { 1f, 2f, 2f };

    /// <summary>Order spawn weight in a 1-based act.</summary>
    public float OrderWeight(int act) => DataUtil.PerAct(orderActWeights, act, 0f);

    /// <summary>A new definition with the current code values of the given product (null for non-products).</summary>
    public static ProductDefinition CreateDefault(ResourceType product)
    {
        var d = CreateInstance<ProductDefinition>();
        d.resource = product;
        switch (product)
        {
            case ResourceType.Meat:
                Set(d, "FreshCut", "Fresh Cut", LPSprites.FreshCut, false, 0, 0f, 4, 40, 3f, 1f, 1f); break;
            case ResourceType.Mince:
                Set(d, "Mince", "Mince", LPSprites.Mince, true, 2, 4f, 2, 100, 1f, 2f, 2f); break;
            case ResourceType.Sausage:
                Set(d, "Sausage", "Sausage", LPSprites.Sausage, true, 4, 7f, 2, 200, 1f, 2f, 2f); break;
            case ResourceType.Fillet:
                Set(d, "Steak", "Steak", LPSprites.Steak, true, 6, 10f, 1, 330, 0.5f, 1f, 3f); break;
            default:
                DestroyImmediate(d);
                return null;
        }
        return d;
    }

    private static void Set(ProductDefinition d, string assetName, string display, string icon, bool processed, int cost,
                            float seconds, int amount, int price, float w1, float w2, float w3)
    {
        d.name = assetName;
        d.displayName = display;
        d.iconPath = icon;
        d.isProcessed = processed;
        d.freshCutCost = cost;
        d.baseSeconds = seconds;
        d.orderBaseAmount = amount;
        d.orderPricePerUnit = price;
        d.orderActWeights = new[] { w1, w2, w3 };
    }

    private void OnValidate()
    {
        if (orderActWeights == null || orderActWeights.Length == 0) orderActWeights = new[] { 0f };
        for (int i = 0; i < orderActWeights.Length; i++) orderActWeights[i] = Mathf.Max(0f, orderActWeights[i]);
        if (!isProcessed) { freshCutCost = 0; baseSeconds = 0f; }
    }
}
