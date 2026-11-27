using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Central store for every <see cref="ResourceType"/> (money, the three feeds, raw meat and the three products).
/// Implements the shared <see cref="IResources"/> contract and registers itself in <see cref="Services.Resources"/>.
/// Other systems should talk to <c>Services.Resources</c>; the Money/Goods members below only exist so older
/// callers keep compiling.
/// </summary>
[DefaultExecutionOrder(-1000)] // register before any other Awake/Start reads Services.Resources
public class ResourceManager : MonoBehaviour, IResources
{
    [Serializable]
    public struct StartingAmount
    {
        public ResourceType type;
        [Min(0)] public int amount;
    }

    public static ResourceManager Instance { get; private set; }

    [Header("Starting stock (a run begins with this)")]
    [Tooltip("Amounts each run starts with. Types not listed start at 0.")]
    [SerializeField] private StartingAmount[] startingAmounts =
    {
        // Balance (P4, Docs/Prototype/Balance/sim_runtime.py): enough feed for the starter pen's first ~4 minutes,
        // plus a "complimentary" GrowMax sample so the temptation exists from minute one.
        // SIMP2, tested and rejected: 60 GrowMax at the start (the best competent line rose to 70-82 %).
        new StartingAmount { type = ResourceType.Money,        amount = 500 },
        new StartingAmount { type = ResourceType.FeedCheap,    amount = 60  },
        new StartingAmount { type = ResourceType.FeedStandard, amount = 60  },
        new StartingAmount { type = ResourceType.FeedGrowMax,  amount = 10  },
    };

    [Header("Debug (testing in isolation)")]
    [Tooltip("Ctrl + 1..8 adds debugStep of that resource, Ctrl + Shift + 1..8 spends it, Ctrl + 0 resets to starting stock, Ctrl + 9 logs all amounts. Only active in the Editor and in Development builds, never in release builds.")]
    [SerializeField] private bool enableDebugKeys = false;
    [SerializeField, Min(1)] private int debugStep = 10;
    [SerializeField] private bool logChanges = false;

    [Header("Shortfall feedback")]
    [Tooltip("A failed TrySpend that repeats the previous failure (same type, same amount, stock unchanged) within this many " +
             "seconds of the previous attempt is treated as automated polling and does NOT raise SpendFailed. " +
             "A polling loop keeps refreshing the timer, so it stays silent; a player retrying after a pause is heard again.")]
    [SerializeField, Min(0f)] private float repeatFailureWindow = 2f;

    private static readonly ResourceType[] AllTypes = (ResourceType[])Enum.GetValues(typeof(ResourceType));

    private readonly int[] amounts = new int[AllTypes.Length];

    // Last failed TrySpend per type, used to filter automated polling out of SpendFailed.
    private readonly int[] lastFailAmount = new int[AllTypes.Length];
    private readonly int[] lastFailStock = new int[AllTypes.Length];
    private readonly float[] lastFailTime = new float[AllTypes.Length];
    private readonly bool[] hasLastFail = new bool[AllTypes.Length];

    /// <summary>Raised after any amount changed (contract event; carries no data, read values with Get).</summary>
    public event Action Changed;

    /// <summary>Richer notification for feedback (e.g. floating "+120" numbers): type and signed delta.</summary>
    public event Action<ResourceType, int> AmountChanged;

    /// <summary>
    /// PLAYER-VISIBLE SHORTFALL: (type, missing amount). The resource bar shakes the entry and shows "need N".
    /// Raised by a failed <see cref="TrySpend"/>, except for repeats that look like automated polling
    /// (see <c>repeatFailureWindow</c>), and never by <see cref="TrySpendSilent"/>.
    /// Systems that retry every frame/tick (production lines, feeding) should check <see cref="Has"/> first or
    /// use <see cref="TrySpendSilent"/>; player actions (build, buy, deliver) should use the normal TrySpend.
    /// </summary>
    public event Action<ResourceType, int> SpendFailed;

    /// <summary>Legacy alias of <see cref="Changed"/>.</summary>
    public event Action ResourceChanged
    {
        add => Changed += value;
        remove => Changed -= value;
    }

