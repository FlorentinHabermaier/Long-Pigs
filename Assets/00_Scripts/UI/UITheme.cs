using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// =====================================================================================================================
//  Long Pigs UI kit (Docs/UI/ui-spec.md sections 1, 3, 4, 5, 6, 8.6).
//
//  UITheme   - static tokens (palette, type sizes, spacing, component sizes), act tone, runtime-generated rounded
//              9-slice sprites, procedural single-colour icons, status language, number formatting and factory
//              helpers (Panel, Header, Label, Button, IconButton, Tile, Toggle, Segmented, ProgressBar, Chip,
//              Stepper, HotkeyBadge, Icon, ScrollArea, Divider, Tooltip).
//  UIRoot    - the ONE screen-space overlay canvas (1920x1080 scaler, match 0.5) with named layers as child canvases
//              (WorldMarkers, HUD, Panels, Tooltip, Modal, End, Debug), the Reserved rect registry and an EventSystem.
//  UITooltips- hover tooltip (350 ms delay, follows the cursor, clamped, flips, Alt pins) + inline errors.
//  UIBack    - one-step-per-press Esc / right-click stack (UIRoot.HandleBackInput turns the polling on).
//
//  Rules baked in: text never below 16 px, interactive targets never below 32 px, icon + colour + word for states,
//  no ellipsis glyph anywhere (LiberationSans SDF lacks it - overflow uses Truncate), no per-frame string rebuilds,
//  press/shake animations use RectTransform scale/position (never fontSize), all timing on unscaled time so the
//  kit keeps working while the game is paused.
// =====================================================================================================================

/// <summary>Colour tokens (ui-spec section 4). Use <see cref="UITheme.Get(UIColor)"/>; brand tokens follow the act.</summary>
public enum UIColor
{
    BgPanel, BgRaised, BgRow, BgRowHover, Line,
    Text, TextDim, TextOff,
    Btn, BtnHover, BtnPress, Focus,
    Paper, Ink, InkDim,
    Brand, BrandDeep, BrandInk,
    Ok, Info, Warn, Bad, BadInk,
    Clear, Track
}

/// <summary>Procedural single-colour glyphs (white sprites, tint with Image.color).</summary>
public enum UIIcon
{
    None,
    // status (ui-spec section 5)
    Check, Gear, Idle, Blocked, Starving, OverCapacity, Warning, Automated, Power, Pause, Missed,
    // actions
    Close, Plus, Minus, Trash, Play, ArrowRight, Info, Clock, Hourglass,
    // things
    Coin, Sack, Truck, Unit,
    // buildings
    Pen, Butcher, Plant, Belt, Dock, FeedStore,
    // products
    FreshCuts, Mince, Fillet, Sausage
}

/// <summary>The status language: every state is icon + colour + word, the same in badges, chips, alerts and tooltips.</summary>
public enum UIStatus { Ready, Working, Idle, Blocked, Starving, OverCapacity, Sick, Automated, Off, Paused, Missed }

public enum UIButtonStyle { Primary, Secondary, Ghost, Danger, Icon, Tile }

public enum UIPanelStyle { Dark, Raised, Row, Paper, Brand }

/// <summary>Named canvas layers of <see cref="UIRoot"/> (ui-spec section 1). Sorting order in brackets.</summary>
public enum UILayer
{
    WorldMarkers, // 5   building badges, port arrows, edge arrows
    HUD,          // 10  status bar, build bar, orders, alerts, next-step note, Marbles
    Panels,       // 20  the inspector (and any other docked panel)
    Modal,        // 100 crisis memo, confirm popover, help overlay, log
    End,          // 200 end screen
    Tooltip,      // 250 tooltip + inline errors (above modals so memo buttons can explain themselves; never raycasts)
    Debug         // 900 debug overlays
}

public static class UITheme
{
    // ------------------------------------------------------------------------------------------------ palette

    public static readonly Color BgPanel    = Hex(0x1F2630, 0.96f);
    public static readonly Color BgRaised   = Hex(0x2A3340);
    public static readonly Color BgRow      = Hex(0x313B49);
    public static readonly Color BgRowHover = Hex(0x3A4656);
    public static readonly Color Line       = Hex(0x4A5666);
    public static readonly Color Text       = Hex(0xE3E8EE);
    public static readonly Color TextDim    = Hex(0x9AA6B4);
    public static readonly Color TextOff    = Hex(0x6B7684);
    public static readonly Color Btn        = Hex(0x4A5A6E);
    public static readonly Color BtnHover   = Hex(0x5B6C82);
    public static readonly Color BtnPress   = Hex(0x3B495A);
    public static readonly Color Focus      = Hex(0x9CC3E6);
    public static readonly Color Paper      = Hex(0xDCDFDA);
    public static readonly Color Ink        = Hex(0x242A33);
    public static readonly Color InkDim     = Hex(0x5A6370);
    public static readonly Color BrandInk   = Hex(0x2A2420);
    public static readonly Color Ok         = Hex(0x8FC79A);
    public static readonly Color Info       = Hex(0x8DB6D9);
    public static readonly Color Warn       = Hex(0xE6C06A);
    public static readonly Color Bad        = Hex(0xE07A6E);
    public static readonly Color BadInk     = Hex(0xA8382C);
    public static readonly Color Track      = new Color(0f, 0f, 0f, 0.2f);

    private static readonly Color Brand1 = Hex(0xF2C38B), BrandDeep1 = Hex(0xDDA15E);
    private static readonly Color Brand2 = Hex(0xD9BE9C), BrandDeep2 = Hex(0xC4A47C);
    private static readonly Color Brand3 = Hex(0xC98F7A), BrandDeep3 = Hex(0xB07462);

    /// <summary>Warm brand accent (Marbles, Sunny Acres, primary CTA, active segment). Desaturates per act.</summary>
    public static Color Brand => act >= 3 ? Brand3 : act == 2 ? Brand2 : Brand1;
    public static Color BrandDeep => act >= 3 ? BrandDeep3 : act == 2 ? BrandDeep2 : BrandDeep1;

    public static Color Get(UIColor c)
    {
        switch (c)
        {
            case UIColor.BgPanel: return BgPanel;
            case UIColor.BgRaised: return BgRaised;
            case UIColor.BgRow: return BgRow;
            case UIColor.BgRowHover: return BgRowHover;
            case UIColor.Line: return Line;
            case UIColor.Text: return Text;
            case UIColor.TextDim: return TextDim;
            case UIColor.TextOff: return TextOff;
            case UIColor.Btn: return Btn;
            case UIColor.BtnHover: return BtnHover;
            case UIColor.BtnPress: return BtnPress;
            case UIColor.Focus: return Focus;
            case UIColor.Paper: return Paper;
            case UIColor.Ink: return Ink;
            case UIColor.InkDim: return InkDim;
            case UIColor.Brand: return Brand;
            case UIColor.BrandDeep: return BrandDeep;
            case UIColor.BrandInk: return BrandInk;
            case UIColor.Ok: return Ok;
            case UIColor.Info: return Info;
            case UIColor.Warn: return Warn;
            case UIColor.Bad: return Bad;
            case UIColor.BadInk: return BadInk;
            case UIColor.Track: return Track;
            default: return Color.clear;
        }
    }

    public static Color WithAlpha(Color c, float a) { c.a = a; return c; }

