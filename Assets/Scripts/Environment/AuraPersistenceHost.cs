// KhwabAura — AuraPersistenceHost
// Makes the KhwabAura environment persist across scene loads and prepares
// the camera for transparent/underlay rendering behind Android UI.
//
// Architecture:
//  • DontDestroyOnLoad applied to this GameObject and its entire hierarchy.
//  • Ensures only one instance exists — duplicate hosts are destroyed.
//  • Sets the Main Camera's clear flags to Depth Only or Solid Color (black)
//    so the Aura renders correctly behind Android UI.
//  • Sets the camera background alpha to 0 when targeting Android overlay mode.
//  • Does NOT restart EnvironmentClock or WeatherSystem.
//  • Does NOT replace scene loading — the Aura scene simply persists.
//
// ANDROID BACKGROUND RENDERING:
//  For KhwabAura to appear behind the Android Khwab UI, the Unity Activity
//  surface must be placed behind the Android overlay. The recommended approach is:
//    1. Use "Unity as a Library" (UAL) to embed Unity in the Khwab Android app.
//    2. Set the Unity SurfaceView z-order to place it behind the main UI layout.
//    3. Configure the camera clear flags as CameraClearFlags.SolidColor with
//       background = new Color(0,0,0,0) so the Khwab UI shows through.
//    4. Ensure the Android window has a transparent surface format.
//  See Unity docs: https://docs.unity3d.com/Manual/UnityasaLibrary-Android.html
//
// WHAT THIS COMPONENT DOES ON THE UNITY SIDE:
//  • Sets camera background to transparent black.
//  • Marks the root as DontDestroyOnLoad.
//  • Logs the configuration for integration verification.

using UnityEngine;

namespace KhwabAura.Environment
{
    /// <summary>
    /// Marks the KhwabAura environment root as persistent across scene loads
    /// and configures the camera for background/underlay rendering.
    /// Attach to the root-most parent of the entire Aura environment hierarchy.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Aura Persistence Host")]
    public sealed class AuraPersistenceHost : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Persistence")]
        [Tooltip("Mark this GameObject and its hierarchy as DontDestroyOnLoad. " +
                 "Enable in production to keep Aura alive across screen navigation.")]
        [SerializeField] private bool _persistAcrossScenes = true;

        [Header("Camera Background")]
        [Tooltip("Configure the Main Camera for transparent/underlay rendering. " +
                 "Enable when Unity is running behind Android UI.")]
        [SerializeField] private bool _configureTransparentBackground = true;

        [Tooltip("Camera background clear color (RGBA). " +
                 "Alpha=0 makes the camera transparent (recommended for Android overlay).")]
        [SerializeField] private Color _backgroundColor = new Color(0f, 0f, 0f, 0f);

        [Tooltip("Camera clear flags to use. " +
                 "SolidColor with alpha=0 background is recommended for Android overlay. " +
                 "Skybox is appropriate for standalone/PC play.")]
        [SerializeField] private CameraClearFlags _clearFlags = CameraClearFlags.SolidColor;

        [Header("Debug")]
        [Tooltip("Log configuration details at startup.")]
        [SerializeField] private bool _logConfiguration = true;

        // ── Singleton guard ───────────────────────────────────────────────────

        private static AuraPersistenceHost _instance;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            // Prevent duplicate persistence hosts.
            if (_instance != null && _instance != this)
            {
                Debug.Log("[AuraPersistenceHost] Duplicate detected — destroying this instance.", this);
                Destroy(gameObject);
                return;
            }
            _instance = this;

            // ── Persist across scenes ─────────────────────────────────────────
            if (_persistAcrossScenes)
            {
                // DontDestroyOnLoad requires the object to be at the scene root.
                // Move to root if it's a child.
                if (transform.parent != null)
                {
                    Debug.LogWarning("[AuraPersistenceHost] GameObject is not at scene root. " +
                                     "Moving to root for DontDestroyOnLoad.", this);
                    transform.SetParent(null);
                }
                DontDestroyOnLoad(gameObject);
                if (_logConfiguration)
                    Debug.Log("[AuraPersistenceHost] DontDestroyOnLoad applied.", this);
            }

            // ── Configure camera ──────────────────────────────────────────────
            if (_configureTransparentBackground)
                ConfigureCamera();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ── Camera configuration ──────────────────────────────────────────────

        /// <summary>
        /// Configures the Main Camera for background/underlay rendering.
        /// Called once in Awake.
        /// </summary>
        private void ConfigureCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                Debug.LogWarning("[AuraPersistenceHost] No main camera found for background configuration.", this);
                return;
            }

            cam.clearFlags       = _clearFlags;
            cam.backgroundColor  = _backgroundColor;

            // For URP: ensure the camera renders to screen with the appropriate
            // render type. UniversalAdditionalCameraData controls this.
#if UNITY_EDITOR || UNITY_ANDROID || UNITY_IOS
            var urpData = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (urpData != null)
            {
                // Base camera — renders to the screen.
                urpData.renderType = UnityEngine.Rendering.Universal.CameraRenderType.Base;
            }
#endif

            if (_logConfiguration)
            {
                Debug.Log($"[AuraPersistenceHost] Camera configured: " +
                          $"ClearFlags={_clearFlags}, " +
                          $"Background={_backgroundColor}, " +
                          $"Camera={cam.name}", this);
                Debug.Log("[AuraPersistenceHost] NOTE: For Android background rendering, " +
                          "the Unity Activity surface must be placed behind the Khwab UI layer. " +
                          "See Unity as a Library documentation.", this);
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Switches the camera to transparent background mode (for Android underlay).
        /// Call this when the Khwab Android UI is ready to display over Unity.
        /// </summary>
        public void SetTransparentBackground()
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags      = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            }
        }

        /// <summary>
        /// Switches the camera back to skybox rendering (for standalone/preview).
        /// </summary>
        public void SetSkyboxBackground()
        {
            Camera cam = Camera.main;
            if (cam != null)
                cam.clearFlags = CameraClearFlags.Skybox;
        }
    }
}
