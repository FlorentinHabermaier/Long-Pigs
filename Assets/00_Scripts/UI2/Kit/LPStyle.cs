using UnityEngine;

/// <summary>
/// UI 1.0 colours used by runtime code (state colours: good / bad, tints, world markers). Fonts, text styles and outline
/// materials live on the TMP components of the UI prefabs (edit them in the Unity editor). All text is ASCII only
/// ("x", "...", no ellipsis / triangle / TM glyphs).
/// </summary>
public static class LPStyle
{
    // ---------------------------------------------------------------- colours
    public static readonly Color InkDark = Hex(0x503830);
    public static readonly Color Muted = Hex(0x957565);
    public static readonly Color Good = Hex(0x0A9A2A);
    public static readonly Color Bad = Hex(0xDA1A12);
    public static readonly Color Cream = Hex(0xF6E3C0);
    public static readonly Color BarGreen = Hex(0x62B262);
    public static readonly Color BarSalmon = Hex(0xE88A6A);
    public static readonly Color Honey = Hex(0xD98A3A);
    public static readonly Color BuildPrice = Hex(0x7A4A22);
    public static readonly Color DisabledTint = new Color(0.55f, 0.55f, 0.55f, 1f);

    /// <summary>Banner text colour per kind (Neutral InkDark, Good green, Bad red).</summary>
    public static Color BannerColor(LPBannerKind kind) =>
        kind == LPBannerKind.Good ? Good : kind == LPBannerKind.Bad ? Bad : InkDark;

    public static Color Hex(int rgb, float a = 1f) =>
        new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
}
