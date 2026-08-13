// KhwabAura — AuraCore
// Central environment orchestrator — Phase 9.
// Coordinates all environment subsystems but performs NO calculations itself.
// It merely holds references, validates the chain on startup, and provides
// runtime API for external callers (UI, future GPS/weather providers).
//
// ARCHITECTURE RULES:
//  • AuraCore does NOT compute solar elevation, time, or weather.
//  • AuraCore does NOT replace EnvironmentClock as the authoritative clock.
//  • AuraCore is a convenience coordinator and scene entry point.
//  • All calculation authority remains in EnvironmentClock → EnvironmentState.
//  • AuraCore exposes the Aura lifecycle API (activate/deactivate/isActive).

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment
{
    /// <summary>
    /// Central coordinator for the KhwabAura environment.
    /// Provides a single validated scene entry point without duplicating any
    /// calculation logic.  Attach to a root coordinator object or [SKY].
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Aura Core")]
    public sealed class AuraCore : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Core References (auto-resolved if null)")]
        [SerializeField] private EnvironmentClock       _clock;
        [SerializeField] private WeatherSystem          _weather;
        [SerializeField] private AuraLifecycleController _lifecycle;

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>Singleton accessor (scene-local, not persistent).</summary>
        public static AuraCore Instance { get; private set; }

        /// <summary>Fast access to current environment state.</summary>
        public EnvironmentState CurrentEnvironment =>
            _clock != null ? _clock.CurrentState : EnvironmentState.Default();

        /// <summary>Fast access to current weather state.</summary>
        public WeatherState CurrentWeather =>
            _weather != null ? _weather.CurrentState : WeatherState.Clear();

        // ── Lifecycle API pass-throughs ───────────────────────────────────────

        /// <summary>Activates the Aura environment (OFF → STARTING → ACTIVE).</summary>
        public void ActivateAura()
        {
            if (_lifecycle != null) _lifecycle.ActivateAura();
            else Debug.LogWarning("[AuraCore] AuraLifecycleController not found.", this);
        }

        /// <summary>Deactivates the Aura environment (ACTIVE → STOPPING → OFF).</summary>
        public void DeactivateAura()
        {
            if (_lifecycle != null) _lifecycle.DeactivateAura();
            else Debug.LogWarning("[AuraCore] AuraLifecycleController not found.", this);
        }

        /// <summary>Returns true when the Aura is Active or Starting.</summary>
        public bool IsAuraActive() =>
            _lifecycle != null && _lifecycle.IsAuraActive();

        /// <summary>Current Aura lifecycle state.</summary>
        public AuraState AuraState =>
            _lifecycle != null ? _lifecycle.State : KhwabAura.Environment.AuraState.Off;

        // ── Time control pass-throughs ────────────────────────────────────────

        /// <summary>Set time of day (hours 0-24).</summary>
        public void SetTimeOfDay(float hours)
        {
            if (_clock != null) _clock.TimeOfDay = hours;
        }

        /// <summary>Set simulated time scale multiplier.</summary>
        public void SetTimeScale(float scale)
        {
            if (_clock != null) _clock.TimeScale = scale;
        }

        /// <summary>Pause or resume time.</summary>
        public void SetTimePaused(bool paused)
        {
            if (_clock != null) _clock.PauseTime = paused;
        }

        // ── Weather control pass-throughs ─────────────────────────────────────

        /// <summary>Change weather type immediately.</summary>
        public void SetWeather(WeatherType type)
        {
            if (_weather != null) _weather.SetWeather(type);
        }

        /// <summary>Set wind direction (degrees, 0=North, 90=East).</summary>
        public void SetWindDirection(float degrees)
        {
            if (_weather != null) _weather.SetWindDirection(degrees);
        }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;

            // Auto-resolve references if not assigned in Inspector
            if (_clock     == null) _clock     = EnvironmentClock.Instance
                                                 ?? FindAnyObjectByType<EnvironmentClock>();
            if (_weather   == null) _weather   = WeatherSystem.Instance
                                                 ?? FindAnyObjectByType<WeatherSystem>();
            if (_lifecycle == null) _lifecycle = AuraLifecycleController.Instance
                                                 ?? FindAnyObjectByType<AuraLifecycleController>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            ValidateChain();
        }

        // ── Validation ────────────────────────────────────────────────────────

        private void ValidateChain()
        {
            if (_clock == null)
                Debug.LogWarning("[AuraCore] EnvironmentClock not found. Sky system inactive.", this);
            if (_weather == null)
                Debug.LogWarning("[AuraCore] WeatherSystem not found. Weather inactive.", this);
            if (_lifecycle == null)
                Debug.LogWarning("[AuraCore] AuraLifecycleController not found. Lifecycle API disabled.", this);

            Debug.Log($"[AuraCore] Environment chain ready. " +
                      $"Phase={CurrentEnvironment.Phase}, " +
                      $"Weather={CurrentWeather.Type}, " +
                      $"AuraState={AuraState}", this);
        }
    }
}
