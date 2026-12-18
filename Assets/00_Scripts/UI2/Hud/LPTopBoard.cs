using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 1.0 top board ("UI - Base.png", plan 1.2), child module "TopBoard" of the HUD: Main_Board with the Money / Feed /
/// GrowMax counters and the Pause, Play (speed), Settings and Info buttons, anchored top-left.
///  * Counters read <see cref="Services.Resources"/>; values from 10,000 up are shown compact ("12.3k").
///  * Play shows the current speed (Play / Play_2x / Play_3x: "button changes to new state when speed changed").
///    While the player pause holds, Pause has a pressed look (scale 0.94, tint 0.85) and Play is dimmed (tint 0.6).
///  * Money shortfall (<see cref="ResourceManager.SpendFailed"/> for Money): the coin counter shakes and the banner
///    says "NOT ENOUGH MONEY". This is the ONLY place that reacts to SpendFailed.
///  * On narrow canvases the board shrinks around its top-left corner so it never runs under the products board.
/// </summary>
[DisallowMultipleComponent]
public class LPTopBoard : MonoBehaviour
{
    /// <summary>Extra pointer target ids (not in LPTargets) for the tutorial: the three counters.</summary>
    public const string TargetMoney = "hud.money", TargetFeed = "hud.feed", TargetGrowMax = "hud.growmax";

    /// <summary>One resource counter: frame (tooltip host), icon and number in a group that shakes as a whole.</summary>
    [Serializable]
    private class Counter
    {
        public RectTransform Group;
        public Image Frame;
        public TextMeshProUGUI Number;
        [NonSerialized] public int Shown;
    }

    [SerializeField] private RectTransform board;
    [SerializeField] private Counter money, feed, growMax;
    [SerializeField] private LPButton pauseButton, playButton, settingsButton, infoButton;

    private LPRestPose boardRest;
    private ResourceManager boundManager;
    private IResources boundResources;
    private int lastSpeed = -1;
    private bool lastPaused;
    private float lastShortfallBanner = -10f;

    // ------------------------------------------------------------------------------------------------ lifecycle

    private void Awake()
    {
        Wire();
    }

    private void Wire()
    {
        boardRest = LPRestPose.Of(board);

        pauseButton.OnClick = LPSpeedControl.TogglePause;
        playButton.OnClick = LPSpeedControl.PressPlay;
        settingsButton.OnClick = LPUI.OpenSettings;
        infoButton.OnClick = LPUI.OpenInfo;
        // live text: the Help key can be rebound in the settings
        LPTooltip.Attach(infoButton.gameObject, () => "How it works (" + GameKeys.Name(GameKeys.Help) + ")");

        LPTooltip.Attach(money.Frame.gameObject, () =>
            "Money: " + LPNames.Money(Get(ResourceType.Money)) + "\nRun out with nothing left to sell and you're fired.");
        LPTooltip.Attach(feed.Frame.gameObject, () =>
            "Feed: " + Get(ResourceType.FeedStandard) + " in stock.\nLong pigs eat it. Buy more at the Feed Store.");
        LPTooltip.Attach(growMax.Frame.gameObject, () =>
            "GrowMax: " + Get(ResourceType.FeedGrowMax) + " in stock.\nDose a Pen from its panel: faster growth, worse welfare.");

        LPUI.RegisterTarget(TargetMoney, money.Group);
        LPUI.RegisterTarget(TargetFeed, feed.Group);
        LPUI.RegisterTarget(TargetGrowMax, growMax.Group);
        LPUI.RegisterTarget(LPTargets.Pause, pauseButton.Rect);
        LPUI.RegisterTarget(LPTargets.Play, playButton.Rect);
        LPSpeedControl.Indicator = pauseButton.Rect;
        LPSpeedControl.Changed += OnSpeedChanged;

        money.Shown = feed.Shown = growMax.Shown = int.MinValue;
        TryBind();
        RefreshCounters(true);
        RefreshSpeed(true);
    }

    private void OnDestroy()
    {
        LPSpeedControl.Changed -= OnSpeedChanged;
        Unbind();
        if (pauseButton != null && LPSpeedControl.Indicator == pauseButton.Rect) LPSpeedControl.Indicator = null;
        LPUI.UnregisterTarget(LPTargets.Pause);
        LPUI.UnregisterTarget(LPTargets.Play);
        LPUI.UnregisterTarget(TargetMoney);
        LPUI.UnregisterTarget(TargetFeed);
        LPUI.UnregisterTarget(TargetGrowMax);
    }

