using TMPro;
using UnityEngine;

/// <summary>
/// One thing riding a conveyor: either a unit (a long pig, carried standing, as a sprite) or a crate of a resource
/// (Meat from the Butcher, Mince / Fillet / Sausage from a plant). Plain data plus a small world-space view.
/// </summary>
public sealed class BeltItem
{
    /// <summary>The unit on the belt (null for crates).</summary>
    public LongPigData Unit { get; private set; }
    /// <summary>Crate content (ignored for units).</summary>
    public ResourceType Resource { get; private set; }
    /// <summary>Crate size (1 for units).</summary>
    public int Amount { get; private set; }

    public bool IsUnit => Unit != null;

    /// <summary>0 = entry edge of the current tile, 1 = exit edge.</summary>
    internal float Progress;
    /// <summary>Direction the item was moving when it entered the current tile (draws turns as a curve).</summary>
    internal Vector2Int EntryDir;
    /// <summary>Frame in which this item last moved (an item handed to the next tile must not move twice per frame).</summary>
    internal int MovedFrame = -1;

    private Transform view;
    private TextMeshPro label;
    private SpriteRenderer sprite;
    private int labelAct = -1;

    public static BeltItem ForUnit(LongPigData pig) => new BeltItem { Unit = pig, Resource = ResourceType.Meat, Amount = 1 };

    public static BeltItem ForCrate(ResourceType resource, int amount) =>
        new BeltItem { Resource = resource, Amount = Mathf.Max(1, amount) };

    /// <summary>Short text for status lines ("Bertha", "#0042", "5 Meat").</summary>
    public string Describe() => IsUnit ? LongPigNames.DisplayName(Unit) : $"{Amount} {Order.ProductName(Resource)}";

    // ------------------------------------------------------------------ view

    internal Transform View => view;

    internal void EnsureView(Transform parent)
    {
        if (view != null) return;
        if (IsUnit) BuildUnitView(parent);
        else BuildCrateView(parent);
    }

    private void BuildUnitView(Transform parent)
    {
        var go = new GameObject("BeltUnit");
        go.transform.SetParent(parent, false);
        view = go.transform;

        var body = new GameObject("Body");
        body.transform.SetParent(view, false);
        body.transform.localScale = Vector3.one * 0.62f;
        sprite = body.AddComponent<SpriteRenderer>();
        PigCondition c = PigCondition.Normal;
        try { c = LongPigView.Evaluate(Unit, new LongPigVisualSettings()); }
        catch (System.Exception) { /* visuals package missing a setting: keep the normal sprite */ }
        sprite.sprite = PigSpriteLibrary.Get(c);
        sprite.sortingOrder = 5;

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(view, false);
        labelGo.transform.localPosition = new Vector3(0f, 0.72f, 0f);
        label = labelGo.AddComponent<TextMeshPro>();
        label.fontSize = 1.6f;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.rectTransform.sizeDelta = new Vector2(3f, 0.5f);
        label.outlineWidth = 0.2f;
        label.outlineColor = new Color32(20, 24, 32, 255);
        label.sortingOrder = 21;
        RefreshLabel();
    }

    private void BuildCrateView(Transform parent)
    {
        var go = new GameObject("BeltCrate");
        go.transform.SetParent(parent, false);
        view = go.transform;
        Material wood = PlaceholderArt.Lit(PlaceholderArt.CrateWood);
        Material lid = PlaceholderArt.Lit(PlaceholderArt.ProductColor(Resource));
        float s = Mathf.Lerp(0.26f, 0.36f, Mathf.Clamp01(Amount / 6f));
        PlaceholderArt.Box(view, "Crate", new Vector3(0f, s * 0.5f, 0f), new Vector3(s, s * 0.8f, s), wood);
        PlaceholderArt.Box(view, "Lid", new Vector3(0f, s * 0.9f + 0.01f, 0f), new Vector3(s * 1.04f, 0.03f, s * 1.04f), lid);
    }

    private void RefreshLabel()
    {
        if (label == null || Unit == null) return;
        int act = Mathf.Clamp(GameState.Act, 1, 3);
        if (act == labelAct) return;
        labelAct = act;
        label.text = LongPigNames.DisplayName(Unit, act);
        label.color = act == 1 ? new Color(0.97f, 0.95f, 0.92f, 0.95f) : new Color(0.86f, 0.9f, 0.95f, 0.55f);
    }

    /// <summary>Moves the view; units face the camera (billboard) and bob a little as they ride.</summary>
    internal void Place(Vector3 position, Quaternion cameraRotation, float time)
    {
        if (view == null) return;
        if (IsUnit)
        {
            float bob = Mathf.Abs(Mathf.Sin(time * 7f + Unit.Id)) * 0.02f;
            view.position = position + Vector3.up * bob;
            view.rotation = cameraRotation;
            RefreshLabel();
        }
        else
        {
            view.position = position;
        }
    }

    internal void DestroyView()
    {
        if (view != null) Object.Destroy(view.gameObject);
        view = null;
        label = null;
        sprite = null;
    }

    /// <summary>
    /// The belt under the item is gone (demolished): nothing may silently vanish. A unit goes the manual way
    /// (GameEvents.PigSentToButcher routes it to the least busy Butcher or into holding), a crate goes into stock.
    /// </summary>
    internal void Spill()
    {
        DestroyView();
        if (IsUnit)
        {
            LongPigData pig = Unit;
            Unit = null;
            GameEvents.PigSentToButcher?.Invoke(pig);
        }
        else if (Services.Resources != null && Amount > 0)
        {
            Services.Resources.Add(Resource, Amount);
            Amount = 0;
        }
    }
}