    public static IReadOnlyList<ResourceType> Types => AllTypes;

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("ResourceManager: a second instance was destroyed.", this);
            Destroy(gameObject);
            return;
        }

        Instance = this;
        ApplyStartingAmounts(notify: false);
        Services.Resources = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            if (ReferenceEquals(Services.Resources, this))
            {
                Services.Resources = null;
            }
        }
    }

    // ---------------------------------------------------------------- IResources

    public int Get(ResourceType type)
    {
        int i = (int)type;
        return i >= 0 && i < amounts.Length ? amounts[i] : 0;
    }

    /// <summary>
    /// Adds <paramref name="amount"/>. A negative amount removes stock but never drops below 0
    /// (use <see cref="TrySpend"/> when the full amount is required).
    /// </summary>
    public void Add(ResourceType type, int amount)
    {
        if (amount == 0 || !IsValid(type))
        {
            return;
        }

        int before = amounts[(int)type];
        long after = (long)before + amount;
        if (after < 0)
        {
            Debug.LogWarning($"ResourceManager: tried to remove {-amount} {type} but only {before} available; clamped to 0.", this);
            after = 0;
        }
        if (after > int.MaxValue)
        {
            after = int.MaxValue;
        }

        SetInternal(type, (int)after);
    }

    public bool TrySpend(ResourceType type, int amount)
    {
        if (amount < 0 || !IsValid(type))
        {
            return false;
        }
        if (amount == 0)
        {
            return true;
        }

        int have = amounts[(int)type];
        if (have < amount)
        {
            if (!IsRepeatedFailure(type, amount, have))
            {
                SpendFailed?.Invoke(type, amount - have);
            }
            return false;
        }

        SetInternal(type, have - amount);
        return true;
    }

    /// <summary>
    /// Same as <see cref="TrySpend"/> but never raises <see cref="SpendFailed"/>. For automated callers that poll
    /// (e.g. a processing line waiting for meat, or a feeding tick that falls back to a partial spend).
    /// Reach it with <c>(Services.Resources as ResourceManager)?.TrySpendSilent(...)</c>, or just check
    /// <c>Get(type) &gt;= amount</c> before calling TrySpend.
    /// </summary>
    public bool TrySpendSilent(ResourceType type, int amount)
    {
        if (amount < 0 || !IsValid(type)) return false;
        if (amount == 0) return true;

        int have = amounts[(int)type];
        if (have < amount) return false;

        SetInternal(type, have - amount);
        return true;
    }

    /// <summary>Explicitly show a shortfall for a player action that did not go through TrySpend.</summary>
    public void ReportShortfall(ResourceType type, int missing)
    {
        if (missing > 0 && IsValid(type)) SpendFailed?.Invoke(type, missing);
    }

    // ---------------------------------------------------------------- helpers

    public bool Has(ResourceType type, int amount) => amount <= 0 || Get(type) >= amount;

    /// <summary>Resets every resource to the configured starting stock (e.g. on run restart).</summary>
    public void ResetToStartingAmounts() => ApplyStartingAmounts(notify: true);

    public int GetStartingAmount(ResourceType type)
    {
        int sum = 0;
        if (startingAmounts != null)
        {
            foreach (var s in startingAmounts)
            {
                if (s.type == type) sum += Mathf.Max(0, s.amount);
            }
        }
        return sum;
    }

    public static ResourceType FeedResource(FeedType feed)
    {
        switch (feed)
        {
            case FeedType.Cheap: return ResourceType.FeedCheap;
            case FeedType.GrowMax: return ResourceType.FeedGrowMax;
            default: return ResourceType.FeedStandard;
        }
    }

    public static bool IsFeed(ResourceType t) =>
        t == ResourceType.FeedCheap || t == ResourceType.FeedStandard || t == ResourceType.FeedGrowMax;

    public static bool IsProduct(ResourceType t) =>
        t == ResourceType.Mince || t == ResourceType.Fillet || t == ResourceType.Sausage;

    // ---------------------------------------------------------------- legacy accessors

    public int Money => Get(ResourceType.Money);

    /// <summary>Legacy: "goods" now means raw meat.</summary>
    public int Goods => Get(ResourceType.Meat);

    public bool CanAfford(int cost) => cost >= 0 && Money >= cost;

    public bool TrySpendMoney(int amount) => amount > 0 && TrySpend(ResourceType.Money, amount);

    public void AddMoney(int amount)
    {
        if (amount > 0) Add(ResourceType.Money, amount);
    }

    public void AddGoods(int amount)
    {
        if (amount > 0) Add(ResourceType.Meat, amount);
    }

    // ---------------------------------------------------------------- internals

    private static bool IsValid(ResourceType type) => (int)type >= 0 && (int)type < AllTypes.Length;

    /// <summary>
    /// True when this failure repeats the previous one (same amount, unchanged stock) within the repeat window,
    /// i.e. something is polling. Always records the attempt, so a polling loop stays filtered.
    /// </summary>
    private bool IsRepeatedFailure(ResourceType type, int amount, int have)
    {
        int i = (int)type;
        float now = Time.unscaledTime;
        bool repeat = hasLastFail[i]
                      && lastFailAmount[i] == amount
                      && lastFailStock[i] == have
                      && now - lastFailTime[i] <= repeatFailureWindow;

        hasLastFail[i] = true;
        lastFailAmount[i] = amount;
        lastFailStock[i] = have;
        lastFailTime[i] = now;
        return repeat;
    }

    private void SetInternal(ResourceType type, int value)
    {
        int i = (int)type;
        int delta = value - amounts[i];
        if (delta == 0)
        {
            return;
        }

        amounts[i] = value;
        if (logChanges)
        {
            Debug.Log($"ResourceManager: {type} {(delta > 0 ? "+" : "")}{delta} -> {value}", this);
        }

        AmountChanged?.Invoke(type, delta);
        Changed?.Invoke();
    }

    private void ApplyStartingAmounts(bool notify)
    {
        int[] old = (int[])amounts.Clone();
        Array.Clear(amounts, 0, amounts.Length);
        if (startingAmounts != null)
        {
            foreach (var s in startingAmounts)
            {
                if (IsValid(s.type)) amounts[(int)s.type] += Mathf.Max(0, s.amount);
            }
        }

        if (!notify)
        {
            return;
        }

        for (int i = 0; i < amounts.Length; i++)
        {
            if (amounts[i] != old[i]) AmountChanged?.Invoke(AllTypes[i], amounts[i] - old[i]);
        }
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- debug keys

    private void Update()
    {
        if (!enableDebugKeys || !(Application.isEditor || Debug.isDebugBuild))
        {
            return; // never ship free resources in a release build
        }

        var kb = Keyboard.current;
        if (kb == null || !kb.ctrlKey.isPressed)
        {
            return;
        }

        bool spend = kb.shiftKey.isPressed;
        for (int i = 0; i < AllTypes.Length && i < 8; i++)
        {
            if (!DigitPressed(kb, i + 1)) continue;

            var type = AllTypes[i];
            int step = type == ResourceType.Money ? debugStep * 10 : debugStep;
            if (spend)
            {
                bool ok = TrySpend(type, step);
                Debug.Log($"[Debug] TrySpend {step} {type}: {(ok ? "ok" : "insufficient")}", this);
            }
            else
            {
                Add(type, step);
                Debug.Log($"[Debug] Add {step} {type} -> {Get(type)}", this);
            }
        }

        if (kb.digit0Key.wasPressedThisFrame)
        {
            ResetToStartingAmounts();
            Debug.Log("[Debug] Resources reset to starting stock.", this);
        }

        if (kb.digit9Key.wasPressedThisFrame)
        {
            var sb = new System.Text.StringBuilder("[Debug] Resources: ");
            foreach (var t in AllTypes) sb.Append(t).Append('=').Append(Get(t)).Append("  ");
            Debug.Log(sb.ToString(), this);
        }
    }

    private static bool DigitPressed(Keyboard kb, int digit)
    {
        switch (digit)
        {
            case 1: return kb.digit1Key.wasPressedThisFrame;
            case 2: return kb.digit2Key.wasPressedThisFrame;
            case 3: return kb.digit3Key.wasPressedThisFrame;
            case 4: return kb.digit4Key.wasPressedThisFrame;
            case 5: return kb.digit5Key.wasPressedThisFrame;
            case 6: return kb.digit6Key.wasPressedThisFrame;
            case 7: return kb.digit7Key.wasPressedThisFrame;
            case 8: return kb.digit8Key.wasPressedThisFrame;
            default: return false;
        }
    }
}

/// <summary>
/// Balance values other packages read (P4 owns the numbers; they match Docs/Prototype/Balance/sim_runtime.py).
/// Building costs are applied by the bootstrap when it creates the runtime BuildingData.
/// </summary>
public static class EconomyBalance
{
    public const int PenCost = 150;            // 3x3 pen = 9 units recommended, 14 "density optimized"
    public const int ButcherCost = 250;
    public const int PlantCost = 250;
    public const int FeedStoreCost = 100;

    /// <summary>Units the pre-placed starter pen holds at scene start, and their mean weight (kg, +/-3).
    /// ~1:30 to market weight (90 kg), so the first harvest comes early (F06).</summary>
    public const int StarterUnits = 4;
    public const float StarterUnitWeightKg = 75f;
}
