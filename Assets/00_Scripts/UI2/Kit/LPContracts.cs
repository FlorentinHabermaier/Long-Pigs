using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================================================================
//  UI 1.0 contract between modules (plan section 3.4). Modules talk only through this file, GameEvents (GameTypes.cs),
//  existing manager events and the sim APIs of plan 3.6.
//  Providers are set in the implementer's Awake and cleared in OnDestroy; every call is a safe no-op without provider.
//  Static events survive a scene reload: subscribers MUST unsubscribe in OnDestroy.
// =====================================================================================================================

/// <summary>Butch portraits (file name = enum name in Resources/UI/Butch).</summary>
public enum LPMood { Regular, Explaining, Approving, Annoyed, Laughing, Thinking, Cool }

public enum LPBannerKind { Neutral, Good, Bad }

/// <summary>Shared UI services and state.</summary>
public static class LPUI
{
    // ------------------------------------------------------------------------------------------------ providers
    /// <summary>M1 LPBanner: (text, kind, seconds).</summary>
    public static Action<string, LPBannerKind, float> BannerProvider;
    /// <summary>M4 LPButch: (text, mood, priority 0 chatter .. 3 critical).</summary>
    public static Action<string, LPMood, int> SayProvider;
    /// <summary>M1 menus.</summary>
    public static Action OpenPauseMenuProvider, OpenSettingsProvider, OpenInfoProvider;
    /// <summary>M1 LPEndScreen.</summary>
    public static Func<bool> EndScreenShowingProvider;

    // ------------------------------------------------------------------------------------------------ shared state
    private static Building openPanel;
    /// <summary>M3 (build menu list open). Read by M4 (tutorial) and others.</summary>
    public static bool BuildMenuOpen;

    public static event Action<Building> PanelOpened, PanelClosed;

    private static readonly Dictionary<string, RectTransform> targets = new Dictionary<string, RectTransform>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        BannerProvider = null;
        SayProvider = null;
        OpenPauseMenuProvider = OpenSettingsProvider = OpenInfoProvider = null;
        EndScreenShowingProvider = null;
        openPanel = null;
        BuildMenuOpen = false;
        PanelOpened = PanelClosed = null;
        targets.Clear();
    }

    // ------------------------------------------------------------------------------------------------ calls

    /// <summary>Big short event banner (UPPERCASE, &lt;= 28 chars). Never takes clicks.</summary>
    public static void Banner(string text, LPBannerKind kind = LPBannerKind.Neutral, float seconds = 2.2f)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (BannerProvider == null) { Debug.Log("[Banner] " + text); return; }
        LPEvents.Safe(() => BannerProvider(text, kind, seconds));
    }

    /// <summary>Butch pops in and says something (only for "something new" and the tutorial).</summary>
    public static void Say(string text, LPMood mood = LPMood.Regular, int priority = 1)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (SayProvider == null) { Debug.Log("[Butch] " + text); return; }
        LPEvents.Safe(() => SayProvider(text, mood, priority));
    }

    public static void OpenPauseMenu() { if (OpenPauseMenuProvider != null) LPEvents.Safe(OpenPauseMenuProvider); }
    public static void OpenSettings() { if (OpenSettingsProvider != null) LPEvents.Safe(OpenSettingsProvider); }
    public static void OpenInfo() { if (OpenInfoProvider != null) LPEvents.Safe(OpenInfoProvider); }

    public static bool EndScreenShowing
    {
        get
        {
            if (EndScreenShowingProvider == null) return false;
            try { return EndScreenShowingProvider(); }
            catch (Exception ex) { Debug.LogException(ex); return false; }
        }
    }

    /// <summary>Building whose panel is open (null = none). Written only by M3 through <see cref="SetOpenPanel"/>.</summary>
    public static Building OpenPanelBuilding => openPanel != null ? openPanel : null;

    /// <summary>M3: sets the open panel's building; raises PanelClosed(old) then PanelOpened(new) when it changes.</summary>
    public static void SetOpenPanel(Building b)
    {
        Building old = openPanel != null ? openPanel : null;
        if (old == b) return;
        openPanel = b;
        if (old != null) { var h = PanelClosed; if (h != null) LPEvents.Safe(() => h(old)); }
        if (b != null) { var h = PanelOpened; if (h != null) LPEvents.Safe(() => h(b)); }
    }

    // ------------------------------------------------------------------------------------------------ pointer targets

    /// <summary>Registers a UI element the tutorial pointer can point at (ids in <see cref="LPTargets"/>).</summary>
    public static void RegisterTarget(string id, RectTransform rt)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (rt == null) { targets.Remove(id); return; }
        targets[id] = rt;
    }

    public static void UnregisterTarget(string id)
    {
        if (!string.IsNullOrEmpty(id)) targets.Remove(id);
    }

    /// <summary>The registered element, or null when missing / destroyed / inactive.</summary>
    public static RectTransform FindTarget(string id)
    {
        if (string.IsNullOrEmpty(id) || !targets.TryGetValue(id, out RectTransform rt)) return null;
        if (rt == null) { targets.Remove(id); return null; }
        return rt.gameObject.activeInHierarchy ? rt : null;
    }
}

