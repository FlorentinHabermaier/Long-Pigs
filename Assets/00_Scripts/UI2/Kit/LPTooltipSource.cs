using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Marks a UI object as having a tooltip (see <see cref="LPTooltip.Attach(GameObject, string)"/>). Static text is
/// serialized (bakes with the prefab); a runtime <see cref="Provider"/> (live text) wins over it.
/// </summary>
[DisallowMultipleComponent]
public class LPTooltipSource : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField, TextArea] private string text;

    /// <summary>Live text, set at runtime (Wire). Null = use <see cref="StaticText"/>.</summary>
    public Func<string> Provider;

    public string StaticText
    {
        get => text;
        set => text = value;
    }

    public string Current
    {
        get
        {
            if (Provider == null) return text;
            try { return Provider(); }
            catch (Exception ex) { Debug.LogException(ex); return null; }
        }
    }

    public void OnPointerEnter(PointerEventData e) => LPTooltipView.Hover(this);

    public void OnPointerExit(PointerEventData e) => LPTooltipView.Unhover(this);

    private void OnDisable() => LPTooltipView.Unhover(this);
}