    private static Color Hex(int rgb, float a = 1f)
        => new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);

    // ------------------------------------------------------------------------------------------------ act tone

    private static int act = 1;

    /// <summary>Current act (1-3). Act 2 desaturates the brand and squares the corners; Act 3 turns the brand rusty.
    /// Status colours never change between acts.</summary>
    public static int Act => act;

    /// <summary>Raised after <see cref="SetAct"/> changes the tone. Kit components re-apply their colours/sprites.</summary>
    public static event Action ToneChanged;

    public static void SetAct(int newAct)
    {
        newAct = Mathf.Clamp(newAct, 1, 3);
        if (newAct == act) return;
        act = newAct;
        ToneChanged?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        act = 1;
        ToneChanged = null;
        InlineErrorRaised = null;
        font = null;
    }

    // ------------------------------------------------------------------------------------------------ typography

    public const float SizeDisplay = 36f;
    public const float SizeH1 = 24f;
    public const float SizeCrisisTitle = 28f;
    public const float SizeH2 = 20f;
    public const float SizeValueXL = 26f;
    public const float SizeValue = 22f;
    public const float SizeBody = 18f;
    public const float SizeSmall = 16f;
    public const float SizeBadge = 16f;
    /// <summary>Floor: nothing is ever rendered smaller (16 px at 1080p).</summary>
    public const float SizeMin = 16f;
    public const float LineSpacing = 15f; // TMP line spacing is additive in em/100: 1.15

    private static TMP_FontAsset font;

    /// <summary>The one font of the UI. Defaults to TMP's default asset (LiberationSans SDF). Set it once to swap faces.</summary>
    public static TMP_FontAsset Font
    {
        get
        {
            if (font == null) font = TMP_Settings.defaultFontAsset;
            return font;
        }
        set => font = value;
    }

    /// <summary>Fixed-width digits for ticking numbers (money, timers, counters) so they do not wobble.</summary>
    public static string Mono(string s) => "<mspace=0.58em>" + s + "</mspace>";

    /// <summary>$1,240 / -$40.</summary>
    public static string Money(float amount)
    {
        long v = (long)Math.Round(amount);
        string body = Math.Abs(v).ToString("N0", CultureInfo.InvariantCulture);
        return v < 0 ? "-$" + body : "$" + body;
    }

    /// <summary>Signed money for deltas: +$35 / -$12.</summary>
    public static string MoneyDelta(float amount) => amount >= 0f ? "+" + Money(amount) : Money(amount);

    /// <summary>m:ss (negative clamps to 0:00).</summary>
    public static string Duration(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static string Kg(float kg) => Mathf.RoundToInt(kg).ToString(CultureInfo.InvariantCulture) + " kg";

    // ------------------------------------------------------------------------------------------------ spacing / sizes

    public const float SafeMargin = 16f;
    public const float Gap = 8f;
    public const float GapSmall = 4f;
    public const float GapLarge = 12f;
    public const float Padding = 12f;
    public const float SectionGap = 12f;

    public const int RadiusSmall = 4;
    public const int RadiusMedium = 8;
    public const int RadiusLarge = 12;

    /// <summary>Corner radius for panels in the current act (Act 2+ loses 2 px: squarer, colder).</summary>
    public static int Radius(int baseRadius) => Mathf.Max(0, act >= 2 ? baseRadius - 2 : baseRadius);

    public const float PrimaryHeight = 48f;
    public const float PrimaryMinWidth = 120f;
    public const float SecondaryHeight = 40f;
    public const float SecondaryMinWidth = 88f;
    public const float IconButtonSize = 40f;
    public const float MinHitTarget = 32f;
    public const float SegmentedHeight = 44f;
    public const float ChipHeight = 28f;
    public const float RowHeight = 52f;
    public const float HotkeySize = 20f;
    public const float IconInline = 24f;
    public const float IconBadge = 32f;
    public const float HeaderHeight = 56f;
    public const float TooltipMaxWidth = 360f;
    public const float TooltipDelay = 0.35f;

    // ------------------------------------------------------------------------------------------------ status language

    public static UIIcon StatusIcon(UIStatus s)
    {
        switch (s)
        {
            case UIStatus.Ready: return UIIcon.Check;
            case UIStatus.Working: return UIIcon.Gear;
            case UIStatus.Idle: return UIIcon.Idle;
            case UIStatus.Blocked: return UIIcon.Blocked;
            case UIStatus.Starving: return UIIcon.Starving;
            case UIStatus.OverCapacity: return UIIcon.OverCapacity;
            case UIStatus.Sick: return UIIcon.Warning;
            case UIStatus.Automated: return UIIcon.Automated;
            case UIStatus.Off: return UIIcon.Power;
            case UIStatus.Paused: return UIIcon.Pause;
            case UIStatus.Missed: return UIIcon.Missed;
            default: return UIIcon.Info;
        }
    }

    public static Color StatusColor(UIStatus s)
    {
        switch (s)
        {
            case UIStatus.Ready: return Ok;
            case UIStatus.Working: return Info;
            case UIStatus.Idle: return TextDim;
            case UIStatus.Blocked: return Warn;
            case UIStatus.Starving: return Bad;
            case UIStatus.OverCapacity: return Warn;
            case UIStatus.Sick: return Bad;
            case UIStatus.Automated: return Info;
            case UIStatus.Off: return TextOff;
            case UIStatus.Paused: return Warn;
            case UIStatus.Missed: return Bad;
            default: return Text;
        }
    }

    /// <summary>Status word; Act 1 is cozy, Act 2+ is corporate.</summary>
    public static string StatusWord(UIStatus s) => StatusWord(s, act);

    public static string StatusWord(UIStatus s, int forAct)
    {
        bool cozy = forAct <= 1;
        switch (s)
        {
            case UIStatus.Ready: return "Ready";
            case UIStatus.Working: return cozy ? "Working" : "Processing";
            case UIStatus.Idle: return cozy ? "Waiting" : "Input low";
            case UIStatus.Blocked: return cozy ? "Full" : "Blocked";
            case UIStatus.Starving: return cozy ? "Out of feed" : "Feed outage";
            case UIStatus.OverCapacity: return cozy ? "Snug!" : "Density optimized";
            case UIStatus.Sick: return cozy ? "Unwell" : "Wellness irregularity";
            case UIStatus.Automated: return cozy ? "Hands-free" : "Automated";
            case UIStatus.Off: return cozy ? "Stopped" : "Line off";
            case UIStatus.Paused: return "Paused";
            case UIStatus.Missed: return "Breach";
            default: return s.ToString();
        }
    }

    /// <summary>TMP-safe ASCII fallback for an icon (for places that can only show text).</summary>
    public static string Glyph(UIIcon icon)
    {
        switch (icon)
        {
            case UIIcon.Check: return "OK";
            case UIIcon.Gear: return "*";
            case UIIcon.Idle: return "zz";
            case UIIcon.Blocked: return "[-]";
            case UIIcon.Starving: return "(_)";
            case UIIcon.OverCapacity: return "<>";
            case UIIcon.Warning: return "!";
            case UIIcon.Automated: return ">>";
            case UIIcon.Power: return "o";
            case UIIcon.Pause: return "||";
            case UIIcon.Missed: return "X";
            case UIIcon.Close: return "x";
            case UIIcon.Plus: return "+";
            case UIIcon.Minus: return "-";
            case UIIcon.Play: return ">";
            case UIIcon.ArrowRight: return "->";
            case UIIcon.Info: return "i";
            case UIIcon.Coin: return "$";
            default: return "";
        }
    }

    // ------------------------------------------------------------------------------------------------ sprites

    private static readonly Dictionary<long, Sprite> spriteCache = new Dictionary<long, Sprite>();
    private const int SpriteScale = 2; // textures at 2x for crisp edges above 1080p
    private const float SpritePpu = 100f * SpriteScale;

    /// <summary>Rounded-rect 9-slice sprite (Image.type = Sliced). <paramref name="outline"/> &gt; 0 gives a ring of that width.</summary>
    public static Sprite RoundedSprite(int radius, int outline = 0)
    {
        radius = Mathf.Clamp(radius, 0, 64);
        outline = Mathf.Clamp(outline, 0, 16);
        long key = 1_000_000L + radius * 100L + outline;
        if (spriteCache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

        int r = radius * SpriteScale;
        int w = outline * SpriteScale;
        int border = Mathf.Max(r, w) + 2;
        int size = border * 2 + 2;
        var tex = NewTexture(size, size, "UITheme.Rounded" + radius + "_" + outline);
        var px = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Vector2 p = new Vector2(x + 0.5f - half, y + 0.5f - half);
            float d = RoundBox(p, new Vector2(half, half), r);
            if (w > 0) d = Mathf.Abs(d + w * 0.5f) - w * 0.5f;
            byte a = (byte)(Mathf.Clamp01(0.5f - d) * 255f);
            px[y * size + x] = new Color32(255, 255, 255, a);
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        var s = Sprite.Create(tex, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), SpritePpu, 0,
            SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        s.name = tex.name;
        s.hideFlags = HideFlags.DontSave;
        spriteCache[key] = s;
        return s;
    }

    /// <summary>Panel sprite for the current act (radius follows the act tone).</summary>
    public static Sprite PanelSprite(int baseRadius = RadiusMedium) => RoundedSprite(Radius(baseRadius));

    /// <summary>Filled circle (Image.type = Simple).</summary>
    public static Sprite CircleSprite() => IconSprite(UIIcon.None);

    /// <summary>Procedural white glyph sprite (64 px, anti-aliased). Tint with Image.color.</summary>
    public static Sprite IconSprite(UIIcon icon)
    {
        long key = 2_000_000L + (int)icon;
        if (spriteCache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

        const int size = 64;
        var tex = NewTexture(size, size, "UITheme.Icon." + icon);
        var px = new Color32[size * size];
        float pix = 2f / size; // one pixel in normalised [-1,1] units
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Vector2 p = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
            float d = IconSdf(icon, p);
            byte a = (byte)(Mathf.Clamp01(0.5f - d / pix) * 255f);
            px[y * size + x] = new Color32(255, 255, 255, a);
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        var s = Sprite.Create(tex, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
        s.name = tex.name;
        s.hideFlags = HideFlags.DontSave;
        spriteCache[key] = s;
        return s;
    }

    private static Texture2D NewTexture(int w, int h, string name)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        return tex;
    }

    // ---- signed distance helpers (normalised space, y up, negative = inside)

    private static float RoundBox(Vector2 p, Vector2 half, float r)
    {
        Vector2 q = new Vector2(Mathf.Abs(p.x) - half.x + r, Mathf.Abs(p.y) - half.y + r);
        Vector2 qm = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f));
        return qm.magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
    }

    private static float BoxD(Vector2 p, Vector2 c, Vector2 half, float r = 0f) => RoundBox(p - c, half, r);
    private static float Circle(Vector2 p, Vector2 c, float r) => (p - c).magnitude - r;
    private static float Ring(Vector2 p, Vector2 c, float r, float w) => Mathf.Abs(Circle(p, c, r)) - w;
    private static float Outline(float d, float w) => Mathf.Abs(d) - w;

    private static float Seg(Vector2 p, Vector2 a, Vector2 b, float w)
    {
        Vector2 pa = p - a, ba = b - a;
        float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-6f, Vector2.Dot(ba, ba)));
        return (pa - ba * h).magnitude - w;
    }

    private static float Path(Vector2 p, float w, params Vector2[] pts)
    {
        float d = float.MaxValue;
        for (int i = 0; i < pts.Length - 1; i++) d = Mathf.Min(d, Seg(p, pts[i], pts[i + 1], w));
        return d;
    }

    private static float Poly(Vector2 p, params Vector2[] v)
    {
        float d = Vector2.Dot(p - v[0], p - v[0]);
        float s = 1f;
        for (int i = 0, j = v.Length - 1; i < v.Length; j = i, i++)
        {
            Vector2 e = v[j] - v[i];
            Vector2 w = p - v[i];
            Vector2 b = w - e * Mathf.Clamp01(Vector2.Dot(w, e) / Vector2.Dot(e, e));
            d = Mathf.Min(d, Vector2.Dot(b, b));
            bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w.y > e.y * w.x;
            if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
        }
        return s * Mathf.Sqrt(d);
    }

    private static float NGon(Vector2 p, float r, int n, float rotDeg)
    {
        var v = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float a = (rotDeg + i * 360f / n) * Mathf.Deg2Rad;
            v[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }
        return Poly(p, v);
    }

    private static float Ellipse(Vector2 p, Vector2 c, Vector2 radii)
    {
        // cheap approximation, good enough for icons
        Vector2 q = new Vector2((p.x - c.x) / radii.x, (p.y - c.y) / radii.y);
        return (q.magnitude - 1f) * Mathf.Min(radii.x, radii.y);
    }

    private static Vector2 Rot(Vector2 p, float deg)
    {
        float a = deg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
        return new Vector2(c * p.x - s * p.y, s * p.x + c * p.y);
    }

    private static float U(float a, float b) => Mathf.Min(a, b);
    private static float Sub(float a, float b) => Mathf.Max(a, -b);

    private static Vector2 V(float x, float y) => new Vector2(x, y);

    private static float IconSdf(UIIcon icon, Vector2 p)
    {
        switch (icon)
        {
            case UIIcon.None: return Circle(p, Vector2.zero, 0.94f);
            case UIIcon.Check:
                return U(Ring(p, Vector2.zero, 0.8f, 0.09f), Path(p, 0.11f, V(-0.4f, 0.02f), V(-0.1f, -0.3f), V(0.42f, 0.32f)));
            case UIIcon.Gear:
            {
                float d = Circle(p, Vector2.zero, 0.56f);
                for (int i = 0; i < 8; i++)
                {
                    Vector2 dir = Rot(V(1f, 0f), i * 45f);
                    d = U(d, Seg(p, dir * 0.5f, dir * 0.8f, 0.14f));
                }
                return Sub(d, Circle(p, Vector2.zero, 0.24f));
            }
            case UIIcon.Idle:
                return U(Path(p, 0.1f, V(-0.78f, 0.15f), V(-0.78f, -0.55f), V(0.78f, -0.55f), V(0.78f, 0.15f)),
                    U(Path(p, 0.07f, V(-0.2f, 0.75f), V(0.2f, 0.75f), V(-0.2f, 0.35f), V(0.2f, 0.35f)),
                      Seg(p, V(-0.45f, -0.18f), V(0.45f, -0.18f), 0.07f)));
            case UIIcon.Blocked:
                return U(Outline(NGon(p, 0.8f, 8, 22.5f), 0.09f), Seg(p, V(-0.4f, 0f), V(0.4f, 0f), 0.13f));
            case UIIcon.Starving:
            {
                float bowl = Mathf.Max(Ring(p, V(0f, 0.08f), 0.7f, 0.1f), p.y - 0.08f);
                return U(U(bowl, Seg(p, V(-0.88f, 0.08f), V(0.88f, 0.08f), 0.09f)), Seg(p, V(-0.3f, -0.78f), V(0.3f, -0.78f), 0.09f));
            }
            case UIIcon.OverCapacity:
            {
                float d = Outline(BoxD(p, Vector2.zero, V(0.38f, 0.38f), 0.06f), 0.07f);
                d = U(d, Path(p, 0.07f, V(0.52f, 0f), V(0.92f, 0f)));
                d = U(d, Path(p, 0.07f, V(0.74f, 0.2f), V(0.94f, 0f), V(0.74f, -0.2f)));
                d = U(d, Path(p, 0.07f, V(-0.52f, 0f), V(-0.92f, 0f)));
                d = U(d, Path(p, 0.07f, V(-0.74f, 0.2f), V(-0.94f, 0f), V(-0.74f, -0.2f)));
                return d;
            }
            case UIIcon.Warning:
                return U(Outline(Poly(p, V(0f, 0.86f), V(-0.92f, -0.72f), V(0.92f, -0.72f)), 0.08f),
                    U(Seg(p, V(0f, 0.36f), V(0f, -0.14f), 0.1f), Circle(p, V(0f, -0.42f), 0.11f)));
            case UIIcon.Automated:
                return U(Path(p, 0.13f, V(-0.62f, 0.52f), V(-0.12f, 0f), V(-0.62f, -0.52f)),
                    Path(p, 0.13f, V(0.06f, 0.52f), V(0.56f, 0f), V(0.06f, -0.52f)));
            case UIIcon.Power:
            {
                float ring = Ring(p, V(0f, -0.08f), 0.66f, 0.1f);
                float gap = Mathf.Max(Mathf.Abs(p.x) - 0.3f, -(p.y - 0.05f));
                return U(Sub(ring, gap), Seg(p, V(0f, 0.12f), V(0f, 0.86f), 0.1f));
            }
            case UIIcon.Pause:
                return U(BoxD(p, V(-0.3f, 0f), V(0.15f, 0.62f), 0.05f), BoxD(p, V(0.3f, 0f), V(0.15f, 0.62f), 0.05f));
            case UIIcon.Missed:
                return U(Ring(p, Vector2.zero, 0.76f, 0.1f),
                    Path(p, 0.08f, V(-0.08f, 0.76f), V(0.16f, 0.26f), V(-0.16f, -0.12f), V(0.1f, -0.76f)));
            case UIIcon.Close:
                return U(Seg(p, V(-0.55f, -0.55f), V(0.55f, 0.55f), 0.12f), Seg(p, V(-0.55f, 0.55f), V(0.55f, -0.55f), 0.12f));
            case UIIcon.Plus:
                return U(Seg(p, V(-0.62f, 0f), V(0.62f, 0f), 0.12f), Seg(p, V(0f, -0.62f), V(0f, 0.62f), 0.12f));
            case UIIcon.Minus:
                return Seg(p, V(-0.62f, 0f), V(0.62f, 0f), 0.12f);
            case UIIcon.Trash:
            {
                float d = Seg(p, V(-0.72f, 0.58f), V(0.72f, 0.58f), 0.08f);
                d = U(d, Outline(BoxD(p, V(0f, 0.74f), V(0.2f, 0.1f), 0.04f), 0.06f));
                d = U(d, Outline(BoxD(p, V(0f, -0.16f), V(0.5f, 0.6f), 0.08f), 0.08f));
                d = U(d, Seg(p, V(-0.18f, 0.18f), V(-0.18f, -0.5f), 0.06f));
                d = U(d, Seg(p, V(0.18f, 0.18f), V(0.18f, -0.5f), 0.06f));
                return d;
            }
            case UIIcon.Play:
                return Poly(p, V(-0.45f, 0.66f), V(-0.45f, -0.66f), V(0.62f, 0f));
            case UIIcon.ArrowRight:
                return U(Seg(p, V(-0.72f, 0f), V(0.6f, 0f), 0.11f), Path(p, 0.11f, V(0.24f, 0.4f), V(0.66f, 0f), V(0.24f, -0.4f)));
            case UIIcon.Info:
                return U(Ring(p, Vector2.zero, 0.8f, 0.09f), U(Seg(p, V(0f, -0.4f), V(0f, 0.1f), 0.1f), Circle(p, V(0f, 0.38f), 0.11f)));
            case UIIcon.Clock:
                return U(Ring(p, Vector2.zero, 0.8f, 0.09f), Path(p, 0.09f, V(0f, 0.5f), V(0f, 0f), V(0.36f, -0.2f)));
            case UIIcon.Hourglass:
                return U(U(Poly(p, V(-0.5f, 0.74f), V(0f, 0.02f), V(0.5f, 0.74f)), Poly(p, V(0f, -0.02f), V(-0.5f, -0.74f), V(0.5f, -0.74f))),
                    U(Seg(p, V(-0.6f, 0.84f), V(0.6f, 0.84f), 0.08f), Seg(p, V(-0.6f, -0.84f), V(0.6f, -0.84f), 0.08f)));
            case UIIcon.Coin:
                return U(Ring(p, Vector2.zero, 0.78f, 0.1f), U(Ring(p, Vector2.zero, 0.5f, 0.05f), Seg(p, V(0f, -0.3f), V(0f, 0.3f), 0.09f)));
            case UIIcon.Sack:
            case UIIcon.FeedStore:
            {
                float d = Circle(p, V(0f, -0.22f), 0.62f);
                d = U(d, BoxD(p, V(0f, 0.46f), V(0.22f, 0.14f), 0.04f));
                d = U(d, Seg(p, V(-0.2f, 0.6f), V(-0.46f, 0.86f), 0.08f));
                d = U(d, Seg(p, V(0.2f, 0.6f), V(0.46f, 0.86f), 0.08f));
                if (icon == UIIcon.FeedStore) d = Sub(d, Seg(p, V(-0.25f, -0.25f), V(0.25f, -0.25f), 0.07f));
                return d;
            }
            case UIIcon.Truck:
            case UIIcon.Dock:
            {
                float d = BoxD(p, V(-0.25f, 0.12f), V(0.56f, 0.4f), 0.06f);
                d = U(d, BoxD(p, V(0.6f, -0.04f), V(0.28f, 0.24f), 0.06f));
                d = Sub(d, Circle(p, V(-0.45f, -0.46f), 0.26f));
                d = Sub(d, Circle(p, V(0.52f, -0.46f), 0.26f));
                d = U(d, Circle(p, V(-0.45f, -0.46f), 0.17f));
                d = U(d, Circle(p, V(0.52f, -0.46f), 0.17f));
                if (icon == UIIcon.Dock) d = U(d, Seg(p, V(-0.95f, -0.86f), V(0.95f, -0.86f), 0.06f));
                return d;
            }
            case UIIcon.Unit:
                return U(Circle(p, V(0f, 0.46f), 0.3f), BoxD(p, V(0f, -0.46f), V(0.52f, 0.36f), 0.3f));
            case UIIcon.Pen:
            {
                float d = Seg(p, V(-0.88f, 0.22f), V(0.88f, 0.22f), 0.08f);
                d = U(d, Seg(p, V(-0.88f, -0.32f), V(0.88f, -0.32f), 0.08f));
                d = U(d, Path(p, 0.1f, V(-0.6f, -0.72f), V(-0.6f, 0.62f)));
                d = U(d, Path(p, 0.1f, V(0f, -0.72f), V(0f, 0.62f)));
                d = U(d, Path(p, 0.1f, V(0.6f, -0.72f), V(0.6f, 0.62f)));
                return d;
            }
            case UIIcon.Butcher:
            {
                float d = BoxD(p, V(0.22f, 0.12f), V(0.56f, 0.4f), 0.08f);
                d = Sub(d, Circle(p, V(0.54f, 0.3f), 0.1f));
                d = U(d, Seg(p, V(-0.36f, 0.26f), V(-0.88f, 0.26f), 0.12f));
                return d;
            }
            case UIIcon.Plant:
            {
                float d = BoxD(p, V(0f, -0.42f), V(0.86f, 0.36f), 0.04f);
                d = U(d, Poly(p, V(-0.86f, -0.08f), V(-0.86f, 0.34f), V(-0.3f, -0.08f)));
                d = U(d, Poly(p, V(-0.3f, -0.08f), V(-0.3f, 0.34f), V(0.26f, -0.08f)));
                d = U(d, BoxD(p, V(0.62f, 0.3f), V(0.13f, 0.46f), 0.03f));
                d = Sub(d, BoxD(p, V(-0.45f, -0.45f), V(0.12f, 0.12f)));
                d = Sub(d, BoxD(p, V(0.05f, -0.45f), V(0.12f, 0.12f)));
                return d;
            }
            case UIIcon.Belt:
            {
                float d = Outline(BoxD(p, Vector2.zero, V(0.88f, 0.42f), 0.4f), 0.08f);
                d = U(d, Path(p, 0.08f, V(-0.36f, 0.2f), V(-0.14f, 0f), V(-0.36f, -0.2f)));
                d = U(d, Path(p, 0.08f, V(0.08f, 0.2f), V(0.3f, 0f), V(0.08f, -0.2f)));
                return d;
            }
            case UIIcon.FreshCuts:
                return Sub(Ellipse(p, V(0f, 0f), V(0.82f, 0.6f)), Circle(p, V(0.32f, 0.12f), 0.15f));
            case UIIcon.Mince:
            {
                float d = Circle(p, V(-0.36f, -0.3f), 0.3f);
                d = U(d, Circle(p, V(0.34f, -0.32f), 0.3f));
                d = U(d, Circle(p, V(0f, 0.28f), 0.3f));
                d = U(d, Circle(p, V(-0.5f, 0.36f), 0.2f));
                d = U(d, Circle(p, V(0.52f, 0.3f), 0.2f));
                return d;
            }
            case UIIcon.Fillet:
                return Ellipse(Rot(p, -30f), Vector2.zero, V(0.88f, 0.38f));
            case UIIcon.Sausage:
                return U(Seg(p, V(-0.5f, -0.24f), V(0.5f, 0.24f), 0.3f),
                    U(Circle(p, V(-0.86f, -0.42f), 0.1f), Circle(p, V(0.86f, 0.42f), 0.1f)));
            default:
                return Circle(p, Vector2.zero, 0.5f);
        }
    }

    // ------------------------------------------------------------------------------------------------ rect helpers

    public static RectTransform Rect(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5; // UI
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    /// <summary>Anchor + pivot + position + size in one call (all in reference pixels).</summary>
    public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    /// <summary>Stretch to the parent with an inset on all sides.</summary>
    public static RectTransform Stretch(RectTransform rt, float inset = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
        return rt;
    }

    /// <summary>Stretch with individual insets (left, top, right, bottom).</summary>
    public static RectTransform Stretch(RectTransform rt, float left, float top, float right, float bottom)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
        return rt;
    }

    /// <summary>Top-left anchored rect at (x, y) measured from the parent's top-left, y downward (spec convention).</summary>
    public static RectTransform TopLeft(RectTransform rt, float x, float y, float w, float h)
        => Place(rt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(w, h));

    public static LayoutElement Layout(Component c, float prefW = -1f, float prefH = -1f, float flexW = -1f, float minW = -1f, float minH = -1f)
    {
        var le = c.GetComponent<LayoutElement>();
        if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = prefW;
        le.preferredHeight = prefH;
        le.flexibleWidth = flexW;
        le.minWidth = minW;
        le.minHeight = minH;
        return le;
    }

    public static HorizontalLayoutGroup HStack(RectTransform rt, float spacing = Gap, RectOffset padding = null,
        TextAnchor align = TextAnchor.MiddleLeft, bool expandWidth = false)
    {
        var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = spacing;
        h.padding = padding ?? new RectOffset(0, 0, 0, 0);
        h.childAlignment = align;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = expandWidth;
        h.childForceExpandHeight = false;
        return h;
    }

    public static VerticalLayoutGroup VStack(RectTransform rt, float spacing = Gap, RectOffset padding = null,
        TextAnchor align = TextAnchor.UpperLeft)
    {
        var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
        v.spacing = spacing;
        v.padding = padding ?? new RectOffset(0, 0, 0, 0);
        v.childAlignment = align;
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        return v;
    }

    /// <summary>Sizes the rect to its layout content (use with HStack/VStack).</summary>
    public static ContentSizeFitter FitContent(RectTransform rt, bool horizontal, bool vertical)
    {
        var f = rt.GetComponent<ContentSizeFitter>();
        if (f == null) f = rt.gameObject.AddComponent<ContentSizeFitter>();
        f.horizontalFit = horizontal ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
        f.verticalFit = vertical ? ContentSizeFitter.FitMode.PreferredSize : ContentSizeFitter.FitMode.Unconstrained;
        return f;
    }

    // ------------------------------------------------------------------------------------------------ factories

    /// <summary>Plain rounded image. <paramref name="radius"/> follows the act tone.</summary>
    public static Image Box(Transform parent, string name, Color color, int radius = RadiusMedium, bool raycast = false, bool themed = true)
    {
        var rt = Rect(parent, name);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = PanelSprite(radius);
        img.type = Image.Type.Sliced;
        img.color = color;
        img.raycastTarget = raycast;
        if (themed) UIThemedImage.Attach(img, radius, 0);
        return img;
    }

    /// <summary>Panel background. Dark/Paper panels block raycasts (clicks never fall through into the world).</summary>
    public static Image Panel(Transform parent, string name, UIPanelStyle style = UIPanelStyle.Dark, Vector2? size = null)
    {
        Color c;
        int radius;
        switch (style)
        {
            case UIPanelStyle.Raised: c = BgRaised; radius = RadiusMedium; break;
            case UIPanelStyle.Row: c = BgRow; radius = RadiusSmall; break;
            case UIPanelStyle.Paper: c = Paper; radius = RadiusSmall; break;
            case UIPanelStyle.Brand: c = Brand; radius = RadiusMedium; break;
            default: c = BgPanel; radius = RadiusLarge; break;
        }
        var img = Box(parent, name, c, radius, style == UIPanelStyle.Dark || style == UIPanelStyle.Paper);
        if (style == UIPanelStyle.Brand) UIThemedImage.Attach(img, radius, 0, UIColor.Brand);
        if (size.HasValue) img.rectTransform.sizeDelta = size.Value;

        if (style == UIPanelStyle.Dark)
        {
            // 1 px outline so panels read as one shape on any background (Gestalt: closure)
            var ol = Rect(img.transform, "Outline");
            Stretch(ol);
            var oli = ol.gameObject.AddComponent<Image>();
            oli.sprite = RoundedSprite(Radius(radius), 1);
            oli.type = Image.Type.Sliced;
            oli.color = WithAlpha(Line, 0.7f);
            oli.raycastTarget = false;
            ol.gameObject.AddComponent<LayoutElement>().ignoreLayout = true; // panels may get a VStack later
            UIThemedImage.Attach(oli, radius, 1);
        }
        return img;
    }

    /// <summary>TMP label with the kit's defaults (no raycast, no autosize below 16, Truncate instead of ellipsis).</summary>
    public static TextMeshProUGUI Label(Transform parent, string text, float size = SizeBody, Color? color = null,
        bool bold = false, TextAlignmentOptions align = TextAlignmentOptions.Left, string name = "Label", bool wrap = false)
    {
        var rt = Rect(parent, name);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (Font != null) t.font = Font;
        t.text = text ?? "";
        t.fontSize = Mathf.Max(SizeMin, size);
        t.enableAutoSizing = false;
        t.fontSizeMin = SizeMin;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.color = color ?? Text;
        t.alignment = align;
        t.richText = true;
        t.raycastTarget = false;
        t.lineSpacing = LineSpacing;
        t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Truncate; // never Ellipsis: the font has no ellipsis glyph
        t.margin = Vector4.zero;
        return t;
    }

    /// <summary>Single-colour icon image.</summary>
    public static Image Icon(Transform parent, UIIcon icon, float size = IconInline, Color? color = null, string name = "Icon")
    {
        var rt = Rect(parent, name);
        rt.sizeDelta = new Vector2(size, size);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = icon == UIIcon.None ? null : IconSprite(icon);
        img.enabled = icon != UIIcon.None;
        img.preserveAspect = true;
        img.color = color ?? Text;
        img.raycastTarget = false;
        Layout(img, size, size, -1f, size, size);
        return img;
    }

    /// <summary>Hotkey badge (20 high, grows for "Shift+B"). Shows players the shortcut where they look (recognition over recall).</summary>
    public static RectTransform HotkeyBadge(Transform parent, string key, bool onPaper = false)
    {
        var img = Box(parent, "Hotkey", onPaper ? WithAlpha(Ink, 0.12f) : BgRaised, RadiusSmall);
        var l = Label(img.transform, key, SizeBadge, onPaper ? InkDim : TextDim, true, TextAlignmentOptions.Center, "Key");
        Stretch(l.rectTransform, 4f, 0f, 4f, 0f);
        float w = Mathf.Max(HotkeySize, l.GetPreferredValues(key ?? "").x + 10f);
        img.rectTransform.sizeDelta = new Vector2(w, HotkeySize);
        Layout(img, w, HotkeySize, -1f, w, HotkeySize);
        return img.rectTransform;
    }

    /// <summary>Thin divider line (Gestalt grouping inside panels).</summary>
    public static Image Divider(Transform parent, bool onPaper = false)
    {
        var rt = Rect(parent, "Divider");
        var img = rt.gameObject.AddComponent<Image>();
        img.color = onPaper ? WithAlpha(Ink, 0.15f) : WithAlpha(Line, 0.6f);
        img.raycastTarget = false;
        rt.sizeDelta = new Vector2(0f, 1f);
        Layout(img, -1f, 1f, 1f, -1f, 1f);
        return img;
    }

    /// <summary>Section heading (h2) with optional right-aligned meta text.</summary>
    public static TextMeshProUGUI SectionHeading(Transform parent, string text, bool onPaper = false)
    {
        var l = Label(parent, text, SizeH2, onPaper ? Ink : Text, true, TextAlignmentOptions.Left, "Heading");
        Layout(l, -1f, 28f, 1f, -1f, 28f);
        return l;
    }

    /// <summary>Panel header: icon, title (h1), subtitle, chip slot, action slot and a close "x" (same everywhere).</summary>
    public static UIHeader Header(Transform panel, string title, string subtitle = null, UIIcon icon = UIIcon.None,
        Action onClose = null, bool onPaper = false)
    {
        var h = new UIHeader();
        h.Root = Rect(panel, "Header");
        Place(h.Root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, HeaderHeight));
        h.Root.anchorMin = new Vector2(0f, 1f);
        h.Root.anchorMax = new Vector2(1f, 1f);

        var band = Rect(h.Root, "BrandLine");
        var bandImg = band.gameObject.AddComponent<Image>();
        bandImg.color = Brand;
        bandImg.raycastTarget = false;
        UIThemedImage.Attach(bandImg, -1, 0, UIColor.Brand);
        band.anchorMin = new Vector2(0f, 1f);
        band.anchorMax = new Vector2(1f, 1f);
        band.pivot = new Vector2(0.5f, 1f);
        band.offsetMin = new Vector2(Radius(RadiusLarge), -4f);
        band.offsetMax = new Vector2(-Radius(RadiusLarge), 0f);
        h.BrandLine = bandImg;

        float x = Padding;
        h.Icon = Icon(h.Root, icon, IconBadge, onPaper ? Ink : Text);
        Place(h.Icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, -2f), new Vector2(IconBadge, IconBadge));
        if (icon != UIIcon.None) x += IconBadge + Gap;

        float closeW = onClose != null ? IconButtonSize + Gap : 0f;
        h.Title = Label(h.Root, title, SizeH1, onPaper ? Ink : Text, true, TextAlignmentOptions.BottomLeft, "Title");
        h.Subtitle = Label(h.Root, subtitle ?? "", SizeSmall, onPaper ? InkDim : TextDim, false, TextAlignmentOptions.TopLeft, "Subtitle");
        bool hasSub = !string.IsNullOrEmpty(subtitle);
        var tr = h.Title.rectTransform;
        tr.anchorMin = new Vector2(0f, hasSub ? 0.42f : 0f);
        tr.anchorMax = new Vector2(1f, 1f);
        tr.offsetMin = new Vector2(x, 0f);
        tr.offsetMax = new Vector2(-(closeW + 180f), -6f);
        if (!hasSub) h.Title.alignment = TextAlignmentOptions.MidlineLeft;
        var sr = h.Subtitle.rectTransform;
        sr.anchorMin = new Vector2(0f, 0f);
        sr.anchorMax = new Vector2(1f, 0.42f);
        sr.offsetMin = new Vector2(x, 2f);
        sr.offsetMax = new Vector2(-(closeW + 180f), 0f);
        h.Subtitle.gameObject.SetActive(hasSub);

        // right side: [chip slot][actions][close]
        var right = Rect(h.Root, "Right");
        Place(right, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-(Gap + closeW), -2f), new Vector2(0f, IconButtonSize));
        HStack(right, Gap, null, TextAnchor.MiddleRight);
        FitContent(right, true, false);
        h.ChipSlot = Rect(right, "ChipSlot");
        HStack(h.ChipSlot, GapSmall, null, TextAnchor.MiddleRight);
        FitContent(h.ChipSlot, true, false);
        h.Actions = Rect(right, "Actions");
        HStack(h.Actions, GapSmall, null, TextAnchor.MiddleRight);
        FitContent(h.Actions, true, false);

        if (onClose != null)
        {
            h.Close = IconButton(h.Root, UIIcon.Close, onClose, "Close", "Esc");
            Place(h.Close.Rect, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-Gap, -2f), new Vector2(IconButtonSize, IconButtonSize));
            h.Close.Style = UIButtonStyle.Ghost;
        }
        return h;
    }

    /// <summary>
    /// Button: [icon][text][hotkey badge]. Primary = brand fill (one per panel), Secondary = default, Ghost = flat,
    /// Danger = red word. Disabled buttons keep a tooltip that says why (<see cref="UIButton.SetInteractable"/>).
    /// </summary>
    public static UIButton Button(Transform parent, string text, Action onClick = null, UIIcon icon = UIIcon.None,
        string hotkey = null, UIButtonStyle style = UIButtonStyle.Secondary, Vector2? size = null, string tooltip = null)
    {
        bool primary = style == UIButtonStyle.Primary;
        float h = primary ? PrimaryHeight : SecondaryHeight;
        float minW = primary ? PrimaryMinWidth : SecondaryMinWidth;

        var bg = Box(parent, "Button " + (text ?? icon.ToString()), Btn, RadiusMedium, true);
        var b = bg.gameObject.AddComponent<UIButton>();
        b.Background = bg;
        var rt = bg.rectTransform;

        var content = Rect(rt, "Content");
        Stretch(content);
        HStack(content, Gap, new RectOffset(12, 12, 0, 0), TextAnchor.MiddleCenter);

        if (icon != UIIcon.None) b.IconImage = Icon(content, icon, IconInline);
        b.Label = Label(content, text ?? "", SizeBody, Text, primary, TextAlignmentOptions.Center);
        b.Label.gameObject.SetActive(!string.IsNullOrEmpty(text));
        if (!string.IsNullOrEmpty(hotkey)) b.HotkeyBadge = HotkeyBadge(content, hotkey);

        float pref = 24f;
        if (icon != UIIcon.None) pref += IconInline + Gap;
        if (!string.IsNullOrEmpty(text)) pref += b.Label.GetPreferredValues(text).x;
        if (b.HotkeyBadge != null) pref += b.HotkeyBadge.sizeDelta.x + Gap;
        rt.sizeDelta = size ?? new Vector2(Mathf.Max(minW, Mathf.Ceil(pref)), h);
        Layout(bg, rt.sizeDelta.x, rt.sizeDelta.y, -1f, MinHitTarget, MinHitTarget);

        b.Hotkey = hotkey;
        b.Style = style;
        if (onClick != null) b.OnClick += onClick;
        b.Tip = bg.gameObject.AddComponent<UITooltip>();
        b.Tip.Title = string.IsNullOrEmpty(tooltip) ? null : text;
        b.Tip.Body = tooltip;
        b.Tip.Hotkey = hotkey;
        b.Tip.enabled = !string.IsNullOrEmpty(tooltip) || !string.IsNullOrEmpty(hotkey);
        b.Refresh();
        return b;
    }

    /// <summary>40x40 icon button (close, pin, demolish, help, speed). Tooltip is required: icons alone are not enough.</summary>
    public static UIButton IconButton(Transform parent, UIIcon icon, Action onClick, string tooltip, string hotkey = null)
    {
        var b = Button(parent, null, onClick, icon, null, UIButtonStyle.Icon, new Vector2(IconButtonSize, IconButtonSize));
        b.Hotkey = hotkey;
        b.Tip.Title = tooltip;
        b.Tip.Body = null;
        b.Tip.Hotkey = hotkey;
        b.Tip.enabled = true;
        return b;
    }

    /// <summary>Build-bar tile (96x84): hotkey badge top-left, icon 40, name, sub line (cost).</summary>
    public static UIButton Tile(Transform parent, string name, UIIcon icon, string hotkey, string sub, Action onClick = null,
        Vector2? size = null)
    {
        var sz = size ?? new Vector2(96f, 84f);
        var bg = Box(parent, "Tile " + name, BgRaised, RadiusMedium, true);
        bg.rectTransform.sizeDelta = sz;
        Layout(bg, sz.x, sz.y, -1f, sz.x, sz.y);
        var b = bg.gameObject.AddComponent<UIButton>();
        b.Background = bg;
        b.IconImage = Icon(bg.transform, icon, 40f);
        Place(b.IconImage.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(40f, 40f));
        b.Label = Label(bg.transform, name, SizeSmall, Text, true, TextAlignmentOptions.Center, "Name");
        Place(b.Label.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(sz.x - 6f, 20f));
        b.SubLabel = Label(bg.transform, sub ?? "", SizeSmall, TextDim, false, TextAlignmentOptions.Center, "Sub");
        Place(b.SubLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(sz.x - 6f, 20f));
        if (!string.IsNullOrEmpty(hotkey))
        {
            b.HotkeyBadge = HotkeyBadge(bg.transform, hotkey);
            Place(b.HotkeyBadge, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -4f), b.HotkeyBadge.sizeDelta);
        }
        b.Hotkey = hotkey;
        b.Style = UIButtonStyle.Tile;
        if (onClick != null) b.OnClick += onClick;
        b.Tip = bg.gameObject.AddComponent<UITooltip>();
        b.Tip.Title = name;
        b.Tip.Hotkey = hotkey;
        b.Refresh();
        return b;
    }

    /// <summary>Toggle row: label left, 44x24 switch, state word right ("On"/"Off").</summary>
    public static UIToggle Toggle(Transform parent, string label, bool isOn, Action<bool> onChanged = null,
        string hotkey = null, string tooltip = null, float width = 400f)
    {
        var rt = Rect(parent, "Toggle " + label);
        rt.sizeDelta = new Vector2(width, 36f);
        var hit = rt.gameObject.AddComponent<Image>();
        hit.color = Color.clear; // full row is the hit target (Fitts)
        hit.raycastTarget = true;
        Layout(hit, width, 36f, 1f, -1f, 36f);
        var t = rt.gameObject.AddComponent<UIToggle>();

        float left = 0f;
        if (!string.IsNullOrEmpty(hotkey))
        {
            var badge = HotkeyBadge(rt, hotkey);
            Place(badge, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, badge.sizeDelta);
            left = badge.sizeDelta.x + Gap;
        }
        t.Label = Label(rt, label, SizeBody, Text, false, TextAlignmentOptions.MidlineLeft);
        var lr = t.Label.rectTransform;
        lr.anchorMin = Vector2.zero;
        lr.anchorMax = Vector2.one;
        lr.offsetMin = new Vector2(left, 0f);
        lr.offsetMax = new Vector2(-(44f + Gap + 40f), 0f);

        t.Track = Box(rt, "Switch", Btn, 12, false, false);
        Place(t.Track.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-(40f + Gap), 0f), new Vector2(44f, 24f));
        var knobRt = Rect(t.Track.transform, "Knob");
        t.Knob = knobRt.gameObject.AddComponent<Image>();
        t.Knob.sprite = CircleSprite();
        t.Knob.raycastTarget = false;
        Place(knobRt, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(12f, 0f), new Vector2(18f, 18f));

        t.StateWord = Label(rt, "", SizeSmall, TextDim, true, TextAlignmentOptions.MidlineRight, "State");
        Place(t.StateWord.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(40f, 24f));

        t.Tip = rt.gameObject.AddComponent<UITooltip>();
        t.Tip.Title = label;
        t.Tip.Body = tooltip;
        t.Tip.Hotkey = hotkey;
        t.Hotkey = hotkey;
        if (onChanged != null) t.OnChanged += onChanged;
        t.SetIsOn(isOn, false);
        return t;
    }

    /// <summary>Segmented selector (h 44, equal segments, each icon + word; active = brand). Used for feed and plant production.</summary>
    public static UISegmented Segmented(Transform parent, string[] labels, UIIcon[] icons = null, int selected = 0,
        Action<int> onChanged = null, float width = 436f, string[] tooltips = null)
    {
        var bg = Box(parent, "Segmented", BgRaised, RadiusMedium, true);
        bg.rectTransform.sizeDelta = new Vector2(width, SegmentedHeight);
        Layout(bg, width, SegmentedHeight, 1f, -1f, SegmentedHeight);
        var s = bg.gameObject.AddComponent<UISegmented>();
        s.Background = bg;
        HStack(bg.rectTransform, 2f, new RectOffset(3, 3, 3, 3), TextAnchor.MiddleCenter, true);

        int n = labels != null ? labels.Length : 0;
        for (int i = 0; i < n; i++)
        {
            int index = i;
            var segImg = Box(bg.transform, "Segment " + labels[i], Color.clear, RadiusSmall + 2, true);
            Layout(segImg, -1f, SegmentedHeight - 6f, 1f, MinHitTarget, MinHitTarget);
            var content = Rect(segImg.transform, "Content");
            Stretch(content);
            HStack(content, 6f, new RectOffset(6, 6, 0, 0), TextAnchor.MiddleCenter);
            Image ic = null;
            if (icons != null && i < icons.Length && icons[i] != UIIcon.None) ic = Icon(content, icons[i], 20f);
            var lab = Label(content, labels[i], SizeSmall, Text, true, TextAlignmentOptions.Center);
            var seg = new UISegmented.Segment { Background = segImg, IconImage = ic, Label = lab };
            seg.Tip = segImg.gameObject.AddComponent<UITooltip>();
            seg.Tip.Title = labels[i];
            seg.Tip.Body = tooltips != null && i < tooltips.Length ? tooltips[i] : null;
            var relay = segImg.gameObject.AddComponent<UIPointerRelay>();
            relay.Click = () => s.Click(index);
            relay.Enter = () => s.SetHover(index, true);
            relay.Exit = () => s.SetHover(index, false);
            s.Segments.Add(seg);
        }
        if (onChanged != null) s.OnChanged += onChanged;
        s.SetSelected(selected, false);
        return s;
    }

    /// <summary>Progress bar (h 8 inline / 12 inspector). Fill via anchors - no fillAmount sprite tricks.</summary>
    public static UIProgressBar ProgressBar(Transform parent, float height = 8f, Color? fill = null, float width = 240f)
    {
        var track = Box(parent, "ProgressBar", Track, 0, false, false);
        track.sprite = RoundedSprite(Mathf.Max(1, Mathf.RoundToInt(height * 0.5f)));
        track.rectTransform.sizeDelta = new Vector2(width, height);
        Layout(track, width, height, -1f, -1f, height);
        var bar = track.gameObject.AddComponent<UIProgressBar>();
        bar.Track = track;
        var fr = Rect(track.transform, "Fill");
        bar.Fill = fr.gameObject.AddComponent<Image>();
        bar.Fill.sprite = track.sprite;
        bar.Fill.type = Image.Type.Sliced;
        bar.Fill.raycastTarget = false;
        bar.Fill.color = fill ?? Info;
        fr.anchorMin = Vector2.zero;
        fr.anchorMax = new Vector2(0f, 1f);
        fr.offsetMin = fr.offsetMax = Vector2.zero;
        bar.SetValue(0f);
        return bar;
    }

    /// <summary>Status chip: icon + word in the status colour (never colour alone).</summary>
    public static UIChip Chip(Transform parent, UIStatus status, bool onPaper = false)
    {
        var c = Chip(parent, StatusIcon(status), StatusWord(status), StatusColor(status), onPaper);
        c.Status = status;
        return c;
    }

    public static UIChip Chip(Transform parent, UIIcon icon, string word, Color color, bool onPaper = false)
    {
        var bg = Box(parent, "Chip", BgRaised, 14, false, false);
        var chip = bg.gameObject.AddComponent<UIChip>();
        chip.Background = bg;
        chip.OnPaper = onPaper;
        HStack(bg.rectTransform, 6f, new RectOffset(10, 10, 0, 0), TextAnchor.MiddleCenter);
        FitContent(bg.rectTransform, true, false);
        bg.rectTransform.sizeDelta = new Vector2(80f, ChipHeight);
        Layout(bg, -1f, ChipHeight, -1f, -1f, ChipHeight);
        chip.IconImage = Icon(bg.transform, icon, 20f);
        chip.Label = Label(bg.transform, word, SizeSmall, Text, true, TextAlignmentOptions.MidlineLeft);
        chip.Set(icon, word, color);
        return chip;
    }

    /// <summary>[-] value [+] stepper with 32x32 buttons.</summary>
    public static UIStepper Stepper(Transform parent, float value, float min, float max, float step,
        Action<float> onChanged = null, Func<float, string> format = null)
    {
        var rt = Rect(parent, "Stepper");
        rt.sizeDelta = new Vector2(150f, 32f);
        Layout(rt, 150f, 32f);
        HStack(rt, GapSmall, null, TextAnchor.MiddleCenter);
        var s = rt.gameObject.AddComponent<UIStepper>();
        s.Min = min; s.Max = max; s.Step = step;
        s.Format = format;
        s.MinusButton = Button(rt, null, () => s.SetValue(s.Value - s.Step, true), UIIcon.Minus, null, UIButtonStyle.Icon, new Vector2(32f, 32f));
        s.ValueLabel = Label(rt, "", SizeBody, Text, true, TextAlignmentOptions.Center, "Value");
        Layout(s.ValueLabel, 78f, 32f);
        s.PlusButton = Button(rt, null, () => s.SetValue(s.Value + s.Step, true), UIIcon.Plus, null, UIButtonStyle.Icon, new Vector2(32f, 32f));
        if (onChanged != null) s.OnChanged += onChanged;
        s.SetValue(value, false);
        return s;
    }

    /// <summary>Vertical scroll area (RectMask2D). Children go into <paramref name="content"/> (VStack, fits height).</summary>
    public static ScrollRect ScrollArea(Transform parent, out RectTransform content, float spacing = Gap)
    {
        var rt = Rect(parent, "Scroll");
        var hit = rt.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        hit.raycastTarget = true; // wheel events
        var sr = rt.gameObject.AddComponent<ScrollRect>();
        var vp = Rect(rt, "Viewport");
        Stretch(vp);
        vp.gameObject.AddComponent<RectMask2D>();
        content = Rect(vp, "Content");
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        VStack(content, spacing);
        FitContent(content, false, true);
        sr.viewport = vp;
        sr.content = content;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 30f;
        sr.inertia = false;
        return sr;
    }

    /// <summary>Adds (or updates) a hover tooltip on any UI object. Ensures it can receive pointer events.</summary>
    public static UITooltip Tooltip(GameObject go, string title, string body = null, string hotkey = null)
    {
        var tip = go.GetComponent<UITooltip>();
        if (tip == null) tip = go.AddComponent<UITooltip>();
        tip.Title = title;
        tip.Body = body;
        tip.Hotkey = hotkey;
        tip.enabled = true;
        var g = go.GetComponent<Graphic>();
        if (g == null)
        {
            var img = go.AddComponent<Image>();
            img.color = Color.clear;
            g = img;
        }
        g.raycastTarget = true;
        return tip;
    }

    /// <summary>Dynamic tooltip body (evaluated when shown and at 4 Hz while visible, never per frame).</summary>
    public static UITooltip Tooltip(GameObject go, string title, Func<string> body, string hotkey = null)
    {
        var tip = Tooltip(go, title, (string)null, hotkey);
        tip.BodyProvider = body;
        return tip;
    }

    /// <summary>Raised whenever an inline error is shown (alert feed hooks this to log the line).</summary>
    public static event Action<string> InlineErrorRaised;

    /// <summary>Inline error under <paramref name="anchor"/> for 3 s: bad icon + reason + fix ("Need $40 more").</summary>
    public static void InlineError(RectTransform anchor, string message, float seconds = 3f)
    {
        InlineErrorRaised?.Invoke(message);
        var root = UIRoot.Ensure();
        if (root != null && root.Tooltips != null) root.Tooltips.ShowInlineError(anchor, message, seconds);
    }
}