    private void Update()
    {
        if ((Services.Resources != null && Services.Resources != boundResources) ||
            (boundManager == null && ResourceManager.Instance != null))
            TryBind();
        RefreshCounters(false);
        RefreshSpeed(false);
        FitWidth();
    }

    // ------------------------------------------------------------------------------------------------ fit

    /// <summary>Right edge of the Main_Board art (design px) and left edge of the TopRight products board / clipboards.</summary>
    private const float BoardRight = 90f + 1155f, ProductsLeftFromRight = 1920f - 1345f, FitGap = 8f;

    /// <summary>
    /// Top board is anchored TopLeft, the products board + clipboards TopRight. On canvases narrower than ~1830 units
    /// (UI scale above ~105 %, 16:10 / 4:3) they would overlap and the products board (drawn later, raycast) would cover
    /// Settings / Info. Shrink the board (relative to its baked scale) around its top-left corner until it fits.
    /// </summary>
    private void FitWidth()
    {
        float w = LPUIRoot.CanvasSize.x;
        float k = w > 1f ? Mathf.Clamp((w - ProductsLeftFromRight - FitGap) / BoardRight, 0.5f, 1f) : 1f;
        Vector3 target = boardRest.Scale * k;
        if (board.localScale != target) board.localScale = target;
    }

    // ------------------------------------------------------------------------------------------------ resources

    private static int Get(ResourceType t) => Services.Resources != null ? Services.Resources.Get(t) : 0;

    private void TryBind()
    {
        IResources res = Services.Resources;
        ResourceManager rm = res as ResourceManager;
        if (rm == null) rm = ResourceManager.Instance;
        if (res == null) res = rm;
        if (res == boundResources && rm == boundManager) return;
        Unbind();
        boundResources = res;
        boundManager = rm;
        if (boundManager != null) boundManager.SpendFailed += OnSpendFailed;
    }

    private void Unbind()
    {
        if (boundManager != null) boundManager.SpendFailed -= OnSpendFailed;
        boundManager = null;
        boundResources = null;
    }

    private void RefreshCounters(bool force)
    {
        SetCounter(money, Get(ResourceType.Money), force);
        SetCounter(feed, Get(ResourceType.FeedStandard), force);
        SetCounter(growMax, Get(ResourceType.FeedGrowMax), force);
    }

    private static void SetCounter(Counter c, int value, bool force)
    {
        if (!force && value == c.Shown) return;
        bool gained = c.Shown != int.MinValue && value > c.Shown;
        c.Shown = value;
        c.Number.text = LPNames.Compact(value);
        if (gained && !force) LPAnim.Punch(c.Number.rectTransform, 1.12f, 0.2f);
    }

    private void OnSpendFailed(ResourceType type, int missing)
    {
        if (type != ResourceType.Money) return;
        LPAnim.Shake(money.Group, 8f, 0.35f);
        // one banner per burst (Shift-buy spam, repeated build clicks)
        if (Time.unscaledTime - lastShortfallBanner < 1f) return;
        lastShortfallBanner = Time.unscaledTime;
        LPUI.Banner("NOT ENOUGH MONEY", LPBannerKind.Bad);
    }

    // ------------------------------------------------------------------------------------------------ speed

    private void OnSpeedChanged() => RefreshSpeed(false);

    private void RefreshSpeed(bool force)
    {
        int speed = LPSpeedControl.Speed;
        bool paused = LPSpeedControl.IsPlayerPaused;
        if (!force && speed == lastSpeed && paused == lastPaused) return;
        bool speedChanged = lastSpeed != -1 && speed != lastSpeed;
        lastSpeed = speed;
        lastPaused = paused;

        playButton.SetSprite(speed >= 3 ? LPSprites.FramedPlay3x : speed == 2 ? LPSprites.FramedPlay2x : LPSprites.FramedPlay);
        playButton.Tint = paused ? new Color(0.6f, 0.6f, 0.6f, 1f) : Color.white;
        playButton.Tooltip = paused
            ? "Resume at " + speed + "x (Space)"
            : "Speed " + speed + "x - click for " + (speed >= 3 ? 1 : speed + 1) + "x (F1 / F2 / F3, Tab)";
        if (speedChanged && !force) playButton.Pulse();

        pauseButton.Tint = paused ? new Color(0.85f, 0.85f, 0.85f, 1f) : Color.white;
        pauseButton.BaseScale = paused ? 0.94f : 1f;
        pauseButton.Tooltip = paused ? "Resume (Space)" : "Pause (Space)";
    }
}
