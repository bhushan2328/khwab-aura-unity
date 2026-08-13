// KhwabAura — LightingDriver
// Consumes the authoritative EnvironmentState and drives the scene's single
// Directional Light: direction, intensity, and colour across the full day cycle.
//
// Lives on: Directional Light
//
// ARCHITECTURE RULES:
//  • This class is a pure consumer — it NEVER calculates solar elevation,
//    solar azimuth, time of day, or atmospheric phase independently.
//  • All environmental data comes exclusively from EnvironmentState.
//  • SunDirection from EnvironmentState is the SOLE source of light direction.
//  • No per-frame Update polling — state is pushed by EnvironmentClock.
//  • Zero per-frame allocations.

using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Sky
{
    /// <summary>
    /// Drives the scene's single Directional Light using the authoritative
    /// <see cref="EnvironmentState"/> pushed by <see cref="EnvironmentClock"/>.
    /// <para>
    /// Attach to the <b>Directional Light</b> GameObject.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Lighting Driver")]
    [RequireComponent(typeof(Light))]
    public sealed class LightingDriver : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Smoothing")]
        [Tooltip("Seconds for light direction to reach the target rotation. 0 = instant.")]
        [Min(0f)]
        [SerializeField] private float _rotationSmoothTime = 0.3f;

        [Tooltip("Seconds for light intensity and colour to reach target values. 0 = instant.")]
        [Min(0f)]
        [SerializeField] private float _colorSmoothTime = 0.6f;

        [Header("Intensity")]
        [Tooltip("Maximum sun intensity at full Day.")]
        [SerializeField] private float _maxDayIntensity = 1.2f;
        [Tooltip("Ambient-style intensity during Night (moon/star ambient).")]
        [SerializeField] private float _nightIntensity  = 0.02f;
        [Tooltip("Intensity at Sunrise/Sunset horizon crossing.")]
        [SerializeField] private float _sunriseIntensity = 0.6f;

        [Header("Light Colours")]
        [SerializeField] private Color _colorNight     = new Color(0.10f, 0.10f, 0.20f);
        [SerializeField] private Color _colorAstronomical = new Color(0.08f, 0.10f, 0.18f);
        [SerializeField] private Color _colorNautical  = new Color(0.15f, 0.18f, 0.30f);
        [SerializeField] private Color _colorCivil     = new Color(0.40f, 0.45f, 0.60f);
        [SerializeField] private Color _colorSunrise   = new Color(1.00f, 0.56f, 0.28f);
        [SerializeField] private Color _colorMorning   = new Color(1.00f, 0.80f, 0.60f);
        [SerializeField] private Color _colorDay       = new Color(1.00f, 0.97f, 0.92f);
        [SerializeField] private Color _colorAfternoon = new Color(1.00f, 0.95f, 0.85f);
        [SerializeField] private Color _colorGolden    = new Color(1.00f, 0.70f, 0.30f);
        [SerializeField] private Color _colorSunset    = new Color(1.00f, 0.50f, 0.20f);
        [SerializeField] private Color _colorBlueHour  = new Color(0.30f, 0.40f, 0.65f);

        // ── Cached component reference ────────────────────────────────────────
        private Light _light;

        // ── Runtime smoothing state ───────────────────────────────────────────
        private Quaternion _currentRotation;
        private float      _currentIntensity;
        private Color      _currentColor;

        // SmoothDamp velocities
        private float _velIntensity;
        private float _velColorR, _velColorG, _velColorB;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _light = GetComponent<Light>();

            // Seed smoothing state from the current light so we start from
            // its serialised defaults rather than from zero.
            _currentRotation  = transform.rotation;
            _currentIntensity = _light.intensity;
            _currentColor     = _light.color;
        }

private void OnEnable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
        }

