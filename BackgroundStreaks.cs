using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Sends a streak of color shooting through the swirl background (Custom/BalatrSwirl shader) every time a
/// score event plays - green for points, red for mult, and so on for every effect type (see Styles).
/// By default every streak spirals out from the swirl's center along its arms, turning with the clouds
/// (see Origin, and the material's Follow Swirl Arms).
///
/// Setup: put this on the background object (the one whose Image or Renderer uses the BalatrSwirl
/// material) and drag your ScoreFXPlayer into Score FX. Streak look (speed, length, width, glow...) is
/// tuned on the material itself, under "Streaks".
///
/// Other code can fire streaks too: BackgroundStreaks.Instance?.Spawn(Color.cyan, new Vector2(0.5f, 0.5f));
/// </summary>
public class BackgroundStreaks : MonoBehaviour
{
    private const int MaxStreaks = 16; // must match MAX_STREAKS in the shader

    public static BackgroundStreaks Instance { get; private set; }

    [Header("Hook-up")]
    [Tooltip("Streaks fire whenever this plays a score event, in sync with the popup and sound.")]
    public ScoreFXPlayer scoreFX;
    [Tooltip("The background's UI Image/RawImage. Found automatically on this object if empty.")]
    public Graphic targetGraphic;
    [Tooltip("Or: the background's MeshRenderer/SpriteRenderer, if it isn't UI. Found automatically if empty.")]
    public Renderer targetRenderer;

    /// <summary>How one kind of score event looks as a streak.</summary>
    [System.Serializable]
    public class Style
    {
        public ScoreEvent.Kind kind;
        public bool enabled = true;
        public Color color = Color.white;
        [Tooltip("Brightness. 1 = normal.")]
        [Range(0f, 3f)] public float strength = 1f;
        [Tooltip("Thickness. 1 = the material's Streak Width.")]
        [Range(0.2f, 4f)] public float width = 1f;
    }

    [Header("Colors per effect")]
    public List<Style> styles = new List<Style>
    {
        new Style { kind = ScoreEvent.Kind.Points,               color = new Color(0.30f, 1.00f, 0.40f) },                    // green
        new Style { kind = ScoreEvent.Kind.Mult,                 color = new Color(1.00f, 0.25f, 0.25f) },                    // red
        new Style { kind = ScoreEvent.Kind.XMult,                color = new Color(1.00f, 0.20f, 0.80f), strength = 1.4f, width = 1.6f }, // hot pink
        new Style { kind = ScoreEvent.Kind.Buff,                 color = new Color(1.00f, 0.85f, 0.30f) },                    // gold
        new Style { kind = ScoreEvent.Kind.AddedToDeck,          color = new Color(1.00f, 1.00f, 1.00f), width = 1.4f },     // white
        new Style { kind = ScoreEvent.Kind.Deleted,              color = new Color(0.55f, 0.55f, 0.60f) },                    // gray
        new Style { kind = ScoreEvent.Kind.BeltSizeIncreased,    color = new Color(0.30f, 0.90f, 0.90f), width = 1.4f },     // cyan
        new Style { kind = ScoreEvent.Kind.RetriggerAll,         color = new Color(1.00f, 0.60f, 0.20f), strength = 1.3f, width = 2f }, // orange
        new Style { kind = ScoreEvent.Kind.CupCapacityIncreased, color = new Color(0.40f, 1.00f, 0.80f), width = 1.4f },     // mint
        new Style { kind = ScoreEvent.Kind.ComboLevelUp,         color = new Color(0.75f, 0.40f, 1.00f), strength = 1.3f, width = 1.6f }, // purple
        new Style { kind = ScoreEvent.Kind.HeatReduced,          color = new Color(0.55f, 0.80f, 1.00f) },                    // icy blue
        new Style { kind = ScoreEvent.Kind.AttemptAdded,         color = new Color(0.40f, 0.60f, 1.00f), width = 1.4f },     // blue
        new Style { kind = ScoreEvent.Kind.Upgrade,              color = new Color(1.00f, 0.70f, 0.20f), width = 1.4f },     // amber
    };
    [Tooltip("Used for any event kind missing from the list above (e.g. one added to the game later).")]
    public Color fallbackColor = Color.white;

