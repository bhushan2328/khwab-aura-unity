// KhwabAura — AuraLifecycleController
// Owns the OFF/STARTING/ACTIVE/STOPPING lifecycle state machine.
// Provides the Unity-side API:
//   ActivateAura()
//   DeactivateAura()
//   IsAuraActive()
//
// This is the single entry point for:
//   • Voice commands translated by the Android bridge
//   • Direct Unity/Editor calls
//   • Future UI toggles
//
// Architecture:
//  • Does NOT restart EnvironmentClock on activation.
//  • Shows/hides the Aura visuals by enabling/disabling root GameObjects.
//  • Smooth fade-in/fade-out via the AuraVisibilityController.
//  • Singleton pattern (scene-local, not DontDestroyOnLoad).
//  • The AuraPersistenceHost (separate component) handles DontDestroyOnLoad.

using UnityEngine;
using KhwabAura.Integration;

namespace KhwabAura.Environment
{
    /// <summary>
    /// Lifecycle states for the KhwabAura environment.
    /// </summary>
    public enum AuraState
    {
        /// <summary>Aura is off. The environment is not rendering.</summary>
        Off       = 0,

        /// <summary>Aura is starting up — fading in or initialising.</summary>
        Starting  = 1,

        /// <summary>Aura is fully active and rendering.</summary>
        Active    = 2,

        /// <summary>Aura is stopping — fading out.</summary>
        Stopping  = 3,
    }

    /// <summary>
    /// Controls the KhwabAura activation lifecycle.
    /// Exposes <see cref="ActivateAura"/> / <see cref="DeactivateAura"/> /
    /// <see cref="IsAuraActive"/> for the Android bridge and UI.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Aura Lifecycle Controller")]
    public sealed class AuraLifecycleController : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Initial State")]
        [Tooltip("Whether Aura starts active. For production, keep false (off by default).")]
        [SerializeField] private bool _startActive = false;

        [Header("Fade Settings")]
        [Tooltip("Seconds for the Aura to fade in when activated.")]
        [Min(0f)]
        [SerializeField] private float _fadeInDuration = 1.5f;

        [Tooltip("Seconds for the Aura to fade out when deactivated.")]
        [Min(0f)]
        [SerializeField] private float _fadeOutDuration = 1.0f;

        [Header("Environment Roots")]
        [Tooltip("Root GameObjects that comprise the Aura environment. " +
                 "These are enabled/disabled based on lifecycle state.")]
        [SerializeField] private GameObject[] _environmentRoots;

        [Header("Camera Alpha")]
        [Tooltip("Optional CanvasGroup on the Aura camera layer for fade-in/out. " +
                 "Leave null if using a full-screen approach.")]
        [SerializeField] private CanvasGroup _auraCanvasGroup;

        // ── Singleton ─────────────────────────────────────────────────────────

        /// <summary>Scene-local singleton. Cleared on destroy.</summary>
        public static AuraLifecycleController Instance { get; private set; }

        // ── State ─────────────────────────────────────────────────────────────

        /// <summary>Current lifecycle state.</summary>
        public AuraState State { get; private set; } = AuraState.Off;

        /// <summary>True when the Aura is Active or Starting.</summary>
        public bool IsAuraActive() => State == AuraState.Active || State == AuraState.Starting;

        // ── Transition progress ───────────────────────────────────────────────
        private float _transitionProgress; // 0=fully off, 1=fully on
        private float _transitionTarget;
        private float _transitionSpeed;

