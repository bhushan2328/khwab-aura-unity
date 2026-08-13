// KhwabAura — EnvironmentRefreshScheduler
// Drives the ~5-minute real-world environment refresh cycle.
//
// Responsibilities:
//  1. Polls the GPS location provider periodically.
//  2. Triggers a weather data fetch from IWeatherProvider every ~5 minutes.
//  3. When new weather data arrives, applies it to WeatherSystem smoothly.
//  4. Does NOT jump visual state — WeatherSystem's existing smooth transitions
//     handle all visual interpolation.
//  5. Syncs EnvironmentClock location on every GPS update.
//
// Architecture:
//  • No duplicate clock/solar calculations.
//  • No bypassing of WeatherSystem.SetWeatherState().
//  • The 5-minute interval is randomised ±30 seconds to prevent all users
//    hitting the API simultaneously (thundering herd avoidance).
//  • Gracefully handles no network / no GPS.

using System;
using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Location;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment
{
    /// <summary>
    /// Schedules periodic (~5 min) real-world environment data refreshes
    /// (GPS location + live weather) and applies updates smoothly via
    /// <see cref="WeatherSystem.SetWeatherState"/>.
    /// Attach to the same root as <see cref="AuraCore"/> or any persistent root.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Environment Refresh Scheduler")]
    public sealed class EnvironmentRefreshScheduler : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Refresh Interval")]
        [Tooltip("Base interval between weather/location refreshes in seconds. " +
                 "Actual interval is randomised ±30 s to avoid thundering herd.")]
        [Min(60f)]
        [SerializeField] private float _refreshIntervalSeconds = 300f;  // 5 minutes

        [Tooltip("Randomisation range around the base interval (seconds).")]
        [Min(0f)]
        [SerializeField] private float _intervalJitter = 30f;

        [Header("References")]
        [Tooltip("The GPS provider. Falls back to MockGeoProvider if null.")]
        [SerializeField] private MonoBehaviour _geoProviderComponent;

        [Tooltip("The weather provider. If null, weather is not updated from live data.")]
        [SerializeField] private OpenMeteoWeatherProvider _weatherProvider;

        [Header("Debug")]
        [Tooltip("Trigger a manual refresh immediately in the Inspector.")]
        [SerializeField] private bool _forceRefreshNow = false;

        // ── Runtime state ─────────────────────────────────────────────────────
        private float       _nextRefreshAt;
        private IGeoProvider _geoProvider;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Resolve geo provider from the assigned component or by searching the scene.
            _geoProvider = _geoProviderComponent as IGeoProvider;
            if (_geoProvider == null)
                _geoProvider = GetComponentInParent<IGeoProvider>()
                            ?? (IGeoProvider)FindAnyObjectByType<UnityLocationProvider>()
                            ?? FindAnyObjectByType<MockGeoProvider>();

            // Schedule first refresh after a short warm-up so the scene has time
            // to initialise before the first network call.
            _nextRefreshAt = Time.time + 5f;

            // Hook into weather provider events.
            if (_weatherProvider != null)
                _weatherProvider.OnWeatherDataReceived += OnNewWeatherData;
        }

        private void OnDestroy()
        {
            if (_weatherProvider != null)
                _weatherProvider.OnWeatherDataReceived -= OnNewWeatherData;
        }

        private void Update()
        {
#if UNITY_EDITOR
            if (_forceRefreshNow)
            {
                _forceRefreshNow = false;
                DoRefresh();
                return;
            }
#endif
            if (Time.time >= _nextRefreshAt)
                DoRefresh();
        }

        // ── Refresh logic ─────────────────────────────────────────────────────

        private void DoRefresh()
        {
            // Schedule next refresh with jitter.
            float jitter = UnityEngine.Random.Range(-_intervalJitter, _intervalJitter);
            _nextRefreshAt = Time.time + _refreshIntervalSeconds + jitter;

            // ── 1. GPS update ─────────────────────────────────────────────────
            if (_geoProvider != null && _geoProvider.IsAvailable)
            {
                var coords = _geoProvider.Coordinates;

                if (EnvironmentClock.Instance != null)
                {
                    EnvironmentClock.Instance.Latitude  = coords.Latitude;
                    EnvironmentClock.Instance.Longitude = coords.Longitude;
                    if (EnvironmentClock.Instance.SyncWithRealTime)
                        EnvironmentClock.Instance.SeedFromRealTime();
                }
            }

            // ── 2. Weather fetch ──────────────────────────────────────────────
            if (_weatherProvider != null && _geoProvider != null)
            {
                GeoCoordinates loc = _geoProvider.IsAvailable
                    ? _geoProvider.Coordinates
                    : GeoCoordinates.Default();

                _weatherProvider.RequestWeatherUpdate(loc);
                Debug.Log($"[RefreshScheduler] Refreshing weather for {loc}", this);
            }
        }

        // ── Weather data callback ─────────────────────────────────────────────

        private void OnNewWeatherData(WeatherProviderData data)
        {
            if (!data.IsValid) return;

            var ws = WeatherSystem.Instance;
            if (ws == null) return;

            // Convert live data to a WeatherState.
            // WindStrength: normalise windSpeed from [0..80 km/h] → [0..1].
            float windStrength = Mathf.Clamp01(data.WindSpeedKmh / 80f);

            // Build a custom WeatherState from the live data.
            // Base it on the ForType preset but override cloud/wind/fog with actual values.
            var baseState = WeatherState.ForType(data.Type, data.WindDirectionDegrees);

            // Override cloud coverage and wind with actual measured values.
            float cloudCover = Mathf.Lerp(baseState.CloudCoverage,
                                          data.CloudCoverFraction, 0.7f);
            cloudCover = Mathf.Clamp01(cloudCover);

            var liveState = new WeatherState(
                type:                    data.Type,
                cloudCoverage:           cloudCover,
                precipitationIntensity:  baseState.PrecipitationIntensity,
                fogIntensity:            baseState.FogIntensity,
                windStrength:            windStrength,
                windDirection:           data.WindDirectionDegrees,
                lightningEnabled:        baseState.LightningEnabled,
                lightingMood:            baseState.LightingMood);

            // Apply smoothly via WeatherSystem — all visual transitions handled there.
            ws.SetWeatherState(in liveState);

            Debug.Log($"[RefreshScheduler] Weather applied: {data.Type} " +
                      $"(cloud={cloudCover:P0}, wind={windStrength:P0})", this);
        }
    }
}
