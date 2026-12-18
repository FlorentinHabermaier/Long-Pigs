using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Visible condition of a long pig. Derived from LongPigData every frame; there is deliberately
/// no number or meter shown anywhere - the sprite IS the feedback ("show, don't score").
/// Order = priority (later entries win when several apply), except Dead which always wins.
/// </summary>
public enum PigCondition { Normal, Obese, Starved, Sick, Injured, Dead }

/// <summary>
/// Tunables for how pig data maps to visuals and movement. One instance lives on each PenVisuals.
/// </summary>
[Serializable]
public class LongPigVisualSettings
{
    // Starved / obese / sick / market-ready thresholds come from GameConfig.PigBalance (same as the simulation).
    [Header("Condition thresholds (LongPigData)")]
    [Tooltip("Health below which a highly stressed pig reads as injured (fight wounds).")]
    [Range(0f, 1f)] public float injuredBelowHealth = 0.65f;
    [Tooltip("Stress above which low health is read as injury instead of sickness.")]
    [Range(0f, 1f)] public float injuredAboveStress = 0.7f;
    [Tooltip("Stress above which a pig visibly fights / jostles.")]
    [Range(0f, 1f)] public float fightAboveStress = 0.7f;
    [Tooltip("Read conditions from PenSimulation when it holds the pig (same rules as the pen panel), plus the raw thresholds above.")]
    public bool usePenSimulationConditions = true;

    [Header("Size")]
    [Tooltip("Sprite height in world units for a normal pig.")]
    public float baseHeight = 0.8f;
    [Tooltip("Minimum on-screen body height in reference pixels (1080p). Zoomed out, sprites grow up to Max Screen Boost.")]
    public float minBodyPixels = 34f;
    [Tooltip("Minimum on-screen label height in reference pixels (1080p).")]
    public float minLabelPixels = 15f;
    [Range(1f, 3f)] public float maxScreenBoost = 1.8f;
    [Tooltip("Reference weight (kg) that maps to scale 1.")]
    public float referenceWeightKg = 70f;
    [Tooltip("How strongly weight changes the sprite width (0 = not at all).")]
    [Range(0f, 1f)] public float weightToWidth = 0.45f;

    [Header("Movement")]
    public float walkSpeed = 0.45f;
    public Vector2 idleSecondsRange = new Vector2(0.8f, 3.2f);
    public float separationRadius = 0.32f;
    public float separationStrength = 1.4f;

    [Header("Label")]
    public float labelFontSize = 2.6f;
    public float labelHeightOffset = 0.12f;
    [Range(0f, 1f)] public float labelAlphaAct1 = 0.95f;
    [Range(0f, 1f)] public float labelAlphaLater = 0.55f;
    [Tooltip("Labels within this screen distance (pixels) of the mouse are shown at full opacity.")]
    public float hoverRadiusPx = 60f;
    [Tooltip("Seconds a crossed-out name stays visible when names turn into IDs (Act 2).")]
    public float strikeSeconds = 1.6f;

    [Header("Removal")]
    [Tooltip("Seconds a dead body stays visible after being removed from the pen (long enough to see it after a crisis memo closes).")]
    public float corpseLingerSeconds = 6f;
    public float fadeSeconds = 0.45f;
}

/// <summary>
/// Billboard sprite for one long pig. Created and driven by PenVisuals (no own Update),
/// so a pen controls all its pigs in one place. Never has a collider: clicks go to the building.
/// </summary>
public class LongPigView : MonoBehaviour
{
    // ---------------------------------------------------------------- public API

    public LongPigData Data { get; private set; }
    public PigCondition Condition { get; private set; } = PigCondition.Normal;
    public bool IsLeaving { get; private set; }
    public bool IsFinished { get; private set; }

    /// <summary>
    /// Optional hook for other systems (e.g. a crisis) to force a look on a pig by id,
    /// without needing to touch LongPigData. Pass null to clear.
    /// </summary>
    public static void SetForcedCondition(int pigId, PigCondition? condition)
    {
        if (condition.HasValue) forcedConditions[pigId] = condition.Value;
        else forcedConditions.Remove(pigId);
    }

