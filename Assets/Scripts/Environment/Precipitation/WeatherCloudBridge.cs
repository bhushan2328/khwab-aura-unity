// KhwabAura — WeatherCloudBridge
// IWeatherConsumer that translates WeatherState cloud coverage/density targets
// into CloudSystem inspector overrides via the existing CloudSystem API.
// Lives on: [WEATHER]
//
// This bridge allows WeatherSystem to override cloud coverage without
// CloudSystem needing to know about weather — clean separation of concerns.

using UnityEngine;
using KhwabAura.Environment.Cloud;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Precipitation
{
    /// <summary>
    /// Bridges <see cref="WeatherState"/> to <see cref="CloudSystem"/> coverage overrides.
    /// Attach to <b>[WEATHER]</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Weather Cloud Bridge")]
    public sealed class WeatherCloudBridge : MonoBehaviour, IWeatherConsumer
    {
        [Header("Cloud System Reference")]
        [SerializeField] private CloudSystem _cloudSystem;

        [Header("Coverage Ranges by Weather")]
        [Tooltip("How much the weather coverage overrides the time-of-day coverage. 0=no override, 1=full override.")]
        [Range(0f, 1f)]
        [SerializeField] private float _overrideStrength = 0.85f;

        // Weather-driven coverage targets (will be smoothly applied)
        private float _targetCoverageOverride = -1f; // -1 = use default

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
            // Pass cloud coverage from WeatherState to CloudSystem via public method
            if (_cloudSystem == null) return;
            _targetCoverageOverride = state.CloudCoverage;
            _cloudSystem.SetWeatherCoverageOverride(_targetCoverageOverride, _overrideStrength);
        }
    }
}