// =====================================================================================================================
//  Components
// =====================================================================================================================

/// <summary>Header handles returned by <see cref="UITheme.Header"/>.</summary>
public class UIHeader
{
    public RectTransform Root;
    public Image BrandLine;
    public Image Icon;
    public TextMeshProUGUI Title;
    public TextMeshProUGUI Subtitle;
    /// <summary>Put the state chip here (right side, before the actions).</summary>
    public RectTransform ChipSlot;
    /// <summary>Extra icon buttons (demolish, pin, help) go here; laid out right-to-left before the close button.</summary>
    public RectTransform Actions;
    public UIButton Close;

    public void SetTitle(string title, string subtitle = null)
    {
        if (Title.text != title) Title.text = title;
        bool has = !string.IsNullOrEmpty(subtitle);
        if (Subtitle.gameObject.activeSelf != has) Subtitle.gameObject.SetActive(has);
        if (has && Subtitle.text != subtitle) Subtitle.text = subtitle;
    }

    public void SetIcon(UIIcon icon)
    {
        Icon.enabled = icon != UIIcon.None;
        if (icon != UIIcon.None) Icon.sprite = UITheme.IconSprite(icon);
    }
}

/// <summary>Keeps a kit image in step with the act tone (corner radius, brand colour).</summary>
[DisallowMultipleComponent]
public class UIThemedImage : MonoBehaviour
{
    public int BaseRadius = -1;   // -1 = do not touch the sprite
    public int OutlineWidth;
    public bool FollowColor;
    public UIColor ColorToken;
    private Image image;