/// <summary>Pointer target ids (tutorial). Anyone registers with <see cref="LPUI.RegisterTarget"/>, M4 reads.</summary>
public static class LPTargets
{
    public const string Hammer = "build.hammer";
    public const string PenHarvest = "panel.pen.harvest";
    public const string PenBuy = "panel.pen.buy";
    public const string PenGrowMax = "panel.pen.growmax";
    public const string PenFeed = "panel.pen.feed";
    public const string Pause = "hud.pause";
    public const string Play = "hud.play";
    public const string Inventory = "hud.inventory";
    public const string DemolishTab = "panel.demolish";

    /// <summary>"build.entry.Pen", "build.entry.Harvestry", "build.entry.Butchery", "build.entry.FeedStore", "build.entry.Conveyor", "build.entry.Dispatchery".</summary>
    public static string BuildEntry(BuildingKind k) => "build.entry." + LPNames.BuildingKey(k);

    /// <summary>"panel.feed.feed.5", "panel.feed.growmax.1".</summary>
    public static string FeedBuy(FeedType f, int n) => "panel.feed." + (f == FeedType.GrowMax ? "growmax" : "feed") + "." + n;

    /// <summary>"panel.butchery.Mince", "panel.butchery.Sausage", "panel.butchery.Steak".</summary>
    public static string ButcheryProduct(ResourceType p) => "panel.butchery." + LPNames.ProductKey(p);

    public static string OrderAccept(int slot) => "order.accept." + slot;
    public static string OrderDecline(int slot) => "order.decline." + slot;
    public static string OrderShip(int slot) => "order.ship." + slot;
}

/// <summary>Run start / restart / quit. Statics survive scene reloads (that is how "Try again" skips the menu).</summary>
public static class LPGameFlow
{
    /// <summary>Main menu (M1) sets it before StartRun; read by M4 RunFlow.</summary>
    public static bool TutorialEnabled;
    /// <summary>End screen "Try again" (M1): the next scene load starts a run at once (M1 resets it).</summary>
    public static bool SkipMainMenuOnce;
    public static bool RunStarted { get; private set; }
    /// <summary>"broke" / "promoted" (M4 sets before GameEvents.GameOver / Promoted).</summary>
    public static string EndReason;

    public const string ReasonBroke = "broke";
    public const string ReasonPromoted = "promoted";

    /// <summary>M4 RunFlow listens. Argument = tutorial.</summary>
    public static event Action<bool> RunStartRequested;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        TutorialEnabled = false;
        SkipMainMenuOnce = false;
        RunStarted = false;
        EndReason = null;
        RunStartRequested = null;
    }

    /// <summary>Starts the run once per scene load (further calls are ignored).</summary>
    public static void StartRun(bool tutorial)
    {
        if (RunStarted) return;
        RunStarted = true;
        TutorialEnabled = tutorial;
        EndReason = null;
        var h = RunStartRequested;
        if (h != null) LPEvents.Safe(() => h(tutorial));
    }

    /// <summary>Reloads the active scene (fresh farm). skipMenu = start a run right away (no tutorial).</summary>
    public static void ReloadScene(bool skipMenu)
    {
        SkipMainMenuOnce = skipMenu;
        RunStarted = false;
        EndReason = null;
        InputGate.MenuOpen = false;
        PauseService.ReleaseAll("reload");
        PauseService.SetSpeed(1f);
        LPAnim.StopAll();
        Scene scene = SceneManager.GetActiveScene();
        if (scene.buildIndex >= 0) { SceneManager.LoadScene(scene.buildIndex); return; }
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.name);
#endif
    }

    public static void QuitGame()
    {
        PlayerPrefs.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}

/// <summary>Game events of the UI 1.0 (Raise* by the owner module, listened to by M1 / M4). Handlers are isolated.</summary>
public static class LPGameEvents
{
    /// <summary>M2: order shipped (order, reward paid).</summary>
    public static event Action<Order, int> OrderShipped;
    /// <summary>M2: offer withdrawn because its accept window ran out.</summary>
    public static event Action<Order> OrderExpired;
    /// <summary>M3: GrowMax doses given in a pen (pen, doses).</summary>
    public static event Action<Pen, int> GrowMaxDosed;
    /// <summary>M3: Feed button pressed in a pen (pen, long pigs fed). Manual feeding.</summary>
    public static event Action<Pen, int> PenFed;
    /// <summary>M3: feed bought (type, units, money spent).</summary>
    public static event Action<FeedType, int, int> FeedBought;
    /// <summary>M3: Butchery finished one product.</summary>
    public static event Action<ResourceType> ProductMade;
    /// <summary>M3: pen went from &lt;= capacity to &gt; capacity.</summary>
    public static event Action<Pen> PenOverCapacity;
    /// <summary>M3: Feed stock hit 0 while pens hold living long pigs (once per empty period).</summary>
    public static event Action OutOfFeed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        OrderShipped = null; OrderExpired = null; GrowMaxDosed = null; PenFed = null; FeedBought = null;
        ProductMade = null; PenOverCapacity = null; OutOfFeed = null;
    }

    public static void RaiseOrderShipped(Order o, int reward) => LPEvents.Each(OrderShipped, h => h(o, reward));
    public static void RaiseOrderExpired(Order o) => LPEvents.Each(OrderExpired, h => h(o));
    public static void RaiseGrowMaxDosed(Pen pen, int doses) => LPEvents.Each(GrowMaxDosed, h => h(pen, doses));
    public static void RaisePenFed(Pen pen, int fed) => LPEvents.Each(PenFed, h => h(pen, fed));
    public static void RaiseFeedBought(FeedType type, int units, int spent) => LPEvents.Each(FeedBought, h => h(type, units, spent));
    public static void RaiseProductMade(ResourceType product) => LPEvents.Each(ProductMade, h => h(product));
    public static void RaisePenOverCapacity(Pen pen) => LPEvents.Each(PenOverCapacity, h => h(pen));
    public static void RaiseOutOfFeed() => LPEvents.Each(OutOfFeed, h => h());
}