    [Header("Combos and retriggers")]
    [Tooltip("Give combo bonuses their own color instead of their kind's color.")]
    public bool comboUsesOwnColor = true;
    public Color comboColor = new Color(0.75f, 0.40f, 1.00f);
    [Tooltip("Brightness multiplier for retrigger fires, so a pile of retriggers doesn't drown out everything else.")]
    [Range(0f, 2f)] public float retriggerStrength = 0.7f;

    public enum OriginMode
    {
        SwirlCenter, // every streak spirals out from the middle of the swirl
        Card,        // starts at the card that caused it (assumes the background fills the screen)
        Fixed        // always starts at Fixed Origin
    }

    [Header("Where streaks start and go")]
    public OriginMode origin = OriginMode.SwirlCenter;
    [Tooltip("The swirl's center, 0-1 across the background. The shader's swirl is centered at 0.5, 0.5.")]
    public Vector2 swirlCenter = new Vector2(0.5f, 0.5f);
    [Tooltip("Fixed mode, and Card mode when an event has no card: where streaks start (0-1 across the background).")]
    public Vector2 fixedOrigin = new Vector2(0.5f, 0.35f);
    [Tooltip("Swirl Center mode: each streak leaves at the golden angle (137.5 degrees) from the last one, so " +
             "they fan out evenly all the way around instead of clumping. Off = fully random directions.")]
    public bool spreadEvenly = true;
    [Tooltip("Random spread added to each streak's direction, in degrees.")]
    [Range(0f, 180f)] public float directionSpread = 20f;
    [Tooltip("How much streaks bend when the material's Follow Swirl Arms is below 1. Same direction as the swirl's Twist.")]
    [Range(0f, 4f)] public float curl = 1.2f;

    private Material _material;
    private readonly Vector4[] _a = new Vector4[MaxStreaks];
    private readonly Vector4[] _b = new Vector4[MaxStreaks];
    private readonly Vector4[] _c = new Vector4[MaxStreaks];
    private int _next;
    private float _lastAngle;
    private bool _dirty = true;
    private Dictionary<ScoreEvent.Kind, Style> _lookup;

    private static readonly int StreakA = Shader.PropertyToID("_StreakA");
    private static readonly int StreakB = Shader.PropertyToID("_StreakB");
    private static readonly int StreakC = Shader.PropertyToID("_StreakC");
    private static readonly int StreakTime = Shader.PropertyToID("_StreakTime");
    private static readonly int StreakAspect = Shader.PropertyToID("_StreakAspect");
    private static readonly int Twist = Shader.PropertyToID("_Twist");

    private void Awake()
    {
        Instance = this;
        if (targetGraphic == null) targetGraphic = GetComponent<Graphic>();
        if (targetRenderer == null) targetRenderer = GetComponent<Renderer>();

        // Work on a copy of the material so streaks never get saved into the material asset.
        if (targetGraphic != null && targetGraphic.material != null)
        {
            _material = new Material(targetGraphic.material);
            targetGraphic.material = _material;
        }
        else if (targetRenderer != null)
        {
            _material = targetRenderer.material; // Unity already makes a per-object copy here
        }

        if (_material == null)
            Debug.LogWarning("[BackgroundStreaks] No Image/Renderer with a material found - streaks won't show.", this);
    }

    private void OnEnable()
    {
        if (scoreFX != null) scoreFX.EventPlayed += OnEventPlayed;
    }

