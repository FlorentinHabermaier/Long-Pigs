using System;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Settings (plan 1.9), module "SettingsMenu" on layer Menu: from the top bar, the pause menu and the main menu
/// (LPUI.OpenSettings toggles it). Dim + Paper_on_Board (320, 180, 1280, 720). Left: Volume slider
/// (AudioListener.volume, pref LP.Volume; the knob sits on the bar at the value) and UI scale 80..100 % (LPUIRoot.UIScale,
/// pref LP.UIScale), fixed (read-only) keys, Close. Right: one row per GameKeys.RebindableKeys (cloned at runtime from
/// the baked inactive "KeyRow" template: label + key button; click, then press a letter; Esc cancels), refusal line,
/// Reset keys. While a row listens, Esc / right-tap do not pop the back stack and InputGate holds world input.
/// </summary>
[DisallowMultipleComponent]
public class LPSettingsMenu : MonoBehaviour
{
    public const string PrefVolume = "LP.Volume";

    public static LPSettingsMenu Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance.visible;

    private static readonly float[] Scales = { 0.8f, 0.9f, 1f }; // above 100 % the UI no longer fits on screen

    [SerializeField] private GameObject content;
    [SerializeField] private CanvasGroup group;
    [SerializeField] private RectTransform frame, paper;
    [SerializeField] private LPBar volumeBar;
    [SerializeField] private RectTransform knob;
    [SerializeField] private TextMeshProUGUI volumeText, scaleText, keysText, keyStatus;
    [SerializeField] private LPButton minus, plus, close, resetKeys;
    [SerializeField] private LPSettingsKeyRow keyRowTemplate;
    [SerializeField] private float keyRowStep = 42f; // vertical distance between cloned key rows

    private LPRestPose frameRest, paperRest;
    private Color statusColor;
    private bool visible, dragging;