    public static UIThemedImage Attach(Image img, int baseRadius, int outline, UIColor? token = null)
    {
        var t = img.GetComponent<UIThemedImage>();
        if (t == null) t = img.gameObject.AddComponent<UIThemedImage>();
        t.image = img;
        t.BaseRadius = baseRadius;
        t.OutlineWidth = outline;
        if (token.HasValue) { t.FollowColor = true; t.ColorToken = token.Value; }
        return t;
    }

    private void OnEnable() { UITheme.ToneChanged += Apply; Apply(); }
    private void OnDisable() { UITheme.ToneChanged -= Apply; }

    public void Apply()
    {
        if (image == null) image = GetComponent<Image>();
        if (image == null) return;
        if (BaseRadius >= 0 && image.type == Image.Type.Sliced)
            image.sprite = UITheme.RoundedSprite(UITheme.Radius(BaseRadius), OutlineWidth);
        if (FollowColor)
        {
            float a = image.color.a;
            image.color = UITheme.WithAlpha(UITheme.Get(ColorToken), a);
        }
    }
}

/// <summary>Small pointer relay so child graphics can forward hover/click without a component per purpose.</summary>
public class UIPointerRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public Action Enter, Exit, Click;
    public void OnPointerEnter(PointerEventData e) => Enter?.Invoke();
    public void OnPointerExit(PointerEventData e) => Exit?.Invoke();
    public void OnPointerClick(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) Click?.Invoke(); }
}

