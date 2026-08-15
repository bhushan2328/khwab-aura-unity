// KhwabAura — AuraAndroidBridge
// Unity-side Android integration bridge.
//
// This script provides two integration mechanisms:
//
// MECHANISM 1 — UnitySendMessage (existing Unity Android plugin pattern):
//   The Khwab Android app calls:
//     UnityPlayer.UnitySendMessage("AuraAndroidBridge", "ActivateAura", "");
//     UnityPlayer.UnitySendMessage("AuraAndroidBridge", "DeactivateAura", "");
//     UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SetLocation", "33.7,73.0,507");
//     UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SetWeather", "Rain");
//
// MECHANISM 2 — AndroidJavaObject callback (if using a custom Android activity):
//   The existing AndroidJavaProxy or plugin can call the static methods directly.
//
// REQUIRED ANDROID-SIDE IMPLEMENTATION:
//   The Khwab Android application must call one of the above mechanisms from its
//   voice command processing layer:
//     Intent/Command: "Activate Aura" or "Activate Khwab Aura"  → ActivateAura
//     Intent/Command: "Deactivate Aura"                          → DeactivateAura
//
//   The Android application also needs to:
//   1. Embed Unity as a library (Unity as a Library / UAL pattern).
//   2. Keep the Unity Activity in the background.
//   3. Place the Unity SurfaceView behind the Khwab UI layer.
//   4. Manage the Unity lifecycle (pause/resume with the app).
//
// WHAT THIS BRIDGE DOES NOT DO:
//   • It does not provide the Android voice recognition system.
//   • It does not provide the Android UI overlay mechanism.
//   • It does not start/stop the Android application lifecycle.
//
// KNOWN LIMITATION:
//   Android-side integration cannot be fully tested or completed without
//   access to the Khwab Android repository and Unity as a Library setup.
//   This bridge provides the complete Unity-side contract.

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Integration
{
    /// <summary>
    /// Unity-side bridge for Android → KhwabAura communication.
    /// The GameObject this is attached to must be named exactly <c>"AuraAndroidBridge"</c>
    /// for <c>UnityPlayer.UnitySendMessage</c> to reach it.
    /// </summary>
    [AddComponentMenu("KhwabAura/Integration/Aura Android Bridge")]
    public sealed class AuraAndroidBridge : MonoBehaviour
    {
        // ── Singleton ─────────────────────────────────────────────────────────

        public static AuraAndroidBridge Instance { get; private set; }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // Rename to the expected bridge name so UnitySendMessage can find it.
            gameObject.name = "AuraAndroidBridge";

            // Persist across scene loads — the bridge must always be reachable.
            DontDestroyOnLoad(gameObject);

            Debug.Log("[AuraAndroidBridge] Bridge initialised. " +
                      "Android can call UnitySendMessage(\"AuraAndroidBridge\", ...) now.", this);

            // Notify Android that the Unity scripting runtime is ready and this
            // bridge GameObject is reachable via UnitySendMessage.
            // This replaces the heuristic 1000ms delay used in UnityAuraManager.
            NotifyAndroidReady();
        }

        /// <summary>
        /// Calls the static <c>onUnityReady()</c> method on the Android
        /// <c>com.toblad.khwab.aura.UnityAuraBridgeCallback</c> helper class.
        /// This signals that Awake() has completed and UnitySendMessage can
        /// now reach this GameObject reliably.
        /// No-op on non-Android platforms or in the Editor.
        /// </summary>
        private static void NotifyAndroidReady()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var bridgeClass = new AndroidJavaClass(
                    "com.toblad.khwab.aura.UnityAuraBridgeCallback");
                bridgeClass.CallStatic("onUnityReady");
                Debug.Log("[AuraAndroidBridge] NotifyAndroidReady() → onUnityReady() called.");
            }
            catch (System.Exception e)
            {
                Debug.LogError(
                    $"[AuraAndroidBridge] NotifyAndroidReady() failed: {e.Message}");
            }
#else
            Debug.Log("[AuraAndroidBridge] NotifyAndroidReady() — non-Android platform, skipped.");
