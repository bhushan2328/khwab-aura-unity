// KhwabAura — CloudSystem
// Central IEnvironmentConsumer that drives all three cloud layers.
// Lives on [CLOUDS].
//
// ARCHITECTURE RULES:
//  • This class is a pure consumer. It NEVER calculates solar elevation,
//    time of day, or atmospheric phase independently.
//  • EnvironmentState is the sole authority for all environmental data.
//  • No per-frame allocations (all Color/float ops are value-type).
//  • No second clock, no second EnvironmentClock.
//
// Registration:
//  OnEnable  → EnvironmentClock.Register(this)
//  Start     → Fallback registration if EnvironmentClock.Instance was null in OnEnable
//  OnDisable → EnvironmentClock.Unregister(this)

using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Cloud
{
    /// <summary>
    /// Authoritative cloud controller.  Consumes <see cref="EnvironmentState"/> from
    /// <see cref="EnvironmentClock"/> and drives the three <see cref="CloudLayerRenderer"/>
    /// instances on <c>Clouds_High</c>, <c>Clouds_Mid</c>, and <c>Clouds_Low</c>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Cloud System")]
    public sealed class CloudSystem : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Layer References")]
        [Tooltip("The High (Cirrus) cloud layer renderer.")]
        [SerializeField] private CloudLayerRenderer _layerHigh;

        [Tooltip("The Mid (Altocumulus) cloud layer renderer.")]
        [SerializeField] private CloudLayerRenderer _layerMid;

        [Tooltip("The Low (Cumulus) cloud layer renderer.")]
        [SerializeField] private CloudLayerRenderer _layerLow;

        [Header("Quality Settings")]
        [Tooltip("ScriptableObject defining Mobile and PC quality tiers.")]
        [SerializeField] private CloudQualitySettings _qualitySettings;

        [Header("Transition Speed")]
        [Tooltip("SmoothDamp time for cloud colour transitions (seconds).")]
        [Min(0f)]
        [SerializeField] private float _colorSmoothTime  = 1.2f;

        [Tooltip("SmoothDamp time for coverage transitions (seconds).")]
        [Min(0f)]
        [SerializeField] private float _coverageSmoothTime = 3.0f;

        // ── Phase-keyed cloud colour tables ───────────────────────────────────
        // Cloud top colours per phase
        [Header("Cloud Top Colours (by phase)")]
        [SerializeField] private Color _topNight        = new Color(0.08f, 0.09f, 0.13f);
        [SerializeField] private Color _topAstronomical = new Color(0.10f, 0.11f, 0.17f);
        [SerializeField] private Color _topNautical     = new Color(0.18f, 0.20f, 0.28f);
        [SerializeField] private Color _topCivil        = new Color(0.42f, 0.45f, 0.55f);
        [SerializeField] private Color _topSunrise      = new Color(0.98f, 0.72f, 0.55f);
        [SerializeField] private Color _topMorning      = new Color(1.00f, 0.93f, 0.82f);
        [SerializeField] private Color _topDay          = new Color(1.00f, 0.98f, 0.96f);
        [SerializeField] private Color _topAfternoon    = new Color(0.98f, 0.96f, 0.90f);
        [SerializeField] private Color _topGoldenHour   = new Color(1.00f, 0.76f, 0.42f);
        [SerializeField] private Color _topSunset       = new Color(0.98f, 0.60f, 0.35f);
        [SerializeField] private Color _topBlueHour     = new Color(0.55f, 0.62f, 0.80f);

        // Cloud base (underside shadow) colours per phase
        [Header("Cloud Base Colours (by phase)")]
        [SerializeField] private Color _baseNight       = new Color(0.04f, 0.04f, 0.07f);
        [SerializeField] private Color _baseDay         = new Color(0.52f, 0.54f, 0.60f);
        [SerializeField] private Color _baseSunrise     = new Color(0.55f, 0.38f, 0.35f);
        [SerializeField] private Color _baseGoldenHour  = new Color(0.55f, 0.40f, 0.22f);
        [SerializeField] private Color _baseSunset      = new Color(0.52f, 0.32f, 0.22f);
        [SerializeField] private Color _baseBlueHour    = new Color(0.22f, 0.28f, 0.40f);

        // ── Phase-keyed coverage targets ───────────────────────────────────────
        [Header("Coverage per Layer per Phase")]
        [Tooltip("Low-layer coverage targets: [Night, Day, Sunrise, Golden, Sunset]")]
        [SerializeField] private float _coverageLowNight   = 0.35f;
        [SerializeField] private float _coverageLowDay     = 0.55f;
        [SerializeField] private float _coverageLowSunrise = 0.48f;

        [Tooltip("Mid-layer coverage targets")]
        [SerializeField] private float _coverageMidNight   = 0.25f;
        [SerializeField] private float _coverageMidDay     = 0.50f;
        [SerializeField] private float _coverageMidSunrise = 0.40f;

        [Tooltip("High-layer coverage targets (cirrus)")]
        [SerializeField] private float _coverageHighNight  = 0.20f;
        [SerializeField] private float _coverageHighDay    = 0.35f;
        [SerializeField] private float _coverageHighSunrise= 0.28f;

        // ── Runtime state — smoothed values ──────────────────────────────────
        // Using separate R/G/B SmoothDamp for allocation-free colour blending.

        // Top colour
        private Color _curTop;
        private float _velTopR, _velTopG, _velTopB;

        // Base colour
        private Color _curBase;
        private float _velBaseR, _velBaseG, _velBaseB;

        // Sun colour (derived from lighting state)
        private Color _curSun;
        private float _velSunR, _velSunG, _velSunB;

        // Coverage per layer
        private float _curCovLow,  _velCovLow;
        private float _curCovMid,  _velCovMid;
        private float _curCovHigh, _velCovHigh;

        // Sun intensity
        private float _curSunInt, _velSunInt;

        // Night dimming
        private float _curNightDim, _velNightDim;

        // ── Weather coverage override ─────────────────────────────────────────
        // Blends between time-of-day coverage and weather-driven coverage.
        private float _weatherCoverageTarget  = -1f;  // -1 = no override
        private float _weatherOverrideStrength = 0f;

        // ── Active quality tier ───────────────────────────────────────────────
        private CloudQualityTier _activeTier;
        private int              _currentQualityLevel = -1;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Seed smoothed values to mid-day defaults so first frame is not black.
            _curTop      = _topDay;
            _curBase     = _baseDay;
            _curSun      = Color.white;
            _curCovLow   = _coverageLowDay;
            _curCovMid   = _coverageMidDay;
            _curCovHigh  = _coverageHighDay;
            _curSunInt   = 1f;
            _curNightDim = 0f;

            ApplyQualityTier();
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

        // ── Public weather override API ───────────────────────────────────────

        /// <summary>
        /// Called by <see cref="KhwabAura.Environment.Precipitation.WeatherCloudBridge"/>
        /// to blend weather-driven coverage into the time-of-day coverage.
        /// </summary>
        /// <param name="coverageTarget">Weather coverage target (0-1).</param>
        /// <param name="strength">How strongly weather overrides time-of-day (0-1).</param>
        public void SetWeatherCoverageOverride(float coverageTarget, float strength)
        {
            _weatherCoverageTarget   = Mathf.Clamp01(coverageTarget);
            _weatherOverrideStrength = Mathf.Clamp01(strength);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        /// <summary>
        /// Called once per frame by <see cref="EnvironmentClock"/>.
        /// Smoothly drives all three cloud layers based on the authoritative state.
        /// Zero allocations.
        /// </summary>
        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            float dt = Time.deltaTime;

            // Re-check quality level each frame (cheap int comparison).
            CheckQualityTierChange();

            // ── Compute target values from EnvironmentState ───────────────────
            Color targetTop  = GetTargetTopColor(in state);
            Color targetBase = GetTargetBaseColor(in state);
            Color targetSun  = GetTargetSunColor(in state);

            float targetSunInt   = state.SunIntensityMult;
            float targetNightDim = Mathf.Clamp01(state.StarVisibility * 1.2f);

            float targetCovLow  = GetTargetCoverage(_coverageLowNight,
                                                     _coverageLowDay,
                                                     _coverageLowSunrise, in state);
            float targetCovMid  = GetTargetCoverage(_coverageMidNight,
                                                     _coverageMidDay,
                                                     _coverageMidSunrise, in state);
            float targetCovHigh = GetTargetCoverage(_coverageHighNight,
                                                     _coverageHighDay,
                                                     _coverageHighSunrise, in state);

            // ── Smooth toward targets ─────────────────────────────────────────
            float cst = _colorSmoothTime > 0f ? _colorSmoothTime : 0.001f;
            float vst = _coverageSmoothTime > 0f ? _coverageSmoothTime : 0.001f;

            _curTop  = SmoothColor(_curTop,  targetTop,  ref _velTopR,  ref _velTopG,  ref _velTopB,  cst, dt);
            _curBase = SmoothColor(_curBase, targetBase, ref _velBaseR, ref _velBaseG, ref _velBaseB, cst, dt);
            _curSun  = SmoothColor(_curSun,  targetSun,  ref _velSunR,  ref _velSunG,  ref _velSunB,  cst, dt);

            _curSunInt   = Mathf.SmoothDamp(_curSunInt,   targetSunInt,   ref _velSunInt,   cst, float.MaxValue, dt);
            _curNightDim = Mathf.SmoothDamp(_curNightDim, targetNightDim, ref _velNightDim, cst, float.MaxValue, dt);
            // Apply weather coverage override (blended with time-of-day targets)
            if (_weatherCoverageTarget >= 0f && _weatherOverrideStrength > 0f)
            {
                targetCovLow  = Mathf.Lerp(targetCovLow,  _weatherCoverageTarget, _weatherOverrideStrength);
                targetCovMid  = Mathf.Lerp(targetCovMid,  _weatherCoverageTarget * 0.9f, _weatherOverrideStrength);
                targetCovHigh = Mathf.Lerp(targetCovHigh, _weatherCoverageTarget * 0.7f, _weatherOverrideStrength);
            }

            _curCovLow   = Mathf.SmoothDamp(_curCovLow,   targetCovLow,   ref _velCovLow,   vst, float.MaxValue, dt);
            _curCovMid   = Mathf.SmoothDamp(_curCovMid,   targetCovMid,   ref _velCovMid,   vst, float.MaxValue, dt);
            _curCovHigh  = Mathf.SmoothDamp(_curCovHigh,  targetCovHigh,  ref _velCovHigh,  vst, float.MaxValue, dt);

            // Silver lining: stronger at sunrise/sunset/golden hour
            float silverStr = GetSilverLiningStrength(in state);
            float atmHaze   = state.AtmosphericHaze;

            // ── Drive each active layer ───────────────────────────────────────
            if (_layerLow  != null && _layerLow.gameObject.activeSelf)
            {
                _layerLow.UpdateLayer(
                    dt, _activeTier.octaveBlend,
                    _curCovLow,
                    GetDensityForLayer(CloudLayer.Low, in state),
                    _curTop, _curBase, _curSun,
                    state.SunDirection,
                    _curSunInt, silverStr, _curNightDim, atmHaze,
                    GetBaseScale(CloudLayer.Low));
            }

            if (_layerMid  != null && _layerMid.gameObject.activeSelf)
            {
                _layerMid.UpdateLayer(
                    dt, _activeTier.octaveBlend,
                    _curCovMid,
                    GetDensityForLayer(CloudLayer.Mid, in state),
                    _curTop, _curBase, _curSun,
                    state.SunDirection,
                    _curSunInt, silverStr * 0.7f, _curNightDim, atmHaze * 0.8f,
                    GetBaseScale(CloudLayer.Mid));
            }

            if (_layerHigh != null && _layerHigh.gameObject.activeSelf)
            {
                _layerHigh.UpdateLayer(
                    dt, _activeTier.octaveBlend,
                    _curCovHigh,
                    GetDensityForLayer(CloudLayer.High, in state),
                    // Cirrus top colour: more transparent, lighter tint
                    Color.Lerp(_curTop, Color.white, 0.4f),
                    Color.Lerp(_curBase, Color.white, 0.6f),
                    _curSun,
                    state.SunDirection,
                    _curSunInt * 0.85f, silverStr * 0.5f, _curNightDim * 0.7f,
                    atmHaze * 0.5f,
                    GetBaseScale(CloudLayer.High));
            }
        }

        // ── Target value selectors ────────────────────────────────────────────

        private Color GetTargetTopColor(in EnvironmentState state)
        {
            if (state.IsBlueHour)    return _topBlueHour;
            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(state.SolarElevationRaw /
                                        AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(_topGoldenHour, _topDay, t * t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:         return _topNight;
                case AtmosphericPhase.Astronomical:  return _topAstronomical;
                case AtmosphericPhase.Nautical:      return _topNautical;
                case AtmosphericPhase.CivilTwilight: return _topCivil;
                case AtmosphericPhase.Sunrise:       return _topSunrise;
                case AtmosphericPhase.MorningSky:    return _topMorning;
                case AtmosphericPhase.Day:           return _topDay;
                case AtmosphericPhase.AfternoonSky:  return _topAfternoon;
                case AtmosphericPhase.Sunset:        return _topSunset;
                default:                             return _topDay;
            }
        }

        private Color GetTargetBaseColor(in EnvironmentState state)
        {
            if (state.IsBlueHour)   return _baseBlueHour;
            if (state.IsGoldenHour) return _baseGoldenHour;

            if (!state.IsDaytime)   return _baseNight;

            switch (state.Phase)
            {
                case AtmosphericPhase.Sunrise: return _baseSunrise;
                case AtmosphericPhase.Sunset:  return _baseSunset;
                default:                       return _baseDay;
            }
        }

        private Color GetTargetSunColor(in EnvironmentState state)
        {
            if (state.IsBlueHour)   return new Color(0.4f, 0.5f, 0.8f);
            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(state.SolarElevationRaw /
                                        AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(new Color(1f, 0.55f, 0.20f),
                                  new Color(1f, 0.90f, 0.70f), t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Sunrise:
                case AtmosphericPhase.Sunset:  return new Color(1f, 0.65f, 0.35f);
                case AtmosphericPhase.MorningSky: return new Color(1f, 0.85f, 0.65f);
                case AtmosphericPhase.Night:
                case AtmosphericPhase.Astronomical:
                case AtmosphericPhase.Nautical:
                case AtmosphericPhase.CivilTwilight:
                    return new Color(0.3f, 0.35f, 0.50f);
                default: return new Color(1f, 0.96f, 0.88f);
            }
        }

        private float GetTargetCoverage(float nightVal, float dayVal, float sunriseVal,
                                        in EnvironmentState state)
        {
            if (!state.IsDaytime)
            {
                // Blend night coverage based on how deep into night we are
                float nightBlend = Mathf.Clamp01(-state.SolarElevationRaw / 20f);
                return Mathf.Lerp(sunriseVal, nightVal, nightBlend);
            }

            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(state.SolarElevationRaw /
                                        AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Mathf.Lerp(sunriseVal, dayVal, t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Sunrise:
                case AtmosphericPhase.Sunset:       return sunriseVal;
                case AtmosphericPhase.MorningSky:
                    return Mathf.Lerp(sunriseVal, dayVal,
                           Mathf.InverseLerp(AtmosphericPhaseThresholds.MORNING_START,
                                             AtmosphericPhaseThresholds.DAY_START,
                                             state.SolarElevationNorm));
                default:                            return dayVal;
            }
        }

        private float GetDensityForLayer(CloudLayer layer, in EnvironmentState state)
        {
            // Density is slightly reduced at night (stars visible through thin clouds)
            float nightReduction = Mathf.Lerp(1f, 0.65f, state.StarVisibility);

            switch (layer)
            {
                case CloudLayer.Low:  return 1.1f * nightReduction;
                case CloudLayer.Mid:  return 0.85f * nightReduction;
                case CloudLayer.High: return 0.5f * nightReduction;   // Cirrus always thin
                default:              return 1f;
            }
        }

        private float GetSilverLiningStrength(in EnvironmentState state)
        {
            if (!state.IsDaytime && !state.IsBlueHour) return 0.05f;
            if (state.IsGoldenHour || state.Phase == AtmosphericPhase.Sunrise ||
                state.Phase == AtmosphericPhase.Sunset)  return 0.45f;
            return 0.22f;
        }

        private float GetBaseScale(CloudLayer layer)
        {
            // Base scale varies slightly per layer for different cloud sizes
            float scaleMult = _activeTier.noiseScaleMult;
            switch (layer)
            {
                case CloudLayer.Low:  return 0.00075f * scaleMult;  // Large cumulus
                case CloudLayer.Mid:  return 0.00095f * scaleMult;  // Medium altocumulus
                case CloudLayer.High: return 0.00060f * scaleMult;  // Wide cirrus sheets
                default:              return 0.0008f * scaleMult;
            }
        }

        // ── Quality tier management ───────────────────────────────────────────

        private void CheckQualityTierChange()
        {
            int q = QualitySettings.GetQualityLevel();
            if (q == _currentQualityLevel) return;
            _currentQualityLevel = q;
            ApplyQualityTier();
        }

        private void ApplyQualityTier()
        {
            if (_qualitySettings == null) return;
            _activeTier = _qualitySettings.GetCurrentTier();

            // Enable/disable layers per tier
            if (_layerHigh != null)
                _layerHigh.gameObject.SetActive(_activeTier.enableHighLayer);
            if (_layerMid  != null)
                _layerMid.gameObject.SetActive(_activeTier.enableMidLayer);
            if (_layerLow  != null)
                _layerLow.gameObject.SetActive(_activeTier.enableLowLayer);

            // Mesh subdivision: mobile = 1×1, PC = 4×4
            int subs = QualitySettings.GetQualityLevel() == 0 ? 1 : 4;
            if (_layerHigh != null) _layerHigh.ApplyQualityTier(_activeTier, subs);
            if (_layerMid  != null) _layerMid.ApplyQualityTier(_activeTier, subs);
            if (_layerLow  != null) _layerLow.ApplyQualityTier(_activeTier, subs);
        }

        // ── Allocation-free colour SmoothDamp ────────────────────────────────

        private static Color SmoothColor(
            Color current, Color target,
            ref float vR, ref float vG, ref float vB,
            float smoothTime, float dt)
        {
            float r = Mathf.SmoothDamp(current.r, target.r, ref vR, smoothTime, float.MaxValue, dt);
            float g = Mathf.SmoothDamp(current.g, target.g, ref vG, smoothTime, float.MaxValue, dt);
            float b = Mathf.SmoothDamp(current.b, target.b, ref vB, smoothTime, float.MaxValue, dt);
            return new Color(r, g, b, 1f);
        }
    }
}
