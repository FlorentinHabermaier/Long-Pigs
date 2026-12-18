using UnityEngine;

/// <summary>Small helpers shared by the balance ScriptableObjects.</summary>
public static class DataUtil
{
    /// <summary>Clamps both components into [min, max] and makes x &lt;= y.</summary>
    public static Vector2 Ordered(Vector2 v, float min, float max)
    {
        float a = Mathf.Clamp(v.x, min, max), b = Mathf.Clamp(v.y, min, max);
        return new Vector2(Mathf.Min(a, b), Mathf.Max(a, b));
    }

    /// <summary>Value of a per-act array for a 1-based act; acts past the end use the last entry. Empty = fallback.</summary>
    public static float PerAct(float[] values, int act, float fallback)
    {
        if (values == null || values.Length == 0) return fallback;
        return values[Mathf.Clamp(act, 1, values.Length) - 1];
    }

    /// <summary>Rounds to the nearest multiple of step (step &lt;= 0: plain RoundToInt).</summary>
    public static int RoundToInt(float value, int step) =>
        step <= 0 ? Mathf.RoundToInt(value) : Mathf.RoundToInt(value / step) * step;

    /// <summary>Same as <see cref="RoundToInt"/> but keeps a float (deadlines).</summary>
    public static float RoundToStep(float value, float step) =>
        step <= 0f ? value : Mathf.Round(value / step) * step;
}