        // ── Diagnostic heartbeat ──────────────────────────────────────────────
        private float _heartbeatTimer;
        private const float HeartbeatInterval = 5f; // log every 5 seconds

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            Debug.Log("[AURA-LIFECYCLE] AuraLifecycleController.Awake() START — " +
                      "gameObject.name=" + gameObject.name + ", active=" + gameObject.activeSelf +
                      ", _startActive=" + _startActive +
                      ", _environmentRoots count=" + (_environmentRoots != null ? _environmentRoots.Length.ToString() : "null"), this);

            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[AURA-LIFECYCLE] Duplicate AuraLifecycleController detected — destroying this copy.", this);
                Destroy(this);
                return;
            }
            Instance = this;

            // Log all environment roots for diagnostic verification.
            if (_environmentRoots != null)
            {
                for (int i = 0; i < _environmentRoots.Length; i++)
                {
                    var r = _environmentRoots[i];
                    Debug.Log("[AURA-LIFECYCLE] _environmentRoots[" + i + "] = " +
                              (r != null ? r.name + " (active=" + r.activeSelf + ")" : "NULL"), this);
                }
            }
            else
            {
                Debug.LogError("[AURA-LIFECYCLE] _environmentRoots array is NULL — roots will NOT be toggled!", this);
            }

            // Initialise state — Aura is off until explicitly activated.
            if (_startActive)
            {
                State = AuraState.Active;
                _transitionProgress = 1f;
                _transitionTarget   = 1f;
                SetRootsActive(true);
                ApplyVisibility(1f);
                Debug.Log("[AURA-LIFECYCLE] Awake() — _startActive=true → state=Active, roots enabled", this);
            }
            else
            {
                State = AuraState.Off;
                _transitionProgress = 0f;
                _transitionTarget   = 0f;
                SetRootsActive(false);
                ApplyVisibility(0f);
                Debug.Log("[AURA-LIFECYCLE] Awake() — _startActive=false → state=Off, roots disabled", this);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            // Heartbeat — proves Update() is executing.  Fires every 5 seconds so it
            // does not flood logcat.  Logs current state and transition progress.
            _heartbeatTimer += Time.deltaTime;
            if (_heartbeatTimer >= HeartbeatInterval)
            {
                _heartbeatTimer = 0f;
                Debug.Log("[AURA-LIFECYCLE] HEARTBEAT — Update() running, state=" + State +
                          ", progress=" + _transitionProgress.ToString("F2") +
                          ", target=" + _transitionTarget.ToString("F2") +
                          ", gameObject.activeSelf=" + gameObject.activeSelf, this);
            }

            if (_transitionProgress == _transitionTarget) return;

            float dt = Time.deltaTime;
            _transitionProgress = Mathf.MoveTowards(
                _transitionProgress, _transitionTarget,
                _transitionSpeed * dt);

            ApplyVisibility(_transitionProgress);

            // State machine progression
            if (_transitionProgress >= 1f && State == AuraState.Starting)
            {
                State = AuraState.Active;
                Debug.Log("[AURA-LIFECYCLE] State → ACTIVE — calling NotifyAndroidActivated()", this);
                NotifyAndroidActivated();
            }
            else if (_transitionProgress <= 0f && State == AuraState.Stopping)
            {
                State = AuraState.Off;
                SetRootsActive(false);
                Debug.Log("[AURA-LIFECYCLE] State → OFF — calling NotifyAndroidDeactivated()", this);
                NotifyAndroidDeactivated();
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Activates the Aura environment.
        /// Transitions: Off → Starting → Active.
        /// Safe to call when already active (no-op).
        /// </summary>
        public void ActivateAura()
        {
            Debug.Log("[AURA-LIFECYCLE] ActivateAura() called — current state=" + State, this);
            if (State == AuraState.Active || State == AuraState.Starting)
            {
                Debug.Log("[AURA-LIFECYCLE] ActivateAura() — already active/starting, ignoring.", this);
                return;
            }

            State             = AuraState.Starting;
            _transitionTarget = 1f;
            _transitionSpeed  = _fadeInDuration > 0f ? 1f / _fadeInDuration : 1000f;
            Debug.Log("[AURA-LIFECYCLE] ActivateAura() → state=Starting, speed=" + _transitionSpeed +
                      ", rootCount=" + (_environmentRoots != null ? _environmentRoots.Length.ToString() : "null"), this);
            SetRootsActive(true);
            Debug.Log("[AURA-LIFECYCLE] ActivateAura() — SetRootsActive(true) complete", this);
        }

        /// <summary>
        /// Deactivates the Aura environment.
        /// Transitions: Active → Stopping → Off.
        /// Safe to call when already off (no-op).
        /// </summary>
        public void DeactivateAura()
        {
            if (State == AuraState.Off || State == AuraState.Stopping)
            {
                Debug.Log("[AuraLifecycle] DeactivateAura() called — already off.", this);
                return;
            }

            Debug.Log("[AuraLifecycle] DeactivateAura() → Stopping", this);
            State             = AuraState.Stopping;
            _transitionTarget = 0f;
            _transitionSpeed  = _fadeOutDuration > 0f ? 1f / _fadeOutDuration : 1000f;
        }

        /// <summary>
        /// Toggle: activates if off, deactivates if active.
        /// </summary>
        public void ToggleAura()
        {
            if (IsAuraActive())
                DeactivateAura();
            else
                ActivateAura();
        }

        // ── Android callbacks ─────────────────────────────────────────────────

        /// <summary>
        /// Notifies the Android side that the Aura fade-in is complete and the
        /// environment is fully active.  No-op outside of Android device builds.
        /// Routed through <c>AuraAndroidBridge.cs</c> which holds the JNI setup.
        /// </summary>
        private static void NotifyAndroidActivated()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AuraAndroidBridge.NotifyAndroidAuraActivated();
#else
            Debug.Log("[AuraLifecycle] NotifyAndroidActivated — non-Android, skipped.");
#endif
        }

        /// <summary>
        /// Notifies the Android side that the Aura fade-out is complete and the
        /// environment is fully off.  No-op outside of Android device builds.
        /// </summary>
        private static void NotifyAndroidDeactivated()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            AuraAndroidBridge.NotifyAndroidAuraDeactivated();
#else
            Debug.Log("[AuraLifecycle] NotifyAndroidDeactivated — non-Android, skipped.");
#endif
        }

        // ── Internal helpers ──────────────────────────────────────────────────

        private void SetRootsActive(bool active)
        {
            if (_environmentRoots == null) return;
            foreach (var root in _environmentRoots)
            {
                if (root != null) root.SetActive(active);
            }
        }

        private void ApplyVisibility(float t)
        {
            // Optional CanvasGroup fade (for layered UI approach).
            if (_auraCanvasGroup != null)
                _auraCanvasGroup.alpha = t;

            // For a non-canvas approach, we rely on root enable/disable.
            // The environment transitions its own values via SmoothDamp,
            // so no abrupt visual changes occur when roots are re-enabled.
        }

        // ── Editor helpers ────────────────────────────────────────────────────

        [ContextMenu("Activate Aura")]
        private void EditorActivate() => ActivateAura();

        [ContextMenu("Deactivate Aura")]
        private void EditorDeactivate() => DeactivateAura();

        [ContextMenu("Toggle Aura")]
        private void EditorToggle() => ToggleAura();
    }
}
