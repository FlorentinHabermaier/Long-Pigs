using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// "How it works" (plan 1.9), module "InfoOverlay" on layer Menu: top bar "i", H key, pause menu "How to play". Dim +
/// Paper_on_Board (320, 180, 1280, 720), production chain Pen -> Harvestry -> Fresh Cut -> Butchery -> Mince / Sausage /
/// Steak -> ship (icons, baked), the rule book (GameKeys.RuleBookText, refreshed on every open) and Close.
/// LPUI.OpenInfo toggles it; H / Esc close it.
/// </summary>
[DisallowMultipleComponent]
public class LPInfoOverlay : MonoBehaviour
{
    public static LPInfoOverlay Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.visible;

    [SerializeField] private GameObject content;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform frame, paper;
    [SerializeField] private TextMeshProUGUI rules;
    [SerializeField] private LPButton close;

    private LPRestPose frameRest, paperRest;
    private bool visible;
    private int shownFrame = -10;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ============================================================================================ text

    private static string RuleBook()
    {
        try { return GameKeys.RuleBookText(); }
        catch (Exception ex) { Debug.LogException(ex); return ""; }
    }

    // ============================================================================================ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        frameRest = LPRestPose.Of(frame);
        paperRest = LPRestPose.Of(paper);
        close.OnClick = Hide;
        LPUI.OpenInfoProvider = Toggle;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (LPUI.OpenInfoProvider == (Action)Toggle) LPUI.OpenInfoProvider = null;
        LPUIRoot.RemoveBack(this);
        LPMenu.Release(this);
    }

    // ============================================================================================ show / hide

    /// <summary>LPUI.OpenInfo: opens, or closes when already open.</summary>
    public void Toggle()
    {
        if (visible) Hide();
        else Show();
    }

    public void Show()
    {
        if (LPUI.EndScreenShowing) return;
        if (visible) { transform.SetAsLastSibling(); return; }
        visible = true;
        shownFrame = Time.frameCount;
        rules.text = RuleBook();
        content.SetActive(true);
        transform.SetAsLastSibling();
        LPMenu.Hold(this, "How it works", () => this != null && visible && content.activeInHierarchy);
        LPUIRoot.PushBack(this, Hide);
        LPMenu.PopIn(group, paper, paperRest);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        LPUIRoot.RemoveBack(this);
        LPAnim.Stop(group);
        paperRest.Apply(paper);
        content.SetActive(false);
        LPMenu.Release(this);
    }

    private void Update()
    {
        if (!visible || Time.frameCount == shownFrame || LPConfirm.IsOpen) return;
        // H closes it again (the HUD's H handler is blocked while a menu holds InputGate.MenuOpen)
        var kb = Keyboard.current;
        if (kb == null) return;
        Key help = GameKeys.Help;
        if (help != Key.None && kb[help].wasPressedThisFrame && LPUIRoot.BackContains(this) && IsTopMenu()) Hide();
    }

    /// <summary>True when no other menu module was raised above this one.</summary>
    private bool IsTopMenu() => transform.GetSiblingIndex() == transform.parent.childCount - 1;

    private void LateUpdate()
    {
        if (visible) LPMenu.FitFrame(frame, frameRest);
    }
}
