using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The one table of gameplay keys (ui-spec 7.10). The help overlay, the "?" tooltip and the pause menu's key settings
/// are generated from it, so the key list cannot drift from the bindings.
///
/// The letter keys are rebindable (pause menu > Settings > Keys). Code reads them through the properties below
/// (<c>kb[GameKeys.Buy]</c>); a rebind is stored in PlayerPrefs and applies on the next key press. Fixed keys (Space,
/// Esc, F1-F3, digits, WASD, arrows, Delete) are not rebindable and a letter can never be bound to them.
/// </summary>
public static class GameKeys
{
    public struct Binding
    {
        public string Context;  // "Global", "Build", "Pen", ...
        public string Keys;     // display text, e.g. "Shift+B"
        public string Action;   // what it does
        public Binding(string context, string keys, string action) { Context = context; Keys = keys; Action = action; }
    }

    /// <summary>A rebindable letter key.</summary>
    public enum Action
    {
        Help, CollectAll, RestockAll, DeliverAll, JumpAlert, AlertLog, Frame,
        Buy, ProcessAll, AutoToggle, LineToggle, PrevProduct, NextProduct, RotateBelt
    }

    public struct Rebindable
    {
        public Action Id;
        public string Label;
        public Key Default;
        public Rebindable(Action id, string label, Key def) { Id = id; Label = label; Default = def; }
    }

    /// <summary>Every rebindable action with its default key (order = order in the settings list).</summary>
    public static readonly Rebindable[] RebindableKeys =
    {
        new Rebindable(Action.Help, "Help", Key.H),
        new Rebindable(Action.CollectAll, "Collect all", Key.C),
        new Rebindable(Action.RestockAll, "Restock all (Shift = feed)", Key.N),
        new Rebindable(Action.DeliverAll, "Deliver all", Key.V),
        new Rebindable(Action.JumpAlert, "Jump to newest alert", Key.J),
        new Rebindable(Action.AlertLog, "Alert log", Key.L),
        new Rebindable(Action.Frame, "Frame selected", Key.F),
        new Rebindable(Action.Buy, "Pen: buy units", Key.B),
        new Rebindable(Action.ProcessAll, "Pen: harvest / process all ready", Key.G),
        new Rebindable(Action.AutoToggle, "Pen: hands-free / Plant: Auto", Key.T),
        new Rebindable(Action.LineToggle, "Plant line / Dock surplus", Key.X),
        new Rebindable(Action.PrevProduct, "Plant: previous product", Key.Q),
        new Rebindable(Action.NextProduct, "Plant: next product", Key.E),
        new Rebindable(Action.RotateBelt, "Conveyor: turn tile", Key.R),
    };

    private const string PrefPrefix = "LongPigs.Key.";

    /// <summary>Raised after a rebind or a reset to defaults (text that names keys can refresh).</summary>
    public static event System.Action Changed;

    /// <summary>Fixed key for 2x speed (tutorial texts name it).</summary>
    public const string SpeedUpKey = "F2";
    private static readonly Dictionary<Action, Key> current = new Dictionary<Action, Key>();
    private static bool loaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { current.Clear(); loaded = false; Changed = null; }

    private static void Load()
    {
        if (loaded) return;
        loaded = true;
        current.Clear();
        foreach (Rebindable r in RebindableKeys)
        {
            Key k = r.Default;
            try
            {
                int stored = PlayerPrefs.GetInt(PrefPrefix + r.Id, (int)r.Default);
                if (IsLetter((Key)stored)) k = (Key)stored;
            }
            catch (System.Exception) { k = r.Default; }
            current[r.Id] = k;
        }
        // A broken pref set (two actions on one key) falls back to the defaults.
        var seen = new HashSet<Key>();
        foreach (var kv in current) if (!seen.Add(kv.Value)) { ResetAll(false); break; }
    }

    /// <summary>Current key of a rebindable action.</summary>
    public static Key Get(Action a)
    {
        Load();
        return current.TryGetValue(a, out Key k) ? k : DefaultOf(a);
    }

    public static Key DefaultOf(Action a)
    {
        foreach (Rebindable r in RebindableKeys) if (r.Id == a) return r.Default;
        return Key.None;
    }

    /// <summary>Only plain letters can be rebound (WASD stay with the camera).</summary>
    public static bool IsLetter(Key k) =>
        k >= Key.A && k <= Key.Z && k != Key.W && k != Key.A && k != Key.S && k != Key.D;

    /// <summary>The action that currently uses this key, or null.</summary>
    public static Action? ActionOn(Key k)
    {
        Load();
        foreach (var kv in current) if (kv.Value == k) return kv.Key;
        return null;
    }

