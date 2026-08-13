// KhwabAura — EnvironmentClock
// Single authoritative MonoBehaviour that owns the environment clock,
// computes EnvironmentState each frame, and distributes it to all registered
// IEnvironmentConsumer implementations.
//
// Lives on: [SKY]/Sky_Controller
//
// ARCHITECTURE RULES:
//  • There must be exactly one EnvironmentClock active per scene.
//  • Consumers register/unregister via OnEnable/OnDisable — never poll per-frame.
//  • This is the only class that calls EnvironmentState.Compute().
//  • No DontDestroyOnLoad — the clock is scene-local.
//  • Real-time sync: on Awake, time can be seeded from System.DateTime if enabled.
//  • Longitude is used to compute the Local Solar Time offset.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace KhwabAura.Environment.Core
{
    /// <summary>
    /// Authoritative environment clock for the KhwabAura sky system.
    /// Advances time, computes the <see cref="EnvironmentState"/> snapshot,
    /// and pushes it to all registered <see cref="IEnvironmentConsumer"/> instances.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Environment Clock")]
    public sealed class EnvironmentClock : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Time")]
        [Tooltip("Current time of day in hours (0 = midnight, 12 = noon, 24 = midnight).")]
        [Range(0f, 24f)]
        [SerializeField] private float _timeOfDay = 10f;

        [Tooltip("Simulated time scale relative to real time. 1 = real-time, 60 = 1 min per second.")]
        [Min(0f)]
        [SerializeField] private float _timeScale = 1f;

        [Tooltip("When true, time does not advance. Useful for inspecting a fixed sky state.")]
        [SerializeField] private bool _pauseTime = false;

        [Header("Real-Time Sync")]
        [Tooltip("Seed time-of-day and day-of-year from the device's real local time on Awake. " +
                 "Disable for editor/testing with manual time values.")]
        [SerializeField] private bool _syncWithRealTime = true;

        [Header("Date & Location")]
        [Tooltip("Day of year (1-365). 172 is approximately the summer solstice (21 June). " +
                 "Overridden by SyncWithRealTime.")]
        [Range(1f, 365f)]
        [SerializeField] private float _dayOfYear = 172f;

        [Tooltip("Observer latitude in decimal degrees. Positive = North. Default 30 (subtropical).")]
        [Range(-90f, 90f)]
        [SerializeField] private float _latitude = 30f;

        [Tooltip("Observer longitude in decimal degrees. Positive = East. Used to compute Local Solar Time. " +
                 "0 = Greenwich.")]
        [Range(-180f, 180f)]
        [SerializeField] private float _longitude = 0f;

        // ── Public API — read-only properties ─────────────────────────────────

        /// <summary>The most recently computed authoritative environment state.</summary>
        public EnvironmentState CurrentState { get; private set; }

        /// <summary>Current time of day (0-24). Settable at runtime for scripted sequences.</summary>
        public float TimeOfDay
        {
            get => _timeOfDay;
            set => _timeOfDay = Mathf.Repeat(value, 24f);
        }

        /// <summary>Simulated time scale multiplier.</summary>
        public float TimeScale
        {
            get => _timeScale;
            set => _timeScale = Mathf.Max(0f, value);
        }

        /// <summary>When true, time does not advance.</summary>
        public bool PauseTime
        {
            get => _pauseTime;
            set => _pauseTime = value;
        }

        /// <summary>Day of the year (1-365).</summary>
        public float DayOfYear
        {
            get => _dayOfYear;
            set => _dayOfYear = Mathf.Clamp(value, 1f, 365f);
        }

        /// <summary>Observer latitude in decimal degrees.</summary>
        public float Latitude
        {
            get => _latitude;
            set => _latitude = Mathf.Clamp(value, -90f, 90f);
        }

        /// <summary>Observer longitude in decimal degrees. Positive = East.</summary>
        public float Longitude
        {
            get => _longitude;
            set => _longitude = Mathf.Clamp(value, -180f, 180f);
        }

        /// <summary>Whether the clock is currently seeding from real device time.</summary>
        public bool SyncWithRealTime
        {
            get => _syncWithRealTime;
            set => _syncWithRealTime = value;
        }

        // ── Scene-local instance reference ────────────────────────────────────

        /// <summary>
        /// The active EnvironmentClock for the current scene.
        /// Assigned in Awake; cleared in OnDestroy.
        /// NOT a persistent global singleton — scoped to the active scene only.
        /// Use OnEnable/OnDisable to register/unregister consumers rather than
        /// caching this reference across scene loads.
        /// </summary>
        public static EnvironmentClock Instance { get; private set; }

        // ── Consumer registry ─────────────────────────────────────────────────

        private readonly List<IEnvironmentConsumer> _consumers = new List<IEnvironmentConsumer>(16);

        /// <summary>
        /// Registers an IEnvironmentConsumer to receive state updates.
        /// Call from the consumer's OnEnable.
        /// </summary>
        public void Register(IEnvironmentConsumer consumer)
        {
            if (consumer == null || _consumers.Contains(consumer)) return;
            _consumers.Add(consumer);
        }

        /// <summary>
        /// Removes an IEnvironmentConsumer from the update list.
        /// Call from the consumer's OnDisable.
        /// </summary>
        public void Unregister(IEnvironmentConsumer consumer)
        {
            if (consumer == null) return;
            _consumers.Remove(consumer);
        }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[EnvironmentClock] Duplicate instance destroyed.", this);
                Destroy(this);
                return;
            }
            Instance = this;

            // Seed from real local time if enabled.
            // This ensures the environment immediately reflects the actual
            // time-of-day on device without any manual setup.
            if (_syncWithRealTime)
                SeedFromRealTime();

            // Compute an initial state so consumers that Register() in OnEnable
            // and immediately read CurrentState receive a valid snapshot.
            CurrentState = EnvironmentState.Compute(
                _timeOfDay, _dayOfYear, _latitude, AtmosphericPhase.Day);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            // ── Advance time ──────────────────────────────────────────────────
            if (!_pauseTime)
            {
                if (_syncWithRealTime && _timeScale == 1f)
                {
                    // Track real time precisely: re-derive local solar time each frame
                    // so drift never accumulates across long sessions.
                    SeedFromRealTime();
                }
                else
                {
                    // Convert real-time seconds to simulated hours.
                    // 1 hour = 3600 real seconds at timeScale = 1.
                    _timeOfDay = Mathf.Repeat(
                        _timeOfDay + Time.deltaTime * _timeScale / 3600f,
                        24f);
                }
            }

            // ── Compute new state ─────────────────────────────────────────────
            // EnvironmentState.Compute() is the SOLE call site for solar geometry
            // in the entire KhwabAura project.
            var newState = EnvironmentState.Compute(
                _timeOfDay, _dayOfYear, _latitude, CurrentState.Phase);

            CurrentState = newState;

            // ── Distribute to consumers ───────────────────────────────────────
            // Iterate backward to allow safe removal during callback (edge case).
            for (int i = _consumers.Count - 1; i >= 0; i--)
            {
                _consumers[i].OnEnvironmentStateUpdated(in newState);
            }
        }

        // ── Real-time seed ────────────────────────────────────────────────────

        /// <summary>
        /// Seeds <see cref="_timeOfDay"/> and <see cref="_dayOfYear"/> from the
        /// device's current local date/time, adjusted for the configured longitude
        /// to produce Local Solar Time (LST).
        /// <para>
        /// LST ≈ LocalTime + 4 × (longitude − timezone_offset_degrees).
        /// We approximate using the UTC offset from System.DateTimeOffset.
        /// </para>
        /// </summary>
        public void SeedFromRealTime()
        {
            try
            {
                DateTimeOffset now   = DateTimeOffset.Now;
                DateTime       local = now.LocalDateTime;

                // Day of year (1-365).
                _dayOfYear = local.DayOfYear;

                // Local clock time in fractional hours.
                float localHours = local.Hour + local.Minute / 60f + local.Second / 3600f;

                // Longitude correction:
                // Each degree of longitude = 4 minutes = 4/60 hours of solar time.
                // UTC offset in degrees = UTCoffset_hours × 15°.
                float utcOffsetHours = (float)now.Offset.TotalHours;
                float standardMeridian = utcOffsetHours * 15f;           // degrees
                float longitudeCorrection = (_longitude - standardMeridian) * (4f / 60f); // hours

                // Apply correction and wrap to [0, 24).
                _timeOfDay = Mathf.Repeat(localHours + longitudeCorrection, 24f);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[EnvironmentClock] SeedFromRealTime failed: {e.Message}. " +
                                 "Using inspector time.", this);
            }
        }

        // ── Editor context-menu helpers ───────────────────────────────────────

        [ContextMenu("Snap to Midnight")]
        private void SnapToMidnight()
        {
            _timeOfDay = 0f;
            Debug.Log("[EnvironmentClock] Snapped to Midnight (00:00).", this);
        }

        [ContextMenu("Snap to Sunrise")]
        private void SnapToSunrise()
        {
            _timeOfDay = 6f;
            Debug.Log("[EnvironmentClock] Snapped to Sunrise (06:00).", this);
        }

        [ContextMenu("Snap to Noon")]
        private void SnapToNoon()
        {
            _timeOfDay = 12f;
            Debug.Log("[EnvironmentClock] Snapped to Noon (12:00).", this);
        }

        [ContextMenu("Snap to Sunset")]
        private void SnapToSunset()
        {
            _timeOfDay = 18f;
            Debug.Log("[EnvironmentClock] Snapped to Sunset (18:00).", this);
        }
    }
}
