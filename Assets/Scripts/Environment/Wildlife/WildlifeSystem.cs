// KhwabAura — WildlifeSystem
// Manages lightweight ambient wildlife (birds, butterflies) using pooled
// particle-based flocking — no per-individual GameObjects.
// Lives on: a child of [ENVIRONMENT] or a new Wildlife_Root.
//
// Architecture:
//  • IEnvironmentConsumer — responds to time-of-day.
//  • IWeatherConsumer — reduces activity during bad weather.
//  • Mobile-safe: capped particle counts, single ParticleSystem per type.

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Wildlife
{
    /// <summary>
    /// Drives ambient wildlife particle systems (birds, butterflies).
    /// Attach to a wildlife root GameObject under <b>[ENVIRONMENT]</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Wildlife System")]
    public sealed class WildlifeSystem : MonoBehaviour,
                                         IEnvironmentConsumer,
                                         IWeatherConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Particle Systems")]
        [Tooltip("Bird flock particle system.")]
        [SerializeField] private ParticleSystem _birdsSystem;
        [Tooltip("Butterfly/insect particle system.")]
        [SerializeField] private ParticleSystem _butterfliesSystem;

        [Header("Bird Settings")]
        [SerializeField] private float _birdsMaxEmissionPC     = 6f;
        [SerializeField] private float _birdsMaxEmissionMobile = 3f;
        [SerializeField] private float _birdsSmoothTime        = 4f;

        [Header("Butterfly Settings")]
        [SerializeField] private float _butterfliesMaxPC     = 8f;
        [SerializeField] private float _butterfliesMaxMobile = 4f;
        [SerializeField] private float _butterfliesSmoothTime = 3f;

        // ── Runtime state ─────────────────────────────────────────────────────
        private float _curBirds,       _velBirds;
        private float _curButterflies, _velButterflies;

        // Multiplier from weather (bad weather reduces wildlife activity)
        private float _weatherMult = 1f;

        // Cached mobile flag — resolved once and updated only on quality-level change.
        // Avoids per-frame QualitySettings.names string allocation in OnEnvironmentStateUpdated.
        private bool  _isMobile;
        private int   _cachedQualityLevel = -1;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Cache mobile flag once — avoids per-frame string allocation.
            _cachedQualityLevel = QualitySettings.GetQualityLevel();
            _isMobile = CheckIsMobileTier(_cachedQualityLevel);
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

        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            // Refresh mobile flag only when quality level changes (cheap int compare).
            // Avoids QualitySettings.names string allocation on the hot path.
            int currentLevel = QualitySettings.GetQualityLevel();
            if (currentLevel != _cachedQualityLevel)
            {
                _cachedQualityLevel = currentLevel;
                _isMobile = CheckIsMobileTier(currentLevel);
            }

            float dt = Time.deltaTime;

            // Birds: active during day, reduced at night
            float birdMax    = _isMobile ? _birdsMaxEmissionMobile : _birdsMaxEmissionPC;
            float targetBird = state.IsDaytime
                ? birdMax * state.SunIntensityMult * _weatherMult
                : birdMax * 0.05f * _weatherMult;  // rare night birds

            float bST = _birdsSmoothTime > 0f ? _birdsSmoothTime : 0.001f;
            _curBirds = Mathf.SmoothDamp(_curBirds, targetBird,
                                          ref _velBirds, bST,
                                          float.MaxValue, dt);
            ApplyEmission(_birdsSystem, _curBirds);

            // Butterflies: only during warm daylight, gone at night and in cold
            float btfMax  = _isMobile ? _butterfliesMaxMobile : _butterfliesMaxPC;
            bool  warmDay = state.IsDaytime && state.SolarElevationRaw > 15f;
            float targetBtf = warmDay
                ? btfMax * Mathf.InverseLerp(15f, 40f, state.SolarElevationRaw) * _weatherMult
                : 0f;

            float btfST = _butterfliesSmoothTime > 0f ? _butterfliesSmoothTime : 0.001f;
            _curButterflies = Mathf.SmoothDamp(_curButterflies, targetBtf,
                                                ref _velButterflies, btfST,
                                                float.MaxValue, dt);
            ApplyEmission(_butterfliesSystem, _curButterflies);
        }

        // ── IWeatherConsumer ──────────────────────────────────────────────────

        public void OnWeatherStateChanged(in WeatherState state)
        {
            // Storm/rain/snow reduces wildlife activity
            switch (state.Type)
            {
                case WeatherType.Clear:
                case WeatherType.Cloudy:   _weatherMult = 1.0f;  break;
                case WeatherType.Overcast: _weatherMult = 0.6f;  break;
                case WeatherType.Rain:     _weatherMult = 0.2f;  break;
                case WeatherType.HeavyRain:
                case WeatherType.Storm:    _weatherMult = 0.0f;  break;
                case WeatherType.Snow:     _weatherMult = 0.1f;  break;
                case WeatherType.Fog:      _weatherMult = 0.4f;  break;
                default:                   _weatherMult = 1.0f;  break;
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static void ApplyEmission(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = rate;
            if (!ps.isPlaying && rate > 0.1f)  ps.Play();
            else if (ps.isPlaying && rate < 0.05f) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        /// <summary>
        /// Checks whether the given quality level is a Mobile tier.
        /// Accepts the level index so callers can cache the result and only
        /// recompute when the level changes — avoiding per-frame string allocations.
        /// </summary>
        private static bool CheckIsMobileTier(int level)
        {
            if (QualitySettings.names.Length == 0) return false;
            // Clamp in case of out-of-range level
            int idx = Mathf.Clamp(level, 0, QualitySettings.names.Length - 1);
            return QualitySettings.names[idx].IndexOf("mobile", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