/// <summary>Crisis presenter (M4 LPCrisisPrompt implements it).</summary>
public interface ILPCrisisPresenter
{
    bool IsOpen { get; }
    CrisisInfo Current { get; }
    void EnsureShown(CrisisInfo info);
    void Withdraw(CrisisInfo info);
    void ReportOutcome(CrisisInfo info, string outcome);
    void NotifyResolved(CrisisInfo info, int index);
}

/// <summary>
/// Drop-in for the old CrisisUI statics used by PenCrises / InputGate / CameraRig. Without a presenter
/// <see cref="Exists"/> is false and PenCrises falls back to its own IMGUI prompt.
/// </summary>
public static class LPCrisis
{
    /// <summary>M4 LPCrisisPrompt sets it in Awake, clears it in OnDestroy.</summary>
    public static ILPCrisisPresenter Presenter;
    /// <summary>PenCrises sets these (seconds until the default option / index of the default option).</summary>
    public static Func<CrisisInfo, float> TimeRemainingProvider;
    public static Func<CrisisInfo, int> DefaultOptionProvider;

    /// <summary>(crisis, chosen index) after PenCrises resolved it.</summary>
    public static event Action<CrisisInfo, int> Resolved;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Presenter = null;
        TimeRemainingProvider = null;
        DefaultOptionProvider = null;
        Resolved = null;
    }

    private static ILPCrisisPresenter Live
    {
        get
        {
            var p = Presenter;
            if (p == null) return null;
            if (p is UnityEngine.Object o && o == null) { Presenter = null; return null; }
            if (p is Behaviour b && !b.isActiveAndEnabled) return null;
            return p;
        }
    }

    public static bool Exists => Live != null;

    public static bool IsOpen
    {
        get
        {
            var p = Live;
            if (p == null) return false;
            try { return p.IsOpen; }
            catch (Exception ex) { Debug.LogException(ex); return false; }
        }
    }

    public static CrisisInfo Current => Live?.Current;

    /// <summary>Seconds until the default option is taken (-1 = unknown).</summary>
    public static float TimeRemaining(CrisisInfo info)
    {
        if (info == null || TimeRemainingProvider == null) return -1f;
        try { return TimeRemainingProvider(info); }
        catch (Exception ex) { Debug.LogException(ex); return -1f; }
    }

    /// <summary>Index of the default option (-1 = none).</summary>
    public static int DefaultOption(CrisisInfo info)
    {
        if (info == null || DefaultOptionProvider == null) return -1;
        try { return DefaultOptionProvider(info); }
        catch (Exception ex) { Debug.LogException(ex); return -1; }
    }

    public static void EnsureShown(CrisisInfo info) { var p = Live; if (p != null && info != null) LPEvents.Safe(() => p.EnsureShown(info)); }
    public static void Withdraw(CrisisInfo info) { var p = Live; if (p != null && info != null) LPEvents.Safe(() => p.Withdraw(info)); }
    public static void ReportOutcome(CrisisInfo info, string outcome) { var p = Live; if (p != null && info != null) LPEvents.Safe(() => p.ReportOutcome(info, outcome)); }

    public static void NotifyResolved(CrisisInfo info, int index)
    {
        var p = Live;
        if (p != null && info != null) LPEvents.Safe(() => p.NotifyResolved(info, index));
        LPEvents.Each(Resolved, h => h(info, index));
    }
}

/// <summary>Exception isolation for contract calls: one broken listener never breaks the raiser or other listeners.</summary>
public static class LPEvents
{
    public static void Safe(Action a)
    {
        if (a == null) return;
        try { a(); }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    public static void Each<T>(T multicast, Action<T> call) where T : Delegate
    {
        if (multicast == null || call == null) return;
        foreach (Delegate d in multicast.GetInvocationList())
        {
            try { call((T)d); }
            catch (Exception ex) { Debug.LogException(ex); }
        }
    }
}
