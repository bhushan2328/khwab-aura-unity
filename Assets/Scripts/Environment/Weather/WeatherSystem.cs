// KhwabAura — WeatherSystem
// Central weather controller. Owns the authoritative WeatherState and distributes
// it to all registered IWeatherConsumer implementations.
// Lives on: [WEATHER]
//
// Currently uses MOCK weather data (no GPS, no external API).
// Architecture supports future replacement of SetWeather() call-site with a
// real WeatherProvider without changing consumer subsystems.
//
// The WeatherSystem is itself an IEnvironmentConsumer so it can adjust
// lighting mood and cloud coverage by cooperating with EnvironmentState.

using System.Collections.Generic;
using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Weather
{
    /// <summary>
    /// Authoritative weather controller for KhwabAura.
    /// Maintains the current <see cref="WeatherState"/> and distributes it
    /// to all registered <see cref="IWeatherConsumer"/> instances.
    /// Attach to <b>[WEATHER]</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Weather System")]
    public sealed class WeatherSystem : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Initial Weather")]
        [Tooltip("Starting weather type when the scene loads.")]
        [SerializeField] private WeatherType _initialWeather = WeatherType.Clear;

        [Tooltip("Initial wind direction in degrees (0=N, 90=E, 180=S, 270=W).")]
        [Range(0f, 360f)]
        [SerializeField] private float _windDirection = 270f;

        [Header("Mock Cycle (Editor Testing)")]
        [Tooltip("When true, cycles through weather types automatically for testing.")]
        [SerializeField] private bool _enableMockCycle = false;

        [Tooltip("Seconds between each mock weather change.")]
        [Min(5f)]
        [SerializeField] private float _mockCycleInterval = 30f;

        // ── Public state ──────────────────────────────────────────────────────

        /// <summary>The current authoritative weather state.</summary>
        public WeatherState CurrentState { get; private set; }

        /// <summary>Singleton accessor (scene-local, not persistent).</summary>
        public static WeatherSystem Instance { get; private set; }

        // ── Consumer registry ─────────────────────────────────────────────────
        private readonly List<IWeatherConsumer> _consumers = new List<IWeatherConsumer>(8);

        // ── Mock cycle ────────────────────────────────────────────────────────
        private float _mockTimer;
        private int   _mockIndex;
        private static readonly WeatherType[] _mockSequence =
        {
            WeatherType.Clear, WeatherType.Cloudy, WeatherType.Overcast,
            WeatherType.Rain, WeatherType.HeavyRain, WeatherType.Storm,
            WeatherType.Snow, WeatherType.Fog
        };

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            CurrentState = WeatherState.ForType(_initialWeather, _windDirection);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
        }

        private void Start()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
            // Push initial state to all consumers
            NotifyConsumers();
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Change the active weather.  Notifies all registered consumers immediately.
        /// </summary>
        public void SetWeather(WeatherType type)
        {
            CurrentState = WeatherState.ForType(type, _windDirection);
            NotifyConsumers();
        }

        /// <summary>Sets weather from a pre-built state (for external providers).</summary>
        public void SetWeatherState(in WeatherState state)
        {
            CurrentState = state;
            NotifyConsumers();
        }

        /// <summary>Sets the wind direction (degrees) and refreshes consumers.</summary>
        public void SetWindDirection(float degrees)
        {
            _windDirection = degrees % 360f;
            CurrentState   = WeatherState.ForType(CurrentState.Type, _windDirection);
            NotifyConsumers();
        }

        public void Register(IWeatherConsumer consumer)
        {
            if (consumer == null || _consumers.Contains(consumer)) return;
            _consumers.Add(consumer);
            var snapshot = CurrentState;
            consumer.OnWeatherStateChanged(in snapshot);  // immediate init push
        }

        public void Unregister(IWeatherConsumer consumer)
        {
            if (consumer == null) return;
            _consumers.Remove(consumer);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        public void OnEnvironmentStateUpdated(in EnvironmentState envState)
        {
            // Mock weather cycle for editor testing
            if (_enableMockCycle)
            {
                _mockTimer += Time.deltaTime;
                if (_mockTimer >= _mockCycleInterval)
                {
                    _mockTimer = 0f;
                    _mockIndex = (_mockIndex + 1) % _mockSequence.Length;
                    SetWeather(_mockSequence[_mockIndex]);
                }
            }
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private void NotifyConsumers()
        {
            var snapshot = CurrentState;
            for (int i = _consumers.Count - 1; i >= 0; i--)
                _consumers[i].OnWeatherStateChanged(in snapshot);
        }
    }
}
