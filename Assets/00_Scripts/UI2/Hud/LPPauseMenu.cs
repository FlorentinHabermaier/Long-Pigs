using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Pause menu (plan 1.9), module "PauseMenu" on layer Menu: Esc with nothing open (LPUI.OpenPauseMenu). Dim +
/// Paper_on_Board (480, 270, 960, 540), "PAUSED", run clock, Resume / Settings / How to play (Skip tutorial while the
/// tutorial runs) / Main menu (asks first). Holds the pause and InputGate.MenuOpen while visible (<see cref="LPMenu"/>);
/// Esc or Space closes it (= Resume).
/// </summary>
[DisallowMultipleComponent]
public class LPPauseMenu : MonoBehaviour
{
    public static LPPauseMenu Instance { get; private set; }

    /// <summary>True while the pause menu is on screen.</summary>
    public static bool IsOpen => Instance != null && Instance.visible;

    [SerializeField] private GameObject content;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform frame, paper;
    [SerializeField] private TextMeshProUGUI clock;
    [SerializeField] private LPButton resume, settings, howTo, mainMenu;

    private LPRestPose frameRest, paperRest;
    private bool visible;
    private bool tutorialMode;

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
        resume.OnClick = Hide;
        settings.OnClick = LPUI.OpenSettings;
        howTo.OnClick = OnHowTo;
        mainMenu.OnClick = OnMainMenu;
        LPUI.OpenPauseMenuProvider = Show;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (LPUI.OpenPauseMenuProvider == (Action)Show) LPUI.OpenPauseMenuProvider = null;
        LPUIRoot.RemoveBack(this);
        LPMenu.Release(this);
    }

    // ============================================================================================ show / hide

    /// <summary>Opens the pause menu (ignored over the main menu, the end screen or before a run started).</summary>
    public void Show()
    {
        if (visible) { transform.SetAsLastSibling(); return; }
        if (LPMainMenu.IsShowing || LPUI.EndScreenShowing || !LPGameFlow.RunStarted) return;
        visible = true;
        Refresh();
        content.SetActive(true);
        transform.SetAsLastSibling();
        LPMenu.Hold(this, "Pause menu", () => this != null && visible && content.activeInHierarchy);
        LPUIRoot.PushBack(this, Hide);
        LPMenu.PopIn(group, paper, paperRest);
    }

    /// <summary>Closes the pause menu (Resume). Also closes settings / info opened from it.</summary>
    public void Hide()
    {
        if (!visible) return;
        visible = false;
        LPUIRoot.RemoveBack(this);
        if (LPSettingsMenu.IsOpen) LPSettingsMenu.Instance.Hide();
        if (LPInfoOverlay.IsOpen) LPInfoOverlay.Instance.Hide();
        LPAnim.Stop(group);
        paperRest.Apply(paper);
        content.SetActive(false);
        LPMenu.Release(this);
    }

    private void Refresh()
    {
        var tut = TutorialDirector.Instance;
        tutorialMode = tut != null && tut.IsRunning;
        howTo.Label.text = tutorialMode ? "SKIP TUTORIAL" : "HOW TO PLAY";

        var act = ActManager.Instance;
        if (act != null && (act.IsRunning || act.ElapsedSeconds > 0f))
            clock.text = LPMenu.Clock(act.ElapsedSeconds) + " / " + LPMenu.Clock(act.TotalRunSeconds);
        else if (tutorialMode)
            clock.text = "Tutorial - the clock starts afterwards";
        else
            clock.text = "";
    }

    private void Update()
    {
        if (!visible) return;
        // the tutorial can end while paused (skip from elsewhere): keep the button honest
        var tut = TutorialDirector.Instance;
        bool t = tut != null && tut.IsRunning;
        if (t != tutorialMode) Refresh();
        // Space resumes as well (the HUD's Space handler is blocked while a menu holds InputGate.MenuOpen).
        var kb = Keyboard.current;
        if (kb != null && kb.spaceKey.wasPressedThisFrame && !LPSettingsMenu.IsOpen && !LPInfoOverlay.IsOpen && !LPConfirm.IsOpen)
            Hide();
    }

    private void LateUpdate()
    {
        if (visible) LPMenu.FitFrame(frame, frameRest);
    }

    private void OnHowTo()
    {
        var tut = TutorialDirector.Instance;
        if (tut != null && tut.IsRunning)
        {
            tut.SkipTutorial();
            Hide();
            return;
        }
        LPUI.OpenInfo();
    }

    private void OnMainMenu()
    {
        LPConfirm.Show("Leave this run? Your progress will be lost.", () => LPGameFlow.ReloadScene(false), null, "Leave", "Stay");
    }
}
