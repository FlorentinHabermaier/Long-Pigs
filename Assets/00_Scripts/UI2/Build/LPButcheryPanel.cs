using TMPro;
using UnityEngine;

/// <summary>
/// Butchery panel (plan 1.6, "UI - Interaction Butchery.png"). Three product buttons (Mince, Sausage, Steak):
/// "clicking a product adds to due production" - click +1, Shift+click +5, right-click -1 (not yet started items only).
/// Below: the Fresh Cut cost of one unit, the due count per product and the progress bar of the item currently in
/// production ("status of product currently in production"). Finished products go straight into the inventory
/// (ProcessingPlant does that). Baked child "Butchery" of the BuildingPanel prefab (absolute 1920x1080 design px);
/// slot i shows <see cref="ProcessingPlant.ProductOrder"/>[i]. Costs and tooltips come from the balance data at runtime.
/// </summary>
public class LPButcheryPanel : LPBuildingPanel
{
    private const int Slots = 3;
    private const float RunningScale = 1.06f;

    [SerializeField] private LPButton[] buttons;              // index = slot
    [SerializeField] private TextMeshProUGUI[] costTexts;
    [SerializeField] private TextMeshProUGUI[] dueTexts;
    [SerializeField] private LPBar bar;
    [SerializeField] private TextMeshProUGUI caption;

    private readonly int[] shownDue = { -1, -1, -1 };
    private ProcessingPlant plant;

    public override BuildingKind Kind => BuildingKind.Plant;

    private static ResourceType ProductAt(int i) => ProcessingPlant.ProductOrder[i];

    protected override void Wire()
    {
        for (int i = 0; i < Slots; i++)
        {
            int idx = i;
            ResourceType product = ProductAt(i);
            buttons[i].OnClick = () => OnAdd(idx);
            buttons[i].OnRightClick = () => OnRemove(idx);
            // balance data: may change between bakes
            buttons[i].Tooltip = TooltipFor(product);
            costTexts[i].text = CostText(product);
            LPUI.RegisterTarget(LPTargets.ButcheryProduct(product), buttons[i].Rect);
        }
    }

    // ------------------------------------------------------------------------------------------------ life cycle

    public override void Bind(Building building)
    {
        plant = Ref != null && Ref.Plant != null ? Ref.Plant
            : building != null ? building.GetComponentInChildren<ProcessingPlant>() : null;
        for (int i = 0; i < Slots; i++) shownDue[i] = -1;
        Refresh();
    }

    public override void Unbind()
    {
        plant = null;
        foreach (var b in buttons) b.BaseScale = 1f;
    }

    public override void Tick() => Refresh();

    // ------------------------------------------------------------------------------------------------ actions

    private void OnAdd(int i)
    {
        if (plant == null) return;
        plant.Enqueue(ProductAt(i), Shift ? 5 : 1);
        Refresh();
    }

    private void OnRemove(int i)
    {
        if (plant == null) return;
        if (plant.DequeueOne(ProductAt(i))) Refresh();
        else buttons[i].Pulse();
    }

    // ------------------------------------------------------------------------------------------------ view

    private void Refresh()
    {
        ResourceType? current = plant != null ? plant.CurrentItem : null;

        for (int i = 0; i < Slots; i++)
        {
            ResourceType product = ProductAt(i);
            int due = plant != null ? plant.Due(product) : 0;
            if (due != shownDue[i])
            {
                if (shownDue[i] >= 0 && due > shownDue[i]) LPAnim.Punch(dueTexts[i].transform, 1.2f, 0.15f);
                shownDue[i] = due;
                dueTexts[i].text = due.ToString();
            }
            buttons[i].BaseScale = current.HasValue && current.Value == product ? RunningScale : 1f;
        }

        bar.Value = plant != null ? plant.Progress01 : 0f;

        string text = "";
        if (plant == null || plant.IsBatchRunning) text = "";
        else if (plant.WaitingForInput)
            text = "Waiting for " + plant.MissingForHead + " " + LPNames.ProductName(ResourceType.Meat);
        else if (plant.DueTotal == 0) text = "Nothing due";
        if (caption.text != text) caption.text = text;
    }

    private static string CostText(ResourceType product) => ProcessingPlant.CostOf(product) + "x";

    private static string TooltipFor(ResourceType product)
    {
        int cost = ProcessingPlant.CostOf(product);
        float secs = ProcessingPlant.BaseSecondsOf(product);
        return LPNames.ProductName(product) + ": " + cost + " " + LPNames.ProductName(ResourceType.Meat) + ", "
               + secs.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s each.\nClick +1, Shift+click +5, right-click -1.";
    }
}
