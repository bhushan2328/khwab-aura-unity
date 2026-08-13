// KhwabAura — EnvironmentTestMode
// Phase 12: Integration test mode that allows rapid time/weather cycling
// for QA and development testing. Attach to any persistent GameObject.
// In production, disable this component.

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment
{
    /// <summary>
    /// Developer utility for testing the full environment system across all
    /// time-of-day and weather combinations. Not for production use.
    /// </summary>
    [AddComponentMenu("KhwabAura/Environment/Environment Test Mode")]
    public sealed class EnvironmentTestMode : MonoBehaviour
    {
        [Header("Time Test")]
        [Tooltip("When true, steps through the defined time presets automatically.")]
        [SerializeField] private bool _cycleTime    = false;
        [Tooltip("Seconds to hold each time preset before advancing.")]
        [Min(1f)]
        [SerializeField] private float _holdSeconds = 5f;
        [Tooltip("Time scale while at each preset (1=realtime, 60=1min/sec).")]
        [Min(0f)]
        [SerializeField] private float _cycleTimeScale = 0f; // 0 = paused at preset; value used by auto-cycle feature

        [Header("Weather Test")]
        [Tooltip("When true, cycles through weather types.")]
        [SerializeField] private bool _cycleWeather = false;
        [Min(1f)]
        [SerializeField] private float _weatherHoldSeconds = 8f;

        // ── Test preset arrays ────────────────────────────────────────────────
        private static readonly float[] _timePresets =
        {
            0.0f,   // Midnight
            3.0f,   // Deep Night
            5.5f,   // Pre-Dawn
            6.0f,   // Sunrise
            8.0f,   // Morning
            12.0f,  // Noon
            17.0f,  // Golden Hour
            18.5f,  // Sunset
            20.0f,  // Blue Hour
            22.0f,  // Night
        };

        private static readonly string[] _timeLabels =
        {
            "00:00 Midnight", "03:00 Deep Night", "05:30 Pre-Dawn",
            "06:00 Sunrise",  "08:00 Morning",    "12:00 Noon",
            "17:00 Golden Hour", "18:30 Sunset",  "20:00 Blue Hour",
            "22:00 Night",
        };

        private static readonly WeatherType[] _weatherPresets =
        {
            WeatherType.Clear,    WeatherType.Cloudy,    WeatherType.Overcast,
            WeatherType.Rain,     WeatherType.HeavyRain, WeatherType.Snow,
            WeatherType.Fog,      WeatherType.Storm,
        };

        // ── Runtime ───────────────────────────────────────────────────────────
        private int   _timeIndex    = 0;
        private int   _weatherIndex = 0;
        private float _timeTimer    = 0f;
        private float _weatherTimer = 0f;

        // ── Public snap API ───────────────────────────────────────────────────

        public void SnapToTime(int presetIndex)
        {
            if (presetIndex < 0 || presetIndex >= _timePresets.Length) return;
            var clock = EnvironmentClock.Instance;
            if (clock == null) return;
            clock.TimeOfDay = _timePresets[presetIndex];
            clock.PauseTime = true;
            Debug.Log($"[TestMode] Snapped to {_timeLabels[presetIndex]}", this);
        }

        public void SnapToWeather(WeatherType type)
        {
            var ws = WeatherSystem.Instance;
            if (ws != null) ws.SetWeather(type);
            Debug.Log($"[TestMode] Weather → {type}", this);
        }

        // Context menu helpers visible in Inspector
        [ContextMenu("Next Time Preset")]
        public void NextTimePreset()
        {
            _timeIndex = (_timeIndex + 1) % _timePresets.Length;
            SnapToTime(_timeIndex);
        }

        [ContextMenu("Next Weather Preset")]
        public void NextWeatherPreset()
        {
            _weatherIndex = (_weatherIndex + 1) % _weatherPresets.Length;
            SnapToWeather(_weatherPresets[_weatherIndex]);
        }

        [ContextMenu("Snap Midnight")]   private void SnapMidnight()    => SnapToTime(0);
        [ContextMenu("Snap Sunrise")]    private void SnapSunrise()     => SnapToTime(3);
        [ContextMenu("Snap Noon")]       private void SnapNoon()        => SnapToTime(5);
        [ContextMenu("Snap Golden Hour")]private void SnapGolden()      => SnapToTime(6);
        [ContextMenu("Snap Sunset")]     private void SnapSunset()      => SnapToTime(7);
        [ContextMenu("Weather Clear")]   private void WxClear()         => SnapToWeather(WeatherType.Clear);
        [ContextMenu("Weather Rain")]    private void WxRain()          => SnapToWeather(WeatherType.Rain);
        [ContextMenu("Weather Storm")]   private void WxStorm()         => SnapToWeather(WeatherType.Storm);
        [ContextMenu("Weather Snow")]    private void WxSnow()          => SnapToWeather(WeatherType.Snow);

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Update()
        {
            if (_cycleTime)
            {
                // Apply the configured time scale while cycling
                var clock = EnvironmentClock.Instance;
                if (clock != null && _cycleTimeScale >= 0f)
                    clock.TimeScale = _cycleTimeScale;

                _timeTimer += Time.deltaTime;
                if (_timeTimer >= _holdSeconds)
                {
                    _timeTimer = 0f;
                    _timeIndex = (_timeIndex + 1) % _timePresets.Length;
                    SnapToTime(_timeIndex);
                }
            }

            if (_cycleWeather)
            {
                _weatherTimer += Time.deltaTime;
                if (_weatherTimer >= _weatherHoldSeconds)
                {
                    _weatherTimer = 0f;
                    _weatherIndex = (_weatherIndex + 1) % _weatherPresets.Length;
                    SnapToWeather(_weatherPresets[_weatherIndex]);
                }
            }
        }
    }
}
