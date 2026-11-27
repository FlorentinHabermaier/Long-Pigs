using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Processing Plant view (ui-spec 7.8 "Processing Plant view", 11.4; audit A1-2, A3-1, A6-1, A10-4, B8-4).
/// PRODUCTION CHOICE: segmented Auto | Mince | Fillet | Sausage with the yield per Fresh Cut under each product, the
/// recipe and open demand in the tooltips, and one plain line that says what Auto follows (or that a manual choice
/// matches no order). Line on/off toggle (X), batch progress and input source, cold store and output route, Collect.
/// </summary>
public class PlantInspector : InspectorView
{
    public override BuildingKind Kind => BuildingKind.Plant;

    private static readonly PlantProduct[] SegmentChoice = { PlantProduct.Auto, PlantProduct.Mince, PlantProduct.Fillet, PlantProduct.Sausage };
    private static readonly ResourceType[] SegmentProduct = { ResourceType.Meat, ResourceType.Mince, ResourceType.Fillet, ResourceType.Sausage };

    private ProcessingPlant plant;
    private UISegmented selector;
    private readonly TextMeshProUGUI[] yields = new TextMeshProUGUI[4];
    private TextMeshProUGUI reason;
    private UIChip retoolChip;
    private RectTransform retoolRow;
    private UIToggle lineToggle;
    private TextMeshProUGUI batchText, inputText, storeText;
    private UIProgressBar batchBar;
    private UIChip inChip, outChip;
    private Building inTarget, outTarget;
    private UIButton collect;
    private readonly List<ConveyorBelt> scratch = new List<ConveyorBelt>();
    private readonly StringBuilder sb = new StringBuilder(128);

    protected override void Build()
    {
        var prod = Section("Production", out _);
        selector = UITheme.Segmented(prod, new[] { "Auto", "Mince", "Fillet", "Sausage" },
            new[] { UIIcon.Automated, UIIcon.Mince, UIIcon.Fillet, UIIcon.Sausage }, 0, OnChoice, 436f);
        var yieldRow = HRow(prod, 22f, 2f);
        for (int i = 0; i < 4; i++)
        {
            yields[i] = Text(yieldRow, "", UITheme.SizeSmall, UITheme.TextDim, false, false, -1f, 1f, TextAlignmentOptions.Center);
            int idx = i;
            UITheme.Tooltip(yields[i].gameObject, i == 0 ? "Auto" : Order.ProductName(SegmentProduct[i]), () => SegmentTooltip(idx));
        }
        // The reason wraps onto a second line and the retool chip has its own row: a long "Auto -> Sausage: orders need
        // 12, due 1:20" is never clipped (it is exactly what the player reads to trust the automation).
        reason = Text(prod, "", UITheme.SizeSmall, UITheme.TextDim, false, true);
        retoolRow = HRow(prod, UITheme.ChipHeight);
        UITheme.Tooltip(reason.gameObject, "Why this product", "Auto picks the product with the largest unmet demand of ACCEPTED orders " +
            "(measured in Fresh Cuts, after stock, belts, docks and other plants). Offers on the table do not count until they are signed. It re-tools only between batches.");
        retoolChip = UITheme.Chip(retoolRow, UIIcon.Gear, "Retooling after this batch", UITheme.Info);

        var line = Section("Line", out _);
        lineToggle = UITheme.Toggle(line, "Line running", true, OnLine, GameKeys.Name(GameKeys.Action.LineToggle),
            "Off = the plant takes no Fresh Cuts at all. Keep cuts for Fresh Cuts orders.", 436f);

        var batch = Section("Batch", out _);
        batchText = Text(batch, "", UITheme.SizeBody, UITheme.Text, true);
        batchBar = UITheme.ProgressBar(batch, 12f, UITheme.Info, 436f);
        inputText = Text(batch, "", UITheme.SizeSmall, UITheme.TextDim, false, true);
        var inRow = HRow(batch, UITheme.ChipHeight);
        Text(inRow, "In:", UITheme.SizeSmall, UITheme.TextDim, false, false, 40f);
        inChip = RouteChip(inRow, () => inTarget);

        var cs = Section("Cold store", out _);
        storeText = Text(cs, "", UITheme.SizeBody, UITheme.Text, true, true);
        var outRow = HRow(cs, UITheme.ChipHeight);
        Text(outRow, "Out:", UITheme.SizeSmall, UITheme.TextDim, false, false, 40f);
        outChip = RouteChip(outRow, () => outTarget);

        collect = UITheme.Button(Footer, "Collect", Collect, UIIcon.Mince, null, UIButtonStyle.Primary);
        Flex(collect);
    }

    public override void Bind(BuildingRef r) { base.Bind(r); plant = r.Plant; }
    public override void Unbind() { plant = null; base.Unbind(); }

