using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Harvestry panel (plan 1.6 [added]; no design screen, same wooden box and text styles). Shows the long pig on the
/// line (class sprite, name, weight, expected Fresh Cut), the progress bar, how many wait in line and a short
/// description. Fresh Cut goes straight into the inventory (Butcher does that).
/// Baked child "Harvestry" of the BuildingPanel prefab (absolute 1920x1080 design px). Two text pairs: "Name" / "Yield"
/// next to the sprite while a long pig is on the line, the wider "IdleName" / "IdleYield" on the free space while idle.
/// </summary>
public class LPHarvestryPanel : LPBuildingPanel
{
    [SerializeField] private TextMeshProUGUI queueText;
    [SerializeField] private Image pigImage;          // max box of the class sprites; the art keeps its aspect
    [SerializeField] private TextMeshProUGUI nameText, yieldText;
    [SerializeField] private TextMeshProUGUI idleNameText, idleYieldText;
    [SerializeField] private LPBar bar;

    private Butcher butcher;
    private int shownClass = -1;
    private int shownBusy = -1;
    private string shownQueue, shownName, shownYield, shownIdleYield;

    public override BuildingKind Kind => BuildingKind.Butcher;

    // ------------------------------------------------------------------------------------------------ life cycle

    public override void Bind(Building building)
    {
        butcher = Ref != null && Ref.Butcher != null ? Ref.Butcher
            : building != null ? building.GetComponentInChildren<Butcher>() : null;
        shownClass = shownBusy = -1;
        shownQueue = shownName = shownYield = shownIdleYield = null;
        Refresh();
    }

    public override void Unbind() => butcher = null;

    public override void Tick() => Refresh();

    private void Refresh()
    {
        LongPigData pig = butcher != null ? butcher.CurrentPig : null;
        int waiting = butcher != null ? butcher.QueueLength : 0;

        SetText(queueText, ref shownQueue, "In line: " + waiting);

        int busy = pig != null ? 1 : 0;
        if (busy != shownBusy)
        {
            shownBusy = busy;
            pigImage.gameObject.SetActive(busy == 1);
            nameText.gameObject.SetActive(busy == 1);
            yieldText.gameObject.SetActive(busy == 1);
            idleNameText.gameObject.SetActive(busy == 0);
            idleYieldText.gameObject.SetActive(busy == 0);
        }

        if (pig != null)
        {
            int cls = (int)PenSimulation.Classify(pig);
            if (cls != shownClass)
            {
                shownClass = cls;
                LPKit.SwapSprite(pigImage, LPNames.PigClassSprite(cls));
            }
            SetText(nameText, ref shownName, Butcher.NameOf(pig) + " - " + Mathf.RoundToInt(pig.Weight) + " kg");
            string freshCut = LPNames.ProductName(ResourceType.Meat);
            string yield = pig.Weight < GameConfig.Instance.PigBalance.minSlaughterKg
                ? "Too light: 0 " + freshCut
                : "About " + butcher.EstimateMeat(pig) + " " + freshCut;
            SetText(yieldText, ref shownYield, yield);
            bar.Value = butcher.Progress01;
        }
        else
        {
            int total = butcher != null ? butcher.TotalFreshCut : 0;
            SetText(idleYieldText, ref shownIdleYield,
                total > 0 ? "Made " + total + " " + LPNames.ProductName(ResourceType.Meat) + " so far" : "");
            bar.Value = 0f;
        }
    }

    private static void SetText(TextMeshProUGUI t, ref string shown, string value)
    {
        if (shown == value) return;
        shown = value;
        t.text = value;
    }
}
