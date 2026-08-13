// KhwabAura — UnityLocationProvider
// Concrete IGeoProvider that uses Unity's Input.location service
// to obtain real GPS coordinates on Android/iOS.
//
// Architecture:
//  • Implements IGeoProvider — drop-in replacement for MockGeoProvider.
//  • Syncs latitude/longitude to EnvironmentClock when location is available.
//  • Handles permission-denied and unsupported hardware gracefully.
//  • Polls location every _updateIntervalSeconds (default 60s) to avoid battery drain.
//  • Falls back to GeoCoordinates.Default() (Islamabad) when location is unavailable.
//  • Safe to attach on any device — no crash when location is denied.

using System.Collections;
using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Location
{
    /// <summary>
    /// Real GPS location provider using Unity's <see cref="Input.location"/> service.
    /// Attach to any persistent root GameObject.
    /// Falls back to <see cref="GeoCoordinates.Default"/> if GPS is unavailable or denied.
    /// </summary>
    [AddComponentMenu("KhwabAura/Environment/Unity Location Provider")]
    public sealed class UnityLocationProvider : MonoBehaviour, IGeoProvider
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Location Settings")]
        [Tooltip("Desired accuracy in metres. Smaller = more battery. 100m is suitable for weather/solar.")]
        [SerializeField] private float _desiredAccuracy = 100f;

        [Tooltip("Minimum distance change in metres before a location update is fired.")]
        [SerializeField] private float _updateDistance = 100f;

        [Tooltip("How often (seconds) to re-check if location has changed and sync to clock.")]
        [Min(10f)]
        [SerializeField] private float _updateIntervalSeconds = 60f;

        [Tooltip("Timeout in seconds when waiting for the first GPS fix.")]
        [Min(5f)]
        [SerializeField] private float _initTimeoutSeconds = 20f;

        [Header("Fallback")]
        [Tooltip("Use this location when GPS is unavailable or denied.")]
        [SerializeField] private float _fallbackLatitude  = 33.7f;  // Islamabad
        [SerializeField] private float _fallbackLongitude = 73.0f;

        [Header("Sync to EnvironmentClock")]
        [Tooltip("Automatically push latitude/longitude to EnvironmentClock when location updates.")]
        [SerializeField] private bool _syncToEnvironmentClock = true;

        // ── IGeoProvider ──────────────────────────────────────────────────────

        /// <summary>True when a real GPS fix has been obtained.</summary>
        public bool IsAvailable { get; private set; }

        /// <summary>
        /// The most recent GPS coordinates.
        /// Returns the fallback location until a real fix is obtained.
        /// </summary>
        public GeoCoordinates Coordinates { get; private set; }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Start with the fallback so the environment has a valid location
            // even before the GPS fix arrives.
            Coordinates  = new GeoCoordinates(_fallbackLatitude, _fallbackLongitude);
            IsAvailable  = false;
        }

        private void Start()
        {
#if UNITY_ANDROID || UNITY_IOS
            RequestLocation();
#else
            // In the Editor or non-mobile platforms, use the fallback and log a note.
            Debug.Log("[UnityLocationProvider] GPS not available on this platform. Using fallback location.", this);
            ApplyLocation(Coordinates);
#endif
        }

        private void OnDisable()
        {
            StopLocation();
        }

        // ── IGeoProvider API ──────────────────────────────────────────────────

        public void RequestLocation()
        {
            if (!Input.location.isEnabledByUser)
            {
                Debug.LogWarning("[UnityLocationProvider] Location permission is not granted. " +
                                 "Using fallback location.", this);
                ApplyLocation(Coordinates);
                return;
            }
            StartCoroutine(StartLocationCoroutine());
        }

        public void StopLocation()
        {
            Input.location.Stop();
            IsAvailable = false;
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private IEnumerator StartLocationCoroutine()
        {
            // Start the location service.
            Input.location.Start(_desiredAccuracy, _updateDistance);

            // Wait for it to initialise with a timeout.
            float elapsed = 0f;
            while (Input.location.status == LocationServiceStatus.Initializing
                   && elapsed < _initTimeoutSeconds)
            {
                yield return new WaitForSeconds(0.5f);
                elapsed += 0.5f;
            }

            if (Input.location.status == LocationServiceStatus.Failed ||
                Input.location.status == LocationServiceStatus.Stopped)
            {
                Debug.LogWarning("[UnityLocationProvider] GPS service failed to start. " +
                                 "Using fallback location.", this);
                ApplyLocation(Coordinates);
                yield break;
            }

            // First fix obtained.
            PushLocationUpdate();

            // Poll periodically for ongoing location updates.
            while (true)
            {
                yield return new WaitForSeconds(_updateIntervalSeconds);
                if (Input.location.status == LocationServiceStatus.Running)
                    PushLocationUpdate();
            }
        }

        private void PushLocationUpdate()
        {
            var loc = Input.location.lastData;
            var coords = new GeoCoordinates(loc.latitude, loc.longitude, loc.altitude);
            IsAvailable = true;
            ApplyLocation(coords);
            Debug.Log($"[UnityLocationProvider] GPS fix: {coords}", this);
        }

        private void ApplyLocation(GeoCoordinates coords)
        {
            Coordinates = coords;
            if (_syncToEnvironmentClock && EnvironmentClock.Instance != null)
            {
                EnvironmentClock.Instance.Latitude  = coords.Latitude;
                EnvironmentClock.Instance.Longitude = coords.Longitude;
                if (EnvironmentClock.Instance.SyncWithRealTime)
                    EnvironmentClock.Instance.SeedFromRealTime();
            }
        }
    }
}