private void Start()
        {
            // Fallback: register if OnEnable fired before EnvironmentClock.Awake.
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
        }


        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        /// <summary>
        /// Called once per frame by <see cref="EnvironmentClock"/> with the
        /// authoritative environment snapshot.
        /// Smoothly drives the Directional Light direction, intensity, and colour.
        /// </summary>
        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            float dt = Time.deltaTime;

            // ── 1. Direction — driven exclusively by EnvironmentState.SunDirection ──
            // SunDirection is a world-space unit vector pointing TOWARD the sun.
            // A directional light's forward vector points FROM the sun TO the scene,
            // so we use the NEGATED sun direction as the forward vector.
            Vector3 lightForward = -state.SunDirection;
            if (lightForward.sqrMagnitude < 1e-6f)
                lightForward = Vector3.down;  // safety: sun at origin

            Quaternion targetRotation = Quaternion.LookRotation(lightForward, Vector3.up);

            // Spherical interpolation for smooth direction following.
            float rotST = _rotationSmoothTime > 0f ? _rotationSmoothTime : 0.001f;
            // Use Slerp-rate that matches SmoothDamp-like feel: step = dt / smoothTime
            _currentRotation = Quaternion.Slerp(
                _currentRotation,
                targetRotation,
                Mathf.Clamp01(dt / rotST));
            transform.rotation = _currentRotation;

            // ── 2. Intensity ───────────────────────────────────────────────────
            float targetIntensity = GetTargetIntensity(in state);
            float colorST = _colorSmoothTime > 0f ? _colorSmoothTime : 0.001f;
            _currentIntensity = Mathf.SmoothDamp(
                _currentIntensity, targetIntensity, ref _velIntensity,
                colorST, float.MaxValue, dt);
            _light.intensity = _currentIntensity;

            // ── 3. Colour ──────────────────────────────────────────────────────
            Color targetColor = GetTargetColor(in state);
            float r = Mathf.SmoothDamp(_currentColor.r, targetColor.r, ref _velColorR, colorST, float.MaxValue, dt);
            float g = Mathf.SmoothDamp(_currentColor.g, targetColor.g, ref _velColorG, colorST, float.MaxValue, dt);
            float b = Mathf.SmoothDamp(_currentColor.b, targetColor.b, ref _velColorB, colorST, float.MaxValue, dt);
            _currentColor = new Color(r, g, b, 1f);
            _light.color  = _currentColor;
        }

        // ── Target value helpers ──────────────────────────────────────────────

        private float GetTargetIntensity(in EnvironmentState state)
        {
            // Base intensity: scale the day maximum by the authoritative SunIntensityMult.
            // When sun is below the horizon SunIntensityMult = 0, so we blend to night ambient.
            float solarComponent = _maxDayIntensity * state.SunIntensityMult;

            if (!state.IsDaytime)
            {
                // Night/twilight: blend between night ambient and a faint horizon glow.
                float horizonGlow = Mathf.Clamp01(
                    (state.SolarElevationRaw + 18f) / 18f); // 0 at −18° (astro. twilight), 1 at horizon
                return Mathf.Lerp(_nightIntensity, _sunriseIntensity * 0.4f, horizonGlow);
            }

            if (state.Phase == AtmosphericPhase.Sunrise || state.Phase == AtmosphericPhase.Sunset)
                return Mathf.Lerp(_sunriseIntensity, solarComponent, state.SunIntensityMult);

            // Blend any residual sunrise intensity into full solar component.
            return Mathf.Max(solarComponent, _nightIntensity);
        }

        private Color GetTargetColor(in EnvironmentState state)
        {
            // Blue hour takes priority when it's active (sun just below horizon).
            if (state.IsBlueHour)
                return _colorBlueHour;

            // Golden hour blend.
            if (state.IsGoldenHour)
            {
                // 0 = near horizon (most golden), 1 = at golden-hour ceiling (more neutral).
                float t = Mathf.Clamp01(state.SolarElevationRaw / AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(_colorGolden, _colorDay, t * t); // squared for nicer falloff
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:         return _colorNight;
                case AtmosphericPhase.Astronomical:  return _colorAstronomical;
                case AtmosphericPhase.Nautical:      return _colorNautical;
                case AtmosphericPhase.CivilTwilight: return _colorCivil;
                case AtmosphericPhase.Sunrise:       return _colorSunrise;
                case AtmosphericPhase.MorningSky:    return _colorMorning;
                case AtmosphericPhase.Day:           return _colorDay;
                case AtmosphericPhase.AfternoonSky:  return _colorAfternoon;
                case AtmosphericPhase.Sunset:        return _colorSunset;
                default:                             return _colorDay;
            }
        }
    }
}
