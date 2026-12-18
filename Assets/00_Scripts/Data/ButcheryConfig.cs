using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Butchery (class ProcessingPlant) settings and the product list. The list holds every sellable good in display order
/// (Fresh Cut, Mince, Sausage, Steak); orders and the Dispatchery read prices / weights from the same definitions.
/// </summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Butchery", fileName = "ButcheryConfig")]
public class ButcheryConfig : ScriptableObject
{
    [Header("Products (display order)")]
    public List<ProductDefinition> products = new List<ProductDefinition>();

    [Header("Production")]
    [Tooltip("Speed bonus per building level above 1 (0.25 = +25% per level).")]
    [Min(0f)] public float speedBonusPerLevel = 0.25f;
    [Tooltip("Most items that can be due (queued + running) at once.")]
    [Min(1)] public int maxDue = 99;

    /// <summary>Definition of a good, or null when it is not in the list.</summary>
    public ProductDefinition Get(ResourceType resource)
    {
        if (products != null)
            foreach (ProductDefinition p in products)
                if (p != null && p.resource == resource) return p;
        return null;
    }

    /// <summary>True for a Butchery product (Mince, Sausage, Steak).</summary>
    public bool IsProcessed(ResourceType resource)
    {
        ProductDefinition p = Get(resource);
        return p != null && p.isProcessed;
    }

    /// <summary>Fresh Cut one unit costs (0 for anything that is not a Butchery product).</summary>
    public int CostOf(ResourceType resource)
    {
        ProductDefinition p = Get(resource);
        return p != null && p.isProcessed ? p.freshCutCost : 0;
    }

    /// <summary>Seconds one unit takes at level 1 (0 for anything that is not a Butchery product).</summary>
    public float BaseSecondsOf(ResourceType resource)
    {
        ProductDefinition p = Get(resource);
        return p != null && p.isProcessed ? p.baseSeconds : 0f;
    }

    /// <summary>Butchery products in list order.</summary>
    public List<ProductDefinition> ProcessedProducts()
    {
        var list = new List<ProductDefinition>();
        if (products != null)
            foreach (ProductDefinition p in products)
                if (p != null && p.isProcessed) list.Add(p);
        return list;
    }

    /// <summary>Runtime config with the code defaults (Fresh Cut, Mince, Sausage, Steak).</summary>
    public static ButcheryConfig CreateDefault()
    {
        var c = CreateInstance<ButcheryConfig>();
        c.name = "ButcheryConfig (default)";
        foreach (ResourceType r in DefaultOrder) c.products.Add(ProductDefinition.CreateDefault(r));
        return c;
    }

    /// <summary>Display order of the default product list.</summary>
    public static readonly ResourceType[] DefaultOrder =
        { ResourceType.Meat, ResourceType.Mince, ResourceType.Sausage, ResourceType.Fillet };
}