#endif
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ── UnitySendMessage receivers ────────────────────────────────────────
        // These methods are called by name from Android via UnitySendMessage.
        // The parameter names MUST match exactly.

        /// <summary>
        /// Called by Android voice command "Activate Aura" or "Activate Khwab Aura".
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "ActivateAura", "");
        /// </summary>
        public void ActivateAura(string _)
        {
            Debug.Log("[AuraAndroidBridge] ActivateAura received from Android.", this);
            var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
            if (lc != null)
                lc.ActivateAura();
            else
                Debug.LogWarning("[AuraAndroidBridge] AuraLifecycleController not found.", this);
        }

        /// <summary>
        /// Called by Android to deactivate the Aura.
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "DeactivateAura", "");
        /// </summary>
        public void DeactivateAura(string _)
        {
            Debug.Log("[AuraAndroidBridge] DeactivateAura received from Android.", this);
            var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
            if (lc != null)
                lc.DeactivateAura();
            else
                Debug.LogWarning("[AuraAndroidBridge] AuraLifecycleController not found.", this);
        }

        /// <summary>
        /// Returns whether the Aura is active as a string for Android callback.
        /// Android can poll this or receive it via a callback after activating.
        /// </summary>
        public string IsAuraActive()
        {
            var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
            return (lc != null && lc.IsAuraActive()).ToString().ToLower();
        }

        /// <summary>
        /// Injects a GPS location from Android.
        /// Format: "latitude,longitude" or "latitude,longitude,altitudeMetres"
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SetLocation", "33.7,73.0,507");
        /// </summary>
        public void SetLocation(string locationString)
        {
            if (string.IsNullOrEmpty(locationString)) return;

            try
            {
                string[] parts = locationString.Split(',');
                if (parts.Length < 2)
                {
                    Debug.LogWarning($"[AuraAndroidBridge] SetLocation: invalid format '{locationString}'", this);
                    return;
                }

                float lat = float.Parse(parts[0].Trim(),
                    System.Globalization.CultureInfo.InvariantCulture);
                float lon = float.Parse(parts[1].Trim(),
                    System.Globalization.CultureInfo.InvariantCulture);

                var clock = EnvironmentClock.Instance;
                if (clock != null)
                {
                    clock.Latitude  = lat;
                    clock.Longitude = lon;
                    if (clock.SyncWithRealTime)
                        clock.SeedFromRealTime();
                    Debug.Log($"[AuraAndroidBridge] Location set: ({lat}°N, {lon}°E)", this);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[AuraAndroidBridge] SetLocation parse error: {e.Message}", this);
            }
        }

        /// <summary>
        /// Forces a specific weather type from Android (for testing or overrides).
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SetWeather", "Rain");
        /// Supported values: Clear, Cloudy, Overcast, Rain, HeavyRain, Snow, Fog, Storm
        /// </summary>
        public void SetWeather(string weatherTypeName)
        {
            if (string.IsNullOrEmpty(weatherTypeName)) return;

            try
            {
                var type = (WeatherType)System.Enum.Parse(
                    typeof(WeatherType), weatherTypeName, ignoreCase: true);

                var ws = WeatherSystem.Instance;
                if (ws != null)
                {
                    ws.SetWeather(type);
                    Debug.Log($"[AuraAndroidBridge] Weather set to {type} by Android.", this);
                }
            }
            catch (System.ArgumentException)
            {
                Debug.LogWarning($"[AuraAndroidBridge] Unknown weather type: '{weatherTypeName}'", this);
            }
        }

        /// <summary>
        /// Sets the time of day from Android (for testing or special modes).
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SetTimeOfDay", "18.5");
        /// </summary>
        public void SetTimeOfDay(string hoursString)
        {
            if (string.IsNullOrEmpty(hoursString)) return;
            if (float.TryParse(hoursString.Trim(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out float hours))
            {
                var clock = EnvironmentClock.Instance;
                if (clock != null)
                {
                    clock.SyncWithRealTime = false; // disable real-time sync when overriding
                    clock.TimeOfDay = hours;
                    Debug.Log($"[AuraAndroidBridge] Time of day set to {hours:F2}h by Android.", this);
                }
            }
        }

        /// <summary>
        /// Re-enables real-time sync (undoes a SetTimeOfDay override).
        /// Android call: UnityPlayer.UnitySendMessage("AuraAndroidBridge", "SyncRealTime", "");
        /// </summary>
        public void SyncRealTime(string _)
        {
            var clock = EnvironmentClock.Instance;
            if (clock != null)
            {
                clock.SyncWithRealTime = true;
                clock.SeedFromRealTime();
                Debug.Log("[AuraAndroidBridge] Real-time sync re-enabled.", this);
            }
        }
    }
}
