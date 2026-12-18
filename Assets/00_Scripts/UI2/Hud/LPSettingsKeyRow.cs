using TMPro;
using UnityEngine;

/// <summary>
/// One rebindable-key row of <see cref="LPSettingsMenu"/>: action label + key button. The settings menu bakes one
/// inactive row as its template and clones it per <see cref="GameKeys.RebindableKeys"/> entry at runtime.
/// </summary>
[DisallowMultipleComponent]
public class LPSettingsKeyRow : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private LPButton button;

    public TextMeshProUGUI Label => label;
    public LPButton Button => button;
    public RectTransform Rect => (RectTransform)transform;
}