    /// <summary>Maps raw pig data to a visible condition. Public so other systems can reuse the same reading.</summary>
    public static PigCondition Evaluate(LongPigData pig, LongPigVisualSettings s)
    {
        if (pig == null) return PigCondition.Normal;
        if (!pig.Alive) return PigCondition.Dead;
        if (forcedConditions.TryGetValue(pig.Id, out PigCondition forced)) return forced;

        // The simulation's reading (recent injuries, starvation, malnutrition) united with the raw thresholds,
        // so crisis damage written straight into LongPigData shows up as well.
        PenSimulation.Condition sim = PenSimulation.Condition.None;
        if (s.usePenSimulationConditions) PenSimulation.TryGetCondition(pig, out sim);

        PigBalanceConfig b = GameConfig.Instance.PigBalance;
        if ((sim & PenSimulation.Condition.Injured) != 0 || (pig.Health < s.injuredBelowHealth && pig.Stress >= s.injuredAboveStress))
            return PigCondition.Injured;
        if ((sim & PenSimulation.Condition.Sick) != 0 || pig.Health < b.sickHealthThreshold) return PigCondition.Sick;
        if ((sim & (PenSimulation.Condition.Starving | PenSimulation.Condition.Underweight)) != 0
            || (pig.Weight > 0f && pig.Weight < b.underweightKg)) return PigCondition.Starved;
        if ((sim & PenSimulation.Condition.Obese) != 0 || pig.Weight > b.obeseKg) return PigCondition.Obese;
        return PigCondition.Normal;
    }

    /// <summary>Ready for the butcher (alive and at market weight).</summary>
    public static bool IsMarketReady(LongPigData pig, LongPigVisualSettings s)
    {
        if (pig == null || !pig.Alive) return false;
        if (s.usePenSimulationConditions && PenSimulation.TryGetCondition(pig, out PenSimulation.Condition c))
            return (c & PenSimulation.Condition.MarketReady) != 0;
        return pig.Weight >= PenSimulation.MarketWeightOf(Pen.FindPenOf(pig));
    }

    // ---------------------------------------------------------------- internals

    private static readonly Dictionary<int, PigCondition> forcedConditions = new Dictionary<int, PigCondition>();
    private static readonly char[] glitchChars = { '#', '0', '1', '?', '_', '/' };

    private PenVisuals owner;
    private LongPigVisualSettings settings;

    private Transform bodyRoot;
    private SpriteRenderer body;      // billboard sprite (null when the 3D model is used)
    private LongPigModel model3D;     // stylised 3D long pig (null = sprite fallback)
    private float fade3D = 1f;        // 3D models shrink away instead of fading (opaque materials)
    private float turn3D;             // 3D models turn a little towards where they walk
    private SpriteRenderer shadow;
    private TextMeshPro label;

    private Vector3 target;
    private float idleTimer;
    private float walkPhase;
    private float facing = 1f;
    private float punch;            // 0..1 scale pop when condition changes / spawns
    private float fightFlash;       // 0..1 red flash while fighting
    private float lungeCooldown;
    private float leaveTimer;
    private float leaveDuration;
    private float strikeTimer;
    private string struckName;
    private int lastAct = -1;
    private float glitchTimer;
    private bool glitchShowsName;
    private float spawnAge;
    private Color baseTint = Color.white;
    private float labelBaseAlpha = 1f;
    private float labelBaseSize = 1f;
    private float screenBoost = 1f;
    private bool marketReady;
    private float shadowAlpha = ShadowAlpha;

    private const float ShadowAlpha = 0.35f;
    private static readonly Color ShadowColor = new Color(0.08f, 0.1f, 0.16f, ShadowAlpha);
    private static readonly Color ReadyShadowColor = new Color(0.98f, 0.82f, 0.32f, 0.7f);
    private static readonly Color ReadyLabelColor = new Color(1f, 0.86f, 0.45f, 1f);
    private static readonly Dictionary<Material, Material> outlineMaterials = new Dictionary<Material, Material>();

    public Vector3 Position => transform.position;

    public void Init(PenVisuals pen, LongPigData data, LongPigVisualSettings s, Vector3 startPos)
    {
        owner = pen;
        Data = data;
        settings = s;
        transform.position = startPos;
        target = startPos;
        idleTimer = UnityEngine.Random.Range(0f, s.idleSecondsRange.y);
        walkPhase = UnityEngine.Random.value * 10f;
        facing = UnityEngine.Random.value < 0.5f ? -1f : 1f;
        punch = 1f;

        BuildHierarchy();
        Condition = Evaluate(data, s);
        ApplyConditionLook(true);
        RefreshLabel(owner.VisibleAct, true);
    }