    // ---- rebinding
    private struct KeyRow { public GameKeys.Action Id; public LPSettingsKeyRow View; }
    private KeyRow[] keyRows;
    private int listening = -1;          // row index waiting for a key, -1 = none
    private int listenEndFrame = -10;    // Esc / key of the ending frame must not reach the back stack
    private float statusUntil;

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
        statusColor = keyStatus.color;
        AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefVolume, AudioListener.volume));

        minus.OnClick = () => StepScale(-1);
        plus.OnClick = () => StepScale(1);
        close.OnClick = Hide;
        resetKeys.OnClick = OnResetKeys;
        CreateKeyRows();

        LPUI.OpenSettingsProvider = Toggle;
        GameKeys.Changed += OnKeysChanged;
        // a listening row owns Esc / right-tap (and one frame after it ends)
        LPUIRoot.AddBackBlocker(this, () => listening >= 0 || Time.frameCount - listenEndFrame <= 1);
    }

    /// <summary>One clone of the baked template per rebindable key, stepped down by <see cref="keyRowStep"/>.</summary>
    private void CreateKeyRows()
    {
        var list = GameKeys.RebindableKeys;
        keyRows = new KeyRow[list.Length];
        Vector2 first = keyRowTemplate.Rect.anchoredPosition;
        for (int i = 0; i < list.Length; i++)
        {
            int idx = i;
            var view = LPKit.CloneTemplate(keyRowTemplate, "KeyRow " + i);
            view.Rect.anchoredPosition = first + new Vector2(0f, -i * keyRowStep);
            view.Label.text = list[i].Label;
            view.Button.OnClick = () => OnKeyButton(idx);
            keyRows[i] = new KeyRow { Id = list[i].Id, View = view };
        }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Instance = null;
        if (LPUI.OpenSettingsProvider == (Action)Toggle) LPUI.OpenSettingsProvider = null;
        GameKeys.Changed -= OnKeysChanged;
        InputGate.Pop(this);
        LPUIRoot.RemoveBackBlocker(this);
        LPUIRoot.RemoveBack(this);
        LPMenu.Release(this);
    }

    // ============================================================================================ show / hide

    /// <summary>LPUI.OpenSettings: opens, or closes when already open.</summary>
    public void Toggle()
    {
        if (visible) Hide();
        else Show();
    }

    public void Show()
    {
        if (LPUI.EndScreenShowing) return;
        if (visible) { transform.SetAsLastSibling(); return; }
        visible = true;
        dragging = false;
        RefreshValues();
        listening = -1;
        SetStatus("", false);
        RefreshKeys();
        content.SetActive(true);
        transform.SetAsLastSibling();
        LPMenu.Hold(this, "Settings", () => this != null && visible && content.activeInHierarchy);
        LPUIRoot.PushBack(this, Hide);
        LPMenu.PopIn(group, paper, paperRest);
    }

    public void Hide()
    {
        if (!visible) return;
        visible = false;
        dragging = false;
        StopListening();
        LPUIRoot.RemoveBack(this);
        LPAnim.Stop(group);
        paperRest.Apply(paper);
        content.SetActive(false);
        PlayerPrefs.Save();
        LPMenu.Release(this);
    }

    // ============================================================================================ values

    private void RefreshValues()
    {
        float v = AudioListener.volume;
        volumeBar.Value = v;
        knob.anchorMin = knob.anchorMax = new Vector2(v, 0.5f);
        volumeText.text = Mathf.RoundToInt(v * 100f) + "%";

        int idx = ScaleIndex();
        scaleText.text = Mathf.RoundToInt(Scales[idx] * 100f) + "%";
        minus.Interactable = idx > 0;
        plus.Interactable = idx < Scales.Length - 1;
    }

    private static int ScaleIndex()
    {
        float s = LPUIRoot.UIScale;
        int best = Scales.Length - 1;
        float bestD = float.MaxValue;
        for (int i = 0; i < Scales.Length; i++)
        {
            float d = Mathf.Abs(Scales[i] - s);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private void StepScale(int dir)
    {
        int idx = Mathf.Clamp(ScaleIndex() + dir, 0, Scales.Length - 1);
        LPUIRoot.UIScale = Scales[idx];
        RefreshValues();
    }

    private void SetVolume(float v)
    {
        v = Mathf.Clamp01(v);
        // snap to 5 % steps so the label reads cleanly
        v = Mathf.Round(v * 20f) / 20f;
        AudioListener.volume = v;
        PlayerPrefs.SetFloat(PrefVolume, v);
        RefreshValues();
    }

    private void Update()
    {
        if (!visible) return;
        if (listening >= 0) PollRebind();
        if (statusUntil > 0f && Time.unscaledTime > statusUntil) SetStatus("", false);
        var p = Pointer.current;
        if (p == null) return;
        Vector2 screen = p.position.ReadValue();
        if (p.press.wasPressedThisFrame && !LPConfirm.IsOpen)
        {
            // grab area: the track plus the knob, a little taller than the 22 px bar
            if (LPUIRoot.Contains(volumeBar.Rect, screen) || LPUIRoot.Contains(knob, screen) || NearTrack(screen)) dragging = true;
        }
        if (!p.press.isPressed) dragging = false;
        if (dragging) SetVolume(TrackValue(screen));
    }

    private void LateUpdate()
    {
        if (visible) LPMenu.FitFrame(frame, frameRest);
    }

    private bool NearTrack(Vector2 screen)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(volumeBar.Rect, screen, null, out Vector2 local)) return false;
        Rect r = volumeBar.Rect.rect;
        return local.x >= r.xMin - 12f && local.x <= r.xMax + 12f && local.y >= r.yMin - 16f && local.y <= r.yMax + 16f;
    }

    private float TrackValue(Vector2 screen)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(volumeBar.Rect, screen, null, out Vector2 local))
            return AudioListener.volume;
        Rect r = volumeBar.Rect.rect;
        return r.width > 0f ? (local.x - r.xMin) / r.width : AudioListener.volume;
    }

    // ============================================================================================ key rebinding

    private void OnKeyButton(int idx)
    {
        if (!visible || idx < 0 || idx >= keyRows.Length) return;
        if (listening == idx) { StopListening(); RefreshKeys(); return; } // second click = cancel
        listening = idx;
        InputGate.Push(this);
        SetStatus("Press a letter key  -  Esc cancels", false, 0f);
        RefreshKeys();
    }

    private void StopListening()
    {
        if (listening < 0) return;
        listening = -1;
        listenEndFrame = Time.frameCount;
        InputGate.Pop(this);
    }

    /// <summary>Polls the keyboard for the row that listens (new Input System). Modifiers alone keep listening.</summary>
    private void PollRebind()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.escapeKey.wasPressedThisFrame)
        {
            LPUIRoot.ConsumeBackThisFrame();
            StopListening();
            SetStatus("", false);
            RefreshKeys();
            return;
        }
        if (!kb.anyKey.wasPressedThisFrame) return;
        Key pressed = Key.None;
        var keys = kb.allKeys;
        for (int i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            if (k == null || !k.wasPressedThisFrame) continue;
            if (IsModifier(k.keyCode)) continue;
            pressed = k.keyCode;
            break;
        }
        if (pressed == Key.None) return;

        LPUIRoot.ConsumeBackThisFrame();
        int row = listening;
        StopListening();
        GameKeys.Action id = keyRows[row].Id;
        string why = null;
        bool ok;
        try { ok = GameKeys.TryRebind(id, pressed, out why); }
        catch (Exception ex) { Debug.LogException(ex); ok = false; }
        if (ok)
        {
            SetStatus(keyRows[row].View.Label.text + ": " + GameKeys.Name(id), false, 2.5f);
            keyRows[row].View.Button.Pulse();
        }
        else
        {
            if (string.IsNullOrEmpty(why)) why = "That key cannot be bound.";
            SetStatus(why, true, 3f);
            LPUI.Banner(why, LPBannerKind.Bad);
        }
        RefreshKeys();
    }

    private static bool IsModifier(Key k) =>
        k == Key.LeftShift || k == Key.RightShift || k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt ||
        k == Key.RightAlt || k == Key.LeftMeta || k == Key.RightMeta || k == Key.ContextMenu;

    private void OnResetKeys()
    {
        StopListening();
        try { GameKeys.ResetAll(true); }
        catch (Exception ex) { Debug.LogException(ex); }
        SetStatus("Keys reset to defaults", false, 2.5f);
        RefreshKeys();
    }

    private void OnKeysChanged()
    {
        if (visible) RefreshKeys();
    }

    /// <summary>Key button labels (current key or the listening prompt) and the fixed-key list.</summary>
    private void RefreshKeys()
    {
        for (int i = 0; i < keyRows.Length; i++)
        {
            string name;
            if (i == listening) name = "Press a key...";
            else
            {
                try { name = GameKeys.Name(keyRows[i].Id); }
                catch (Exception ex) { Debug.LogException(ex); name = "-"; }
            }
            keyRows[i].View.Button.Label.text = name;
        }
        keysText.text = FixedKeyList();
    }

    private void SetStatus(string text, bool bad, float seconds = 0f)
    {
        keyStatus.text = text ?? "";
        keyStatus.color = bad ? LPStyle.Bad : statusColor;
        statusUntil = seconds > 0f ? Time.unscaledTime + seconds : 0f;
    }

    /// <summary>
    /// The fixed (not rebindable) part of GameKeys.All as one wrapped run, ASCII only: rows whose keys are only a
    /// rebindable key are listed on the right instead.
    /// </summary>
    private static string FixedKeyList()
    {
        var sb = new StringBuilder(1024);
        GameKeys.Binding[] all;
        try { all = GameKeys.All; }
        catch (Exception ex) { Debug.LogException(ex); return ""; }
        string ink = ColorUtility.ToHtmlStringRGB(LPStyle.InkDark);
        string muted = ColorUtility.ToHtmlStringRGB(LPStyle.BuildPrice);
        string buy = GameKeys.Name(GameKeys.Action.Buy);
        string dragBelt = "Drag / " + GameKeys.Name(GameKeys.Action.RotateBelt);
        bool first = true;
        for (int i = 0; i < all.Length; i++)
        {
            string keys = all[i].Keys, action = all[i].Action;
            if (IsRebindableName(keys) || keys == buy + " / Shift+" + buy) continue;
            if (keys == dragBelt) { keys = "Drag"; action = "Conveyor: lay a run"; }
            int paren = action.IndexOf(" (", StringComparison.Ordinal);
            if (paren > 0) action = action.Substring(0, paren); // keep the run short (e.g. the Mac fn note)
            if (!first) sb.Append("    ");
            first = false;
            sb.Append("<b><color=#").Append(muted).Append('>').Append(keys).Append("</color></b> ")
              .Append("<color=#").Append(ink).Append('>').Append(action).Append("</color>");
        }
        return sb.ToString();
    }

    private static bool IsRebindableName(string keys)
    {
        foreach (var r in GameKeys.RebindableKeys)
            if (keys == GameKeys.Name(r.Id)) return true;
        return false;
    }
}
