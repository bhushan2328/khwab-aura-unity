// KhwabAura — WeatherAtmosBridge
// IWeatherConsumer that translates WeatherState fog/visibility intensity
// into AtmosphericSystem haze multiplier changes.
// Lives on: [WEATHER]  (alongside WeatherSystem and WeatherCloudBridge)
//
// Architecture:
//  • Pure consumer of WeatherState — no independent calculations.
//  • Calls AtmosphericSystem.SetWeatherHazeMult() when weather changes.
//  • Separation of concerns: AtmosphericSystem stays unaware of weather types;
//    this bridge translates WeatherState.FogIntensity to a multiplier.

using UnityEngine;
using KhwabAura.Environment.Atmosphere;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Precipitation
{
    /// <summary>
    /// Bridges <see cref="WeatherState"/> fog intensity to
    /// <see cref="AtmosphericSystem.SetWeatherHazeMult"/>.
    /// Attach to <b>[WEATHER]</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Weather Atmos Bridge")]
    public sealed class WeatherAtmosBridge : MonoBehaviour, IWeatherConsumer
    {
        [Header("Atmospheric System Reference")]
        [SerializeField] private AtmosphericSystem _atmosphericSystem;

        [Header("Haze Multiplier Range")]
        [Tooltip("Haze multiplier at FogIntensity = 0 (clear weather). 1 = no extra haze.")]
        [Min(0f)] [SerializeField] private float _hazeMultMin = 1.0f;
        [Tooltip("Haze multiplier at FogIntensity = 1 (maximum fog). Roughly 5–8× base density.")]
        [Min(0f)] [SerializeField] private float _hazeMultMax = 8.0f;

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

        public void OnWeatherStateChanged(in WeatherState state)
        {
            if (_atmosphericSystem == null) return;
            // Map FogIntensity 0–1 → haze multiplier min–max
            float mult = Mathf.Lerp(_hazeMultMin, _hazeMultMax, state.FogIntensity);
            _atmosphericSystem.SetWeatherHazeMult(mult);
        }
    }
}
