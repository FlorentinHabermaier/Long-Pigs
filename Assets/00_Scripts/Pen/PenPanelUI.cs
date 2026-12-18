// UI 1.0 (plan 2.2 / 5.2): replacement of UI/PenPanelUI.cs (logic only, class name unchanged).
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pen logic used by the UI 1.0 Pen panel (<see cref="LPPenPanel"/>), the tutorial and automation: buy long pigs, harvest
/// the ready ones. No UI of its own.
///
/// Design notes kept from T08:
/// - There is NO welfare score. A long pig is described only by what you could see standing at the fence.
/// - Act 1 shows names, Act 2+ IDs (LongPigNames.DisplayName), Act 3 lets the old names flicker through.
/// </summary>
[DefaultExecutionOrder(110)]
public class PenPanelUI : MonoBehaviour
{
    // Prices, bulk count and new-pig ranges: GameConfig.PigEconomy / PigBalance. Thresholds: PigBalance.
    private static PigEconomyConfig Economy => GameConfig.Instance.PigEconomy;
    private static PigBalanceConfig Balance => GameConfig.Instance.PigBalance;

    [Header("Audio (optional)")]
    [SerializeField] private AudioClip buyClip;
    [SerializeField] private AudioClip sendClip;
    [SerializeField] private AudioClip errorClip;

    private AudioSource audioSource;

    // ------------------------------------------------------------------ lifecycle

    /// <summary>The pen logic of the running scene (null when none).</summary>
    public static PenPanelUI Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------ public code API (tutorial, automation, panel)

    /// <summary>True while the UI 1.0 building panel shows a pen.</summary>
    public bool IsShowing
    {
        get
        {
            Building b = LPUI.OpenPanelBuilding;
            return b != null && b.GetComponentInChildren<Pen>() != null;
        }
    }

    /// <summary>Price of one new long pig right now (rises per act).</summary>
    public int UnitPrice => CurrentPigPrice();

    /// <summary>Long pigs bought by Shift + Buy / Shift+B.</summary>
    public int BulkBuyCount => Mathf.Max(1, Economy.bulkBuyCount);

    /// <summary>Default market weight (PigBalance.marketKg); a pen's own Auto-ship weight wins.</summary>
    public float ReadyWeightKg => Balance.marketKg;

    /// <summary>Market weight of this pen (its Auto-ship weight), else <see cref="ReadyWeightKg"/>.</summary>
    public float MarketWeightOf(IPen pen) => PenSimulation.MarketWeightOf(pen);

    public static float MinSendWeight => Balance.minSlaughterKg;

    /// <summary>
    /// Buys up to <paramref name="count"/> long pigs into <paramref name="pen"/> (same price, same factory, refund at the
    /// hard limit). Returns the number bought.
    /// </summary>
    public int TryBuyUnits(IPen pen, int count) => TryBuyUnits(pen, count, out _);

    /// <summary>Why a pen at capacity takes nobody in Act 1.</summary>
    public const string Act1FullReason = "This pen is full. Build another Pen.";

    /// <summary>As <see cref="TryBuyUnits(IPen,int)"/>; <paramref name="failReason"/> says why it stopped early (null = all bought).</summary>
    public int TryBuyUnits(IPen pen, int count, out string failReason)
    {
        failReason = null;
        if (pen == null || count <= 0) return 0;
        IResources res = Services.Resources;
        if (res == null) { failReason = "The ledger is offline."; return 0; }
        int price = CurrentPigPrice();
        int bought = 0;
        // Balance round 2: stocking above capacity in Act 1 bankrupted exactly the newcomer who trusted "extra snug!".
        // Overstocking unlocks after Act 1 (no season names are shown any more).
        int act1Room = int.MaxValue;
        if (GameState.Act <= 1)
        {
            int alive = 0;
            if (pen.Pigs != null) foreach (LongPigData p in pen.Pigs) if (p != null && p.Alive) alive++;
            act1Room = Mathf.Max(0, pen.Capacity - alive);
            if (act1Room <= 0)
            {
                failReason = Act1FullReason;
                Play(errorClip);
                return 0;
            }
        }
        for (int i = 0; i < count; i++)
        {
            if (bought >= act1Room) { failReason = Act1FullReason; break; }
            // Normal TrySpend: a money shortfall raises ResourceManager.SpendFailed, which the HUD (M1) banners.
            if (!res.TrySpend(ResourceType.Money, price))
            {
                int short_ = price - res.Get(ResourceType.Money);
                failReason = "Need " + LPNames.Money(Mathf.Max(1, short_)) + " more (" + LPNames.Money(price) + " per long pig).";
                break;
            }
            LongPigData pig = CreatePig();
            if (!pen.TryAddPig(pig))
            {
                res.Add(ResourceType.Money, price); // refund - the pen is at its hard limit
                failReason = "This pen is full. Build another Pen. (Refunded)";
                break;
            }
            bought++;
        }
        if (bought > 0) Play(buyClip);
        else Play(errorClip);
        return bought;
    }

    /// <summary>Harvest: sends every living long pig at or above the pen's market weight to the Harvestry. Returns how many left.</summary>
    public int SendAllReady(IPen pen)
    {
        if (pen == null || pen.Pigs == null) return 0;
        float kg = MarketWeightOf(pen);
        var ready = new List<LongPigData>();
        foreach (LongPigData p in pen.Pigs)
            if (p != null && p.Alive && p.Weight >= kg && p.Weight >= MinSendWeight) ready.Add(p);
        foreach (LongPigData p in ready) Dispatch(pen, p);
        if (ready.Count > 0) Play(sendClip);
        return ready.Count;
    }

    /// <summary>Living long pigs at or above the pen's market weight.</summary>
    public int ReadyCount(IPen pen)
    {
        if (pen is Pen p) return p.ReadyCount;
        if (pen == null || pen.Pigs == null) return 0;
        int n = 0;
        float kg = MarketWeightOf(pen);
        foreach (var x in pen.Pigs) if (x != null && x.Alive && x.Weight >= kg) n++;
        return n;
    }

    // ------------------------------------------------------------------ helpers

    private void Dispatch(IPen pen, LongPigData pig)
    {
        pen.RemovePig(pig);
        GameEvents.PigSentToButcher?.Invoke(pig);
    }

    private static int CurrentPigPrice() => Economy.PigPrice(GameConfig.Instance.RunSchedule.ClampAct(GameState.Act));

    /// <summary>New long pig through the shared pen factory (unique id, Act-1 name bag from LongPigNames).</summary>
    private LongPigData CreatePig()
    {
        PigBalanceConfig b = Balance;
        LongPigData pig = Pen.CreatePig(Random.Range(b.spawnWeightRangeKg.x, b.spawnWeightRangeKg.y));
        pig.Health = Random.Range(b.newPigHealthRange.x, b.newPigHealthRange.y);
        pig.Stress = Random.Range(b.newPigStressRange.x, b.newPigStressRange.y);
        return pig;
    }

    private void Play(AudioClip clip)
    {
        if (clip != null && audioSource != null) audioSource.PlayOneShot(clip);
    }
}
