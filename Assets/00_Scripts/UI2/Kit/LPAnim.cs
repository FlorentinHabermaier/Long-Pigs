using System;
using System.Collections.Generic;
using UnityEngine;

public enum LPEase { Linear, InQuad, OutQuad, InOutQuad, OutCubic, OutBack, InBack }

/// <summary>
/// The editor-set ("baked") pose of a rect: capture it in Awake, before anything animates, and animate relative to it
/// (<see cref="LPAnim.SlideIn"/>, <see cref="LPAnim.SlideOut"/>, <see cref="LPAnim.PopIn"/>). Never animate to design
/// coordinates: the designer may have moved the object in the prefab.
/// </summary>
[Serializable]
public struct LPRestPose
{
    public Vector2 Position;
    public Vector3 Scale;

    public static LPRestPose Of(RectTransform rt) =>
        rt != null ? new LPRestPose { Position = rt.anchoredPosition, Scale = rt.localScale } : new LPRestPose { Scale = Vector3.one };

    /// <summary>Puts the rect back to the rest pose (stops its slide / scale tweens first).</summary>
    public void Apply(RectTransform rt)
    {
        if (rt == null) return;
        LPAnim.Stop(rt);
        rt.anchoredPosition = Position;
        rt.localScale = Scale;
    }
}

/// <summary>
/// Tiny tween system for the UI 1.0 (unscaled time: works while the game is paused). One hidden runner object.
/// A new Slide / Fade / Scale / Punch / Shake on the same target replaces the running one of the same kind
/// (Punch / Shake keep the original base so repeated calls never drift). Delay never replaces.
/// Tweens whose target was destroyed are dropped silently.
/// Baked UI animates relative to its <see cref="LPRestPose"/> (captured in Awake): use SlideIn / SlideOut / PopIn, or
/// Slide / Scale with targets computed from the rest pose (rest.Position + offset, rest.Scale * factor).
/// </summary>
public static class LPAnim
{
    internal enum Kind { Slide, Fade, Scale, Punch, Shake, Delay }

    internal class Tween
    {
        public Kind Kind;
        public UnityEngine.Object Target;
        public bool HasTarget;
        public float Duration, Elapsed;
        public LPEase Ease;
        public Action<float> Step;   // eased progress 0..1 (raw for Punch / Shake)
        public Action Done;
        public Vector3 Base;         // Punch: base scale, Shake: base position
        public bool Removed;
    }

    private static readonly List<Tween> tweens = new List<Tween>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => tweens.Clear();

    // ================================================================================================ API

    /// <summary>Moves anchoredPosition to <paramref name="to"/> (compute it from the rect's <see cref="LPRestPose"/>).</summary>
    public static void Slide(RectTransform rt, Vector2 to, float seconds, LPEase ease = LPEase.OutQuad, Action done = null)
    {
        if (rt == null) return;
        Vector2 from = rt.anchoredPosition;
        Add(Kind.Slide, rt, seconds, ease, p => rt.anchoredPosition = Vector2.LerpUnclamped(from, to, p), done);
    }

    public static void Fade(CanvasGroup g, float to, float seconds, Action done = null, LPEase ease = LPEase.Linear)
    {
        if (g == null) return;
        float from = g.alpha;
        Add(Kind.Fade, g, seconds, ease, p => g.alpha = Mathf.LerpUnclamped(from, to, p), done);
    }

    /// <summary>Scales to <paramref name="to"/> (compute it from the rest pose: rest.Scale * factor).</summary>
    public static void Scale(Transform t, Vector3 to, float seconds, LPEase ease = LPEase.OutQuad, Action done = null)
    {
        if (t == null) return;
        Vector3 from = t.localScale;
        Add(Kind.Scale, t, seconds, ease, p => t.localScale = Vector3.LerpUnclamped(from, to, p), done);
    }

    // ------------------------------------------------------------------------------------------------ rest-pose helpers

    /// <summary>Jumps to rest + <paramref name="offset"/> and slides to the rest position.</summary>
    public static void SlideIn(RectTransform rt, LPRestPose rest, Vector2 offset, float seconds, LPEase ease = LPEase.OutBack,
        Action done = null)
    {
        if (rt == null) return;
        rt.anchoredPosition = rest.Position + offset;
        Slide(rt, rest.Position, seconds, ease, done);
    }

    /// <summary>Slides from wherever the rect is to rest + <paramref name="offset"/> (e.g. off screen).</summary>
    public static void SlideOut(RectTransform rt, LPRestPose rest, Vector2 offset, float seconds, LPEase ease = LPEase.InBack,
        Action done = null) =>
        Slide(rt, rest.Position + offset, seconds, ease, done);

    /// <summary>Pop-in: jumps to rest scale x <paramref name="fromFactor"/> and eases back to the rest scale.</summary>
    public static void PopIn(Transform t, LPRestPose rest, float fromFactor = 0.9f, float seconds = 0.15f,
        LPEase ease = LPEase.OutBack, Action done = null)
    {
        if (t == null) return;
        t.localScale = rest.Scale * fromFactor;
        Scale(t, rest.Scale, seconds, ease, done);
    }

    /// <summary>Scale bump: base -> base x amount -> base (amount 1.15 = +15 %).</summary>
    public static void Punch(Transform t, float amount, float seconds, Action done = null)
    {
        if (t == null) return;
        Tween old = Find(t, Kind.Punch);
        Vector3 b = old != null ? old.Base : t.localScale;
        if (old != null) old.Removed = true;
        var tw = Add(Kind.Punch, t, seconds, LPEase.Linear, null, done);
        tw.Base = b;
        tw.Step = p =>
        {
            float k = 1f + (amount - 1f) * Mathf.Sin(p * Mathf.PI);
            t.localScale = p >= 1f ? b : b * k;
        };
    }

