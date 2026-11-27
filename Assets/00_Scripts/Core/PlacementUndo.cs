using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Ctrl / Cmd + Z within <see cref="WindowSeconds"/> (ui-spec 8.4): takes back the last placement (a building or a
/// whole belt drag, including the tiles it re-routed) with a FULL refund, instead of a partial demolish refund. One step only; the alert feed says what
/// was undone. A pen that already holds units is not undone (nobody disappears from the tally).
/// Demolitions cannot be undone (the bodies and stock that went with them are gone).
/// </summary>
public class PlacementUndo : MonoBehaviour
{
    public const float WindowSeconds = 10f;

    private static PlacementUndo instance;
    private readonly List<Building> last = new List<Building>();
    private readonly List<KeyValuePair<ConveyorBelt, Vector2Int>> lastTurns = new List<KeyValuePair<ConveyorBelt, Vector2Int>>();
    private string lastLabel;
    private float lastTime = -999f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    public static PlacementUndo Ensure(GameObject host)
    {
        if (instance != null) return instance;
        instance = host.GetComponent<PlacementUndo>();
        if (instance == null) instance = host.AddComponent<PlacementUndo>();
        return instance;
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(this); return; }
        instance = this;
    }

    private void OnDestroy() { if (instance == this) instance = null; }

    /// <summary>True while there is something to take back.</summary>
    public static bool CanUndo => instance != null && instance.HasRecord && Time.unscaledTime - instance.lastTime <= WindowSeconds;

    private bool HasRecord => last.Count > 0 || lastTurns.Count > 0;

    /// <summary>Records one player placement (replaces the previous record).</summary>
    public static void Record(Building b, string label)
    {
        if (instance == null || b == null) return;
        instance.last.Clear();
        instance.lastTurns.Clear();
        instance.last.Add(b);
        instance.lastLabel = label;
        instance.lastTime = Time.unscaledTime;
    }

    /// <summary>Records one belt drag (all new tiles of it).</summary>
    public static void RecordRun(List<Building> tiles) => RecordRun(tiles, null);

    /// <summary>
    /// Records one belt drag: the new tiles (demolished with a full refund on undo) and the existing tiles it
    /// re-routed, each with the direction it had before (turned back on undo). Replaces the previous record
    /// whenever either list has something in it, so a re-route-only drag never undoes an older run.
    /// </summary>
    public static void RecordRun(List<Building> tiles, List<KeyValuePair<ConveyorBelt, Vector2Int>> turned)
    {
        int newCount = tiles != null ? tiles.Count : 0;
        int turnCount = turned != null ? turned.Count : 0;
        if (instance == null || (newCount == 0 && turnCount == 0)) return;
        instance.last.Clear();
        instance.lastTurns.Clear();
        if (newCount > 0) instance.last.AddRange(tiles);
        if (turnCount > 0) instance.lastTurns.AddRange(turned);
        instance.lastLabel = RunLabel(newCount, turnCount);
        instance.lastTime = Time.unscaledTime;
    }

    private static string RunLabel(int newCount, int turnCount)
    {
        if (turnCount == 0) return "belt run (" + newCount + (newCount == 1 ? " tile)" : " tiles)");
        if (newCount == 0) return "belt re-route (" + turnCount + (turnCount == 1 ? " tile" : " tiles") + " turned back)";
        return "belt run (" + newCount + " new, " + turnCount + " turned back)";
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || !kb.zKey.wasPressedThisFrame) return;
        bool mod = kb.ctrlKey.isPressed || kb.leftMetaKey.isPressed || kb.rightMetaKey.isPressed;
        if (!mod || InputGate.HotkeysBlocked) return;
        Undo();
    }

    public void Undo()
    {
        if (!HasRecord) { InspectorUI.Log("Nothing to undo.", true); return; }
        if (Time.unscaledTime - lastTime > WindowSeconds)
        {
            InspectorUI.Log("Undo only works for " + Mathf.RoundToInt(WindowSeconds) + " s after placing. Demolish it instead.", true);
            last.Clear();
            lastTurns.Clear();
            return;
        }
        int refunded = 0, done = 0, refused = 0, turnedBack = 0;
        string why = null;
        if (last.Count > 0)
        {
            BuildingSelection sel = FindAnyObjectByType<BuildingSelection>();
            if (sel == null) return;
            foreach (Building b in last)
            {
                if (b == null) continue;
                int paid = b.PaidCost;
                string blocker = sel.GetDemolishBlocker(b);
                if (blocker != null) { refused++; why = blocker; continue; }
                if (!sel.TryDemolish(b, out int refund, true)) { refused++; continue; }
                int top = Mathf.Max(0, paid - refund); // the demolish paid its share; undo returns the rest
                if (top > 0 && Services.Resources != null) Services.Resources.Add(ResourceType.Money, top);
                refunded += refund + top;
                done++;
            }
        }
        foreach (KeyValuePair<ConveyorBelt, Vector2Int> t in lastTurns)
        {
            if (t.Key == null) continue; // demolished since: nothing to turn back
            if (t.Key.Direction != t.Value) t.Key.SetDirection(t.Value);
            turnedBack++;
        }
        string label = lastLabel;
        last.Clear();
        lastTurns.Clear();
        if (done > 0 || turnedBack > 0)
        {
            string text = "Undone: " + label;
            if (refunded > 0) text += ", +" + UITheme.Money(refunded) + " refunded";
            AlertFeedUI.Post(text, UIStatus.Idle, (Building)null, 6f, "undo");
        }
        if (refused > 0) InspectorUI.Log("Could not undo " + refused + ": " + (why ?? "it is in use."), true);
    }
}