    /// <summary>
    /// Binds <paramref name="a"/> to <paramref name="k"/>. If another action already uses the key, the two swap.
    /// Returns false (with the reason) when the key cannot be used.
    /// </summary>
    public static bool TryRebind(Action a, Key k, out string why)
    {
        Load();
        why = null;
        if (!IsLetter(k))
        {
            why = "Only letter keys can be bound (W, A, S, D move the camera).";
            return false;
        }
        Key old = Get(a);
        Action? other = ActionOn(k);
        if (other.HasValue && other.Value != a) current[other.Value] = old;
        current[a] = k;
        Save();
        RaiseChanged();
        return true;
    }

    public static void ResetAll(bool save = true)
    {
        current.Clear();
        foreach (Rebindable r in RebindableKeys) current[r.Id] = r.Default;
        loaded = true;
        if (save) { Save(); RaiseChanged(); }
    }

    private static void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch (System.Exception e) { Debug.LogException(e); }
    }

    private static void Save()
    {
        try
        {
            foreach (var kv in current) PlayerPrefs.SetInt(PrefPrefix + kv.Key, (int)kv.Value);
            PlayerPrefs.Save();
        }
        catch (System.Exception e) { Debug.LogWarning("[GameKeys] Could not save key bindings: " + e.Message); }
    }

    /// <summary>"B", "Shift+B" display text of a key.</summary>
    public static string Name(Key k) => k == Key.None ? "-" : k.ToString().ToUpperInvariant();
    public static string Name(Action a) => Name(Get(a));

    // ---- keys read by code (properties: they follow rebinds)
    public static Key RestockAll => Get(Action.RestockAll);
    public static Key Help => Get(Action.Help);
    public static Key CollectAll => Get(Action.CollectAll);
    public static Key DeliverAll => Get(Action.DeliverAll);
    public static Key JumpAlert => Get(Action.JumpAlert);
    public static Key AlertLog => Get(Action.AlertLog);
    public static Key Frame => Get(Action.Frame);
    public static Key Buy => Get(Action.Buy);
    public static Key ProcessAll => Get(Action.ProcessAll);
    public static Key AutoToggle => Get(Action.AutoToggle);
    public static Key LineToggle => Get(Action.LineToggle);
    public static Key PrevProduct => Get(Action.PrevProduct);
    public static Key NextProduct => Get(Action.NextProduct);
    public static Key RotateBelt => Get(Action.RotateBelt);

    /// <summary>On a Mac the F-keys need fn unless "Use F1, F2, etc. keys as standard function keys" is on.</summary>
    public const string MacFnNote = "Mac: F-keys may need fn";

    /// <summary>One-line rules summary (help overlay, pause menu): the short form of rule 1.</summary>
    public const string RulesLine = "3 missed orders = replaced  ·  survive 20:00 = promoted";

    /// <summary>
    /// The whole player-facing order / economy rulebook (Docs/Design/rules-simplified.md, section 2): eight sentences.
    /// Placeholders are filled from the live config by <see cref="RuleBookText"/>: {0} strike limit, {1} decline window
    /// (s), {2}/{3}/{4} declines in Q1/Q2/Q3, {5} dock share, {6} first-contract client.
    /// </summary>
    public static readonly string[] RuleBook =
    {
        "Miss {0} orders and you are replaced; survive until 20:00 and you are promoted.",
        "An order pays only when it is complete; if its clock runs out, delivered units are lost and you get a strike.",
        "An order's clock starts the moment it arrives; if you do not decline within {1} s, it is yours.",
        "You may decline {2} orders in Q1, {3} in Q2 and {4} in Q3; with none left, orders arrive already accepted.",
        "Every quarter Corporate raises order volume, shortens deadlines, cuts pay per unit and allows fewer declines (see the quarter memo).",
        "In Q1 Corporate only orders what your farm can make; from Q2 it also orders Mince, Sausage and Fillet, so build a Processing Plant.",
        "Goods no order needs are sold at the Shipping Dock for {5}.",
        "Your first contract ({6}) has no deadline and cannot be declined.",
    };

    /// <summary>The eight rules, numbered, one per line, with the numbers of the running config.</summary>
    public static string RuleBookText()
    {
        OrderManager om = OrderManager.Instance;
        string Declines(int act)
        {
            int q = om != null ? om.DeclineQuota(act) : act == 1 ? 3 : act == 2 ? 2 : 0;
            return q < 0 ? "any number of" : q == 0 ? "none" : q.ToString();
        }
        float share = om != null ? om.SpotShare : AutomationBalance.SpotPriceFactor;
        string spot = Mathf.Approximately(share, 0.5f) ? "half price" : Mathf.RoundToInt(share * 100f) + "% of the order price";
        object[] args =
        {
            om != null ? om.StrikeLimit : 3,
            Mathf.RoundToInt(om != null ? om.DeclineWindow : 25f),
            Declines(1), Declines(2), Declines(3),
            spot,
            om != null ? om.FirstContractClient : "Sunny Acres Staff Canteen",
        };
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < RuleBook.Length; i++)
        {
            string line;
            try { line = string.Format(RuleBook[i], args); }
            catch (System.FormatException) { line = RuleBook[i]; }
            if (i > 0) sb.Append('\n');
            sb.Append(i + 1).Append(". ").Append(line);
        }
        return sb.ToString();
    }

    /// <summary>The key table with the current bindings.</summary>
    public static Binding[] All
    {
        get
        {
            string N(Action a) => Name(a);
            // Same words as the pen panel: "Harvest all" / "Hands-free harvesting" in Act 1, "Process all" /
            // "Auto-dispatch" from Act 2 (UI/Inspectors/PenInspector.cs).
            int act = GameState.Act;
            string processAll = (act <= 1 ? "Harvest" : "Process") + " all ready";
            string autoWord = act <= 1 ? "Hands-free harvesting" : act == 2 ? "Auto-dispatch" : "OUTFLOW";
            return new[]
            {
                new Binding("Global", "Space", "Pause / resume"),
                new Binding("Global", "F1 / F2 / F3", "Speed 1x / 2x / 3x (" + MacFnNote + ")"),
                new Binding("Global", "Tab", "Cycle speed"),
                new Binding("Global", "Esc / right-click", "Back one step (nothing open: pause menu)"),
                new Binding("Global", N(Action.Help), "This help"),
                new Binding("Farm", N(Action.CollectAll), "Collect all cold stores into stock"),
                new Binding("Farm", N(Action.RestockAll), "Restock all pens to capacity"),
                new Binding("Farm", "Shift+" + N(Action.RestockAll), "Restock feed (all feeds in use)"),
                new Binding("Farm", N(Action.DeliverAll), "Deliver all open orders from stock"),
                new Binding("Farm", N(Action.JumpAlert) + " / " + N(Action.AlertLog), "Jump to newest alert / alert log"),
                new Binding("Farm", "Click feed chip", "Buy +5 sacks (Shift = +10)"),
                new Binding("Build", "1 - 6", "Pen, Butcher, Plant, Feed Store, Conveyor, Dock"),
                new Binding("Build", "Shift + click", "Place several"),
                new Binding("Build", "Drag / " + N(Action.RotateBelt), "Conveyor: lay a run / turn the tile"),
                new Binding("Build", "Delete / Backspace", "Demolish selected (asks first)"),
                new Binding("Build", "Ctrl/Cmd+Z", "Undo last placement or belt run (10 s, full refund)"),
                new Binding("Pen", N(Action.Buy) + " / Shift+" + N(Action.Buy), "Buy 1 / 5 units"),
                new Binding("Pen", N(Action.ProcessAll), processAll),
                new Binding("Pen", N(Action.AutoToggle), autoWord + " on / off (needs a belt)"),
                new Binding("Plant", N(Action.PrevProduct) + " / " + N(Action.NextProduct), "Previous / next product"),
                new Binding("Plant", N(Action.AutoToggle), "Auto (follow open orders)"),
                new Binding("Plant", N(Action.LineToggle), "Line on / off"),
                new Binding("Dock", N(Action.LineToggle), "Sell surplus on / off (shipping to orders is always on)"),
                new Binding("Camera", "WASD / arrows", "Pan (Shift = fast)"),
                new Binding("Camera", "Drag (left / right / middle)", "Grab and move the map"),
                new Binding("Camera", "Wheel", "Zoom"),
                new Binding("Camera", N(Action.Frame) + " / double-click", "Frame selected building"),
                new Binding("Camera", "Home", "Recentre"),
            };
        }
    }

    /// <summary>Rich-text key map grouped by context (TMP; ASCII only).</summary>
    public static string KeyMapText(string keyColorHex, string contextColorHex, params string[] contexts)
    {
        var sb = new StringBuilder(1024);
        string last = null;
        foreach (Binding b in All)
        {
            if (contexts != null && contexts.Length > 0 && System.Array.IndexOf(contexts, b.Context) < 0) continue;
            if (b.Context != last)
            {
                if (last != null) sb.Append('\n');
                sb.Append("<b><color=#").Append(contextColorHex).Append('>').Append(b.Context).Append("</color></b>\n");
                last = b.Context;
            }
            sb.Append("<color=#").Append(keyColorHex).Append('>').Append(b.Keys).Append("</color>  ").Append(b.Action).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>Compact one-line-per-context list for a tooltip.</summary>
    public static string TooltipText()
    {
        var sb = new StringBuilder(512);
        var byContext = new Dictionary<string, StringBuilder>();
        var order = new List<string>();
        foreach (Binding b in All)
        {
            if (!byContext.TryGetValue(b.Context, out StringBuilder line))
            {
                line = new StringBuilder();
                byContext[b.Context] = line;
                order.Add(b.Context);
            }
            if (line.Length > 0) line.Append("  ·  ");
            line.Append(b.Keys).Append(' ').Append(b.Action);
        }
        foreach (string c in order) sb.Append(c).Append(": ").Append(byContext[c]).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }
}