/// <summary>
/// Kit button. Hover = lighter + tooltip after 350 ms, press = darker + 0.95 scale for 80 ms, disabled = dim + tooltip
/// saying why, failure = shake + inline error. <see cref="Press"/> lets hotkeys drive the same feedback as a click.
/// </summary>
public class UIButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    public Image Background;
    public Image IconImage;
    public TextMeshProUGUI Label;
    public TextMeshProUGUI SubLabel;
    public RectTransform HotkeyBadge;
    public UITooltip Tip;
    public string Hotkey;
    public event Action OnClick;

    private UIButtonStyle style;
    private bool interactable = true;
    private bool selected;
    private bool hover, down;
    private float pressUntil = -1f, shakeUntil = -1f;
    private Vector2 shakeBase;
    private string disabledReason;
    private Color? customFill;

    public RectTransform Rect => (RectTransform)transform;
    public bool Interactable => interactable;
    public bool Selected => selected;
    public string DisabledReason => disabledReason;

    public UIButtonStyle Style { get => style; set { style = value; Refresh(); } }

    private void OnEnable() { UITheme.ToneChanged += Refresh; Refresh(); }
    private void OnDisable()
    {
        UITheme.ToneChanged -= Refresh;
        hover = down = false;
        transform.localScale = Vector3.one;
        if (shakeUntil > 0f) { Rect.anchoredPosition = shakeBase; shakeUntil = -1f; }
    }

    /// <summary>Enables/disables the button. A disabled button keeps its tooltip and shows <paramref name="reasonWhenDisabled"/>.</summary>
    public void SetInteractable(bool value, string reasonWhenDisabled = null)
    {
        if (interactable == value && disabledReason == reasonWhenDisabled) return;
        interactable = value;
        disabledReason = value ? null : reasonWhenDisabled;
        if (Tip != null)
        {
            Tip.Warning = disabledReason;
            if (!string.IsNullOrEmpty(disabledReason)) Tip.enabled = true;
        }
        Refresh();
    }

    /// <summary>Active state (selected tool, active speed, active tab): brand fill.</summary>
    public void SetSelected(bool value) { if (selected == value) return; selected = value; Refresh(); }

    /// <summary>Overrides the idle fill (e.g. Pause button in warn while paused). Null restores the style colour.</summary>
    public void SetFill(Color? fill) { customFill = fill; Refresh(); }

    public void SetText(string text)
    {
        if (Label == null) return;
        text ??= "";
        if (Label.text != text) Label.text = text;
        bool has = text.Length > 0;
        if (Label.gameObject.activeSelf != has) Label.gameObject.SetActive(has);
    }

    public void SetSubText(string text)
    {
        if (SubLabel != null && SubLabel.text != text) SubLabel.text = text ?? "";
    }

    public void SetIcon(UIIcon icon)
    {
        if (IconImage == null) return;
        IconImage.enabled = icon != UIIcon.None;
        if (icon != UIIcon.None) IconImage.sprite = UITheme.IconSprite(icon);
    }

    /// <summary>Hotkey path: same feedback as a click. Disabled = shake + inline error with the reason. Returns true if it fired.</summary>
    public bool Press()
    {
        if (!isActiveAndEnabled) return false;
        if (!interactable)
        {
            Fail(string.IsNullOrEmpty(disabledReason) ? "Not available right now." : disabledReason);
            return false;
        }
        pressUntil = UnityEngine.Time.unscaledTime + 0.08f;
        transform.localScale = new Vector3(0.95f, 0.95f, 1f);
        Refresh();
        OnClick?.Invoke();
        return true;
    }

    /// <summary>Failed action feedback: 0.2 s shake + inline error under the button.</summary>
    public void Fail(string message)
    {
        if (shakeUntil < 0f) shakeBase = Rect.anchoredPosition;
        shakeUntil = UnityEngine.Time.unscaledTime + 0.2f;
        if (!string.IsNullOrEmpty(message)) UITheme.InlineError(Rect, message);
    }

    public void OnPointerEnter(PointerEventData e) { hover = true; Refresh(); }
    public void OnPointerExit(PointerEventData e) { hover = false; down = false; Refresh(); }
    public void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || !interactable) return;
        down = true;
        transform.localScale = new Vector3(0.95f, 0.95f, 1f);
        Refresh();
    }
    public void OnPointerUp(PointerEventData e)
    {
        down = false;
        if (pressUntil < 0f) transform.localScale = Vector3.one;
        Refresh();
    }
    public void OnPointerClick(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        if (!interactable)
        {
            Fail(disabledReason);
            return;
        }
        UITooltips.HideFor(Tip);
        OnClick?.Invoke();
    }

    private void Update()
    {
        float now = UnityEngine.Time.unscaledTime;
        if (pressUntil > 0f && now >= pressUntil)
        {
            pressUntil = -1f;
            if (!down) transform.localScale = Vector3.one;
            Refresh();
        }
        if (shakeUntil > 0f)
        {
            if (now >= shakeUntil)
            {
                Rect.anchoredPosition = shakeBase;
                shakeUntil = -1f;
            }
            else
            {
                float t = (shakeUntil - now) / 0.2f;
                Rect.anchoredPosition = shakeBase + new Vector2(Mathf.Sin(now * 90f) * 6f * t, 0f);
            }
        }
    }

    public void Refresh()
    {
        if (Background == null) return;
        bool pressed = down || pressUntil > 0f;
        Color fill, ink;
        switch (style)
        {
            case UIButtonStyle.Primary:
                fill = pressed ? Color.Lerp(UITheme.BrandDeep, UITheme.BrandInk, 0.15f) : hover ? UITheme.BrandDeep : UITheme.Brand;
                ink = UITheme.BrandInk;
                break;
            case UIButtonStyle.Ghost:
                fill = pressed ? UITheme.BtnPress : hover ? UITheme.BgRowHover : Color.clear;
                ink = hover ? UITheme.Text : UITheme.TextDim;
                break;
            case UIButtonStyle.Danger:
                fill = pressed ? UITheme.BtnPress : hover ? UITheme.BtnHover : UITheme.Btn;
                ink = UITheme.Bad;
                break;
            case UIButtonStyle.Tile:
                fill = pressed ? UITheme.BtnPress : hover || selected ? UITheme.BgRowHover : UITheme.BgRaised;
                ink = UITheme.Text;
                break;
            default:
                fill = pressed ? UITheme.BtnPress : hover ? UITheme.BtnHover : UITheme.Btn;
                ink = UITheme.Text;
                break;
        }
        if (customFill.HasValue && !hover && !pressed) { fill = customFill.Value; ink = UITheme.BrandInk; }
        if (selected && style != UIButtonStyle.Tile && style != UIButtonStyle.Primary)
        {
            fill = hover ? UITheme.BrandDeep : UITheme.Brand;
            ink = UITheme.BrandInk;
        }
        fill.a = Mathf.Min(1f, fill.a);
        if (!interactable)
        {
            fill = style == UIButtonStyle.Ghost ? Color.clear : UITheme.BgRaised;
            ink = UITheme.TextOff;
        }
        Background.color = fill;
        if (Label != null) Label.color = ink;
        if (SubLabel != null) SubLabel.color = interactable ? UITheme.TextDim : UITheme.TextOff;
        if (IconImage != null) IconImage.color = ink;

        // Tile selection outline (brand 3 px)
        if (style == UIButtonStyle.Tile) SetOutline(selected ? UITheme.Brand : (Color?)null, 3);
    }

    private Image outline;
    private void SetOutline(Color? color, int width)
    {
        if (color == null) { if (outline != null) outline.enabled = false; return; }
        if (outline == null)
        {
            var rt = UITheme.Rect(transform, "SelectedOutline");
            UITheme.Stretch(rt);
            outline = rt.gameObject.AddComponent<Image>();
            outline.type = Image.Type.Sliced;
            outline.raycastTarget = false;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
        }
        outline.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium), width);
        outline.color = color.Value;
        outline.enabled = true;
    }
}

