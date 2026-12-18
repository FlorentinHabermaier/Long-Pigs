using UnityEngine;

/// <summary>
/// UI 1.0 module M3, prefab "BuildUI" (layer Hud). Holds the child module <see cref="LPHammerMenu"/> (hammer + build
/// list). The building panel is its own module (<see cref="LPPanelHost"/>, prefab "BuildingPanel"). The root itself has
/// no visuals: it shows the global "A LONG PIG DIED" banner (GameEvents.PigDied; deaths within 3 s merge into
/// "N LONG PIGS DIED").
/// </summary>
[DisallowMultipleComponent]
public class LPBuildUI : MonoBehaviour
{
    public static LPBuildUI Instance { get; private set; }

    [SerializeField] private LPHammerMenu hammer;

    private const float DeathMergeSeconds = 3f;
    private const float SingleDeathDelay = 0.6f;
    private int deathsPending;
    private float deathFirstAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ------------------------------------------------------------------------------------------------ life cycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire() => GameEvents.PigDied += OnPigDied;

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        GameEvents.PigDied -= OnPigDied;
    }

    // ------------------------------------------------------------------------------------------------ death banner (plan 3.4, merged within 3 s)

    private void OnPigDied(LongPigData pig)
    {
        if (deathsPending == 0) deathFirstAt = Time.unscaledTime;
        deathsPending++;
    }

    private void Update()
    {
        if (deathsPending == 0) return;
        // A single death shows after a short wait; a second one in that wait holds the banner for the whole window and
        // every death in it is counted into one banner.
        float age = Time.unscaledTime - deathFirstAt;
        if (age < (deathsPending == 1 ? SingleDeathDelay : DeathMergeSeconds)) return;
        int n = deathsPending;
        deathsPending = 0;
        LPUI.Banner(n == 1 ? "A LONG PIG DIED" : n + " LONG PIGS DIED", LPBannerKind.Bad);
    }
}
