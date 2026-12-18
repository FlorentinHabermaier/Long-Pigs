using System;

/// <summary>
/// Yes / No question on the Modal layer, drawn by the baked <see cref="LPConfirmView"/> module ("Confirm": dim +
/// Standard_dark box, centred). Esc / right-tap = No, Enter = Yes. One at a time: a new Show answers the open one with
/// No first. Does not pause the game.
/// </summary>
public static class LPConfirm
{
    public static bool IsOpen => LPConfirmView.Instance != null && LPConfirmView.Instance.IsOpen;

    /// <summary>
    /// Asks <paramref name="text"/>. <paramref name="yesLabel"/> / <paramref name="noLabel"/> null = keep the baked
    /// button labels ("Yes" / "No").
    /// </summary>
    public static void Show(string text, Action onYes, Action onNo = null, string yesLabel = null, string noLabel = null)
    {
        var view = LPConfirmView.Instance != null ? LPConfirmView.Instance : LPUIModules.Ensure<LPConfirmView>();
        if (view != null) view.Open(text, onYes, onNo, yesLabel, noLabel);
    }

    /// <summary>Closes the open question as "No" (no-op when none).</summary>
    public static void Cancel()
    {
        if (IsOpen) LPConfirmView.Instance.Answer(false);
    }
}
