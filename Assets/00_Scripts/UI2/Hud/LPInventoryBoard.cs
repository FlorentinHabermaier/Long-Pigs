using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 1.0 products board / inventory (plan 1.3), child module "InventoryBoard" of the HUD: Products_Board top right with
/// Fresh Cut, Mince, Sausage, Steak and their stock (the order clipboards hang behind it on HudBack).
/// On a change the number punches (1.15) and a small "+3" (green) / "-4" (red) floats 30 px up from its baked position
/// over 0.8 s. Changes within a short burst are summed into one floating number.
/// </summary>
[DisallowMultipleComponent]
public class LPInventoryBoard : MonoBehaviour
{
    private const float FloatSeconds = 0.8f, FloatRise = 30f, MergeWindow = 0.35f;

    /// <summary>One product: tooltip hit area, stock number and the floating delta (baked hidden).</summary>
    [Serializable]
    private class Slot
    {
        public ResourceType Product;
        public Image Hit;
        public TextMeshProUGUI Number;
        public TextMeshProUGUI Float;
        public CanvasGroup FloatGroup;

        // runtime state
        [NonSerialized] public int Shown;
        [NonSerialized] public float FloatAge;
        [NonSerialized] public int FloatDelta;
        [NonSerialized] public Vector2 FloatRest;
    }

    [SerializeField] private RectTransform board;
    [SerializeField] private Slot[] slots;

    private ResourceManager boundManager;

    // ------------------------------------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        Wire();
    }

    private void Wire()
    {
        LPUI.RegisterTarget(LPTargets.Inventory, board);
        foreach (var s in slots)
        {
            s.Shown = int.MinValue;
            s.FloatAge = -1f;
            s.FloatRest = s.Float.rectTransform.anchoredPosition;
            ResourceType p = s.Product;
            LPTooltip.Attach(s.Hit.gameObject, () => LPNames.ProductName(p) + ": " + Get(p) + " in stock." + Hint(p));
        }
        TryBind();
        Refresh(true);
    }

    private void OnDestroy()
    {
        Unbind();
        LPUI.UnregisterTarget(LPTargets.Inventory);
    }

    private void Update()
    {
        if (boundManager == null && ResourceManager.Instance != null) TryBind();
        Refresh(false);
        TickFloats();
    }

    private static string Hint(ResourceType p)
    {
        string freshCut = LPNames.ProductName(ResourceType.Meat);
        if (p == ResourceType.Meat)
            return "\nMade by the " + LPNames.BuildingName(BuildingKind.Butcher) + ". The " + LPNames.BuildingName(BuildingKind.Plant)
                   + " turns it into " + ProcessedList() + ".";
        int cost = ProcessingPlant.CostOf(p);
        return cost > 0 ? "\nMade at the " + LPNames.BuildingName(BuildingKind.Plant) + " from " + cost + " " + freshCut + "." : "";
    }

    /// <summary>"Mince, Sausage and Steak" from the Butchery product list.</summary>
    private static string ProcessedList()
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (ProductDefinition d in GameConfig.Instance.Butchery.ProcessedProducts()) names.Add(LPNames.ProductName(d.resource));
        if (names.Count == 0) return "products";
        if (names.Count == 1) return names[0];
        return string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
    }

    // ------------------------------------------------------------------------------------------------ data

    private static int Get(ResourceType t) => Services.Resources != null ? Services.Resources.Get(t) : 0;

    private void TryBind()
    {
        var rm = ResourceManager.Instance;
        if (rm == null) rm = Services.Resources as ResourceManager;
        if (rm == boundManager) return;
        Unbind();
        boundManager = rm;
        // values are polled in Refresh (cheap); AmountChanged only feeds the floating deltas
        if (boundManager != null) boundManager.AmountChanged += OnAmountChanged;
    }

    private void Unbind()
    {
        if (boundManager != null) boundManager.AmountChanged -= OnAmountChanged;
        boundManager = null;
    }

    private void Refresh(bool force)
    {
        foreach (var s in slots)
        {
            int v = Get(s.Product);
            if (!force && v == s.Shown) continue;
            bool animate = !force && s.Shown != int.MinValue;
            s.Shown = v;
            s.Number.text = LPNames.Compact(v);
            if (animate) LPAnim.Punch(s.Number.rectTransform, 1.15f, 0.22f);
        }
    }

    private void OnAmountChanged(ResourceType type, int delta)
    {
        if (delta == 0) return;
        foreach (var s in slots)
        {
            if (s.Product != type) continue;
            AddFloat(s, delta);
            return;
        }
    }

    // ------------------------------------------------------------------------------------------------ floating deltas

    private static void AddFloat(Slot s, int delta)
    {
        bool merge = s.FloatAge >= 0f && s.FloatAge < MergeWindow && Mathf.Sign(s.FloatDelta) == Mathf.Sign(delta);
        s.FloatDelta = merge ? s.FloatDelta + delta : delta;
        s.FloatAge = 0f;
        s.Float.text = (s.FloatDelta > 0 ? "+" : "") + s.FloatDelta;
        s.Float.color = s.FloatDelta > 0 ? LPStyle.Good : LPStyle.Bad;
        s.Float.gameObject.SetActive(true);
        s.FloatGroup.alpha = 1f;
        PlaceFloat(s, 0f);
    }

    private void TickFloats()
    {
        float dt = Time.unscaledDeltaTime;
        foreach (var s in slots)
        {
            if (s.FloatAge < 0f) continue;
            s.FloatAge += dt;
            float p = Mathf.Clamp01(s.FloatAge / FloatSeconds);
            if (p >= 1f)
            {
                s.FloatAge = -1f;
                PlaceFloat(s, 0f);
                s.Float.gameObject.SetActive(false);
                continue;
            }
            PlaceFloat(s, LPAnim.Evaluate(LPEase.OutQuad, p));
            // full for the first 60 %, then fade out
            s.FloatGroup.alpha = p < 0.6f ? 1f : 1f - (p - 0.6f) / 0.4f;
        }
    }

    /// <summary>Floating delta at its baked rest position, risen by <see cref="FloatRise"/> x eased progress.</summary>
    private static void PlaceFloat(Slot s, float eased) =>
        s.Float.rectTransform.anchoredPosition = s.FloatRest + new Vector2(0f, FloatRise * eased);
}