    private void OnDisable()
    {
        if (scoreFX != null) scoreFX.EventPlayed -= OnEventPlayed;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_material != null && targetGraphic != null) Destroy(_material);
    }

    private void OnValidate() => _lookup = null; // rebuild after editing Styles

    private void Update()
    {
        if (_material == null) return;

        _material.SetFloat(StreakTime, Time.time);
        _material.SetFloat(StreakAspect, Aspect());

        if (_dirty)
        {
            // Always send all 16 - Unity fixes an array's size the first time it's set.
            _material.SetVectorArray(StreakA, _a);
            _material.SetVectorArray(StreakB, _b);
            _material.SetVectorArray(StreakC, _c);
            _dirty = false;
        }
    }

    private void OnEventPlayed(ScoreEvent ev)
    {
        var style = StyleFor(ev.kind);
        if (style != null && !style.enabled) return;

        Color color = ev.isCombo && comboUsesOwnColor ? comboColor : style != null ? style.color : fallbackColor;
        float strength = (style != null ? style.strength : 1f) * (ev.isRetrigger ? retriggerStrength : 1f);
        float width = style != null ? style.width : 1f;

        Vector2 start = origin == OriginMode.SwirlCenter ? swirlCenter
                      : origin == OriginMode.Card && ev.anchor != null ? ViewportPointOf(ev.anchor)
                      : fixedOrigin;
        Spawn(color, start, strength, width);
    }

    /// <summary>
    /// Fires one streak. start is 0-1 across the background (0,0 = bottom-left). It shoots away from the
    /// swirl's center; one starting right at the center fans out around it (see Spread Evenly).
    /// </summary>
    public void Spawn(Color color, Vector2 start, float strength = 1f, float width = 1f)
    {
        if (strength <= 0f) return;

        // Away from the swirl's center (in aspect-corrected space, so "away" looks right on wide screens).
        Vector2 fromCenter = start - swirlCenter;
        fromCenter.x *= Aspect();
        float baseAngle;
        if (fromCenter.sqrMagnitude > 0.0004f)
            baseAngle = Mathf.Atan2(fromCenter.y, fromCenter.x);
        else if (spreadEvenly)
            baseAngle = _lastAngle = _lastAngle + 137.5f * Mathf.Deg2Rad;
        else
            baseAngle = Random.Range(0f, Mathf.PI * 2f);
        float angle = baseAngle + Random.Range(-directionSpread, directionSpread) * Mathf.Deg2Rad;

        float twistSign = _material != null && _material.HasProperty(Twist) && _material.GetFloat(Twist) < 0f ? -1f : 1f;
        float curlAmount = curl * twistSign * Random.Range(0.6f, 1.3f);

        _a[_next] = new Vector4(start.x, start.y, angle, Time.time);
        _b[_next] = new Vector4(color.r, color.g, color.b, strength);
        _c[_next] = new Vector4(curlAmount, width * Random.Range(0.8f, 1.2f), Random.value, 0f);

        _next = (_next + 1) % MaxStreaks; // ring buffer: the oldest streak gets replaced
        _dirty = true;
    }

    private Style StyleFor(ScoreEvent.Kind kind)
    {
        if (_lookup == null)
        {
            _lookup = new Dictionary<ScoreEvent.Kind, Style>();
            foreach (var s in styles)
                if (s != null) _lookup[s.kind] = s;
        }
        return _lookup.TryGetValue(kind, out var style) ? style : null;
    }

    /// <summary>A UI element's position as 0-1 across the screen.</summary>
    private static Vector2 ViewportPointOf(RectTransform anchor)
    {
        var canvas = anchor.GetComponentInParent<Canvas>();
        Camera cam = null;
        if (canvas != null)
        {
            canvas = canvas.rootCanvas;
            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) cam = canvas.worldCamera;
        }
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, anchor.position);
        return new Vector2(screen.x / Mathf.Max(1, Screen.width), screen.y / Mathf.Max(1, Screen.height));
    }

    /// <summary>Width / height of the background, so streaks aren't stretched.</summary>
    private float Aspect()
    {
        if (targetGraphic != null)
        {
            var size = targetGraphic.rectTransform.rect.size;
            if (size.y > 0f) return size.x / size.y;
        }
        if (targetRenderer != null)
        {
            var size = targetRenderer.bounds.size;
            if (size.y > 0f) return size.x / size.y;
        }
        return Screen.height > 0 ? (float)Screen.width / Screen.height : 1.777f;
    }
}