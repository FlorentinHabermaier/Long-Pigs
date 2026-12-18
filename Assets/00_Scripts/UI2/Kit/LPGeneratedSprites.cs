using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The procedurally drawn UI sprites (white, rounded rects, triangle, ring, arrow, missing). They are assets under
/// <c>Assets/Resources/UI/Generated/</c> (imported by <c>Editor/LPSpriteImporter.cs</c> with the border from
/// <see cref="Border"/>), referenced directly by the UI prefabs. Code that needs one by name loads it with
/// <see cref="Get"/>.
/// </summary>
public static class LPGeneratedSprites
{
    /// <summary>Resources-relative folder of the generated assets.</summary>
    public const string ResourcesFolder = "UI/Generated";

    public const string ArrowRight = "ArrowRight";
    public const string Missing = "Missing";
    private const string RoundedPrefix = "Rounded_";

    private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => ClearCache();

    /// <summary>Drops cached sprites.</summary>
    public static void ClearCache() => cache.Clear();

    /// <summary>The generated sprite <paramref name="name"/> from <c>Resources/UI/Generated</c> (null, with an error, if missing).</summary>
    public static Sprite Get(string name)
    {
        if (cache.TryGetValue(name, out Sprite s) && s != null) return s;
        s = Resources.Load<Sprite>(ResourcesFolder + "/" + name);
        if (s == null) Debug.LogError("[LPGeneratedSprites] Missing sprite asset Resources/" + ResourcesFolder + "/" + name);
        else cache[name] = s;
        return s;
    }

    /// <summary>9-slice border (L, B, R, T) of a generated sprite in pixels: radius + 1 for rounded rects, else zero.</summary>
    public static Vector4 Border(string name)
    {
        int r = RadiusOf(name);
        return r > 0 ? new Vector4(r + 1, r + 1, r + 1, r + 1) : Vector4.zero;
    }

    private static int RadiusOf(string name) =>
        name != null && name.StartsWith(RoundedPrefix, StringComparison.Ordinal) &&
        int.TryParse(name.Substring(RoundedPrefix.Length), out int r) ? r : 0;
}
