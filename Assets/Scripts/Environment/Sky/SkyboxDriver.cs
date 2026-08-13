// KhwabAura — SkyboxDriver
// Consumes the authoritative EnvironmentState and drives Unity's built-in
// Skybox/Procedural material parameters smoothly across the full day cycle.
//
// Lives on: [SKY]/Sky_Controller   (alongside EnvironmentClock)
//
// ARCHITECTURE RULES:
//  • This class is a pure consumer — it NEVER calculates solar elevation,
//    time of day, or atmospheric phase independently.
//  • All environmental data comes exclusively from EnvironmentState.
//  • No per-frame Update polling — state is pushed by EnvironmentClock.
//  • Zero per-frame allocations (all color/float operations are value types).

using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Sky
{
    /// <summary>
    /// Drives the Unity built-in <c>Skybox/Procedural</c> material parameters
    /// using the authoritative <see cref="EnvironmentState"/> pushed by
    /// <see cref="EnvironmentClock"/>.
    /// <para>
    /// Attach to <b>[SKY]/Sky_Controller</b> alongside
    /// <see cref="EnvironmentClock"/>.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Skybox Driver")]
    public sealed class SkyboxDriver : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Smoothing")]
        [Tooltip("Seconds for sky parameters to reach the target values. 0 = instant.")]
        [Min(0f)]
        [SerializeField] private float _smoothTime = 0.5f;

        [Header("Exposure")]
        [Tooltip("Sky exposure at full Night.")]
        [SerializeField] private float _exposureNight = 0.4f;
        [Tooltip("Sky exposure during Sunrise/Sunset golden band.")]
        [SerializeField] private float _exposureSunrise = 1.1f;
        [Tooltip("Sky exposure at full Day.")]
        [SerializeField] private float _exposureDay = 1.3f;

        [Header("Atmosphere Thickness")]
        [Tooltip("Atmosphere thickness at Night (thin — dark, starry look).")]
        [SerializeField] private float _atmosphereNight = 0.4f;
        [Tooltip("Atmosphere thickness at Sunrise/Sunset.")]
        [SerializeField] private float _atmosphereSunrise = 1.8f;
        [Tooltip("Atmosphere thickness at Day.")]
        [SerializeField] private float _atmosphereDay = 1.0f;

        [Header("Sky Tint")]
        [SerializeField] private Color _skyTintNight       = new Color(0.02f, 0.03f, 0.08f);
        [SerializeField] private Color _skyTintAstronomical = new Color(0.04f, 0.05f, 0.10f);
        [SerializeField] private Color _skyTintNautical    = new Color(0.06f, 0.07f, 0.15f);
        [SerializeField] private Color _skyTintCivil       = new Color(0.12f, 0.14f, 0.22f);
        [SerializeField] private Color _skyTintSunrise     = new Color(0.50f, 0.35f, 0.30f);
        [SerializeField] private Color _skyTintMorning     = new Color(0.45f, 0.45f, 0.48f);
        [SerializeField] private Color _skyTintDay         = new Color(0.50f, 0.50f, 0.50f);
        [SerializeField] private Color _skyTintAfternoon   = new Color(0.47f, 0.47f, 0.47f);
        [SerializeField] private Color _skyTintSunset      = new Color(0.50f, 0.32f, 0.28f);

        [Header("Ground Color")]
        [SerializeField] private Color _groundColorNight   = new Color(0.02f, 0.02f, 0.04f);
        [SerializeField] private Color _groundColorDay     = new Color(0.37f, 0.35f, 0.34f);
        [SerializeField] private Color _groundColorSunrise = new Color(0.40f, 0.28f, 0.20f);

        // ── Shader property IDs (cached — zero allocation) ────────────────────
        private static readonly int _idSunDisk             = Shader.PropertyToID("_SunDisk");
        private static readonly int _idSunSize             = Shader.PropertyToID("_SunSize");
        private static readonly int _idAtmosphereThickness = Shader.PropertyToID("_AtmosphereThickness");
        private static readonly int _idSkyTint             = Shader.PropertyToID("_SkyTint");
        private static readonly int _idGroundColor         = Shader.PropertyToID("_GroundColor");
        private static readonly int _idExposure            = Shader.PropertyToID("_Exposure");

        // ── Runtime state ─────────────────────────────────────────────────────
        private Material _skyboxMaterial;

        // Current smoothed values
        private float _currentExposure;
        private float _currentAtmosphere;
        private Color _currentSkyTint;
        private Color _currentGroundColor;

        // Velocity accumulators for SmoothDamp
        private float _velExposure;
        private float _velAtmosphere;
        private float _velSkyTintR, _velSkyTintG, _velSkyTintB;
        private float _velGroundR,  _velGroundG,  _velGroundB;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Use the existing RenderSettings skybox — do NOT replace it.
            _skyboxMaterial = RenderSettings.skybox;
            if (_skyboxMaterial == null)
            {
                Debug.LogWarning("[SkyboxDriver] No skybox material found in RenderSettings. " +
                                 "Skybox driving will be inactive.", this);
                return;
            }

            // Seed current values from the material so smoothing starts from the
            // actual current state instead of from zero.
            _currentExposure    = _skyboxMaterial.GetFloat(_idExposure);
            _currentAtmosphere  = _skyboxMaterial.GetFloat(_idAtmosphereThickness);
            _currentSkyTint     = _skyboxMaterial.GetColor(_idSkyTint);
            _currentGroundColor = _skyboxMaterial.GetColor(_idGroundColor);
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
        /// Smoothly drives the Skybox/Procedural material toward the target
        /// parameters derived from <paramref name="state"/>.
        /// </summary>
        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            if (_skyboxMaterial == null) return;

            // ── Compute targets from EnvironmentState ─────────────────────────
            float targetExposure   = GetTargetExposure(in state);
            float targetAtmosphere = GetTargetAtmosphere(in state);
            Color targetSkyTint    = GetTargetSkyTint(in state);
            Color targetGround     = GetTargetGroundColor(in state);

            // ── Smooth toward targets ─────────────────────────────────────────
            float dt = Time.deltaTime;
            float st = _smoothTime > 0f ? _smoothTime : 0.001f;

            _currentExposure   = Mathf.SmoothDamp(_currentExposure,   targetExposure,   ref _velExposure,   st, float.MaxValue, dt);
            _currentAtmosphere = Mathf.SmoothDamp(_currentAtmosphere, targetAtmosphere, ref _velAtmosphere, st, float.MaxValue, dt);

            // Smooth each colour channel independently (no Color.Lerp allocation).
            float r, g, b;
            r = Mathf.SmoothDamp(_currentSkyTint.r, targetSkyTint.r, ref _velSkyTintR, st, float.MaxValue, dt);
            g = Mathf.SmoothDamp(_currentSkyTint.g, targetSkyTint.g, ref _velSkyTintG, st, float.MaxValue, dt);
            b = Mathf.SmoothDamp(_currentSkyTint.b, targetSkyTint.b, ref _velSkyTintB, st, float.MaxValue, dt);
            _currentSkyTint = new Color(r, g, b, 1f);

            r = Mathf.SmoothDamp(_currentGroundColor.r, targetGround.r, ref _velGroundR, st, float.MaxValue, dt);
            g = Mathf.SmoothDamp(_currentGroundColor.g, targetGround.g, ref _velGroundG, st, float.MaxValue, dt);
            b = Mathf.SmoothDamp(_currentGroundColor.b, targetGround.b, ref _velGroundB, st, float.MaxValue, dt);
            _currentGroundColor = new Color(r, g, b, 1f);

            // ── Apply to material ─────────────────────────────────────────────
            _skyboxMaterial.SetFloat(_idExposure,            _currentExposure);
            _skyboxMaterial.SetFloat(_idAtmosphereThickness, _currentAtmosphere);
            _skyboxMaterial.SetColor(_idSkyTint,             _currentSkyTint);

            // Blend skybox ground color toward the current fog color so the
            // lower hemisphere of the procedural skybox matches the ground-plane
            // horizon fade, eliminating the visible seam at the ground boundary.
            // The fog color is the authoritative horizon color (driven by AtmosphericSystem).
            Color blendedGround = Color.Lerp(_currentGroundColor, RenderSettings.fogColor, 0.5f);
            _skyboxMaterial.SetColor(_idGroundColor,         blendedGround);

            // Sun disk: hide below horizon (civil twilight), show above.
            // 0 = None, 1 = Simple, 2 = HighQuality
            int sunDisk = (state.SolarElevationRaw > -3f) ? 2 : 0;
            _skyboxMaterial.SetFloat(_idSunDisk, sunDisk);

            // Sun size: larger/redder near horizon (atmospheric scattering effect).
            float horizonFactor = 1f - Mathf.Clamp01(state.SolarElevationRaw / 30f);
            float sunSize = Mathf.Lerp(0.04f, 0.07f, horizonFactor);
            _skyboxMaterial.SetFloat(_idSunSize, sunSize);

            // Refresh ambient lighting to match the new sky.
            DynamicGI.UpdateEnvironment();
        }

        // ── Target value selectors ────────────────────────────────────────────

        private float GetTargetExposure(in EnvironmentState state)
        {
            switch (state.Phase)
            {
                case AtmosphericPhase.Night:
                case AtmosphericPhase.Astronomical:
                    return _exposureNight;

                case AtmosphericPhase.Nautical:
                    return Mathf.Lerp(_exposureNight, _exposureSunrise, 0.3f);

                case AtmosphericPhase.CivilTwilight:
                    return Mathf.Lerp(_exposureNight, _exposureSunrise, 0.7f);

                case AtmosphericPhase.Sunrise:
                case AtmosphericPhase.Sunset:
                    return _exposureSunrise;

                case AtmosphericPhase.MorningSky:
                    return Mathf.Lerp(_exposureSunrise, _exposureDay,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));

                case AtmosphericPhase.Day:
                    return _exposureDay;

                case AtmosphericPhase.AfternoonSky:
                    // Slight warm-down as golden hour approaches.
                    float t = state.IsGoldenHour
                        ? Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.AFTERNOON_START / 90f,
                            AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG / 90f,
                            state.SolarElevationNorm)
                        : 1f;
                    return Mathf.Lerp(_exposureSunrise, _exposureDay, t);

                default:
                    return _exposureDay;
            }
        }

        private float GetTargetAtmosphere(in EnvironmentState state)
        {
            switch (state.Phase)
            {
                case AtmosphericPhase.Night:
                case AtmosphericPhase.Astronomical:
                    return _atmosphereNight;

                case AtmosphericPhase.Nautical:
                    return Mathf.Lerp(_atmosphereNight, _atmosphereSunrise, 0.4f);

                case AtmosphericPhase.CivilTwilight:
                    return Mathf.Lerp(_atmosphereNight, _atmosphereSunrise, 0.75f);

                case AtmosphericPhase.Sunrise:
                case AtmosphericPhase.Sunset:
                    return _atmosphereSunrise;

                case AtmosphericPhase.MorningSky:
                    return Mathf.Lerp(_atmosphereSunrise, _atmosphereDay,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));

                case AtmosphericPhase.Day:
                    return _atmosphereDay;

                case AtmosphericPhase.AfternoonSky:
                    return _atmosphereDay;

                default:
                    return _atmosphereDay;
            }
        }

        private Color GetTargetSkyTint(in EnvironmentState state)
        {
            switch (state.Phase)
            {
                case AtmosphericPhase.Night:        return _skyTintNight;
                case AtmosphericPhase.Astronomical: return _skyTintAstronomical;
                case AtmosphericPhase.Nautical:     return _skyTintNautical;
                case AtmosphericPhase.CivilTwilight:return _skyTintCivil;
                case AtmosphericPhase.Sunrise:      return _skyTintSunrise;
                case AtmosphericPhase.MorningSky:   return _skyTintMorning;
                case AtmosphericPhase.Day:          return _skyTintDay;
                case AtmosphericPhase.AfternoonSky: return _skyTintAfternoon;
                case AtmosphericPhase.Sunset:       return _skyTintSunset;
                default:                            return _skyTintDay;
            }
        }

        private Color GetTargetGroundColor(in EnvironmentState state)
        {
            if (!state.IsDaytime)
                return _groundColorNight;
            if (state.IsGoldenHour)
                return Color.Lerp(_groundColorSunrise, _groundColorDay,
                    Mathf.Clamp01(state.SolarElevationRaw / AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG));
            return _groundColorDay;
        }
    }
}