    private void BuildHierarchy()
    {
        // Shadow lies flat on the ground: anchors the billboard to the 3D floor and keeps it readable.
        var shadowGo = new GameObject("Shadow");
        shadowGo.transform.SetParent(transform, false);
        shadowGo.transform.localPosition = new Vector3(0f, 0.01f, 0f);
        shadowGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        shadow = shadowGo.AddComponent<SpriteRenderer>();
        shadow.sprite = PigSpriteLibrary.Shadow;
        shadow.color = ShadowColor;
        shadowGo.transform.localScale = Vector3.one * settings.baseHeight * 0.9f;

        var bodyGo = new GameObject("Body");
        bodyGo.transform.SetParent(transform, false);
        bodyRoot = bodyGo.transform;
        // Stylised 3D model when Resources/Models/LongPig is there, else the billboard sprite.
        model3D = LongPigModel.TryCreate(bodyRoot);
        if (model3D == null)
        {
            body = bodyGo.AddComponent<SpriteRenderer>();
            if (owner.SpriteMaterial != null) body.sharedMaterial = owner.SpriteMaterial;
            body.sortingOrder = 1;
        }

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(transform, false);
        label = labelGo.AddComponent<TextMeshPro>();
        if (owner.LabelFont != null) label.font = owner.LabelFont;
        label.fontSize = settings.labelFontSize;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.richText = true;
        label.rectTransform.sizeDelta = new Vector2(3f, 0.4f);
        label.sortingOrder = 5;
        label.raycastTarget = false;
        label.fontStyle = FontStyles.Bold;
        ApplyOutlineMaterial(label);
    }

