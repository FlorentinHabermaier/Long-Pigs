using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Help overlay (ui-spec 7.10): modal-lite panel with the key map (generated from <see cref="GameKeys"/>), the status
/// icon legend and the pen -> butcher -> plant -> dock flow. Opened by the "?" button or H; closed by H, the x button
/// or Esc / right-click through <see cref="UIBack"/> (one press = one layer). Pauses the farm while open (player pause,
/// restored on close: order timers must not run behind a panel that covers the centre). States the whole rulebook
/// (<see cref="GameKeys.RuleBookText"/>, eight sentences) above the key map.
/// </summary>
[DefaultExecutionOrder(70)]
public class HelpOverlayUI : MonoBehaviour
{
    private static HelpOverlayUI instance;
    private RectTransform panel;
    private TMPro.TextMeshProUGUI keysLeft, keysRight, ruleBook;
    private bool heldPause, wasPaused;

    private const float W = 1000f, H = 860f;
    /// <summary>Height of the "Rules" block; the key map and the legend start below it.</summary>
    private const float RulesH = 220f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    public static bool IsOpen => instance != null && instance.panel != null && instance.panel.gameObject.activeSelf;

    public static HelpOverlayUI Ensure()
    {
        if (instance != null) return instance;
        instance = FindAnyObjectByType<HelpOverlayUI>();
        if (instance == null) instance = new GameObject("HelpOverlayUI").AddComponent<HelpOverlayUI>();
        return instance;
    }

    public static void Toggle()
    {
        HelpOverlayUI h = Ensure();
        if (IsOpen) h.Close(); else h.Open();
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        UIBack.Remove(this);
        ReleasePause();
        if (panel != null) Destroy(panel.gameObject);
    }

    private void Update()
    {
        if (IsOpen && InputGate.BlockingModalOpen) { Close(); return; } // a crisis memo / end screen takes over
        var kb = Keyboard.current;
        if (kb == null || InputGate.BlockingModalOpen) return;
        if (kb.ctrlKey.isPressed || kb.altKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed) return;
        if (TextFieldFocused()) return;
        if (kb[GameKeys.Help].wasPressedThisFrame) Toggle();
    }

    public void Open()
    {
        if (panel == null) Build();
        RefreshKeys(); // bindings may have changed in the pause menu
        bool wasOpen = panel.gameObject.activeSelf;
        panel.gameObject.SetActive(true);
        panel.SetAsLastSibling();
        if (!wasOpen) TakePause();
        UIBack.Push(this, () => { if (!IsOpen) return false; Close(); return true; });
    }

    public void Close()
    {
        if (panel != null) panel.gameObject.SetActive(false);
        UIBack.Remove(this);
        ReleasePause();
    }

    private void TakePause()
    {
        GameSpeedUI gs = GameSpeedUI.Instance;
        if (gs == null) { PauseService.Acquire(this, "Help", () => IsOpen, Close); return; }
        wasPaused = gs.IsPlayerPaused;
        if (!wasPaused) gs.SetPaused(true);
        heldPause = true;
    }

    private void ReleasePause()
    {
        if (PauseService.IsHeldBy(this)) PauseService.Release(this);
        if (!heldPause) return;
        heldPause = false;
        GameSpeedUI gs = GameSpeedUI.Instance;
        if (gs != null && !wasPaused) gs.SetPaused(false);
    }

    private void RefreshKeys()
    {
        string key = ColorUtility.ToHtmlStringRGB(UITheme.Text);
        string ctx = ColorUtility.ToHtmlStringRGB(UITheme.Brand);
        if (keysLeft != null) keysLeft.text = GameKeys.KeyMapText(key, ctx, "Global", "Farm", "Build");
        if (keysRight != null) keysRight.text = GameKeys.KeyMapText(key, ctx, "Pen", "Plant", "Dock", "Camera");
        if (ruleBook != null) ruleBook.text = GameKeys.RuleBookText();   // numbers from the live config
    }

