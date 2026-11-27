using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Single source of truth for pausing the game (Time.timeScale = 0).
///
/// A modal that needs the farm frozen calls <see cref="Acquire"/> with itself as owner and a predicate that says
/// whether it is really on screen and answerable; it calls <see cref="Release"/> when it closes. While at least one
/// owner holds the pause, the time scale is kept at 0 (other scripts cannot "unpause" behind a modal). When the last
/// owner releases, the time scale that was active before the first pause is restored.
///
/// Nobody else should write Time.timeScale = 0 directly. <see cref="PauseWatchdog"/> catches the cases that slip
/// through anyway (an owner that never released, a modal that is invisible / destroyed, a raw timeScale = 0).
/// </summary>
public static class PauseService
{
    private class Holder
    {
        public object Owner;
        public string Label;
        public Func<bool> IsVisible;
        public Action OnForcedRelease;
    }

    private static readonly List<Holder> holders = new List<Holder>();
    private static float resumeScale = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        holders.Clear();
        resumeScale = 1f;
    }

    /// <summary>True while any owner holds the pause.</summary>
    public static bool IsPaused { get { Prune(); return holders.Count > 0; } }

    /// <summary>True while the given owner holds the pause.</summary>
    public static bool IsHeldBy(object owner) => Find(owner) != null;

    /// <summary>Time scale that is restored when the last owner releases.</summary>
    public static float ResumeScale => resumeScale > 0f ? resumeScale : 1f;

    /// <summary>
    /// Pauses the game for <paramref name="owner"/>. Acquiring twice with the same owner counts once (label / predicate
    /// are updated). <paramref name="isVisible"/> must return true while the modal is on screen and answerable; null
    /// means "trust me". <paramref name="onForcedRelease"/> is called if the watchdog had to break this pause.
    /// </summary>
    public static void Acquire(object owner, string label, Func<bool> isVisible, Action onForcedRelease = null)
    {
        if (owner == null) return;
        Prune();
        Holder h = Find(owner);
        if (h == null)
        {
            if (holders.Count == 0 && Time.timeScale > 0f) resumeScale = Time.timeScale;
            h = new Holder { Owner = owner };
            holders.Add(h);
        }
        h.Label = string.IsNullOrEmpty(label) ? owner.ToString() : label;
        h.IsVisible = isVisible;
        h.OnForcedRelease = onForcedRelease;
        Time.timeScale = 0f;
        PauseWatchdog.EnsureExists();
    }

    /// <summary>Releases the owner's pause. Unknown owners are ignored. The last release restores the time scale.</summary>
    public static void Release(object owner)
    {
        if (owner == null) return;
        Holder h = Find(owner);
        if (h == null) return;
        holders.Remove(h);
        Prune();
        if (holders.Count == 0 && Time.timeScale <= 0f) Time.timeScale = ResumeScale;
    }

    /// <summary>Drops every pause (scene restart, watchdog). Restores the time scale.</summary>
    public static void ReleaseAll(string reason)
    {
        if (holders.Count > 0 && !string.IsNullOrEmpty(reason))
            Debug.Log($"[PauseService] Releasing all pauses ({reason}): {Describe()}");
        holders.Clear();
        if (Time.timeScale <= 0f) Time.timeScale = ResumeScale;
    }

    /// <summary>
    /// The one way to change the game speed (1x/2x/3x, the bot's fast-forward). While paused only the resume scale
    /// changes, so the speed applies the moment the last pause is released. Never pass 0: use Acquire for pausing.
    /// </summary>
    public static void SetSpeed(float scale)
    {
        scale = Mathf.Clamp(scale, 0.01f, 100f);
        resumeScale = scale;
        Prune();
        if (holders.Count == 0) Time.timeScale = scale;
    }

    /// <summary>Human-readable list of the current pause owners (for logs).</summary>
    public static string Describe()
    {
        Prune();
        if (holders.Count == 0) return "(no pause owner)";
        var sb = new StringBuilder();
        for (int i = 0; i < holders.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(holders[i].Label);
            sb.Append(SafeVisible(holders[i]) ? " [visible]" : " [NOT visible]");
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- used by the watchdog

    /// <summary>Keeps the time scale at 0 while someone holds the pause.</summary>
    internal static void Enforce()
    {
        Prune();
        if (holders.Count > 0 && Time.timeScale != 0f) Time.timeScale = 0f;
    }

    /// <summary>True when at least one holder is on screen and answerable.</summary>
    internal static bool AnyVisibleHolder()
    {
        Prune();
        for (int i = 0; i < holders.Count; i++)
            if (SafeVisible(holders[i])) return true;
        return false;
    }

    /// <summary>Breaks every pause and tells the owners (they may re-show and re-acquire).</summary>
    internal static void ForceReleaseAll()
    {
        var broken = new List<Holder>(holders);
        holders.Clear();
        Time.timeScale = ResumeScale;
        foreach (Holder h in broken)
        {
            if (h.OnForcedRelease == null) continue;
            try { h.OnForcedRelease(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    private static bool SafeVisible(Holder h)
    {
        if (h.IsVisible == null) return true;
        try { return h.IsVisible(); }
        catch (Exception e) { Debug.LogException(e); return false; }
    }

    private static Holder Find(object owner)
    {
        if (owner == null) return null;
        for (int i = 0; i < holders.Count; i++)
            if (ReferenceEquals(holders[i].Owner, owner)) return holders[i];
        return null;
    }

    /// <summary>Destroyed Unity objects that never released (scene unload) must not freeze the game.</summary>
    private static void Prune()
    {
        for (int i = holders.Count - 1; i >= 0; i--)
        {
            object o = holders[i].Owner;
            if (o == null || (o is UnityEngine.Object uo && uo == null)) holders.RemoveAt(i);
        }
    }
}

/// <summary>
/// Safety net against soft-locks: if Time.timeScale is 0 for more than <see cref="StuckSeconds"/> (unscaled) while no
/// visible, answerable modal holds the pause, it logs a warning naming the culprit and restores the time scale.
/// Created automatically; lives across scene loads.
/// </summary>
[DefaultExecutionOrder(10000)]
public class PauseWatchdog : MonoBehaviour
{
    public const float StuckSeconds = 1f;

    private static PauseWatchdog instance;
    private float stuckFor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot() => EnsureExists();

    public static void EnsureExists()
    {
        if (instance != null || !Application.isPlaying) return;
        var go = new GameObject("PauseWatchdog");
        // No DontSave: such objects survive leaving play mode in the editor and leak. DontDestroyOnLoad is enough.
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PauseWatchdog>();
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        if (instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        stuckFor = 0f;
        // A fresh run never starts frozen: modals of the old scene are gone.
        if (!PauseService.IsPaused && Time.timeScale <= 0f) Time.timeScale = PauseService.ResumeScale;
    }

    private void LateUpdate()
    {
        PauseService.Enforce();

        if (Time.timeScale > 0f) { stuckFor = 0f; return; }
        if (PauseService.AnyVisibleHolder()) { stuckFor = 0f; return; }

        stuckFor += Time.unscaledDeltaTime;
        if (stuckFor < StuckSeconds) return;
        stuckFor = 0f;

        string culprit = PauseService.IsPaused
            ? PauseService.Describe()
            : "no pause owner: some script set Time.timeScale = 0 directly (use PauseService.Acquire/Release)";
        Debug.LogWarning($"[PauseWatchdog] Game was paused for > {StuckSeconds:0.#}s without a visible modal. " +
                         $"Culprit: {culprit}. Restoring time scale {PauseService.ResumeScale:0.##}.");
        PauseService.ForceReleaseAll();
    }
}