/// <summary>Toggle row. Click anywhere on the row; <see cref="SetIsOn"/> with notify=false for model-driven updates.</summary>
public class UIToggle : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    public TextMeshProUGUI Label;
    public TextMeshProUGUI StateWord;
    public Image Track;
    public Image Knob;
    public UITooltip Tip;
    public string Hotkey;
    public string OnWord = "On", OffWord = "Off";
    public event Action<bool> OnChanged;

    private bool isOn, interactable = true, hover;
    private string disabledReason;

    public bool IsOn => isOn;
    public bool Interactable => interactable;

    private void OnEnable() { UITheme.ToneChanged += Refresh; Refresh(); }
    private void OnDisable() { UITheme.ToneChanged -= Refresh; hover = false; }

    public void SetIsOn(bool value, bool notify = true)
    {
        bool changed = isOn != value;
        isOn = value;
        Refresh();
        if (changed && notify) OnChanged?.Invoke(isOn);
    }

    public void SetInteractable(bool value, string reasonWhenDisabled = null)
    {
        interactable = value;
        disabledReason = value ? null : reasonWhenDisabled;
        if (Tip != null) { Tip.Warning = disabledReason; Tip.enabled = true; }
        Refresh();
    }

    /// <summary>Hotkey path (T): toggles, or shows the reason inline when disabled.</summary>
    public bool Press()
    {
        if (!interactable)
        {
            UITheme.InlineError((RectTransform)transform, string.IsNullOrEmpty(disabledReason) ? "Not available right now." : disabledReason);
            return false;
        }
        SetIsOn(!isOn);
        return true;
    }

    public void OnPointerClick(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) Press(); }
    public void OnPointerEnter(PointerEventData e) { hover = true; Refresh(); }
    public void OnPointerExit(PointerEventData e) { hover = false; Refresh(); }

    public void Refresh()
    {
        if (Track == null) return;
        Color on = UITheme.Brand;
        Track.color = !interactable ? UITheme.BgRaised : isOn ? (hover ? UITheme.BrandDeep : on) : (hover ? UITheme.BtnHover : UITheme.Btn);
        Knob.color = !interactable ? UITheme.TextOff : isOn ? UITheme.BrandInk : UITheme.Text;
        var kr = Knob.rectTransform;
        kr.anchorMin = kr.anchorMax = new Vector2(isOn ? 1f : 0f, 0.5f);
        kr.anchoredPosition = new Vector2(isOn ? -12f : 12f, 0f);
        if (Label != null) Label.color = interactable ? UITheme.Text : UITheme.TextOff;
        if (StateWord != null)
        {
            string w = isOn ? OnWord : OffWord;
            if (StateWord.text != w) StateWord.text = w;
            StateWord.color = !interactable ? UITheme.TextOff : isOn ? UITheme.Brand : UITheme.TextDim;
        }
    }
}

/// <summary>Segmented selector. Disabled segments keep their tooltip with the reason.</summary>
public class UISegmented : MonoBehaviour
{
    public class Segment
    {
        public Image Background;
        public Image IconImage;
        public TextMeshProUGUI Label;
        public UITooltip Tip;
        public bool Interactable = true;
        public string DisabledReason;
        public bool Hover;
    }

    public Image Background;
    public readonly List<Segment> Segments = new List<Segment>();
    public event Action<int> OnChanged;
    private int selected = -1;

    public int Selected => selected;

    private void OnEnable() { UITheme.ToneChanged += Refresh; Refresh(); }
    private void OnDisable() { UITheme.ToneChanged -= Refresh; }

    public void SetSelected(int index, bool notify = true)
    {
        index = Mathf.Clamp(index, 0, Mathf.Max(0, Segments.Count - 1));
        bool changed = index != selected;
        selected = index;
        Refresh();
        if (changed && notify) OnChanged?.Invoke(selected);
    }

    /// <summary>Q/E style cycling, skipping disabled segments.</summary>
    public void Cycle(int dir, bool notify = true)
    {
        int n = Segments.Count;
        if (n == 0) return;
        int i = selected;
        for (int k = 0; k < n; k++)
        {
            i = ((i + dir) % n + n) % n;
            if (Segments[i].Interactable) { SetSelected(i, notify); return; }
        }
    }

    public void SetSegmentInteractable(int index, bool value, string reason = null)
    {
        if (index < 0 || index >= Segments.Count) return;
        var s = Segments[index];
        s.Interactable = value;
        s.DisabledReason = value ? null : reason;
        if (s.Tip != null) s.Tip.Warning = s.DisabledReason;
        Refresh();
    }

    public void SetSegmentText(int index, string text)
    {
        if (index < 0 || index >= Segments.Count) return;
        var l = Segments[index].Label;
        if (l.text != text) l.text = text;
    }

    public void SetSegmentTooltip(int index, string body)
    {
        if (index < 0 || index >= Segments.Count || Segments[index].Tip == null) return;
        Segments[index].Tip.Body = body;
    }

    internal void Click(int index)
    {
        if (index < 0 || index >= Segments.Count) return;
        var s = Segments[index];
        if (!s.Interactable)
        {
            UITheme.InlineError(s.Background.rectTransform, string.IsNullOrEmpty(s.DisabledReason) ? "Not available right now." : s.DisabledReason);
            return;
        }
        SetSelected(index);
    }

    internal void SetHover(int index, bool value)
    {
        if (index < 0 || index >= Segments.Count) return;
        Segments[index].Hover = value;
        Refresh();
    }

    public void Refresh()
    {
        for (int i = 0; i < Segments.Count; i++)
        {
            var s = Segments[i];
            bool active = i == selected;
            Color fill = active ? (s.Hover ? UITheme.BrandDeep : UITheme.Brand) : s.Hover && s.Interactable ? UITheme.BgRowHover : Color.clear;
            Color ink = !s.Interactable ? UITheme.TextOff : active ? UITheme.BrandInk : UITheme.Text;
            s.Background.color = fill;
            s.Label.color = ink;
            if (s.IconImage != null) s.IconImage.color = ink;
        }
    }
}

/// <summary>Progress bar. <see cref="SetValue"/> only touches anchors (no mesh/string rebuild).</summary>
public class UIProgressBar : MonoBehaviour
{
    public Image Track;
    public Image Fill;
    private float value = -1f;

    public float Value => value;

    public void SetValue(float v)
    {
        v = Mathf.Clamp01(v);
        if (Mathf.Abs(v - value) < 0.0005f) return;
        value = v;
        var r = Fill.rectTransform;
        r.anchorMax = new Vector2(v, 1f);
        r.offsetMax = Vector2.zero;
        Fill.enabled = v > 0.001f;
    }

    public void SetColor(Color c) { if (Fill.color != c) Fill.color = c; }

    /// <summary>Colour by status (working = info, blocked = warn, ...).</summary>
    public void SetStatus(UIStatus s) => SetColor(UITheme.StatusColor(s));
}

/// <summary>Status chip (icon + word + colour).</summary>
public class UIChip : MonoBehaviour
{
    public Image Background;
    public Image IconImage;
    public TextMeshProUGUI Label;
    public bool OnPaper;
    public UIStatus? Status;

    public void Set(UIStatus s)
    {
        Status = s;
        Set(UITheme.StatusIcon(s), UITheme.StatusWord(s), UITheme.StatusColor(s));
    }

    public void Set(UIIcon icon, string word, Color color)
    {
        if (IconImage != null)
        {
            IconImage.enabled = icon != UIIcon.None;
            if (icon != UIIcon.None) IconImage.sprite = UITheme.IconSprite(icon);
        }
        if (Label.text != word) Label.text = word;
        if (OnPaper)
        {
            Background.color = Color.Lerp(UITheme.Paper, color, 0.45f);
            Label.color = UITheme.Ink;
            if (IconImage != null) IconImage.color = UITheme.Ink;
        }
        else
        {
            Background.color = Color.Lerp(UITheme.BgRaised, color, 0.22f);
            Label.color = color;
            if (IconImage != null) IconImage.color = color;
        }
    }

    private void OnEnable() { UITheme.ToneChanged += Retone; }
    private void OnDisable() { UITheme.ToneChanged -= Retone; }
    private void Retone() { if (Status.HasValue) Set(Status.Value); } // words change with the act
}

/// <summary>[-] value [+] stepper.</summary>
public class UIStepper : MonoBehaviour
{
    public UIButton MinusButton, PlusButton;
    public TextMeshProUGUI ValueLabel;
    public float Min, Max, Step = 1f;
    public Func<float, string> Format;
    public event Action<float> OnChanged;
    private float value = float.NaN;

    public float Value => value;

