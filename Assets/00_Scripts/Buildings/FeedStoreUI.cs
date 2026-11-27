using UnityEngine;

/// <summary>
/// T03 - Feed Store shop panel, RETIRED (ui-spec 7.8 "Feed Store view", 13; audit D5-1, A1-4, B8-1, B8-3).
///
/// The bottom-centre shop is replaced by the one inspector (<see cref="InspectorUI"/>, view
/// <see cref="FeedStoreInspector"/>), which buys through <see cref="FeedStore.TryBuy(FeedType,int)"/>.
/// This class stays as a thin compatibility shim so FeedStore, BuildMenuUI and InputGate keep compiling:
/// <see cref="Show"/> only makes sure the inspector exists, and <see cref="Current"/> is always null - so the shop is
/// never a modal (InputGate.ModalOpen) and FeedStore's digit keys (which collided with the build hotkeys) never run.
/// </summary>
[DefaultExecutionOrder(110)]
public class FeedStoreUI : MonoBehaviour
{
    /// <summary>Always null: the shop no longer opens as its own panel.</summary>
    public static FeedStore Current => null;

    public static void Show(FeedStore store)
    {
        if (store == null) return;
        InspectorUI.Ensure(); // the inspector shows the selected Feed Store
    }

    public static void Hide(FeedStore store) { }
}