    /// <summary>One shared outlined copy of the label font material, so names stay readable on any ground colour.</summary>
    private static void ApplyOutlineMaterial(TMP_Text t)
    {
        Material src = t.fontSharedMaterial;
        if (src == null) return;
        if (!outlineMaterials.TryGetValue(src, out Material m) || m == null)
        {
            m = new Material(src) { name = src.name + " (pig label outline)", hideFlags = HideFlags.DontSave };
            m.EnableKeyword(ShaderUtilities.Keyword_Outline);
            if (m.HasProperty(ShaderUtilities.ID_OutlineWidth)) m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.22f);
            if (m.HasProperty(ShaderUtilities.ID_OutlineColor)) m.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.12f, 0.14f, 0.2f, 1f));
            if (m.HasProperty(ShaderUtilities.ID_FaceDilate)) m.SetFloat(ShaderUtilities.ID_FaceDilate, 0.1f);
            outlineMaterials[src] = m;
        }
        t.fontSharedMaterial = m;
    }

    /// <summary>
    /// Factor that keeps something of <paramref name="worldHeight"/> at least <paramref name="minRefPixels"/> tall
    /// on a 1080p-equivalent screen (perspective or orthographic camera). 1 = already big enough.
    /// </summary>
    public static float ScreenBoost(Camera cam, Vector3 pos, float worldHeight, float minRefPixels, float maxBoost)
    {
        if (cam == null || worldHeight <= 0f || minRefPixels <= 0f) return 1f;
        float viewHeight;
        if (cam.orthographic) viewHeight = 2f * cam.orthographicSize;
        else
        {
            float d = Vector3.Dot(pos - cam.transform.position, cam.transform.forward);
            if (d <= 0.01f) return 1f;
            viewHeight = 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        }
        if (viewHeight <= 0f) return 1f;
        float refPixels = worldHeight / viewHeight * 1080f;
        return refPixels >= minRefPixels ? 1f : Mathf.Min(maxBoost, minRefPixels / refPixels);
    }

    /// <summary>Called by PenVisuals once per frame.</summary>
    public void Tick(float dt, Bounds area, float groundY, float crowding, IReadOnlyList<LongPigView> neighbours, Camera cam, Vector2 mouseScreen, bool hasMouse)
    {
        if (IsFinished) return;
        spawnAge += dt;

        // ---- condition (re-read every frame: the simulation owns the data, we only show it)
        if (!IsLeaving)
        {
            PigCondition now = Evaluate(Data, settings);
            if (now != Condition)
            {
                Condition = now;
                punch = 1f;     // visible "something just happened to this one"
                ApplyConditionLook(false);
            }
        }

        // ---- movement
        if (IsLeaving) TickLeaving(dt);
        else if (Condition != PigCondition.Dead) TickWander(dt, area, groundY, crowding, neighbours);

        // ---- animation & label
        Animate(dt, cam);
        RefreshLabel(owner.VisibleAct, false);
        TickLabel(dt, cam, mouseScreen, hasMouse);
    }

    // ---------------------------------------------------------------- movement

    private float SpeedFactor()
    {
        switch (Condition)
        {
            case PigCondition.Obese: return 0.45f;
            case PigCondition.Starved: return 0.8f;
            case PigCondition.Sick: return 0.35f;
            case PigCondition.Injured: return 0.5f;
            case PigCondition.Dead: return 0f;
            default: return 1f;
        }
    }

    private bool IsFighting => Data != null && Data.Alive && Data.Stress >= settings.fightAboveStress;

    private void TickWander(float dt, Bounds area, float groundY, float crowding, IReadOnlyList<LongPigView> neighbours)
    {
        Vector3 pos = transform.position;
        Vector3 velocity = Vector3.zero;

        Vector3 toTarget = target - pos;
        toTarget.y = 0f;
        bool arrived = toTarget.sqrMagnitude < 0.0025f;

        if (arrived)
        {
            idleTimer -= dt;
            if (idleTimer <= 0f) PickTarget(area, crowding);
        }
        else
        {
            float speed = settings.walkSpeed * SpeedFactor();
            // Crowded pens: everyone shuffles restlessly but gets nowhere fast.
            speed *= Mathf.Lerp(1f, 0.6f, Mathf.Clamp01(crowding - 0.6f));
            if (IsFighting) speed *= 1.8f;
            velocity = toTarget.normalized * speed;
        }

        // Separation keeps sprites readable; in an overcrowded pen it visibly fails.
        Vector3 push = Vector3.zero;
        float r = settings.separationRadius;
        for (int i = 0; i < neighbours.Count; i++)
        {
            LongPigView other = neighbours[i];
            if (other == this || other.IsLeaving) continue;
            Vector3 d = pos - other.Position;
            d.y = 0f;
            float m = d.magnitude;
            if (m >= r) continue;
            if (m < 0.0001f) d = new Vector3(UnityEngine.Random.Range(-1f, 1f), 0f, UnityEngine.Random.Range(-1f, 1f));
            push += d.normalized * (1f - m / r);
        }
        velocity += push * settings.separationStrength * settings.walkSpeed;

        // Fighting: lunge at the closest neighbour now and then; both flash.
        lungeCooldown -= dt;
        if (IsFighting && lungeCooldown <= 0f && neighbours.Count > 1)
        {
            LongPigView closest = null;
            float best = float.MaxValue;
            for (int i = 0; i < neighbours.Count; i++)
            {
                LongPigView o = neighbours[i];
                if (o == this || o.IsLeaving || o.Condition == PigCondition.Dead) continue;
                float sq = (o.Position - pos).sqrMagnitude;
                if (sq < best) { best = sq; closest = o; }
            }
            if (closest != null)
            {
                target = closest.Position;
                idleTimer = 0.2f;
                fightFlash = 1f;
                closest.fightFlash = Mathf.Max(closest.fightFlash, 0.8f);
            }
            lungeCooldown = UnityEngine.Random.Range(1.2f, 2.6f);
        }

        pos += velocity * dt;
        pos.x = Mathf.Clamp(pos.x, area.min.x, area.max.x);
        pos.z = Mathf.Clamp(pos.z, area.min.z, area.max.z);
        pos.y = groundY;
        transform.position = pos;

        if (Mathf.Abs(velocity.x) > 0.02f) facing = Mathf.Sign(velocity.x);
        if (velocity.sqrMagnitude > 0.0004f) walkPhase += dt * (6f + 6f * SpeedFactor());
    }

    private void PickTarget(Bounds area, float crowding)
    {
        // Short hops in crowded pens, long strolls when there is room.
        float range = Mathf.Lerp(Mathf.Max(area.extents.x, area.extents.z), 0.25f, Mathf.Clamp01(crowding));
        Vector3 p = transform.position + new Vector3(UnityEngine.Random.Range(-range, range), 0f, UnityEngine.Random.Range(-range, range));
        p.x = Mathf.Clamp(p.x, area.min.x, area.max.x);
        p.z = Mathf.Clamp(p.z, area.min.z, area.max.z);
        target = p;

        float idleScale = Condition == PigCondition.Sick || Condition == PigCondition.Obese ? 1.8f : 1f;
        if (Condition == PigCondition.Starved) idleScale = 0.5f; // restless, searching for food
        idleTimer = UnityEngine.Random.Range(settings.idleSecondsRange.x, settings.idleSecondsRange.y) * idleScale;
    }

    /// <summary>Snap back inside a moved/resized pen area.</summary>
    public void Confine(Bounds area, float groundY)
    {
        Vector3 p = transform.position;
        p.x = Mathf.Clamp(p.x, area.min.x, area.max.x);
        p.z = Mathf.Clamp(p.z, area.min.z, area.max.z);
        p.y = groundY;
        transform.position = p;
        target = p;
    }

    // ---------------------------------------------------------------- removal

    /// <summary>The pig left the pen (butcher, culled, died and was removed). Plays an exit and then self-destroys.</summary>
    public void BeginLeave()
    {
        if (IsLeaving) return;
        IsLeaving = true;
        bool dead = Data == null || !Data.Alive || owner.WasReportedDead(Data);
        if (dead && Condition != PigCondition.Dead)
        {
            Condition = PigCondition.Dead;
            ApplyConditionLook(false);
        }
        leaveDuration = (dead ? settings.corpseLingerSeconds : 0f) + settings.fadeSeconds;
        leaveTimer = leaveDuration;
    }

    private void TickLeaving(float dt)
    {
        leaveTimer -= dt;
        float fadeT = Mathf.Clamp01(leaveTimer / Mathf.Max(0.01f, settings.fadeSeconds));
        SetAlpha(fadeT);
        if (leaveTimer <= 0f)
        {
            IsFinished = true;
            Destroy(gameObject);
        }
    }

    private void SetAlpha(float a)
    {
        if (body != null) { Color c = body.color; c.a = baseTint.a * a; body.color = c; }
        else fade3D = a;
        Color sc = shadow.color; sc.a = shadowAlpha * a; shadow.color = sc;
        label.alpha = Mathf.Min(label.alpha, a);
    }

    // ---------------------------------------------------------------- look

    private void ApplyConditionLook(bool initial)
    {
        if (model3D != null)
        {
            model3D.SetCondition(Condition);
            return;
        }
        Sprite s = owner.GetSprite(Condition);
        body.sprite = s;
        // Tints are strong enough to read from the default camera; silhouettes carry the condition too (colour-blind safe).
        switch (Condition)
        {
            case PigCondition.Sick: baseTint = new Color(0.72f, 0.92f, 0.58f, 1f); break;
            case PigCondition.Starved: baseTint = new Color(0.78f, 0.8f, 0.92f, 1f); break;
            case PigCondition.Injured: baseTint = new Color(1f, 0.68f, 0.66f, 1f); break;
            case PigCondition.Obese: baseTint = new Color(1f, 0.9f, 0.8f, 1f); break;
            case PigCondition.Dead: baseTint = new Color(0.52f, 0.54f, 0.6f, 1f); break;
            default: baseTint = Color.white; break;
        }
        // When a custom sprite set has no dedicated sprite, the tint carries the condition.
        if (owner.NeedsTintFallback(Condition)) baseTint *= PigSpriteLibrary.FallbackTint(Condition);
        if (!IsLeaving) body.color = baseTint;
        if (initial) body.color = baseTint;
    }

    private void Animate(float dt, Camera cam)
    {
        punch = Mathf.MoveTowards(punch, 0f, dt * 3f);
        fightFlash = Mathf.MoveTowards(fightFlash, 0f, dt * 2.5f);

        float weightScale = 1f;
        if (Data != null && Data.Weight > 0f && settings.referenceWeightKg > 0f)
            weightScale = Mathf.Clamp(Data.Weight / settings.referenceWeightKg, 0.6f, 1.8f);
        float width = Mathf.Lerp(1f, weightScale, settings.weightToWidth);
        float height = Mathf.Lerp(1f, Mathf.Sqrt(weightScale), settings.weightToWidth * 0.5f);

        // Spawn pop-in
        float spawnT = Mathf.Clamp01(spawnAge / 0.25f);
        float pop = 1f + 0.18f * Mathf.Sin(punch * Mathf.PI);

        // Walk bob / squash. Injured pigs limp (uneven bob), sick pigs shiver.
        float bob = 0f, squash = 0f, shake = 0f;
        if (Condition != PigCondition.Dead)
        {
            float s = Mathf.Sin(walkPhase);
            bob = Mathf.Abs(s) * 0.035f;
            if (Condition == PigCondition.Injured) bob *= (s > 0f ? 1.6f : 0.3f);
            squash = s * 0.04f;
            if (Condition == PigCondition.Sick) shake = Mathf.Sin(Time.time * 47f + walkPhase) * 0.012f;
            if (IsFighting) shake += Mathf.Sin(Time.time * 61f + walkPhase) * 0.02f;
        }

        screenBoost = ScreenBoost(cam, transform.position, settings.baseHeight, settings.minBodyPixels, settings.maxScreenBoost);
        float h = settings.baseHeight * screenBoost;
        if (model3D != null)
        {
            Animate3D(dt, cam, h, width, height, pop, squash, bob, shake, spawnT);
            return;
        }
        bodyRoot.localScale = new Vector3(h * width * pop * (1f - squash) * facing, h * height * pop * (1f + squash), h) * spawnT;

        // Billboard: face the camera, stand on the ground. Dead pigs lie on their side.
        if (cam != null)
        {
            Quaternion face = cam.transform.rotation;
            if (Condition == PigCondition.Dead) face *= Quaternion.Euler(0f, 0f, 90f * facing);
            bodyRoot.rotation = face;
        }
        bodyRoot.localPosition = new Vector3(shake, bob + (Condition == PigCondition.Dead ? h * 0.15f : 0f), 0f);

        if (!IsLeaving)
        {
            Color c = Color.Lerp(baseTint, new Color(1f, 0.55f, 0.5f, 1f), fightFlash * 0.6f);
            body.color = c;
        }
        AnimateShadow(h, width, spawnT);
    }

    /// <summary>
    /// The 3D long pig: stands upright (no billboard tilt), faces the camera's yaw and turns a little towards its
    /// walking direction; same scale pop / squash / bob / limp / shiver as the sprite. Dead pigs lie on their side.
    /// Leaving pigs shrink away (opaque materials cannot fade).
    /// </summary>
    private void Animate3D(float dt, Camera cam, float h, float width, float height, float pop, float squash, float bob, float shake, float spawnT)
    {
        float k = spawnT * fade3D;
        float wide = h * width * pop * (1f - squash);
        bodyRoot.localScale = new Vector3(wide, h * height * pop * (1f + squash), wide) * k;

        float yaw = cam != null ? cam.transform.eulerAngles.y : 0f;
        bool dead = Condition == PigCondition.Dead;
        turn3D = Mathf.MoveTowards(turn3D, dead ? 0f : -facing * 25f, dt * 160f);
        Quaternion face = Quaternion.Euler(0f, yaw + turn3D, 0f);
        if (dead) face *= Quaternion.Euler(0f, 0f, 90f * facing);
        bodyRoot.rotation = face;
        bodyRoot.localPosition = new Vector3(shake, bob + (dead ? h * 0.15f * k : 0f), 0f);

        if (!IsLeaving) model3D.SetFlash(fightFlash * 0.6f);
        AnimateShadow(h, width, spawnT * fade3D);
    }

    private void AnimateShadow(float h, float width, float spawnT)
    {
        shadow.transform.localScale = new Vector3(h * 0.9f * width, h * 0.9f * width, 1f) * spawnT * (marketReady ? 1.25f : 1f);

        // Ready for the butcher: a warm ring under the feet (the farm's "ready" colour, never a number).
        bool ready = !IsLeaving && IsMarketReady(Data, settings);
        if (ready != marketReady)
        {
            marketReady = ready;
            shadowAlpha = ready ? ReadyShadowColor.a : ShadowAlpha;
            shadow.color = ready ? ReadyShadowColor : ShadowColor;
        }
    }

    // ---------------------------------------------------------------- label

    private void RefreshLabel(int act, bool initial)
    {
        if (act == lastAct) return;
        int prev = lastAct;
        lastAct = act;

        // Names -> IDs. The first time it happens to a pig we can see, the name is struck out first.
        if (!initial && prev == 1 && act >= 2 && !string.IsNullOrEmpty(Data.Name))
        {
            struckName = Data.Name;
            strikeTimer = settings.strikeSeconds;
        }
        else
        {
            strikeTimer = 0f;
        }
        labelBaseAlpha = act <= 1 ? settings.labelAlphaAct1 : settings.labelAlphaLater;
        labelBaseSize = act <= 1 ? settings.labelFontSize : settings.labelFontSize * 0.85f;
        label.fontSize = labelBaseSize;
        label.text = LabelText(act);
    }

    public static string FormatId(int id) => LongPigNames.FormatId(Mathf.Abs(id));

    private string LabelText(int act)
    {
        if (act <= 1 && !string.IsNullOrEmpty(Data.Name)) return Data.Name;
        return FormatId(Data.Id);
    }

    private void TickLabel(float dt, Camera cam, Vector2 mouseScreen, bool hasMouse)
    {
        Vector3 top = transform.position + Vector3.up * (settings.baseHeight * screenBoost + settings.labelHeightOffset);
        label.transform.position = top;
        if (cam != null) label.transform.rotation = cam.transform.rotation;

        // TMP world text: ~0.1 world units per point. Grow the label when zoomed out so it stays legible.
        float labelWorld = labelBaseSize * 0.1f;
        float boost = ScreenBoost(cam, top, labelWorld, settings.minLabelPixels, settings.maxScreenBoost * 1.5f);
        float size = labelBaseSize * boost;
        if (Mathf.Abs(label.fontSize - size) > size * 0.03f) label.fontSize = size;

        string text = LabelText(lastAct);

        if (strikeTimer > 0f)
        {
            strikeTimer -= dt;
            text = strikeTimer > settings.strikeSeconds * 0.35f
                ? "<s>" + struckName + "</s>"
                : "<s>" + struckName + "</s> " + FormatId(Data.Id);
        }
        else if (lastAct >= 3 && Condition != PigCondition.Dead)
        {
            // Act 3: the system frays - IDs flicker now and then.
            glitchTimer -= dt;
            if (glitchTimer <= 0f)
            {
                glitchTimer = UnityEngine.Random.Range(2f, 7f);
                glitchShowsName = UnityEngine.Random.value < 0.35f;
            }
            else if (glitchTimer < 0.14f && !string.IsNullOrEmpty(Data.Name) && glitchShowsName)
            {
                // The real name bleeds through for a split second.
                text = Data.Name;
            }
            else if (glitchTimer < 0.09f && text.Length > 1)
            {
                char[] chars = text.ToCharArray();
                int i = UnityEngine.Random.Range(1, chars.Length);
                chars[i] = glitchChars[UnityEngine.Random.Range(0, glitchChars.Length)];
                text = new string(chars);
            }
        }
        if (label.text != text) label.text = text;

        float alpha = labelBaseAlpha;
        if (Condition == PigCondition.Dead) alpha *= 0.6f;
        if (hasMouse && cam != null)
        {
            Vector3 sp = cam.WorldToScreenPoint(transform.position);
            if (sp.z > 0f && Vector2.Distance(mouseScreen, sp) < settings.hoverRadiusPx) alpha = 1f;
        }
        if (IsLeaving) alpha *= Mathf.Clamp01(leaveTimer / Mathf.Max(0.01f, settings.fadeSeconds));
        label.alpha = alpha;
        Color lc = Condition == PigCondition.Dead ? new Color(0.75f, 0.76f, 0.8f)
                 : marketReady ? ReadyLabelColor : new Color(0.97f, 0.95f, 0.92f);
        lc.a = alpha;
        label.color = lc;
    }
}