    private static int IndexOf(PlantProduct c)
    {
        for (int i = 0; i < SegmentChoice.Length; i++) if (SegmentChoice[i] == c) return i;
        return 0;
    }

    public override void Refresh()
    {
        if (plant == null) return;
        OrderManager om = OrderManager.Instance;

        // production choice
        int sel = IndexOf(plant.Choice);
        if (selector.Selected != sel) selector.SetSelected(sel, false);
        Set(yields[0], "orders");
        for (int i = 1; i < 4; i++)
        {
            var r = plant.GetRecipeFor(SegmentProduct[i]);
            if (r == null) { Set(yields[i], "-"); continue; }
            float y = r.OutputPerBatch / (float)Mathf.Max(1, r.MeatPerBatch);
            Set(yields[i], "x" + y.ToString("0.##", CultureInfo.InvariantCulture) + " / cut");
            selector.SetSegmentTooltip(i, SegmentTooltip(i));
        }
        selector.SetSegmentTooltip(0, SegmentTooltip(0));

        ResourceType product = plant.Product;
        bool auto = plant.FollowOrders;
        bool retooling = auto && plant.AutoTarget != product && plant.IsBatchRunning;
        SetActive(retoolChip, retooling);
        if (retoolRow != null && retoolRow.gameObject.activeSelf != retooling) retoolRow.gameObject.SetActive(retooling);
        if (auto)
        {
            ResourceType target = plant.AutoTarget;
            Order o = om != null ? om.EarliestOpenOrder(target) : null;
            int owed = om != null ? om.OpenDemand(target, false) : 0;
            if (owed > 0)
                Set(reason, "Auto -> " + Order.ProductName(target) + ": orders need " + owed + (o != null && !o.Mandatory ? ", due " + UITheme.Duration(o.TimeLeft) : ""));
            else if (om != null && om.OpenDemand(target, true) > 0 && plant.PlansForOffers)
                Set(reason, "Auto -> " + Order.ProductName(target) + " (for an offered order)");
            else if (om != null && HasOffer(om))
                Set(reason, "Auto: an offer is waiting - accept it to start the line (its clock is already running)");
            else
                Set(reason, "Auto: no open demand - holding " + Order.ProductName(product));
            SetColor(reason, UITheme.Info);
        }
        else
        {
            int owed = om != null ? om.OpenDemand(product, true) : 0;
            Order o = om != null ? om.EarliestOpenOrder(product) : null;
            if (owed <= 0) { Set(reason, "No open order wants " + Order.ProductName(product)); SetColor(reason, UITheme.Warn); }
            else { Set(reason, "Orders want " + owed + " " + Order.ProductName(product) + (o != null && !o.Mandatory ? ", due " + UITheme.Duration(o.TimeLeft) : "")); SetColor(reason, UITheme.TextDim); }
        }

        // line
        if (lineToggle.IsOn != plant.LineOn) lineToggle.SetIsOn(plant.LineOn, false);

        // batch
        var recipe = plant.GetRecipeFor(product);
        if (!plant.LineOn) Set(batchText, "Line off");
        else if (plant.IsBatchRunning) Set(batchText, "Making " + Order.ProductName(product) + " - " + Mathf.CeilToInt(plant.SecondsLeft) + " s left" +
                                            (plant.BatchHandLoaded ? " (hand-loaded, +" + HandLoad + " s)" : ""));
        else if (plant.IsFull) Set(batchText, "Halted - cold store full");
        else Set(batchText, "Waiting for Fresh Cuts" + (recipe != null ? " (needs " + recipe.MeatPerBatch + ")" : ""));
        SetColor(batchText, plant.IsFull ? UITheme.Warn : !plant.LineOn ? UITheme.TextOff : UITheme.Text);
        batchBar.SetValue(plant.Progress01);
        batchBar.SetStatus(plant.IsFull ? UIStatus.Blocked : UIStatus.Working);

        int stock = Res != null ? Res.Get(ResourceType.Meat) : 0;
        int reserved = om != null ? om.ReservedMeat : 0;
        sb.Clear();
        sb.Append("Hopper ").Append(plant.InputMeat).Append('/').Append(plant.InputCapacity).Append(" Fresh Cuts (belt), farm stock ")
          .Append(stock);
        if (reserved > 0) sb.Append(" (").Append(reserved).Append(" kept for Fresh Cuts orders)");
        sb.Append(". ").Append(plant.QueueLength).Append(plant.QueueLength == 1 ? " batch" : " batches").Append(" possible.");
        Set(inputText, sb.ToString());
        inTarget = plant.HasInputBelt ? BeltRun.SourceOf(Building, scratch) : null;
        if (plant.HasInputBelt) inChip.Set(UIIcon.Belt, "Belt from " + (inTarget != null ? InspectorNames.Short(inTarget) : "a belt"), UITheme.Info);
        else inChip.Set(UIIcon.Sack, "Farm stock (no belt): +" + HandLoad + " s per batch", UITheme.TextDim);

        // cold store
        sb.Clear();
        sb.Append(plant.StoredBatches).Append(" / ").Append(plant.MaxStoredBatches).Append(" batches");
        bool any = false;
        for (int i = 1; i < 4; i++)
        {
            int n = plant.StoredOf(SegmentProduct[i]);
            if (n <= 0) continue;
            sb.Append(any ? ", " : ": ").Append(n).Append(' ').Append(Order.ProductName(SegmentProduct[i]));
            any = true;
        }
        Set(storeText, sb.ToString());
        SetColor(storeText, plant.IsFull ? UITheme.Warn : UITheme.Text);
        outTarget = plant.HasOutputBelt ? BeltRun.DestinationOf(Building, scratch) : null;
        if (plant.HasOutputBelt) outChip.Set(UIIcon.Belt, "Crates -> " + (outTarget != null ? InspectorNames.Short(outTarget) : "belt end"), UITheme.Info);
        else outChip.Set(UIIcon.Sack, "Stock (no belt) - collect by hand", UITheme.TextDim);

        // footer
        int units = 0;
        for (int i = 1; i < 4; i++) units += plant.StoredOf(SegmentProduct[i]);
        collect.SetText(units > 0 ? "Collect " + units : "Collect");
        collect.SetInteractable(plant.HasOutput, plant.HasOutputBelt ? "Nothing waiting: the belt carries the crates away." : "Nothing waiting in the cold store.");
        collect.Tip.Title = "Collect into farm stock";
        collect.Tip.Body = "Moves finished products into stock for Deliver.";
        collect.Tip.enabled = true;
    }

