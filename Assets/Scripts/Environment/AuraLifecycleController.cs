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

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;

            // Initialise state — Aura is off until explicitly activated.
            if (_startActive)
            {
                State = AuraState.Active;
                _transitionProgress = 1f;
                _transitionTarget   = 1f;
                SetRootsActive(true);
                ApplyVisibility(1f);
            }
            else
            {
                State = AuraState.Off;
                _transitionProgress = 0f;
                _transitionTarget   = 0f;
                SetRootsActive(false);
                ApplyVisibility(0f);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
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
                Debug.Log("[AuraLifecycle] State → ACTIVE", this);
            }
            else if (_transitionProgress <= 0f && State == AuraState.Stopping)
            {
                State = AuraState.Off;
                SetRootsActive(false);
                Debug.Log("[AuraLifecycle] State → OFF", this);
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
            if (State == AuraState.Active || State == AuraState.Starting)
            {
                Debug.Log("[AuraLifecycle] ActivateAura() called — already active.", this);
                return;
            }

            Debug.Log("[AuraLifecycle] ActivateAura() → Starting", this);
            State             = AuraState.Starting;
            _transitionTarget = 1f;
            _transitionSpeed  = _fadeInDuration > 0f ? 1f / _fadeInDuration : 1000f;
            SetRootsActive(true);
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
