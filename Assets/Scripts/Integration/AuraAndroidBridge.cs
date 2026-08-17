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

        // ── Diagnostic state — readable by Android via diagnostic callback ────

        /// <summary>True once Awake() has started executing.</summary>
        public static bool DiagAwakeStarted    { get; private set; }
        /// <summary>True once Awake() has completed (before NotifyAndroidReady).</summary>
        public static bool DiagAwakeCompleted  { get; private set; }
        /// <summary>True once NotifyAndroidReady() was invoked at least once.</summary>
        public static bool DiagNotifyStarted   { get; private set; }
        /// <summary>True once AndroidJavaClass construction succeeded at least once.</summary>
        public static bool DiagJniClassOk      { get; private set; }
        /// <summary>True once CallStatic("onUnityReady") succeeded at least once.</summary>
        public static bool DiagCallStaticOk    { get; private set; }
        /// <summary>Most recent JNI exception type:message, or empty string if none.</summary>
        public static string DiagLastJniError  { get; private set; } = "";
        /// <summary>Most recent Unity-side exception, or empty string.</summary>
        public static string DiagLastUnityError{ get; private set; } = "";

        // ── Retry state ───────────────────────────────────────────────────────

        /// <summary>True once onUnityReady has been acknowledged by Android.</summary>
        private bool _readyAcknowledged;
        /// <summary>Seconds between retry attempts.</summary>
        private const float RetryInterval = 0.5f;
        /// <summary>Accumulated time since last retry attempt.</summary>
        private float _retryTimer;
        /// <summary>Number of retry attempts made so far (for logging throttle).</summary>
        private int _retryCount;

        // ── Heartbeat state ───────────────────────────────────────────────────

        private float _heartbeatTimer;
        private const float HeartbeatInterval = 3f;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            DiagAwakeStarted = true;
            Debug.Log("[AURA-UNITY] AuraAndroidBridge.Awake() START — gameObject.name=" + gameObject.name +
                      ", Instance=" + (Instance != null ? Instance.name : "null"), this);

            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[AURA-UNITY] AuraAndroidBridge.Awake() — duplicate detected, destroying this copy.", this);
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // Rename to the expected bridge name so UnitySendMessage can find it.
            gameObject.name = "AuraAndroidBridge";

            // Persist across scene loads — the bridge must always be reachable.
            DontDestroyOnLoad(gameObject);

            DiagAwakeCompleted = true;
            Debug.Log("[AURA-UNITY] AuraAndroidBridge.Awake() COMPLETE — calling NotifyAndroidReady()", this);

            // Attempt first notification immediately on Awake.
            // If it fails (classloader not ready yet), Update() will retry.
            NotifyAndroidReady();
        }

        private void Update()
        {
            // ── Heartbeat — proves Update() is executing ──────────────────────
            _heartbeatTimer += Time.deltaTime;
            if (_heartbeatTimer >= HeartbeatInterval)
            {
                _heartbeatTimer = 0f;
                var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
                int rootCount = 0;
                int activeRootCount = 0;
#if UNITY_ANDROID && !UNITY_EDITOR
                // Report heartbeat back to Android via JNI (best-effort, no retry on failure here).
                SendHeartbeatToAndroid();
#endif
                Debug.Log("[AURA-UNITY] HEARTBEAT — Update() running, " +
                          "AwakeStarted=" + DiagAwakeStarted +
                          ", AwakeCompleted=" + DiagAwakeCompleted +
                          ", ReadyAcknowledged=" + _readyAcknowledged +
                          ", JniClassOk=" + DiagJniClassOk +
                          ", CallStaticOk=" + DiagCallStaticOk +
                          ", RetryCount=" + _retryCount +
                          ", AuraState=" + (lc != null ? lc.State.ToString() : "LC_NULL") +
                          ", LastJniError=" + (DiagLastJniError.Length > 0 ? DiagLastJniError : "none"), this);
            }

            // ── Retry NotifyAndroidReady until acknowledged ───────────────────
            if (!_readyAcknowledged)
            {
                _retryTimer += Time.deltaTime;
                if (_retryTimer >= RetryInterval)
                {
                    _retryTimer = 0f;
                    _retryCount++;
                    // Only log every 5 attempts to avoid flooding logcat.
                    if (_retryCount % 5 == 1)
                    {
                        Debug.Log("[AURA-UNITY] NotifyAndroidReady() retry #" + _retryCount +
                                  " — JniClassOk=" + DiagJniClassOk +
                                  ", CallStaticOk=" + DiagCallStaticOk +
                                  ", LastError=" + (DiagLastJniError.Length > 0 ? DiagLastJniError : "none"), this);
                    }
                    NotifyAndroidReady();
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ── Readiness notification (with retry support) ───────────────────────

        /// <summary>
        /// Calls the static <c>onUnityReady()</c> method on the Android
        /// <c>com.toblad.khwab.aura.UnityAuraBridgeCallback</c> helper class.
        /// Records precise diagnostic state for each stage.
        /// No-op on non-Android platforms or in the Editor.
        /// Called from Awake() and retried from Update() until acknowledged.
        /// </summary>
        private void NotifyAndroidReady()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            DiagNotifyStarted = true;
            Debug.Log("[AURA-JNI] NotifyAndroidReady() — attempting AndroidJavaClass(com.toblad.khwab.aura.UnityAuraBridgeCallback)" +
                      " retry#" + _retryCount);
            try
            {
                // CLASSLOADER FIX: Use the application context classloader explicitly.
                // In Unity-as-Library, currentActivity may be the host app Activity.
                // We use the activity classloader to resolve host app classes.
                AndroidJavaClass bridgeClass;
                try
                {
                    bridgeClass = new AndroidJavaClass(
                        "com.toblad.khwab.aura.UnityAuraBridgeCallback");
                }
                catch (System.Exception classEx)
                {
                    // Class not found via default loader — try via currentActivity classloader.
                    DiagLastJniError = "ClassLoad1:" + classEx.GetType().Name + ": " + classEx.Message;
                    Debug.LogWarning("[AURA-JNI] NotifyAndroidReady() — default classloader failed: " +
                                     classEx.GetType().Name + ": " + classEx.Message +
                                     " — trying currentActivity classloader");
                    bridgeClass = LoadClassViaActivityClassLoader();
                }

                if (bridgeClass == null)
                {
                    DiagLastJniError = "ClassLoadNull: both classloader paths returned null";
                    Debug.LogError("[AURA-JNI] NotifyAndroidReady() — class could not be loaded via any path. " +
                                   "Verify com.toblad.khwab.aura.UnityAuraBridgeCallback exists in the APK.");
                    return;
                }

                DiagJniClassOk = true;
                Debug.Log("[AURA-JNI] NotifyAndroidReady() — class loaded OK, calling onUnityReady()");

                try
                {
                    bridgeClass.CallStatic("onUnityReady");
                    DiagCallStaticOk = true;
                    DiagLastJniError = "";
                    _readyAcknowledged = true;
                    Debug.Log("[AURA-JNI] NotifyAndroidReady() → onUnityReady() returned successfully. " +
                              "ReadyAcknowledged=true — retry loop stopped.");
                }
                catch (System.Exception callEx)
                {
                    DiagLastJniError = "CallStatic:" + callEx.GetType().Name + ": " + callEx.Message;
                    Debug.LogError("[AURA-JNI] NotifyAndroidReady() CallStatic FAILED: " +
                                   callEx.GetType().Name + ": " + callEx.Message);
                }
                finally
                {
                    bridgeClass.Dispose();
                }
            }
            catch (System.Exception e)
            {
                DiagLastJniError = e.GetType().Name + ": " + e.Message;
                Debug.LogError(
                    $"[AURA-JNI] NotifyAndroidReady() FAILED: {e.GetType().Name}: {e.Message}");
            }
#else
            _readyAcknowledged = true; // Editor/non-Android: treat as acknowledged immediately
            Debug.Log("[AURA-UNITY] NotifyAndroidReady() — non-Android platform, skipped.");
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>
        /// Fallback: resolves UnityAuraBridgeCallback using currentActivity's ClassLoader.
        /// This is needed when Unity's default JNI classloader cannot see the host-app's
        /// classes (which can happen in Unity-as-Library when the classloader chain differs).
        /// Returns null if all attempts fail.
        /// </summary>
        private static AndroidJavaClass LoadClassViaActivityClassLoader()
        {
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity    = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null)
                {
                    Debug.LogError("[AURA-JNI] LoadClassViaActivityClassLoader — currentActivity is null");
                    DiagLastJniError = "ClassLoaderFallback: currentActivity is null";
                    return null;
                }

                using var classLoader = activity.Call<AndroidJavaObject>("getClassLoader");
                if (classLoader == null)
                {
                    Debug.LogError("[AURA-JNI] LoadClassViaActivityClassLoader — classLoader is null");
                    DiagLastJniError = "ClassLoaderFallback: classLoader is null";
                    return null;
                }

                // Use ClassLoader.loadClass() to get the Class object, then wrap it.
                // Note: AndroidJavaClass(string) internally uses FindClass which may use
                // a different loader; here we use loadClass on the host-app loader directly.
                using var javaClass = classLoader.Call<AndroidJavaObject>(
                    "loadClass", "com.toblad.khwab.aura.UnityAuraBridgeCallback");
                if (javaClass == null)
                {
                    Debug.LogError("[AURA-JNI] LoadClassViaActivityClassLoader — loadClass returned null");
                    DiagLastJniError = "ClassLoaderFallback: loadClass returned null";
                    return null;
                }

                // We have the Class object — get its name and use standard AndroidJavaClass
                // which will succeed now because the class is loaded into the VM.
                Debug.Log("[AURA-JNI] LoadClassViaActivityClassLoader — loadClass succeeded, constructing AndroidJavaClass");
                return new AndroidJavaClass("com.toblad.khwab.aura.UnityAuraBridgeCallback");
            }
            catch (System.Exception e)
            {
                DiagLastJniError = "ClassLoaderFallback:" + e.GetType().Name + ": " + e.Message;
                Debug.LogError("[AURA-JNI] LoadClassViaActivityClassLoader FAILED: " +
                               e.GetType().Name + ": " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Sends a diagnostic heartbeat to Android via JNI.
        /// Best-effort — failure is logged but does not affect _readyAcknowledged.
        /// </summary>
        private void SendHeartbeatToAndroid()
        {
            // Only attempt heartbeat JNI call if the class is already confirmed loadable.
            if (!DiagJniClassOk) return;
            try
            {
                var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
                string stateStr = lc != null ? lc.State.ToString() : "NULL";
                using var cb = new AndroidJavaClass("com.toblad.khwab.aura.UnityAuraBridgeCallback");
                cb.CallStatic("onUnityHeartbeat",
                    /* awakeStarted   */ DiagAwakeStarted,
                    /* awakeCompleted */ DiagAwakeCompleted,
                    /* jniClassOk     */ DiagJniClassOk,
                    /* callStaticOk   */ DiagCallStaticOk,
                    /* auraState      */ stateStr,
                    /* lastJniError   */ DiagLastJniError,
                    /* retryCount     */ _retryCount);
            }
            catch (System.Exception e)
            {
                // Heartbeat failures are diagnostic-only; do not update DiagLastJniError.
                Debug.LogWarning("[AURA-JNI] SendHeartbeatToAndroid FAILED: " + e.Message);
            }
        }
#endif

        // ── Android → Unity completion callbacks ──────────────────────────────

        /// <summary>
        /// Called by <see cref="KhwabAura.Environment.AuraLifecycleController"/> when
        /// the Aura fade-in transition completes and the environment is fully ACTIVE.
        /// Forwards to the Android Kotlin callback class via JNI.
        /// No-op in non-Android / Editor builds.
        /// </summary>
        public static void NotifyAndroidAuraActivated()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Debug.Log("[AURA-JNI] NotifyAndroidAuraActivated() — attempting onAuraActivated() JNI call");
            try
            {
                using var cb = new AndroidJavaClass(
                    "com.toblad.khwab.aura.UnityAuraBridgeCallback");
                cb.CallStatic("onAuraActivated");
                Debug.Log("[AURA-JNI] NotifyAndroidAuraActivated() → onAuraActivated() returned successfully.");
            }
            catch (System.Exception e)
            {
                Debug.LogError(
                    $"[AURA-JNI] NotifyAndroidAuraActivated() FAILED: {e.GetType().Name}: {e.Message}");
            }
#else
            Debug.Log("[AURA-UNITY] NotifyAndroidAuraActivated — non-Android, skipped.");
#endif
        }

        /// <summary>
        /// Called by <see cref="KhwabAura.Environment.AuraLifecycleController"/> when
        /// the Aura fade-out transition completes and the environment is fully OFF.
        /// Forwards to the Android Kotlin callback class via JNI.
        /// No-op in non-Android / Editor builds.
        /// </summary>
        public static void NotifyAndroidAuraDeactivated()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var cb = new AndroidJavaClass(
                    "com.toblad.khwab.aura.UnityAuraBridgeCallback");
                cb.CallStatic("onAuraDeactivated");
                Debug.Log("[AuraAndroidBridge] NotifyAndroidAuraDeactivated → onAuraDeactivated()");
            }
            catch (System.Exception e)
            {
                Debug.LogError(
                    $"[AuraAndroidBridge] NotifyAndroidAuraDeactivated failed: {e.Message}");
            }
#else
            Debug.Log("[AuraAndroidBridge] NotifyAndroidAuraDeactivated — non-Android, skipped.");
#endif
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
            var lc = KhwabAura.Environment.AuraLifecycleController.Instance;
            Debug.Log("[AURA-UNITY] AuraAndroidBridge.ActivateAura() received from Android — " +
                      "AuraLifecycleController.Instance=" + (lc != null ? "non-null (state=" + lc.State + ")" : "NULL"), this);
            if (lc != null)
            {
                Debug.Log("[AURA-UNITY] AuraAndroidBridge.ActivateAura() → calling lc.ActivateAura()", this);
                lc.ActivateAura();
                Debug.Log("[AURA-UNITY] AuraAndroidBridge.ActivateAura() → lc.ActivateAura() returned, state now=" + lc.State, this);
            }
            else
            {
                Debug.LogError("[AURA-UNITY] AuraAndroidBridge.ActivateAura() — AuraLifecycleController.Instance is NULL. " +
                               "Ensure AuraLifecycleController is in the scene and its Awake() ran.", this);
            }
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