/// <summary>
/// Procedural placeholder pixel sprites (one per condition) so the task works without art.
/// Pale figure, greyish-blue outline; differences are in silhouette, not only in colour,
/// so conditions stay readable for colour-blind players.
/// </summary>
public static class PigSpriteLibrary
{
    private const int W = 16, H = 24;
    private static readonly Dictionary<PigCondition, Sprite> cache = new Dictionary<PigCondition, Sprite>();
    private static Sprite shadow;

    private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);
    private static readonly Color Outline = new Color(0.22f, 0.24f, 0.32f, 1f);
    private static readonly Color Skin = new Color(0.9f, 0.76f, 0.74f, 1f);
    private static readonly Color SkinShade = new Color(0.78f, 0.62f, 0.64f, 1f);
    private static readonly Color SickSkin = new Color(0.74f, 0.78f, 0.6f, 1f);
    private static readonly Color SickSpot = new Color(0.52f, 0.6f, 0.36f, 1f);
    private static readonly Color Wound = new Color(0.58f, 0.12f, 0.14f, 1f);
    private static readonly Color Rib = new Color(0.62f, 0.5f, 0.55f, 1f);
    private static readonly Color Tag = new Color(0.95f, 0.82f, 0.3f, 1f);

    public static Color FallbackTint(PigCondition c)
    {
        switch (c)
        {
            case PigCondition.Sick: return new Color(0.8f, 0.95f, 0.7f, 1f);
            case PigCondition.Injured: return new Color(1f, 0.75f, 0.75f, 1f);
            case PigCondition.Starved: return new Color(0.85f, 0.85f, 0.9f, 1f);
            case PigCondition.Obese: return new Color(1f, 0.92f, 0.88f, 1f);
            default: return Color.white;
        }
    }

    public static Sprite Get(PigCondition c)
    {
        if (cache.TryGetValue(c, out Sprite s) && s != null) return s;
        s = Build(c);
        cache[c] = s;
        return s;
    }

    public static Sprite Shadow
    {
        get
        {
            if (shadow != null) return shadow;
            const int S = 16;
            var tex = NewTexture(S, S);
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = (x + 0.5f - S / 2f) / (S / 2f), dy = (y + 0.5f - S / 2f) / (S / 4f);
                    px[y * S + x] = dx * dx + dy * dy <= 1f ? Color.white : Clear;
                }
            tex.SetPixels(px);
            tex.Apply();
            shadow = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
            return shadow;
        }
    }

    private static Texture2D NewTexture(int w, int h)
    {
        return new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "LongPigPlaceholder"
        };
    }

    private static Sprite Build(PigCondition c)
    {
        var px = new Color[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = Clear;

        // Body widths per condition (half-width of the torso in pixels).
        int torsoHalf = 3, legGap = 1, armOut = 1;
        switch (c)
        {
            case PigCondition.Starved: torsoHalf = 2; armOut = 1; break;
            case PigCondition.Obese: torsoHalf = 5; armOut = 0; break;
        }
        Color skin = c == PigCondition.Sick ? SickSkin : Skin;
        int cx = W / 2;

        // Legs (y 0..6)
        for (int y = 1; y <= 6; y++)
        {
            int lw = c == PigCondition.Obese ? 2 : (c == PigCondition.Starved ? 1 : 1);
            for (int x = cx - legGap - lw; x < cx - legGap; x++) Put(px, x, y, SkinShade);
            for (int x = cx + legGap; x < cx + legGap + lw; x++) Put(px, x, y, SkinShade);
        }
        // Torso (y 7..15), belly bulge for obese
        for (int y = 7; y <= 15; y++)
        {
            int half = torsoHalf;
            if (c == PigCondition.Obese && y >= 8 && y <= 12) half += 1;
            for (int x = cx - half; x < cx + half; x++) Put(px, x, y, skin);
        }
        // Arms
        for (int y = 9; y <= 14; y++)
        {
            Put(px, cx - torsoHalf - armOut, y, SkinShade);
            Put(px, cx + torsoHalf + armOut - 1, y, SkinShade);
        }
        // Head (y 16..22)
        int headHalf = c == PigCondition.Obese ? 3 : (c == PigCondition.Starved ? 2 : 3);
        for (int y = 16; y <= 22; y++)
        {
            int half = (y == 16 || y == 22) ? headHalf - 1 : headHalf;
            for (int x = cx - half; x < cx + half; x++) Put(px, x, y, skin);
        }
        // Ear tag (yellow livestock tag): the one cheerful colour on a body.
        Put(px, cx + headHalf, 20, Tag);
        Put(px, cx + headHalf, 19, Tag);
        // Eyes
        Color eye = Outline;
        Put(px, cx - 2, 19, eye);
        Put(px, cx + 1, 19, eye);

        switch (c)
        {
            case PigCondition.Starved:
                for (int y = 9; y <= 13; y += 2)
                    for (int x = cx - torsoHalf; x < cx + torsoHalf; x++) Put(px, x, y, Rib);
                // hollow eyes
                Put(px, cx - 2, 18, SkinShade); Put(px, cx + 1, 18, SkinShade);
                break;
            case PigCondition.Sick:
                Put(px, cx - 2, 12, SickSpot); Put(px, cx + 1, 10, SickSpot);
                Put(px, cx, 14, SickSpot); Put(px, cx + 1, 21, SickSpot);
                Put(px, cx - 2, 18, SickSpot); Put(px, cx + 1, 18, SickSpot); // dark circles
                break;
            case PigCondition.Injured:
                Put(px, cx - 2, 11, Wound); Put(px, cx - 1, 12, Wound); Put(px, cx, 13, Wound);
                Put(px, cx + 1, 9, Wound); Put(px, cx - 1, 21, Wound); Put(px, cx - 2, 4, Wound);
                break;
            case PigCondition.Dead:
                // X eyes
                Put(px, cx - 2, 19, Clear); Put(px, cx + 1, 19, Clear);
                Put(px, cx - 3, 20, Outline); Put(px, cx - 2, 19, Outline); Put(px, cx - 3, 18, Outline);
                Put(px, cx + 1, 20, Outline); Put(px, cx + 2, 19, Outline); Put(px, cx + 1, 18, Outline);
                break;
        }

        AddOutline(px);
        var tex = NewTexture(W, H);
        tex.SetPixels(px);
        tex.Apply();
        // Pivot at the feet so the sprite stands on the ground.
        return Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0f), H);
    }

    private static void Put(Color[] px, int x, int y, Color c)
    {
        if (x < 0 || y < 0 || x >= W || y >= H) return;
        px[y * W + x] = c;
    }

    private static void AddOutline(Color[] px)
    {
        var copy = (Color[])px.Clone();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (copy[y * W + x].a > 0f) continue;
                bool edge = false;
                for (int dy = -1; dy <= 1 && !edge; dy++)
                    for (int dx = -1; dx <= 1 && !edge; dx++)
                    {
                        if (dx == 0 && dy == 0 || Mathf.Abs(dx) + Mathf.Abs(dy) > 1) continue;
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                        if (copy[ny * W + nx].a > 0f) edge = true;
                    }
                if (edge) px[y * W + x] = Outline;
            }
    }
}
