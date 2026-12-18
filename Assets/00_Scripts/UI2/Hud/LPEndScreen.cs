using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// End of the run (plan 1.9), module "EndScreen" on layer Menu: listens to GameEvents.GameOver (FIRED, the farm went
/// broke) and GameEvents.Promoted (made it to the end of the run clock). Banner "FIRED!" / "PROMOTED!" first, the screen 1.5 s later:
/// Wood_only + Paper_on_Board (320, 140, 1280, 720), title, reason, stats, the names of the bodies, Butch (Annoyed /
/// Approving, swapped into the baked portrait rect) and TRY AGAIN (reload, no menu, no tutorial) / MAIN MENU / QUIT.
/// Holds pause + InputGate.MenuOpen; LPUI.EndScreenShowing is true from the run end on (also during the 1.5 s delay).
/// </summary>
[DisallowMultipleComponent]
public class LPEndScreen : MonoBehaviour
{
    private const float ShowDelay = 1.5f;

    public static LPEndScreen Instance { get; private set; }

    [SerializeField] private GameObject content;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform frame, paper;
    [SerializeField] private TextMeshProUGUI title, reason, stats, names;
    [SerializeField] private Image butch;
    [SerializeField] private LPButton tryAgain, mainMenu, quit;

    private LPRestPose frameRest, paperRest;
    private bool pending, visible, ended;
    private RunSummary summary;
    private bool promoted;
    private float endedAtSeconds;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Instance = null;

    // ============================================================================================ lifecycle

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Wire();
    }

    private void Wire()
    {
        frameRest = LPRestPose.Of(frame);
        paperRest = LPRestPose.Of(paper);
        tryAgain.OnClick = () => LPGameFlow.ReloadScene(true);
        mainMenu.OnClick = () => LPGameFlow.ReloadScene(false);
        quit.OnClick = LPGameFlow.QuitGame;
        LPUI.EndScreenShowingProvider = ShowingProvider;
        GameEvents.GameOver += OnGameOver;
        GameEvents.Promoted += OnPromoted;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        GameEvents.GameOver -= OnGameOver;
        GameEvents.Promoted -= OnPromoted;
        if (LPUI.EndScreenShowingProvider == (Func<bool>)ShowingProvider) LPUI.EndScreenShowingProvider = null;
        LPMenu.Release(this);
    }

    /// <summary>LPUI.EndScreenShowing: true from the run end (banner) until the scene reloads.</summary>
    private bool ShowingProvider() => pending || visible;

    // ============================================================================================ run end

    private void OnGameOver(RunSummary s) => RunEnded(s, false);

    private void OnPromoted(RunSummary s) => RunEnded(s, true);

    private void RunEnded(RunSummary s, bool wasPromoted)
    {
        if (ended) return;
        ended = true;
        pending = true;
        summary = s;
        promoted = wasPromoted || s.Promoted;
        var act = ActManager.Instance;
        endedAtSeconds = act != null ? act.ElapsedSeconds : 0f;

        LPConfirm.Cancel();
        LPMenu.CloseAll();
        LPUI.Banner(promoted ? "PROMOTED!" : "FIRED!", promoted ? LPBannerKind.Good : LPBannerKind.Bad, ShowDelay);
        LPAnim.Delay(this, ShowDelay, Show);
    }

    private void Show()
    {
        if (this == null || visible) return;
        pending = false;
        visible = true;
        LPConfirm.Cancel();
        LPMenu.CloseAll();
        Fill();
        content.SetActive(true);
        transform.SetAsLastSibling();
        LPMenu.Hold(this, "End screen", () => this != null && visible && content.activeInHierarchy);
        LPMenu.PopIn(group, paper, paperRest);
    }

    private void Fill()
    {
        title.text = promoted ? "PROMOTED" : "FIRED";
        title.color = promoted ? LPStyle.Good : LPStyle.Bad;

        if (promoted)
            {
            var am = ActManager.Instance;
            float total = am != null ? am.TotalRunSeconds : GameConfig.Instance.RunSchedule.TotalRunSeconds;
            reason.text = "You made it to " + LPMenu.Clock(total) + ". Regional Manager awaits.";
        }
        else if (LPGameFlow.EndReason == LPGameFlow.ReasonBroke || string.IsNullOrEmpty(LPGameFlow.EndReason))
            reason.text = "The farm went broke at " + LPMenu.Clock(endedAtSeconds) + ". Corporate has found a replacement.";
        else
            reason.text = "Corporate has found a replacement.";

        var sb = new StringBuilder(256);
        Line(sb, "Orders shipped", summary.OrdersMet);
        Line(sb, "Orders missed", summary.OrdersMissed);
        Line(sb, "Long pigs processed", summary.Processed);
        Line(sb, "Long pigs died", summary.Died);
        sb.Append("Manager<pos=62%>#").Append(Mathf.Max(1, summary.ManagerNumber));
        stats.text = sb.ToString();

        string[] n = summary.FirstNames;
        if (n != null && n.Length > 0)
        {
            var nb = new StringBuilder("Every body was somebody: ");
            int shown = Mathf.Min(n.Length, 40);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) nb.Append(", ");
                nb.Append(n[i]);
            }
            if (n.Length > shown) nb.Append(", ...");
            names.text = nb.ToString();
        }
        else names.text = "";

        LPKit.SwapSprite(butch, LPSprites.Butch(promoted ? LPMood.Approving : LPMood.Annoyed));
    }

    private static void Line(StringBuilder sb, string label, int value)
    {
        sb.Append(label).Append("<pos=62%>").Append(value).Append('\n');
    }

    private void LateUpdate()
    {
        if (visible) LPMenu.FitFrame(frame, frameRest);
    }
}
