using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The one table of gameplay keys (UI 1.0, plan 2.12). The settings menu's key list and the info overlay's rule book
/// are generated from it, so the key list cannot drift from the bindings.
///
/// The letter keys are rebindable in code (<see cref="TryRebind"/>; the settings list is read-only in 1.0). Code reads
/// them through the properties below (<c>kb[GameKeys.Buy]</c>); a rebind is stored in PlayerPrefs. Fixed keys (Space,
/// Esc, F1-F3, Tab, digits, WASD, arrows, Delete, Enter) are not rebindable and a letter can never be bound to them.
/// Prefs of removed actions (collect, restock, alerts, auto, line, product cycle) are ignored.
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
        Help, BuildMenu, ShipAll, Frame, Buy, Harvest, GrowMax, RotateBelt, Feed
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
        new Rebindable(Action.Help, "How to play", Key.H),
        new Rebindable(Action.BuildMenu, "Build menu", Key.Q),
        new Rebindable(Action.ShipAll, "Ship all ready orders", Key.V),
        new Rebindable(Action.Frame, "Focus selected building", Key.F),
        new Rebindable(Action.Buy, "Pen: buy long pigs", Key.B),
        new Rebindable(Action.Harvest, "Pen: harvest ready", Key.G),
        new Rebindable(Action.Feed, "Pen: feed", Key.N),
        new Rebindable(Action.GrowMax, "Pen: GrowMax dose", Key.M),
        new Rebindable(Action.RotateBelt, "Conveyor: turn tile", Key.R),
    };

    private const string PrefPrefix = "LongPigs.Key.";

    /// <summary>Raised after a rebind or a reset to defaults (text that names keys can refresh).</summary>
    public static event System.Action Changed;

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
    public static Key Help => Get(Action.Help);
    public static Key BuildMenu => Get(Action.BuildMenu);
    public static Key ShipAll => Get(Action.ShipAll);
    public static Key Frame => Get(Action.Frame);
    public static Key Buy => Get(Action.Buy);
    public static Key Harvest => Get(Action.Harvest);
    public static Key GrowMax => Get(Action.GrowMax);
    public static Key Feed => Get(Action.Feed);
    public static Key RotateBelt => Get(Action.RotateBelt);

    /// <summary>On a Mac the F-keys need fn unless "Use F1, F2, etc. keys as standard function keys" is on.</summary>
    public const string MacFnNote = "Mac: F-keys may need fn";

    /// <summary>One-line rules summary (info overlay, pause menu).</summary>
    public const string RulesLine = "Broke = fired  -  survive 20:00 = promoted";

    /// <summary>The player-facing rule book (plan 5.4): seven sentences, no live lookups.</summary>
    public static readonly string[] RuleBook =
    {
        "Accept an order on its clipboard, make the goods, and press the check to ship it. You are paid when it ships.",
        "An accepted order that runs out of time is lost and costs a penalty.",
        "Long pigs only eat when you feed them: press Feed in the Pen. Buy Feed and GrowMax at the Feed Store; GrowMax makes them grow faster, at a price.",
        "Pen -> Harvestry makes Fresh Cut. The Butchery turns Fresh Cut into Mince, Sausage and Steak.",
        "A Dispatchery ships ready orders by itself and buys your surplus at half price.",
        "Every few minutes Corporate raises the targets: bigger orders, less pay per piece.",
        "Run out of money with nothing left to sell, and you are fired. Make it to 20:00, and you are promoted.",
    };

    /// <summary>The rules, numbered, one per line.</summary>
    public static string RuleBookText()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < RuleBook.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(i + 1).Append(". ").Append(RuleBook[i]);
        }
        return sb.ToString();
    }

    /// <summary>The key table with the current bindings (plan 2.12).</summary>
    public static Binding[] All
    {
        get
        {
            string N(Action a) => Name(a);
            return new[]
            {
                new Binding("Global", "Space", "Pause / resume"),
                new Binding("Global", "F1 / F2 / F3", "Speed 1x / 2x / 3x (" + MacFnNote + ")"),
                new Binding("Global", "Tab", "Cycle speed"),
                new Binding("Global", "Esc / right-click", "Back one step (nothing open: pause menu)"),
                new Binding("Global", N(Action.Help), "How to play"),
                new Binding("Global", N(Action.ShipAll), "Ship all ready orders"),
                new Binding("Build", N(Action.BuildMenu), "Open / close the build menu"),
                new Binding("Build", "1 - 6", "Pen, Harvestry, Butchery, Feed Store, Conveyor, Dispatchery"),
                new Binding("Build", "Shift + click", "Place several"),
                new Binding("Build", "Drag / " + N(Action.RotateBelt), "Conveyor: lay a run / turn the tile"),
                new Binding("Build", "Ctrl/Cmd+Z", "Undo last placement (10 s, full refund)"),
                new Binding("Build", "Delete / Backspace", "Demolish selected (asks first)"),
                new Binding("Build", N(Action.Frame), "Focus selected building"),
                new Binding("Pen", N(Action.Buy) + " / Shift+" + N(Action.Buy), "Buy 1 / 5 long pigs"),
                new Binding("Pen", N(Action.Harvest), "Harvest ready long pigs"),
                new Binding("Pen", N(Action.Feed), "Feed the pen"),
                new Binding("Pen", N(Action.GrowMax), "GrowMax dose"),
                new Binding("Butch", "Enter / click", "Next line"),
                new Binding("Camera", "WASD / arrows", "Pan (Shift = fast)"),
                new Binding("Camera", "Drag", "Grab and move the map"),
                new Binding("Camera", "Wheel", "Zoom"),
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
            if (line.Length > 0) line.Append("  -  ");
            line.Append(b.Keys).Append(' ').Append(b.Action);
        }
        foreach (string c in order) sb.Append(c).Append(": ").Append(byContext[c]).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }
}