    public void SetValue(float v, bool notify = true)
    {
        v = Mathf.Clamp(v, Min, Max);
        bool changed = !Mathf.Approximately(v, value);
        value = v;
        string s = Format != null ? Format(v) : v.ToString("0.##", CultureInfo.InvariantCulture);
        if (ValueLabel.text != s) ValueLabel.text = s;
        MinusButton.SetInteractable(v > Min + 1e-4f, "Minimum reached");
        PlusButton.SetInteractable(v < Max - 1e-4f, "Maximum reached");
        if (changed && notify) OnChanged?.Invoke(value);
    }
}

/// <summary>
/// Hover tooltip on any UI element (needs a raycast graphic; <see cref="UITheme.Tooltip(GameObject,string,string,string)"/>
/// adds one). Content: title, body (or <see cref="BodyProvider"/>), warning (disabled reason / fix) and hotkey.
/// </summary>
public class UITooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler
{
    public string Title;
    [TextArea] public string Body;
    public Func<string> BodyProvider;
    /// <summary>Shown in warn colour (why it is disabled and how to fix it).</summary>
    public string Warning;
    public string Hotkey;

    public bool HasContent => !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Body) || BodyProvider != null || !string.IsNullOrEmpty(Warning);

    public void OnPointerEnter(PointerEventData e) { if (enabled) UITooltips.Hover(this); }
    public void OnPointerExit(PointerEventData e) => UITooltips.Unhover(this);
    public void OnPointerDown(PointerEventData e) => UITooltips.HideFor(this);
    private void OnDisable() => UITooltips.Unhover(this);
}

/// <summary>One-step-per-press back stack (Esc / right-click). Panels push a close callback when they open.</summary>
public static class UIBack
{
    private struct Entry { public object Owner; public Func<bool> Close; }
    private static readonly List<Entry> stack = new List<Entry>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => stack.Clear();

    /// <summary>Registers (or moves to the top) a closable layer. <paramref name="close"/> returns true if it consumed the press.</summary>
    public static void Push(object owner, Func<bool> close)
    {
        if (owner == null || close == null) return;
        Remove(owner);
        stack.Add(new Entry { Owner = owner, Close = close });
    }

    public static void Push(object owner, Action close) { if (close != null) Push(owner, () => { close(); return true; }); }

    public static void Remove(object owner)
    {
        for (int i = stack.Count - 1; i >= 0; i--) if (ReferenceEquals(stack[i].Owner, owner)) stack.RemoveAt(i);
    }

    public static bool Contains(object owner)
    {
        for (int i = 0; i < stack.Count; i++) if (ReferenceEquals(stack[i].Owner, owner)) return true;
        return false;
    }

    public static int Count { get { Prune(); return stack.Count; } }

    private static int consumedFrame = -10;

    /// <summary>A world tool (placement cancel, belt drag cancel) already used this frame's Esc / right-tap: the stack
    /// must not also pop a layer (one press = one step).</summary>
    public static void ConsumeThisFrame() => consumedFrame = UnityEngine.Time.frameCount;

    public static bool ConsumedThisFrame => consumedFrame == UnityEngine.Time.frameCount;

    private static int rightClaimFrame = -10;

    /// <summary>
    /// A UI element that has its own right-click meaning (alert row = dismiss) claims the current right press on
    /// pointer-down, so the release does not also pop a UIBack layer (one click = one action).
    /// </summary>
    public static void ClaimRightTap() => rightClaimFrame = UnityEngine.Time.frameCount;

    /// <summary>True when the right press that started on <paramref name="pressFrame"/> was claimed by a UI element.</summary>
    public static bool RightTapClaimedSince(int pressFrame) => rightClaimFrame >= pressFrame;

    /// <summary>Closes exactly one layer (the top). Returns true if something closed.</summary>
    public static bool Back()
    {
        Prune();
        while (stack.Count > 0)
        {
            var e = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            bool consumed;
            try { consumed = e.Close(); }
            catch (Exception ex) { UnityEngine.Debug.LogException(ex); consumed = true; }
            if (consumed) return true;
        }
        return false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetClaim() => rightClaimFrame = -10;

    private static void Prune()
    {
        for (int i = stack.Count - 1; i >= 0; i--)
        {
            object o = stack[i].Owner;
            if (o == null || (o is UnityEngine.Object uo && uo == null)) stack.RemoveAt(i);
        }
    }
}

// =====================================================================================================================
//  UIRoot - the one canvas
// =====================================================================================================================

/// <summary>
/// Owns the ONE screen-space overlay canvas (CanvasScaler 1920x1080, match 0.5) and its named layers.
/// Use <c>UIRoot.Layer(UILayer.HUD)</c> as the parent for anything new. Panels register their rect in
/// <see cref="Reserve"/> so the camera framing, world labels and Marbles can avoid them.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(200)] // after the BuildingSystem (placement cancel) and every panel: one Esc = one step
public class UIRoot : MonoBehaviour
{
    public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    private static UIRoot instance;
    public static UIRoot Instance => instance;

    /// <summary>When true, UIRoot polls Esc and right-click (press + release within 6 px) and calls <see cref="UIBack.Back"/>.
    /// Off by default so it never double-handles with a dedicated input router.</summary>
    public static bool HandleBackInput;

    public Canvas Canvas { get; private set; }
    public CanvasScaler Scaler { get; private set; }
    public RectTransform RootRect { get; private set; }
    public UITooltips Tooltips { get; private set; }

    private readonly RectTransform[] layers = new RectTransform[Enum.GetValues(typeof(UILayer)).Length];
    private static readonly List<RectTransform> reserved = new List<RectTransform>();
    private Vector2 rightDownPos;
    private bool rightDown;
    private int rightDownFrame;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        HandleBackInput = false;
        reserved.Clear();
    }

    /// <summary>Returns the scene's UIRoot, creating it (and an EventSystem) if needed. Scene-local on purpose.</summary>
    public static UIRoot Ensure()
    {
        if (instance != null) return instance;
        instance = FindAnyObjectByType<UIRoot>();
        if (instance != null) { instance.Build(); return instance; }
        var go = new GameObject("UIRoot", typeof(RectTransform));
        go.layer = 5;
        instance = go.AddComponent<UIRoot>();
        instance.Build();
        return instance;
    }

    /// <summary>Parent transform for a layer.</summary>
    public static RectTransform Layer(UILayer layer) => Ensure().layers[(int)layer];

    public static int SortOrder(UILayer layer)
    {
        switch (layer)
        {
            case UILayer.WorldMarkers: return 5;
            case UILayer.HUD: return 10;
            case UILayer.Panels: return 20;
            case UILayer.Modal: return 100;
            case UILayer.End: return 200;
            case UILayer.Tooltip: return 250;
            case UILayer.Debug: return 900;
            default: return 0;
        }
    }

    private static bool LayerRaycasts(UILayer layer) => layer != UILayer.Tooltip && layer != UILayer.Debug;

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        Build();
    }

    private void OnDestroy() { if (instance == this) instance = null; }

    private void Build()
    {
        if (Canvas != null) return;
        gameObject.layer = 5;
        Canvas = GetComponent<Canvas>();
        if (Canvas == null) Canvas = gameObject.AddComponent<Canvas>();
        Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        Canvas.sortingOrder = 0;
        Canvas.pixelPerfect = false;
        Canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

        Scaler = GetComponent<CanvasScaler>();
        if (Scaler == null) Scaler = gameObject.AddComponent<CanvasScaler>();
        Scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        // Player UI scale (pause menu > Settings, 90-125 %): a smaller reference resolution = bigger UI.
        Scaler.referenceResolution = ReferenceResolution / (PauseMenuUI.StoredUiScale / 100f);
        Scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        Scaler.matchWidthOrHeight = 0.5f;
        Scaler.referencePixelsPerUnit = 100f;

        if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
        RootRect = (RectTransform)transform;

        foreach (UILayer l in Enum.GetValues(typeof(UILayer)))
        {
            string n = "Layer " + l;
            var existing = transform.Find(n) as RectTransform;
            var rt = existing != null ? existing : UITheme.Rect(transform, n);
            UITheme.Stretch(rt);
            var c = rt.GetComponent<Canvas>();
            if (c == null) c = rt.gameObject.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = SortOrder(l);
            c.additionalShaderChannels = Canvas.additionalShaderChannels;
            if (LayerRaycasts(l) && rt.GetComponent<GraphicRaycaster>() == null) rt.gameObject.AddComponent<GraphicRaycaster>();
            layers[(int)l] = rt;
        }
        // keep hierarchy order = sort order (easier to read in the inspector)
        for (int i = 0; i < layers.Length; i++) layers[i].SetSiblingIndex(i);

        Tooltips = GetComponent<UITooltips>();
        if (Tooltips == null) Tooltips = gameObject.AddComponent<UITooltips>();
        Tooltips.Init(this);

        EnsureEventSystem();
    }

    private void OnEnable()
    {
        // overrideSorting resets when a nested canvas is re-enabled under some Unity versions - reassert it.
        for (int i = 0; i < layers.Length; i++)
        {
            if (layers[i] == null) continue;
            var c = layers[i].GetComponent<Canvas>();
            if (c != null) { c.overrideSorting = true; c.sortingOrder = SortOrder((UILayer)i); }
        }
    }

    public static void EnsureEventSystem()
    {
        if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
        // Scene-local on purpose: a DontDestroyOnLoad EventSystem would duplicate the scene's one after a restart.
        new GameObject("EventSystem (UIRoot)", typeof(EventSystem), typeof(InputSystemUIInputModule));
    }

    // ------------------------------------------------------------------------------------------------ reserved rects

    /// <summary>Registers a panel rect that the world must not draw labels under / the camera should frame around.</summary>
    public static void Reserve(RectTransform rt) { if (rt != null && !reserved.Contains(rt)) reserved.Add(rt); }
    public static void Unreserve(RectTransform rt) => reserved.Remove(rt);

    /// <summary>True if the screen point is under a registered, active panel.</summary>
    public static bool IsReserved(Vector2 screenPoint)
    {
        for (int i = reserved.Count - 1; i >= 0; i--)
        {
            var rt = reserved[i];
            if (rt == null) { reserved.RemoveAt(i); continue; }
            if (!rt.gameObject.activeInHierarchy) continue;
            if (RectTransformUtility.RectangleContainsScreenPoint(rt, screenPoint, null)) return true;
        }
        return false;
    }

    /// <summary>Screen-space rects (pixels) of all active reserved panels. Fills <paramref name="into"/> (cleared first).</summary>
    public static void GetReservedScreenRects(List<Rect> into)
    {
        into.Clear();
        var corners = new Vector3[4];
        for (int i = reserved.Count - 1; i >= 0; i--)
        {
            var rt = reserved[i];
            if (rt == null) { reserved.RemoveAt(i); continue; }
            if (!rt.gameObject.activeInHierarchy) continue;
            rt.GetWorldCorners(corners); // overlay canvas: world == screen
            into.Add(new Rect(corners[0].x, corners[0].y, corners[2].x - corners[0].x, corners[2].y - corners[0].y));
        }
    }

    // ------------------------------------------------------------------------------------------------ coordinates

    /// <summary>Canvas scale factor (screen pixels per reference pixel).</summary>
    public static float Scale { get { var r = Ensure(); return r.Canvas != null ? r.Canvas.scaleFactor : 1f; } }

    /// <summary>Screen pixel -> local position inside a layer (reference pixels, origin at the layer centre).</summary>
    public static Vector2 ScreenToLayer(UILayer layer, Vector2 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(Layer(layer), screen, null, out Vector2 local);
        return local;
    }

    /// <summary>World position -> screen pixel using the main camera. z &lt; 0 means behind the camera.</summary>
    public static Vector3 WorldToScreen(Vector3 world, Camera cam = null)
    {
        cam = cam != null ? cam : Camera.main;
        return cam != null ? cam.WorldToScreenPoint(world) : new Vector3(-9999f, -9999f, -1f);
    }

    /// <summary>True when the pointer is over any raycast-receiving UI element.</summary>
    public static bool PointerOverUI => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    // ------------------------------------------------------------------------------------------------ back input

    private void Update()
    {
        if (!HandleBackInput) return;
        var mouse = Mouse.current;
        if (mouse != null && mouse.rightButton.wasPressedThisFrame) { rightDown = true; rightDownPos = mouse.position.ReadValue(); rightDownFrame = Time.frameCount; }
        // A modal (crisis memo, end screen) or the legacy feed shop owns Esc; a world tool may already have used it.
        bool blocked = InputGate.ModalOpen || UIBack.ConsumedThisFrame;
        var kb = Keyboard.current;
        // Nothing left to close (step 6): Esc opens the pause menu (resume, restart, settings, quit). Right-click never does.
        if (kb != null && kb.escapeKey.wasPressedThisFrame && !blocked && !UIBack.Back()) PauseMenuUI.OpenMenu();
        if (mouse == null) return;
        if (mouse.rightButton.wasReleasedThisFrame)
        {
            bool claimed = UIBack.RightTapClaimedSince(rightDownFrame); // an alert row (or other UI) owns this right-click
            if (rightDown && !claimed && !blocked && (mouse.position.ReadValue() - rightDownPos).sqrMagnitude <= 36f) UIBack.Back();
            rightDown = false;
        }
    }
}