    /// <summary>Horizontal shake of +-<paramref name="px"/>, decaying, back to the start position.</summary>
    public static void Shake(RectTransform rt, float px, float seconds, Action done = null)
    {
        if (rt == null) return;
        Tween old = Find(rt, Kind.Shake);
        Vector3 b = old != null ? old.Base : (Vector3)rt.anchoredPosition;
        if (old != null) old.Removed = true;
        var tw = Add(Kind.Shake, rt, seconds, LPEase.Linear, null, done);
        tw.Base = b;
        tw.Step = p =>
        {
            float off = p >= 1f ? 0f : Mathf.Sin(p * Mathf.PI * 8f) * px * (1f - p);
            rt.anchoredPosition = new Vector2(b.x + off, b.y);
        };
    }

    /// <summary>Runs <paramref name="done"/> after <paramref name="seconds"/> unscaled (dropped if the owner dies; owner may be null).</summary>
    public static void Delay(UnityEngine.Object owner, float seconds, Action done)
    {
        if (done == null) return;
        Add(Kind.Delay, owner, seconds, LPEase.Linear, null, done);
    }

    /// <summary>Stops every tween on the target. complete = jump to the end values and run the done callbacks.</summary>
    public static void Stop(UnityEngine.Object target, bool complete = false)
    {
        if (target == null) return;
        for (int i = 0; i < tweens.Count; i++)
        {
            var tw = tweens[i];
            if (tw.Removed || !ReferenceEquals(tw.Target, target)) continue;
            tw.Removed = true;
            if (complete) Finish(tw);
            else if (tw.Kind == Kind.Punch || tw.Kind == Kind.Shake) Restore(tw);
        }
    }

    /// <summary>True while any tween runs on the target.</summary>
    public static bool IsRunning(UnityEngine.Object target)
    {
        for (int i = 0; i < tweens.Count; i++)
            if (!tweens[i].Removed && ReferenceEquals(tweens[i].Target, target)) return true;
        return false;
    }

    /// <summary>Drops every tween (scene reload).</summary>
    public static void StopAll()
    {
        for (int i = 0; i < tweens.Count; i++) tweens[i].Removed = true;
        tweens.Clear();
    }

    public static float Evaluate(LPEase e, float p)
    {
        p = Mathf.Clamp01(p);
        switch (e)
        {
            case LPEase.InQuad: return p * p;
            case LPEase.OutQuad: return 1f - (1f - p) * (1f - p);
            case LPEase.InOutQuad: return p < 0.5f ? 2f * p * p : 1f - Mathf.Pow(-2f * p + 2f, 2f) / 2f;
            case LPEase.OutCubic: return 1f - Mathf.Pow(1f - p, 3f);
            case LPEase.OutBack:
            {
                const float c1 = 1.70158f, c3 = c1 + 1f;
                return 1f + c3 * Mathf.Pow(p - 1f, 3f) + c1 * Mathf.Pow(p - 1f, 2f);
            }
            case LPEase.InBack:
            {
                const float c1 = 1.70158f, c3 = c1 + 1f;
                return c3 * p * p * p - c1 * p * p;
            }
            default: return p;
        }
    }

    // ================================================================================================ internals

    private static Tween Add(Kind kind, UnityEngine.Object target, float seconds, LPEase ease, Action<float> step, Action done)
    {
        if (kind != Kind.Delay && kind != Kind.Punch && kind != Kind.Shake && target != null)
        {
            Tween old = Find(target, kind);
            if (old != null) old.Removed = true;
        }
        var tw = new Tween
        {
            Kind = kind, Target = target, HasTarget = !ReferenceEquals(target, null), Duration = Mathf.Max(0f, seconds),
            Ease = ease, Step = step, Done = done
        };
        tweens.Add(tw);
        LPAnimRunner.EnsureExists();
        if (tw.Duration <= 0f)
        {
            // instant: apply now (no frame of the old state)
            tw.Removed = true;
            Finish(tw);
        }
        return tw;
    }

    private static Tween Find(UnityEngine.Object target, Kind kind)
    {
        for (int i = tweens.Count - 1; i >= 0; i--)
        {
            var tw = tweens[i];
            if (!tw.Removed && tw.Kind == kind && ReferenceEquals(tw.Target, target)) return tw;
        }
        return null;
    }

    private static bool Alive(Tween tw) => !tw.HasTarget || tw.Target != null;

    private static void Finish(Tween tw)
    {
        if (!Alive(tw)) return;
        try
        {
            tw.Step?.Invoke(1f);
            tw.Done?.Invoke();
        }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    private static void Restore(Tween tw)
    {
        if (!Alive(tw)) return;
        try { tw.Step?.Invoke(1f); }
        catch (Exception ex) { Debug.LogException(ex); }
    }

    /// <summary>Called by the runner once per frame.</summary>
    internal static void Tick(float dt)
    {
        int count = tweens.Count; // tweens added by callbacks start next frame
        for (int i = 0; i < count && i < tweens.Count; i++)
        {
            var tw = tweens[i];
            if (tw.Removed) continue;
            if (!Alive(tw)) { tw.Removed = true; continue; }
            tw.Elapsed += dt;
            float raw = tw.Duration > 0f ? Mathf.Clamp01(tw.Elapsed / tw.Duration) : 1f;
            if (raw >= 1f)
            {
                tw.Removed = true;
                Finish(tw);
                continue;
            }
            float p = (tw.Kind == Kind.Punch || tw.Kind == Kind.Shake) ? raw : Evaluate(tw.Ease, raw);
            try { tw.Step?.Invoke(p); }
            catch (Exception ex) { Debug.LogException(ex); tw.Removed = true; }
        }
        tweens.RemoveAll(t => t.Removed);
    }
}
