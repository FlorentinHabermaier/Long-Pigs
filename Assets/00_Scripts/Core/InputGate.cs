using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Central "is a modal UI eating the input?" check.
///
/// Any panel that must own the keyboard/mouse while it is open calls <see cref="Push"/> when it opens
/// and <see cref="Pop"/> when it closes (same owner object). On top of that the existing modal panels
/// are detected through their own public statics, so they work without calling Push/Pop:
///   CrisisUI.IsOpen, EndScreenUI.Instance.IsShowing, FeedStoreUI.Current, PenCrises.OpenCrisis (IMGUI fallback only).
///
/// World input (building hotkeys, placement, selection) checks this before acting.
/// </summary>
public static class InputGate
{
    private static readonly List<object> owners = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { owners.Clear(); lastBlockingFrame = -10; MenuOpen = false; }

    /// <summary>
    /// The pause menu is open. It is deliberately NOT a blocking modal (the HUD stays readable and undimmed behind it),
    /// but gameplay hotkeys and world clicks must not act behind it: they check <see cref="HotkeysBlocked"/>.
    /// </summary>
    public static bool MenuOpen;

    /// <summary>Gameplay hotkeys / world input must not act: a blocking modal or the pause menu is up.</summary>
    public static bool HotkeysBlocked => BlockingModalOpen || MenuOpen;

    /// <summary>True while any modal panel is open (pushed owners, crisis, end screen, feed store).</summary>
    public static bool ModalOpen => BlockingModalOpen || FeedStoreUI.Current != null;

    /// <summary>
    /// Modal panels that block clicks into the world entirely (crisis memo, end screen, pushed owners).
    /// The feed store is excluded: it is a shop docked to the screen that closes when the player clicks
    /// another building, so world clicks must still reach the selection while it is open.
    /// </summary>
    public static bool BlockingModalOpen
    {
        get
        {
            // One frame of grace after a modal closes: the click / key that answered the memo must not also reach
            // the world (select, build, demolish) in the same or the next frame.
            if (RawBlocking()) { lastBlockingFrame = Time.frameCount; return true; }
            return Time.frameCount - lastBlockingFrame <= 1;
        }
    }

    private static int lastBlockingFrame = -10;

    private static bool RawBlocking()
    {
        {
            if (CrisisUI.IsOpen) return true;
            // An open pen crisis blocks input only through the memo that shows it. Without a CrisisUI the IMGUI fallback
            // is the modal. (It used to block always: a crisis that never reached the screen locked camera, build menu
            // and selection for good, which looked like a frozen game.)
            if (PenCrises.OpenCrisis != null && !CrisisUI.Exists) return true;
            EndScreenUI end = EndScreenUI.Instance;
            if (end != null && end.IsShowing) return true;
            return HasLiveOwner();
        }
    }

    /// <summary>Registers an open modal panel. Pushing the same owner twice counts once.</summary>
    public static void Push(object owner)
    {
        if (owner == null || owners.Contains(owner)) return;
        owners.Add(owner);
    }

    /// <summary>Removes a modal panel registered with <see cref="Push"/>. Unknown owners are ignored.</summary>
    public static void Pop(object owner)
    {
        if (owner == null) return;
        owners.Remove(owner);
    }

    private static bool HasLiveOwner()
    {
        // Destroyed Unity objects that never popped (scene unload) must not lock input forever.
        for (int i = owners.Count - 1; i >= 0; i--)
        {
            object o = owners[i];
            if (o == null || (o is Object uo && uo == null)) owners.RemoveAt(i);
        }
        return owners.Count > 0;
    }
}