// =====================================================================================================================
//  UITooltips - hover tooltip + inline errors (lives on the UIRoot, draws into the Tooltip layer)
// =====================================================================================================================

public class UITooltips : MonoBehaviour
{
    private static UITooltips current;

    private UIRoot root;
    private RectTransform layer;
    private RectTransform box;
    private Image boxImage;
    private TextMeshProUGUI title, body, warning;
    private RectTransform hotkeyBadge;
    private TextMeshProUGUI hotkeyLabel;

    private UITooltip hovered;
    private float hoverStart;
    private bool shown, pinned;
    private float nextRefresh;
    private string lastBody;

    private class InlineErr { public RectTransform Box; public RectTransform Anchor; public float Until; }
    private readonly List<InlineErr> errors = new List<InlineErr>();
    private readonly Vector3[] corners = new Vector3[4];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => current = null;

    public bool IsShowing => shown;
    public UITooltip Hovered => hovered;

    internal void Init(UIRoot r)
    {
        root = r;
        current = this;
        if (box != null) return;
        layer = UIRoot.Layer(UILayer.Tooltip);

        var img = UITheme.Box(layer, "Tooltip", UITheme.WithAlpha(UITheme.BgPanel, 0.98f), UITheme.RadiusMedium);
        boxImage = img;
        box = img.rectTransform;
        box.pivot = new Vector2(0f, 1f);
        box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
        var ol = UITheme.Rect(box, "Outline");
        UITheme.Stretch(ol);
        var oli = ol.gameObject.AddComponent<Image>();
        oli.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusMedium), 1);
        oli.type = Image.Type.Sliced;
        oli.color = UITheme.Line;
        oli.raycastTarget = false;
        UIThemedImage.Attach(oli, UITheme.RadiusMedium, 1);

        title = UITheme.Label(box, "", UITheme.SizeBody, UITheme.Text, true, TextAlignmentOptions.TopLeft, "Title", true);
        body = UITheme.Label(box, "", UITheme.SizeSmall, UITheme.TextDim, false, TextAlignmentOptions.TopLeft, "Body", true);
        warning = UITheme.Label(box, "", UITheme.SizeSmall, UITheme.Warn, false, TextAlignmentOptions.TopLeft, "Warning", true);
        foreach (var t in new[] { title, body, warning })
        {
            var rt = t.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
        }
        hotkeyBadge = UITheme.HotkeyBadge(box, "H");
        hotkeyLabel = hotkeyBadge.GetComponentInChildren<TextMeshProUGUI>();
        hotkeyBadge.anchorMin = hotkeyBadge.anchorMax = new Vector2(1f, 1f);
        hotkeyBadge.pivot = new Vector2(1f, 1f);
        box.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------------------------------------ static API

    public static void Hover(UITooltip tip)
    {
        var t = Get();
        if (t == null || tip == null || !tip.HasContent) return;
        if (t.hovered == tip) return;
        t.hovered = tip;
        t.hoverStart = UnityEngine.Time.unscaledTime;
        if (t.shown && !t.pinned) t.Hide(); // re-arm the delay for the new target
    }

    public static void Unhover(UITooltip tip)
    {
        var t = current;
        if (t == null || t.hovered != tip) return;
        t.hovered = null;
        if (!t.pinned) t.Hide();
    }

    /// <summary>Hide now (click on the element).</summary>
    public static void HideFor(UITooltip tip)
    {
        var t = current;
        if (t == null || tip == null || t.hovered != tip) return;
        t.Hide();
        t.hoverStart = float.MaxValue; // do not reappear until the pointer leaves and comes back
    }

    /// <summary>Shows a tooltip immediately at the cursor for arbitrary content (world badges, IMGUI-free world hovers).
    /// Call every frame while the hover lasts is NOT needed: call once, then <see cref="HideManual"/> when it ends.</summary>
    public static void ShowManual(string titleText, string bodyText, string warn = null, string hotkey = null)
    {
        var t = Get();
        if (t == null) return;
        t.hovered = null;
        t.ShowContent(titleText, bodyText, warn, hotkey);
    }

    public static void HideManual()
    {
        var t = current;
        if (t != null && t.hovered == null && !t.pinned) t.Hide();
    }

    private static UITooltips Get()
    {
        if (current != null) return current;
        var r = UIRoot.Ensure();
        return r != null ? r.Tooltips : null;
    }

    // ------------------------------------------------------------------------------------------------ update

    private void Update()
    {
        float now = UnityEngine.Time.unscaledTime;
        var kb = Keyboard.current;
        bool alt = kb != null && (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed);

        if (!ReferenceEquals(hovered, null) && (hovered == null || !hovered.isActiveAndEnabled))
        {
            hovered = null;
            if (!pinned) Hide();
        }

        if (pinned)
        {
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { pinned = false; Hide(); }
        }
        else if (hovered != null)
        {
            if (!shown && now - hoverStart >= UITheme.TooltipDelay)
            {
                ShowContent(hovered.Title, EvaluateBody(hovered), hovered.Warning, hovered.Hotkey);
                nextRefresh = now + 0.25f;
            }
            else if (shown && now >= nextRefresh)
            {
                nextRefresh = now + 0.25f;
                string b = EvaluateBody(hovered);
                if (b != lastBody) ShowContent(hovered.Title, b, hovered.Warning, hovered.Hotkey);
            }
            if (shown && alt) pinned = true;
        }

        if (shown && !pinned) FollowCursor();
        UpdateErrors(now);
    }

    private static string EvaluateBody(UITooltip tip)
    {
        if (tip.BodyProvider == null) return tip.Body;
        try { return tip.BodyProvider(); }
        catch (Exception e) { UnityEngine.Debug.LogException(e); return tip.Body; }
    }

    private void ShowContent(string t, string b, string w, string key)
    {
        if (box == null) return;
        lastBody = b;
        bool hasT = !string.IsNullOrEmpty(t), hasB = !string.IsNullOrEmpty(b), hasW = !string.IsNullOrEmpty(w), hasK = !string.IsNullOrEmpty(key);
        if (!hasT && !hasB && !hasW) { Hide(); return; }

        const float pad = UITheme.Padding;
        float keyW = 0f;
        hotkeyBadge.gameObject.SetActive(hasK);
        if (hasK)
        {
            hotkeyLabel.text = key;
            keyW = Mathf.Max(UITheme.HotkeySize, hotkeyLabel.GetPreferredValues(key).x + 10f);
            hotkeyBadge.sizeDelta = new Vector2(keyW, UITheme.HotkeySize);
            keyW += UITheme.Gap;
        }

        float maxInner = UITheme.TooltipMaxWidth - pad * 2f;
        float inner = 120f;
        if (hasT) inner = Mathf.Max(inner, Mathf.Min(maxInner, title.GetPreferredValues(t).x + keyW + 1f));
        if (hasB) inner = Mathf.Max(inner, Mathf.Min(maxInner, body.GetPreferredValues(b).x + 1f));
        if (hasW) inner = Mathf.Max(inner, Mathf.Min(maxInner, warning.GetPreferredValues(w).x + 1f));

        float y = pad;
        y = PlaceLabel(title, hasT ? t : null, inner - keyW, y, pad);
        y = PlaceLabel(body, hasB ? b : null, inner, y, pad);
        y = PlaceLabel(warning, hasW ? w : null, inner, y, pad);
        if (hasK)
        {
            hotkeyBadge.anchoredPosition = new Vector2(-pad, -pad);
            y = Mathf.Max(y, pad + UITheme.HotkeySize + UITheme.GapSmall);
        }
        box.sizeDelta = new Vector2(inner + pad * 2f, y - UITheme.GapSmall + pad);
        box.SetAsLastSibling();
        if (!box.gameObject.activeSelf) box.gameObject.SetActive(true);
        shown = true;
        FollowCursor();
    }

    private static float PlaceLabel(TextMeshProUGUI l, string text, float width, float y, float pad)
    {
        bool has = text != null;
        if (l.gameObject.activeSelf != has) l.gameObject.SetActive(has);
        if (!has) return y;
        if (l.text != text) l.text = text;
        float h = l.GetPreferredValues(text, width, 0f).y;
        var rt = l.rectTransform;
        rt.anchoredPosition = new Vector2(pad, -y);
        rt.sizeDelta = new Vector2(width, h);
        return y + h + UITheme.GapSmall;
    }

    private void FollowCursor()
    {
        var mouse = Mouse.current;
        if (mouse == null || box == null) return;
        Vector2 local = UIRoot.ScreenToLayer(UILayer.Tooltip, mouse.position.ReadValue());
        Vector2 size = box.sizeDelta;
        Vector2 half = layer.rect.size * 0.5f;
        float m = UITheme.SafeMargin;

        // default: right of and below the cursor (+16, -20); flip so it never covers the hovered element
        float x = local.x + 16f;
        float y = local.y - 20f;
        if (x + size.x > half.x - m) x = local.x - 16f - size.x;
        if (y - size.y < -half.y + m) y = local.y + 20f + size.y;
        x = Mathf.Clamp(x, -half.x + m, Mathf.Max(-half.x + m, half.x - m - size.x));
        y = Mathf.Clamp(y, Mathf.Min(half.y - m, -half.y + m + size.y), half.y - m);
        box.anchoredPosition = new Vector2(Mathf.Round(x), Mathf.Round(y));
    }

    private void Hide()
    {
        shown = false;
        pinned = false;
        if (box != null && box.gameObject.activeSelf) box.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------------------------------------ inline errors

    internal void ShowInlineError(RectTransform anchor, string message, float seconds)
    {
        if (layer == null || string.IsNullOrEmpty(message)) return;
        // one error per anchor: replace the old one
        for (int i = errors.Count - 1; i >= 0; i--)
            if (errors[i].Anchor == anchor) { if (errors[i].Box != null) Destroy(errors[i].Box.gameObject); errors.RemoveAt(i); }

        var bg = UITheme.Box(layer, "InlineError", UITheme.WithAlpha(UITheme.BgPanel, 0.98f), UITheme.RadiusSmall);
        var rt = bg.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 1f);
        var ol = UITheme.Rect(rt, "Outline");
        UITheme.Stretch(ol);
        var oli = ol.gameObject.AddComponent<Image>();
        oli.sprite = UITheme.RoundedSprite(UITheme.Radius(UITheme.RadiusSmall), 2);
        oli.type = Image.Type.Sliced;
        oli.color = UITheme.Bad;
        oli.raycastTarget = false;

        var icon = UITheme.Icon(rt, UIIcon.Warning, 20f, UITheme.Bad);
        UITheme.Place(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(20f, 20f));
        var label = UITheme.Label(rt, message, UITheme.SizeSmall, UITheme.Text, false, TextAlignmentOptions.MidlineLeft, "Message", true);
        float w = Mathf.Min(UITheme.TooltipMaxWidth - 44f, label.GetPreferredValues(message).x + 1f);
        float h = Mathf.Max(20f, label.GetPreferredValues(message, w, 0f).y);
        UITheme.Place(label.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(36f, 0f), new Vector2(w, h));
        rt.sizeDelta = new Vector2(w + 46f, h + 14f);

        var e = new InlineErr { Box = rt, Anchor = anchor, Until = UnityEngine.Time.unscaledTime + Mathf.Max(0.5f, seconds) };
        errors.Add(e);
        PositionError(e);
    }

    private void UpdateErrors(float now)
    {
        for (int i = errors.Count - 1; i >= 0; i--)
        {
            var e = errors[i];
            if (e.Box == null) { errors.RemoveAt(i); continue; }
            if (now >= e.Until)
            {
                Destroy(e.Box.gameObject);
                errors.RemoveAt(i);
                continue;
            }
            PositionError(e);
        }
    }

    private void PositionError(InlineErr e)
    {
        Vector2 half = layer.rect.size * 0.5f;
        float m = UITheme.SafeMargin;
        Vector2 size = e.Box.sizeDelta;
        Vector2 pos;
        if (e.Anchor != null && e.Anchor.gameObject.activeInHierarchy)
        {
            e.Anchor.GetWorldCorners(corners); // overlay canvas: world == screen
            Vector2 bottomCentre = new Vector2((corners[0].x + corners[3].x) * 0.5f, corners[0].y);
            Vector2 topCentre = new Vector2((corners[1].x + corners[2].x) * 0.5f, corners[1].y);
            pos = UIRoot.ScreenToLayer(UILayer.Tooltip, bottomCentre) + new Vector2(0f, -6f);
            if (pos.y - size.y < -half.y + m) pos = UIRoot.ScreenToLayer(UILayer.Tooltip, topCentre) + new Vector2(0f, 6f + size.y);
        }
        else
        {
            var mouse = Mouse.current;
            pos = mouse != null ? UIRoot.ScreenToLayer(UILayer.Tooltip, mouse.position.ReadValue()) + new Vector2(0f, -24f) : Vector2.zero;
        }
        pos.x = Mathf.Clamp(pos.x, -half.x + m + size.x * 0.5f, half.x - m - size.x * 0.5f);
        pos.y = Mathf.Clamp(pos.y, -half.y + m + size.y, half.y - m);
        e.Box.anchoredPosition = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
    }

    private void OnDestroy() { if (current == this) current = null; }
}
