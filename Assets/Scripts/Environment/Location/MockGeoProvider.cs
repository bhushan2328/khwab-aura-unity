// KhwabAura — MockGeoProvider
// Mock implementation of IGeoProvider that returns a fixed default location.
// Used while real GPS/Android integration is pending.
// Replace or supplement with a real GPS implementation for production.

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Location;

namespace KhwabAura.Environment.Location
{
    /// <summary>
    /// Mock geographic location provider that always returns a fixed
    /// <see cref="GeoCoordinates"/>. Attach to any GameObject alongside
    /// <see cref="AuraCore"/> for testing without a real device.
    /// </summary>
    [AddComponentMenu("KhwabAura/Environment/Mock Geo Provider")]
    public sealed class MockGeoProvider : MonoBehaviour, IGeoProvider
    {
        [Header("Mock Location")]
        [Tooltip("Mock latitude (decimal degrees, positive=North).")]
        [Range(-90f, 90f)]
        [SerializeField] private float _latitude  = 33.7f;   // Islamabad

        [Tooltip("Mock longitude (decimal degrees, positive=East).")]
        [Range(-180f, 180f)]
        [SerializeField] private float _longitude = 73.0f;

        [Tooltip("Mock altitude above sea level (metres).")]
        [SerializeField] private float _altitude  = 507f;

        [Header("Sync to EnvironmentClock")]
        [Tooltip("When true, automatically updates EnvironmentClock latitude and longitude from this provider.")]
        [SerializeField] private bool _syncToEnvironmentClock = true;

        // ── IGeoProvider ──────────────────────────────────────────────────────

        public bool           IsAvailable  => true;
        public GeoCoordinates Coordinates  => new GeoCoordinates(_latitude, _longitude, _altitude);

        public void RequestLocation() { /* Mock: always available */ }
        public void StopLocation()    { /* Mock: nothing to stop  */ }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Start()
        {
            if (_syncToEnvironmentClock && EnvironmentClock.Instance != null)
            {
                EnvironmentClock.Instance.Latitude  = _latitude;
                EnvironmentClock.Instance.Longitude = _longitude;
                // Re-seed real time now that location is set so solar offset is correct
                if (EnvironmentClock.Instance.SyncWithRealTime)
                    EnvironmentClock.Instance.SeedFromRealTime();
                Debug.Log($"[MockGeoProvider] Set clock location to ({_latitude}°N, {_longitude}°E)", this);
            }
        }

        private void OnValidate()
        {
            // Live update in Editor
            if (_syncToEnvironmentClock && EnvironmentClock.Instance != null)
            {
                EnvironmentClock.Instance.Latitude  = _latitude;
                EnvironmentClock.Instance.Longitude = _longitude;
            }
        }
    }
}
