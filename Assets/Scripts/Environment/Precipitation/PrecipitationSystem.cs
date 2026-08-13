// KhwabAura — PrecipitationSystem
// IWeatherConsumer that drives Rain_System, Snow_System, Lightning_System,
// and Wind_Zone based on the authoritative WeatherState.
// Lives on: [WEATHER]
//
// Architecture:
//  • Pure consumer of WeatherState — no independent weather calculations.
//  • All precipitation intensity/type from WeatherState.
//  • Lightning is randomised but only active during Storm weather.
//  • Mobile-safe: capped particle counts, no compute.

using System.Collections;
using UnityEngine;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Precipitation
{
    /// <summary>
    /// Drives rain, snow, lightning, and wind using the authoritative
    /// <see cref="WeatherState"/> from <see cref="WeatherSystem"/>.
    /// Attach to <b>[WEATHER]</b> alongside <see cref="WeatherSystem"/>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Precipitation System")]
    public sealed class PrecipitationSystem : MonoBehaviour, IWeatherConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Scene References")]
        [SerializeField] private ParticleSystem _rainSystem;
        [SerializeField] private ParticleSystem _snowSystem;
        [SerializeField] private Light          _lightningLight;
        [SerializeField] private WindZone        _windZone;

        [Header("Rain Settings")]
        [Tooltip("Max particles per second at full rain intensity.")]
        [SerializeField] private float _rainMaxEmission  = 800f;
        [Tooltip("Max particles per second cap on mobile.")]
        [SerializeField] private float _rainMaxMobile    = 300f;
        [Tooltip("Rain particle speed (downward).")]
        [SerializeField] private float _rainSpeed        = 12f;

        [Header("Snow Settings")]
        [SerializeField] private float _snowMaxEmission  = 200f;
        [SerializeField] private float _snowMaxMobile    = 80f;
        [SerializeField] private float _snowSpeed        = 1.2f;

        [Header("Lightning")]
        [Tooltip("Minimum seconds between lightning strikes.")]
        [Min(1f)]
        [SerializeField] private float _lightningMinInterval = 3f;
        [Tooltip("Maximum seconds between lightning strikes.")]
        [Min(2f)]
        [SerializeField] private float _lightningMaxInterval = 12f;
        [Tooltip("Peak intensity of the lightning flash.")]
        [SerializeField] private float _lightningPeakIntensity = 8f;
        [Tooltip("Duration of the lightning flash in seconds.")]
        [Min(0.05f)]
        [SerializeField] private float _lightningFlashDuration = 0.18f;

        [Header("Wind")]
        [SerializeField] private float _windZoneMaxMain  = 5f;
        [SerializeField] private float _windZoneMaxTurb  = 1.5f;

        [Header("Transition Speed")]
        [SerializeField] private float _emissionSmoothTime = 2.5f;

        // ── Runtime state ─────────────────────────────────────────────────────
        private float _curRainEmission;
        private float _velRainEmission;
        private float _curSnowEmission;
        private float _velSnowEmission;
        private float _curWindMain;
        private float _velWindMain;

        private bool  _lightningActive;
        private float _lightningTimer;
        private float _nextLightningTime;

        private bool  _isMobile;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _isMobile = IsMobileTier();
            // Schedule first lightning strike
            _nextLightningTime = Random.Range(_lightningMinInterval, _lightningMaxInterval);

            // Disable lightning light initially
            if (_lightningLight != null)
            {
                _lightningLight.enabled   = false;
                _lightningLight.intensity = 0f;
            }
        }

        private void OnEnable()
        {
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void Start()
        {
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void OnDisable()
        {
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Unregister(this);
        }

        private void Update()
        {
            // Lightning is handled in Update (time-based, random, not pushed by state)
            if (_lightningActive)
                UpdateLightning();
        }

        // ── IWeatherConsumer ──────────────────────────────────────────────────

        public void OnWeatherStateChanged(in WeatherState state)
        {
            _isMobile = IsMobileTier();

            float dt = Time.deltaTime;
            float st = _emissionSmoothTime > 0f ? _emissionSmoothTime : 0.001f;

            // ── Rain ──────────────────────────────────────────────────────────
            bool  isRaining    = state.Type == WeatherType.Rain ||
                                 state.Type == WeatherType.HeavyRain ||
                                 state.Type == WeatherType.Storm;
            float rainCap      = _isMobile ? _rainMaxMobile : _rainMaxEmission;
            float targetRain   = isRaining
                ? rainCap * state.PrecipitationIntensity
                : 0f;

            _curRainEmission = Mathf.SmoothDamp(_curRainEmission, targetRain,
                                                 ref _velRainEmission, st,
                                                 float.MaxValue, dt);

            if (_rainSystem != null)
            {
                var em = _rainSystem.emission;
                em.rateOverTime = _curRainEmission;
                if (!_rainSystem.isPlaying && targetRain > 0.1f) _rainSystem.Play();
                else if (_rainSystem.isPlaying && targetRain < 0.1f && _curRainEmission < 0.5f)
                    _rainSystem.Stop(false, ParticleSystemStopBehavior.StopEmitting);

                // Wind affects rain direction — all axes must use the same curve mode.
                var velocity  = _rainSystem.velocityOverLifetime;
                velocity.enabled = true;
                float windX  = Mathf.Sin(state.WindDirection * Mathf.Deg2Rad) * state.WindStrength * 3f;
                // Use two-constant mode on all axes so Unity doesn't complain about mixed modes.
                velocity.x   = new ParticleSystem.MinMaxCurve(windX - 0.3f, windX + 0.3f);
                velocity.y   = new ParticleSystem.MinMaxCurve(-_rainSpeed - 1f, -_rainSpeed + 1f);
                velocity.z   = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
            }

            // ── Snow ──────────────────────────────────────────────────────────
            bool  isSnowing    = state.Type == WeatherType.Snow;
            float snowCap      = _isMobile ? _snowMaxMobile : _snowMaxEmission;
            float targetSnow   = isSnowing
                ? snowCap * state.PrecipitationIntensity
                : 0f;

            _curSnowEmission = Mathf.SmoothDamp(_curSnowEmission, targetSnow,
                                                 ref _velSnowEmission, st,
                                                 float.MaxValue, dt);

            if (_snowSystem != null)
            {
                var em = _snowSystem.emission;
                em.rateOverTime = _curSnowEmission;
                if (!_snowSystem.isPlaying && targetSnow > 0.1f) _snowSystem.Play();
                else if (_snowSystem.isPlaying && targetSnow < 0.1f && _curSnowEmission < 0.5f)
                    _snowSystem.Stop(false, ParticleSystemStopBehavior.StopEmitting);

                // Apply downward drift — all three axes in consistent TwoConstants mode.
                var velocity = _snowSystem.velocityOverLifetime;
                velocity.enabled = true;
                velocity.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
                velocity.y = new ParticleSystem.MinMaxCurve(-_snowSpeed - 0.2f, -_snowSpeed + 0.2f);
                velocity.z = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
            }

            // ── Wind Zone ─────────────────────────────────────────────────────
            if (_windZone != null)
            {
                float targetWind = state.WindStrength * _windZoneMaxMain;
                _curWindMain = Mathf.SmoothDamp(_curWindMain, targetWind,
                                                 ref _velWindMain, st * 0.5f,
                                                 float.MaxValue, dt);
                _windZone.windMain        = _curWindMain;
                _windZone.windTurbulence  = state.WindStrength * _windZoneMaxTurb;

                // Rotate wind zone to match wind direction
                Vector3 windEuler = _windZone.transform.eulerAngles;
                windEuler.y       = state.WindDirection;
                _windZone.transform.eulerAngles = windEuler;
            }

            // ── Lightning ─────────────────────────────────────────────────────
            _lightningActive = state.LightningEnabled;
            if (!_lightningActive && _lightningLight != null)
            {
                _lightningLight.enabled   = false;
                _lightningLight.intensity = 0f;
            }
        }

        // ── Lightning update (called in Update) ───────────────────────────────

        private void UpdateLightning()
        {
            if (_lightningLight == null) return;

            _lightningTimer += Time.deltaTime;

            if (_lightningTimer >= _nextLightningTime)
            {
                _lightningTimer     = 0f;
                _nextLightningTime  = Random.Range(_lightningMinInterval, _lightningMaxInterval);
                StartCoroutine(LightningFlash());
            }
        }

        private IEnumerator LightningFlash()
        {
            if (_lightningLight == null) yield break;

            // Quick double-flash (realistic behaviour)
            _lightningLight.enabled   = true;
            _lightningLight.intensity = _lightningPeakIntensity;
            yield return new WaitForSeconds(_lightningFlashDuration * 0.3f);
            _lightningLight.intensity = _lightningPeakIntensity * 0.3f;
            yield return new WaitForSeconds(_lightningFlashDuration * 0.15f);
            _lightningLight.intensity = _lightningPeakIntensity * 0.8f;
            yield return new WaitForSeconds(_lightningFlashDuration * 0.55f);

            // Fade out
            float t = _lightningFlashDuration;
            while (t > 0f)
            {
                t -= Time.deltaTime;
                _lightningLight.intensity = Mathf.Lerp(0f, _lightningPeakIntensity * 0.3f,
                                                        t / _lightningFlashDuration);
                yield return null;
            }
            _lightningLight.intensity = 0f;
            _lightningLight.enabled   = false;
        }

        // ── Helpers ───────────────────────────────────────────────────────────
        private static bool IsMobileTier()
        {
            string q = QualitySettings.names.Length > 0
                ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                : "PC";
            return q.ToUpperInvariant().Contains("MOBILE");
        }
    }
}
