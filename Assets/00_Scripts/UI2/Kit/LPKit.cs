using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 1.0 runtime helpers: sprite loading by Resources path (with a fallback for textures that were not imported as
/// sprites), runtime sprite swaps, template clones for dynamic list items and the generated sprites still used by code.
/// The UI hierarchy itself lives in the prefabs under Assets/03_Prefabs/UI and the "LP UI" canvas of Game.unity (edit it
/// in the Unity editor). Runtime code only changes state (text, sprite swap, colour, visibility), animates relative to
/// the rest pose (LPRestPose) and clones inactive templates of the prefab for dynamic content.
/// </summary>
public static class LPKit
{
    public const float DesignWidth = 1920f;
    public const float DesignHeight = 1080f;

    private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();
    private static readonly HashSet<string> warned = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache.Clear();
        warned.Clear();
        LPGeneratedSprites.ClearCache();
    }

    // ================================================================================================ sprites

    /// <summary>
    /// Sprite at <c>Resources/UI/&lt;path&gt;</c> (e.g. "boxes/Main_Board"). Cached. If the PNG was imported as a
    /// Default texture, a sprite is built from the Texture2D with the border from <see cref="LPSprites"/> (scaled if the
    /// import rescaled the texture). Missing file: warning once, magenta sprite.
    /// </summary>
    public static Sprite Sprite(string path)
    {
        if (string.IsNullOrEmpty(path)) return Missing;
        if (cache.TryGetValue(path, out Sprite s) && s != null) return s;

        Vector4 nativeBorder = LPSprites.Border(path);
        bool known = LPSprites.TryGet(path, out LPSprites.Info info);
        s = Resources.Load<Sprite>("UI/" + path);
        if (s != null && nativeBorder != Vector4.zero && s.border == Vector4.zero)
        {
            // imported as a sprite but without borders (manual import): rebuild with the table's border
            float k = known && info.W > 0 ? s.rect.width / info.W : 1f;
            s = UnityEngine.Sprite.Create(s.texture, s.rect, new Vector2(0.5f, 0.5f), s.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, nativeBorder * k);
            s.name = path;
        }
        if (s == null)
        {
            var tex = Resources.Load<Texture2D>("UI/" + path);
            if (tex != null)
            {
                float k = known && info.W > 0 ? (float)tex.width / info.W : 1f;
                s = UnityEngine.Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, nativeBorder * k);
                s.name = path;
            }
        }
        if (s == null)
        {
            if (warned.Add(path)) Debug.LogWarning("[LPKit] Missing UI sprite: Resources/UI/" + path);
            return Missing;
        }
        cache[path] = s;
        return s;
    }

    // ================================================================================================ runtime changes

    /// <summary>
    /// Runtime sprite swap for state-dependent art (product icon of an order line, pause / play ...): only the sprite
    /// changes; the prefab's rect stays and <c>preserveAspect</c> fits the new art into it.
    /// </summary>
    public static void SwapSprite(Image img, string path)
    {
        if (img == null) return;
        img.sprite = Sprite(path);
        img.preserveAspect = true;
    }

    /// <summary>
    /// Sets a 9-sliced sprite on an existing image (used by LPButton.SetSprite for framed buttons).
    /// <paramref name="borderPx"/> = how wide the border is drawn on screen (design px); sprites without a border are
    /// drawn Simple.
    /// </summary>
    public static void ApplyFrame(Image img, string path, float borderPx)
    {
        if (img == null) return;
        var s = Sprite(path);
        img.sprite = s;
        float b = s != null ? Mathf.Max(s.border.x, s.border.y, s.border.z, s.border.w) : 0f;
        if (b > 0f && borderPx > 0f)
        {
            img.type = UnityEngine.UI.Image.Type.Sliced;
            img.fillCenter = true;
            // displayed border (canvas units) = sprite border px * (canvas refPPU / sprite PPU) / multiplier
            float ppuRatio = s.pixelsPerUnit > 0f ? 100f / s.pixelsPerUnit : 1f;
            img.pixelsPerUnitMultiplier = Mathf.Max(0.01f, b * ppuRatio / borderPx);
        }
        else
        {
            img.type = UnityEngine.UI.Image.Type.Simple;
            img.pixelsPerUnitMultiplier = 1f;
        }
    }

    /// <summary>
    /// Runtime copy of an inactive TEMPLATE child of a prefab (list rows, build entries ...): instantiated next to the
    /// template (same parent, after it), activated, keeps every editor-set value. Position the copy relative to the
    /// template's own anchoredPosition, never with design coordinates.
    /// </summary>
    public static T CloneTemplate<T>(T template, string name = null) where T : Component
    {
        if (template == null) return null;
        T copy = Object.Instantiate(template, template.transform.parent, false);
        copy.name = string.IsNullOrEmpty(name) ? template.name : name;
        copy.gameObject.SetActive(true);
        return copy;
    }

    // ================================================================================================ generated sprites
    // Assets under Resources/UI/Generated (see LPGeneratedSprites).

    /// <summary>White arrow head pointing RIGHT (belt port markers), 48x64.</summary>
    public static Sprite ArrowRight => LPGeneratedSprites.Get(LPGeneratedSprites.ArrowRight);

    /// <summary>Magenta placeholder for missing art.</summary>
    private static Sprite Missing => LPGeneratedSprites.Get(LPGeneratedSprites.Missing);
}
