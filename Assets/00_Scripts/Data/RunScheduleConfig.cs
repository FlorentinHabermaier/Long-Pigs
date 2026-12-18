using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>The acts of a run (length, target ratchet, order rules per act) and the time milestones.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Data/Run Schedule", fileName = "RunScheduleConfig")]
public class RunScheduleConfig : ScriptableObject
{
    [Serializable]
    public class ActDefinition
    {
        [Tooltip("Debug / log name only. Never shown to the player.")]
        public string displayName = "Act 1";
        [Tooltip("Length of this act in seconds.")]
        [Min(1f)] public float durationSeconds = 420f;
        [Tooltip("GameState.TargetMultiplier for the whole act. Must never go down.")]
        [Min(0.1f)] public float targetMultiplier = 1f;
        [Tooltip("Time to complete an order, counted from its arrival.")]
        [Min(1f)] public float orderDeadlineSeconds = 180f;
        [Tooltip("Order pay per unit is multiplied by this (margin compression).")]
        [Range(0f, 2f)] public float orderPayFactor = 1f;
        [Tooltip("Chance of a second product line on an order.")]
        [Range(0f, 1f)] public float twoLineChance = 0f;
    }

    [Serializable]
    public class Milestone
    {
        [Tooltip("Seconds before the end of the run.")]
        [Min(0f)] public float secondsLeft;
        [Tooltip("Banner shown at that moment.")]
        public string banner;
    }

    [Header("Acts (default 0-7, 7-14, 14-20 min)")]
    public List<ActDefinition> acts = new List<ActDefinition>
    {
        new ActDefinition { displayName = "Act 1", durationSeconds = 420f, targetMultiplier = 1.0f, orderDeadlineSeconds = 180f, orderPayFactor = 1f,    twoLineChance = 0f },
        new ActDefinition { displayName = "Act 2", durationSeconds = 420f, targetMultiplier = 1.3f, orderDeadlineSeconds = 165f, orderPayFactor = 0.85f, twoLineChance = 0.5f },
        new ActDefinition { displayName = "Act 3", durationSeconds = 360f, targetMultiplier = 1.8f, orderDeadlineSeconds = 115f, orderPayFactor = 0.7f,  twoLineChance = 1f },
    };

    [Header("Announcements")]
    [Tooltip("Seconds before an act ends at which Butch announces the next target review.")]
    [Min(0f)] public float announceSeconds = 45f;

    [Header("Time milestones")]
    public List<Milestone> milestones = new List<Milestone>
    {
        new Milestone { secondsLeft = 300f, banner = "5 MINUTES LEFT" },
        new Milestone { secondsLeft = 60f, banner = "1 MINUTE LEFT" },
    };

    public int ActCount => acts != null ? acts.Count : 0;

    /// <summary>Sum of all act durations.</summary>
    public float TotalRunSeconds
    {
        get { float t = 0f; if (acts != null) foreach (ActDefinition a in acts) if (a != null) t += a.durationSeconds; return t; }
    }

    /// <summary>Definition of a 1-based act, clamped to the list (null only when the list is empty).</summary>
    public ActDefinition Act(int act)
    {
        if (acts == null || acts.Count == 0) return null;
        return acts[Mathf.Clamp(act, 1, acts.Count) - 1];
    }

    /// <summary>Clamps a 1-based act into 1..ActCount.</summary>
    public int ClampAct(int act) => Mathf.Clamp(act, 1, Mathf.Max(1, ActCount));

    private void OnValidate()
    {
        if (acts == null) return;
        float prev = 0f;
        foreach (ActDefinition a in acts)
        {
            if (a == null) continue;
            a.durationSeconds = Mathf.Max(1f, a.durationSeconds);
            a.targetMultiplier = Mathf.Max(Mathf.Max(0.1f, prev), a.targetMultiplier);
            prev = a.targetMultiplier;
        }
        if (milestones != null) milestones.Sort((x, y) => (y?.secondsLeft ?? 0f).CompareTo(x?.secondsLeft ?? 0f));
    }
}
