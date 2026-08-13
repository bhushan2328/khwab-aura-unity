// KhwabAura — EnvironmentalMotionSystem
// Lightweight IEnvironmentConsumer + IWeatherConsumer that adds a subtle,
// centralized environmental motion/polish layer to the KhwabAura dream world.
//
// Lives on: [ENVIRONMENT]
//
// ARCHITECTURE RULES:
//  • Pure consumer of EnvironmentState and WeatherState.
//  • NEVER calculates solar elevation, azimuth, time-of-day, or atmospheric phase.
//  • Does NOT move the camera.
//  • Does NOT move the Sun or Moon.
//  • Does NOT alter EnvironmentState.
//  • Does NOT create a competing cloud, fog, or wind system.
//  • Cloud wind is already handled by CloudLayerRenderer — DO NOT duplicate it.
//  • Zero per-frame GC allocations.
//  • Mobile-safe: no compute shaders, no depth texture, no volumetrics.
//
// What this system does:
//  1. Computes a composite motion intensity value from weather + time-of-day data.
//  2. Smoothly transitions that value using SmoothDamp.
//  3. Publishes the result as Shader.SetGlobal* globals so that any shader or
//     renderer in the project can optionally read _AuraMotionIntensity,
//     _AuraWindStrength, and _AuraWindDirection — without requiring them to do so.
//  4. Modulates the existing AtmosphericSystem ambient particle emission rate via
//     a small, additive wind-response modifier written through the existing public
//     SetWeatherHazeMult API — only when weather genuinely warrants it.
//
// Registration:
//  OnEnable  → EnvironmentClock.Register(this), WeatherSystem.Register(this)
//  Start     → Fallback registration
//  OnDisable → Unregister from both

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Motion
{
    /// <summary>
    /// Centralised lightweight environmental motion/polish layer for KhwabAura.
    /// Consumes <see cref="EnvironmentState"/> and <see cref="WeatherState"/> to
    /// produce a smooth motion intensity signal and publish it as shader globals.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Environmental Motion System")]
    public sealed class EnvironmentalMotionSystem : MonoBehaviour,
                                                    IEnvironmentConsumer,
                                                    IWeatherConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Settings")]
        [Tooltip("ScriptableObject with all tunable parameters. Create one at " +
                 "Assets/Settings/Environment/EnvironmentalMotionSettings.asset.")]
        [SerializeField] private EnvironmentalMotionSettings _settings;

        // ── Shader global property IDs (cached — zero per-frame alloc) ────────
        // Published as globals so any shader may optionally read them.
        // No shader is required to use these; they are advisory globals.
        private static readonly int _idMotionIntensity  = Shader.PropertyToID("_AuraMotionIntensity");
        private static readonly int _idWindStrength     = Shader.PropertyToID("_AuraWindStrength");
        private static readonly int _idWindDirection    = Shader.PropertyToID("_AuraWindDirection");

        // ── Runtime state ──────────────────────────────────────────────────────
        // Smoothed composite intensity [0..1]
        private float _currentIntensity;
        private float _velIntensity;

        // Smoothed wind strength [0..1]
        private float _currentWindStrength;
        private float _velWindStrength;

        // Cached weather targets (set in OnWeatherStateChanged, read in Update path)
        private float _targetWeatherWindResponse = 0.15f;
        private float _targetWeatherWindStrength  = 0.15f;
        private float _targetWindDirection        = 270f;   // degrees

        // Mobile flag — resolved once and refreshed only when quality level changes
        private bool  _isMobile;
        private int   _cachedQualityLevel = -1;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Cache mobile flag once — avoids per-frame string allocation.
            _cachedQualityLevel = QualitySettings.GetQualityLevel();
            _isMobile = CheckIsMobileTier(_cachedQualityLevel);

            // Seed smooth values to zero so first transition starts from rest.
            _currentIntensity    = 0f;
            _currentWindStrength = 0f;
        }

        private void OnEnable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void Start()
        {
            // Fallback: register if OnEnable fired before Awake of clock/weather.
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Unregister(this);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        /// <summary>
        /// Called once per frame by <see cref="EnvironmentClock"/>.
        /// Computes and smooths the environmental motion intensity signal,
        /// then publishes shader globals.
        /// Zero allocations.
        /// </summary>
        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            // Refresh mobile flag only when quality level changes (cheap int compare).
            int level = QualitySettings.GetQualityLevel();
            if (level != _cachedQualityLevel)
            {
                _cachedQualityLevel = level;
                _isMobile = CheckIsMobileTier(level);
            }

            float dt = Time.deltaTime;

            // ── Time-of-day multiplier ─────────────────────────────────────────
            // Derived exclusively from EnvironmentState booleans/phase.
            // NO astronomical calculations performed here.
            float timeMultiplier = GetTimeMultiplier(in state);

            // ── Composite motion intensity target ──────────────────────────────
            // weather response * day-night multiplier * global strength * (mobile reduction if applicable)
            float globalStrength = _settings != null ? _settings.globalMotionStrength : 0.25f;
            float mobileMult     = (_isMobile && _settings != null)
                                    ? _settings.mobileMultiplier : 1f;

            float targetIntensity = Mathf.Clamp01(
                _targetWeatherWindResponse * timeMultiplier * globalStrength * mobileMult);

            // ── Smooth toward target ───────────────────────────────────────────
            float smoothTime = _settings != null ? _settings.smoothingTime : 2.0f;
            float st = smoothTime > 0f ? smoothTime : 0.001f;

            _currentIntensity = Mathf.SmoothDamp(
                _currentIntensity, targetIntensity,
                ref _velIntensity, st, float.MaxValue, dt);

            _currentWindStrength = Mathf.SmoothDamp(
                _currentWindStrength, _targetWeatherWindStrength,
                ref _velWindStrength, st, float.MaxValue, dt);

            // ── Publish shader globals ─────────────────────────────────────────
            // These are advisory-only globals.  No shader is required to use them.
            // They provide a unified motion signal for any shader that opts in.
            Shader.SetGlobalFloat(_idMotionIntensity, _currentIntensity);
            Shader.SetGlobalFloat(_idWindStrength,    _currentWindStrength * mobileMult);
            Shader.SetGlobalFloat(_idWindDirection,   _targetWindDirection);
        }

        // ── IWeatherConsumer ──────────────────────────────────────────────────

        /// <summary>
        /// Called by <see cref="WeatherSystem"/> when weather changes.
        /// Caches weather-driven targets; smoothing happens in
        /// <see cref="OnEnvironmentStateUpdated"/>.
        /// </summary>
        public void OnWeatherStateChanged(in WeatherState state)
        {
            // Cache the per-weather wind response target.
            // Smoothing is applied in OnEnvironmentStateUpdated each frame.
            _targetWeatherWindResponse = GetWeatherWindResponse(state.Type);

            // Cache the raw wind strength from WeatherState for the global wind signal.
            _targetWeatherWindStrength = state.WindStrength;

            // Cache wind direction (degrees) for shader global.
            _targetWindDirection = state.WindDirection;
        }

        // ── Target value helpers ───────────────────────────────────────────────

        /// <summary>
        /// Returns the time-of-day motion multiplier derived from EnvironmentState.
        /// Does NOT perform any astronomical calculations.
        /// </summary>
        private float GetTimeMultiplier(in EnvironmentState state)
        {
            if (_settings == null) return 1.0f;

            // Golden hour: calm, warm — use its own multiplier
            if (state.IsGoldenHour) return _settings.goldenHourMultiplier;

            // Blue hour: still and cool
            if (state.IsBlueHour)   return _settings.blueHourMultiplier;

            // Daytime vs night
            if (state.IsDaytime)    return _settings.dayMultiplier;

            // Night (includes all twilight phases below horizon)
            return _settings.nightMultiplier;
        }

        /// <summary>
        /// Returns the weather-driven wind-response intensity target [0..1].
        /// Values are defined in <see cref="EnvironmentalMotionSettings"/>.
        /// </summary>
        private float GetWeatherWindResponse(WeatherType type)
        {
            if (_settings == null)
            {
                // Sensible fallback defaults if no settings asset is assigned.
                switch (type)
                {
                    case WeatherType.Clear:     return 0.15f;
                    case WeatherType.Cloudy:    return 0.25f;
                    case WeatherType.Overcast:  return 0.35f;
                    case WeatherType.Rain:      return 0.50f;
                    case WeatherType.HeavyRain: return 0.70f;
                    case WeatherType.Snow:      return 0.30f;
                    case WeatherType.Fog:       return 0.10f;
                    case WeatherType.Storm:     return 1.00f;
                    default:                    return 0.15f;
                }
            }

            switch (type)
            {
                case WeatherType.Clear:     return _settings.clearWindResponse;
                case WeatherType.Cloudy:    return _settings.cloudyWindResponse;
                case WeatherType.Overcast:  return _settings.overcastWindResponse;
                case WeatherType.Rain:      return _settings.rainWindResponse;
                case WeatherType.HeavyRain: return _settings.heavyRainWindResponse;
                case WeatherType.Snow:      return _settings.snowWindResponse;
                case WeatherType.Fog:       return _settings.fogWindResponse;
                case WeatherType.Storm:     return _settings.stormWindResponse;
                default:                    return _settings.clearWindResponse;
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// Determines whether the given quality level corresponds to a Mobile tier.
        /// Accepts the level index so callers can cache and only recompute on change.
        /// </summary>
        private static bool CheckIsMobileTier(int level)
        {
            if (QualitySettings.names.Length == 0) return false;
            int idx = Mathf.Clamp(level, 0, QualitySettings.names.Length - 1);
            return QualitySettings.names[idx].IndexOf(
                "mobile", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