    private void Build()
    {
        RectTransform layer = UIRoot.Layer(UILayer.Modal);
        var bg = UITheme.Panel(layer, "HelpOverlay", UIPanelStyle.Dark);
        panel = bg.rectTransform;
        UITheme.Place(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(W, H));

        var title = UITheme.Label(panel, "How the farm works", UITheme.SizeH1, UITheme.Text, true, TextAlignmentOptions.TopLeft, "Title");
        UITheme.TopLeft(title.rectTransform, 24f, 18f, 300f, 32f);
        var rules = UITheme.Label(panel, GameKeys.RulesLine + "  ·  game paused", UITheme.SizeSmall, UITheme.Warn, true, TextAlignmentOptions.MidlineLeft, "Rules");
        UITheme.TopLeft(rules.rectTransform, 330f, 22f, W - 400f, 26f);
        var close = UITheme.IconButton(panel, UIIcon.Close, Close, "Close", "H / Esc");
        UITheme.Place(close.Rect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -14f), new Vector2(40f, 40f));

        string brand = ColorUtility.ToHtmlStringRGB(UITheme.Brand);
        string info = ColorUtility.ToHtmlStringRGB(UITheme.Info);
        var flow = UITheme.Label(panel,
            "<b>Flow</b>  Pen  >  Butcher  >  Processing Plant  >  Shipping Dock  >  order\n" +
            "Belts: a tile pointing <color=#" + brand + ">away</color> from a building is its OUT, one pointing <color=#" + info +
            ">into</color> it is its IN. Arrows on the edges show the ports while the Conveyor tool is on.",
            UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "Flow", true);
        UITheme.TopLeft(flow.rectTransform, 24f, 58f, W - 48f, 66f);

        // rules: the eight sentences of the order / economy rulebook
        var rulesTitle = UITheme.Label(panel, "Rules", UITheme.SizeBody, UITheme.Text, true, TextAlignmentOptions.TopLeft, "RuleBookTitle");
        UITheme.TopLeft(rulesTitle.rectTransform, 24f, 128f, W - 48f, 26f);
        ruleBook = UITheme.Label(panel, GameKeys.RuleBookText(), UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "RuleBook", true);
        ruleBook.overflowMode = TextOverflowModes.Overflow;
        UITheme.TopLeft(ruleBook.rectTransform, 24f, 156f, W - 48f, RulesH - 30f);

        // keys (left)
        string key = ColorUtility.ToHtmlStringRGB(UITheme.Text);
        string ctx = ColorUtility.ToHtmlStringRGB(UITheme.Brand);
        keysLeft = KeyColumn(GameKeys.KeyMapText(key, ctx, "Global", "Farm", "Build"), 24f);
        keysRight = KeyColumn(GameKeys.KeyMapText(key, ctx, "Pen", "Plant", "Dock", "Camera"), 344f);

        // icon legend (right)
        var legendTitle = UITheme.Label(panel, "Status icons", UITheme.SizeBody, UITheme.Text, true, TextAlignmentOptions.TopLeft, "LegendTitle");
        UITheme.TopLeft(legendTitle.rectTransform, 680f, 132f + RulesH, 296f, 26f);
        var legend = UITheme.Rect(panel, "Legend");
        UITheme.TopLeft(legend, 680f, 164f + RulesH, 296f, H - 180f - RulesH);
        var v = UITheme.VStack(legend, 6f);
        v.childForceExpandWidth = false;
        UIStatus[] states =
        {
            UIStatus.Ready, UIStatus.Working, UIStatus.Idle, UIStatus.Blocked, UIStatus.Starving,
            UIStatus.OverCapacity, UIStatus.Sick, UIStatus.Automated, UIStatus.Off
        };
        foreach (UIStatus s in states) UITheme.Chip(legend, s);
        var note = UITheme.Label(legend, "Small chevron in a badge corner = belted / automated.", UITheme.SizeSmall, UITheme.TextDim,
            false, TextAlignmentOptions.TopLeft, "ChevronNote", true);
        UITheme.Layout(note, 296f, 44f);
    }

    private TMPro.TextMeshProUGUI KeyColumn(string text, float x)
    {
        var keys = UITheme.Label(panel, text, UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "Keys", true);
        keys.overflowMode = TextOverflowModes.Overflow;
        UITheme.TopLeft(keys.rectTransform, x, 132f + RulesH, 316f, H - 150f - RulesH);
        return keys;
    }

    private static bool TextFieldFocused()
    {
        var es = EventSystem.current;
        var go = es != null ? es.currentSelectedGameObject : null;
        if (go == null) return false;
        var f = go.GetComponent<TMP_InputField>();
        return f != null && f.isFocused;
    }
}
