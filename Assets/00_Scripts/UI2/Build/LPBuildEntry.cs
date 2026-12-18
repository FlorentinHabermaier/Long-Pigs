using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One entry of the build list (plan 1.5): honey 9-slice tile (112x100) with the building icon, name and live price.
/// Can't afford: tile + icon tinted 0.55 (of their baked colours), price red. Placement running for this entry: scale 1.08 + gold outline.
/// The hammer menu prefab holds ONE inactive template ("EntryTemplate") and clones it per catalog entry at runtime
/// (<see cref="Bind"/> fills in kind, name, icon and tooltip). The holder rect (this component's transform) is what slides
/// in / out; the LPButton inside animates its own scale.
/// </summary>
[DisallowMultipleComponent]
public class LPBuildEntry : MonoBehaviour
{
    private static readonly Color PoorTint = new Color(0.55f, 0.55f, 0.55f, 1f);

    [SerializeField] private LPButton button;
    [SerializeField] private Image outline;
    [SerializeField] private Image icon;             // max box of the building icons; the art keeps its aspect
    [SerializeField] private TextMeshProUGUI nameText, priceText;

    public BuildingData Data { get; private set; }
    public BuildingKind Kind { get; private set; }
    public LPButton Button => button;
    public RectTransform Holder => (RectTransform)transform;

    private bool lastAffordable = true, lastPlacing;
    private int lastCost = -1;
    private Color priceRest, iconRest;   // baked colours (the affordable look)
    private float nameRestAlpha;

    /// <summary>Runtime, once per clone: the catalog entry this tile builds.</summary>
    public void Bind(BuildingData data, BuildingKind kind, string tooltip)
    {
        Data = data;
        Kind = kind;
        priceRest = priceText.color;
        iconRest = icon.color;
        nameRestAlpha = nameText.alpha;
        nameText.text = LPNames.BuildingName(kind);
        LPKit.SwapSprite(icon, LPNames.BuildingIcon(kind));
        button.Tooltip = tooltip;
        Refresh(true, false, true);
    }

    /// <summary>One-line hover text per building (plan 1.5).</summary>
    public static string Description(BuildingKind k)
    {
        switch (k)
        {
            case BuildingKind.Pen: return "Holds 9 long pigs. They eat Feed.";
            case BuildingKind.Butcher: return "Turns long pigs into Fresh Cut.";
            case BuildingKind.Plant: return "Turns Fresh Cut into Mince, Sausage and Steak.";
            case BuildingKind.FeedStore: return "Sells Feed and GrowMax.";
            case BuildingKind.Belt: return "Carries long pigs from a Pen to a Harvestry. Drag to lay.";
            case BuildingKind.Dock: return "Ships ready orders by itself and sells surplus.";
            default: return null;
        }
    }

    /// <summary>Kind of a catalog entry, read from its model template's components.</summary>
    public static BuildingKind KindOf(BuildingData d)
    {
        if (d == null || d.Model == null) return BuildingKind.Unknown;
        GameObject m = d.Model.gameObject;
        if (m.GetComponentInChildren<Pen>(true) != null) return BuildingKind.Pen;
        if (m.GetComponentInChildren<Butcher>(true) != null) return BuildingKind.Butcher;
        if (m.GetComponentInChildren<ProcessingPlant>(true) != null) return BuildingKind.Plant;
        if (m.GetComponentInChildren<FeedStore>(true) != null) return BuildingKind.FeedStore;
        if (m.GetComponentInChildren<ShippingDock>(true) != null) return BuildingKind.Dock;
        if (m.GetComponentInChildren<ConveyorBelt>(true) != null) return BuildingKind.Belt;
        return BuildingKind.Unknown;
    }

    /// <summary>Updates price, affordability and the "placing" look (cheap; changes only when something changed).</summary>
    public void Refresh(bool affordable, bool placing, bool force = false)
    {
        int cost = Data != null ? Data.CurrentCost : 0;
        if (!force && cost == lastCost && affordable == lastAffordable && placing == lastPlacing) return;
        lastCost = cost;
        lastAffordable = affordable;
        lastPlacing = placing;

        priceText.text = LPNames.Money(cost) + (Kind == BuildingKind.Belt ? "/tile" : "");
        priceText.color = affordable ? priceRest : LPStyle.Bad;
        button.Tint = affordable ? Color.white : PoorTint;
        icon.color = affordable ? iconRest : iconRest * PoorTint;
        nameText.alpha = nameRestAlpha * (affordable ? 1f : 0.75f);
        button.BaseScale = placing ? 1.08f : 1f;
        outline.enabled = placing;
    }
}
