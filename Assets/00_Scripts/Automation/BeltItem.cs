using TMPro;
using UnityEngine;

/// <summary>A long pig riding a conveyor, with its world-space view.</summary>
public sealed class BeltItem
{
    /// <summary>The long pig on the belt.</summary>
    public LongPigData Unit { get; private set; }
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
    private LongPigModel model3D;
    private int labelAct = -1;

    public static BeltItem ForUnit(LongPigData pig) => new BeltItem { Unit = pig };

    /// <summary>Short text for status lines ("Bertha", "#0042").</summary>
    public string Describe() => LongPigNames.DisplayName(Unit);

    // ------------------------------------------------------------------ view

    internal Transform View => view;

    internal void EnsureView(Transform parent)
    {
        if (view != null) return;
        BuildUnitView(parent);
    }

    private void BuildUnitView(Transform parent)
    {
        var go = new GameObject("BeltUnit");
        go.transform.SetParent(parent, false);
        view = go.transform;

        var body = new GameObject("Body");
        body.transform.SetParent(view, false);
        body.transform.localScale = Vector3.one * 0.62f;
        PigCondition c = PigCondition.Normal;
        try { c = LongPigView.Evaluate(Unit, new LongPigVisualSettings()); }
        catch (System.Exception) { /* visuals package missing a setting: keep the normal look */ }
        // Stylised 3D long pig (1 unit tall under Body, so 0.62 on the belt) when the model is there, else the sprite.
        model3D = LongPigModel.TryCreate(body.transform);
        if (model3D != null)
        {
            model3D.SetCondition(c);
            if (c == PigCondition.Dead)
            {
                body.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                body.transform.localPosition = new Vector3(0f, 0.62f * 0.15f, 0f);
            }
        }
        else
        {
            sprite = body.AddComponent<SpriteRenderer>();
            sprite.sprite = PigSpriteLibrary.Get(c);
            sprite.sortingOrder = 5;
        }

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
            if (model3D != null)
            {
                // The 3D figure stands upright and faces the camera's yaw; only the label is a billboard.
                view.rotation = Quaternion.Euler(0f, cameraRotation.eulerAngles.y, 0f);
                if (label != null) label.transform.rotation = cameraRotation;
            }
            else view.rotation = cameraRotation;
            RefreshLabel();
        }
    }

    internal void DestroyView()
    {
        if (view != null) Object.Destroy(view.gameObject);
        view = null;
        label = null;
        sprite = null;
        model3D = null;
    }

    /// <summary>Return the pig to manual routing when its conveyor is demolished.</summary>
    internal void Spill()
    {
        DestroyView();
        if (!IsUnit) return;
        LongPigData pig = Unit;
        Unit = null;
        GameEvents.PigSentToButcher?.Invoke(pig);
    }
}
