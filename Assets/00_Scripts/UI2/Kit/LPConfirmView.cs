using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The <see cref="LPConfirm"/> dialog (module "Confirm", layer Modal). Prefab layout: an inactive "Content" (full-screen
/// click-blocking dim) holding the "Box" (560x240, centre anchor and pivot) with "Text", "Yes" and "No". The default
/// button labels are part of the layout; <see cref="Open"/> only replaces them when a caller passes its own.
/// </summary>
[DisallowMultipleComponent]
public class LPConfirmView : MonoBehaviour
{
    public static LPConfirmView Instance { get; private set; }

    [SerializeField] private GameObject content;
    [SerializeField] private RectTransform box;
    [SerializeField] private TextMeshProUGUI text;
    [SerializeField] private LPButton yes;
    [SerializeField] private LPButton no;

    private LPRestPose boxRest;
    private string yesDefault, noDefault;
    private Action onYes, onNo;
    private int openFrame;

    public bool IsOpen { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ life cycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        boxRest = LPRestPose.Of(box);
        yesDefault = yes.Label != null ? yes.Label.text : null;
        noDefault = no.Label != null ? no.Label.text : null;
        yes.OnClick = () => Answer(true);
        no.OnClick = () => Answer(false);
        content.SetActive(false);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        LPUIRoot.RemoveBack(this);
    }

    // ------------------------------------------------------------------------------------------------ question

    /// <summary>Shows the question (answers an open one with No first). Null labels = the baked defaults.</summary>
    internal void Open(string question, Action yesAction, Action noAction, string yesLabel, string noLabel)
    {
        if (IsOpen) Answer(false);
        IsOpen = true;
        onYes = yesAction;
        onNo = noAction;
        openFrame = Time.frameCount;

        text.text = question ?? "";
        if (yes.Label != null) yes.Label.text = yesLabel ?? yesDefault;
        if (no.Label != null) no.Label.text = noLabel ?? noDefault;

        content.SetActive(true);
        LPUIRoot.PushBack(this, () => { Answer(false); return true; });
        LPAnim.PopIn(box, boxRest);
    }

    /// <summary>Closes the question and runs the chosen callback once.</summary>
    internal void Answer(bool accepted)
    {
        if (!IsOpen) return;
        IsOpen = false;
        LPUIRoot.RemoveBack(this);
        boxRest.Apply(box);
        content.SetActive(false);
        Action a = accepted ? onYes : onNo;
        onYes = onNo = null;
        if (a == null) return;
        try { a(); }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    private void Update()
    {
        if (!IsOpen || Time.frameCount == openFrame) return;
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Answer(true);
    }
}