    /// <summary>BAL2: hand-load seconds as shown ("3").</summary>
    private string HandLoad => plant != null ? plant.HandLoadSeconds.ToString("0.#", CultureInfo.InvariantCulture) : "0";

    private static bool HasOffer(OrderManager om)
    {
        foreach (Order o in om.Orders)
            if (o != null && o.State == OrderState.Offered && OrderManager.IsProcessed(o.Product)) return true;
        return false;
    }

    private string SegmentTooltip(int i)
    {
        if (plant == null) return "";
        OrderManager om = OrderManager.Instance;
        if (i == 0)
            return "Follow open orders: picks the product with the largest unmet accepted demand and re-tools between batches." +
                   (plant.FollowOrders ? "\nNow: " + Order.ProductName(plant.AutoTarget) : "") + "\nHotkey T toggles Auto.";
        ResourceType t = SegmentProduct[i];
        var r = plant.GetRecipeFor(t);
        string recipe = r != null
            ? r.MeatPerBatch + " Fresh Cuts -> " + r.OutputPerBatch + " " + Order.ProductName(t) + ", " + r.SecondsPerBatch.ToString("0.#", CultureInfo.InvariantCulture) + " s" +
              (plant.HandLoadSeconds > 0f ? " (+" + HandLoad + " s hand-loaded from farm stock)" : "")
            : "no recipe";
        int acc = om != null ? om.OpenDemand(t, false) : 0;
        int off = om != null ? om.OpenDemand(t, true) - acc : 0;
        int price = om != null ? om.BasePricePerUnit(t) : 0;
        return recipe + "\nOpen demand: " + acc + " accepted, " + off + " offered" + (price > 0 ? "\nBase price " + UITheme.Money(price) + " per unit" : "") +
               "\nQ / E cycle the products.";
    }

    private void OnChoice(int index)
    {
        if (plant == null) return;
        PlantProduct c = SegmentChoice[Mathf.Clamp(index, 0, 3)];
        if (plant.Choice == c) return;
        bool wasRunning = plant.IsBatchRunning;
        plant.Choice = c;
        Ok(InspectorNames.Of(Ref) + " set to " + plant.ChoiceLabel(c) + (wasRunning && c != PlantProduct.Auto ? " (running batch restarted)" : "") + ".");
        Shell.MarkDirty();
    }

    private void OnLine(bool on)
    {
        if (plant == null) return;
        plant.LineOn = on;
        Shell.MarkDirty();
    }

    private void Collect()
    {
        if (plant == null) return;
        int n = plant.Collect();
        if (n <= 0) { Fail(collect, "Nothing waiting in the cold store."); return; }
        Ok("+" + n + " collected from " + InspectorNames.Of(Ref) + ".");
        Shell.MarkDirty();
    }

    public override bool HandleKey(Keyboard kb, bool shift)
    {
        // Q / E / X are polled by ProcessingPlant itself while it is selected; only Auto (T) lives here.
        if (kb[GameKeys.AutoToggle].wasPressedThisFrame && plant != null)
        {
            selector.SetSelected(plant.FollowOrders ? IndexOf(ProcessingPlant.ChoiceFor(plant.Product)) : 0);
            return true;
        }
        return false;
    }
}
