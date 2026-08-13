// KhwabAura — DreamCameraController
// Immersive look-around camera for the KhwabAura dream environment.
// Task 12 — Camera & Viewing Experience.
//
// ARCHITECTURE RULES:
//  • Attaches to Main Camera only.
//  • Controls camera rotation exclusively — does NOT touch camera position.
//  • Does NOT calculate solar elevation, time-of-day, or any astronomical value.
//  • Does NOT interact with EnvironmentClock, WeatherSystem, or any environment system.
//  • Reads _AuraMotionIntensity shader global (published by EnvironmentalMotionSystem)
//    only as an optional subtle sway multiplier — never modifies it.
//  • Zero per-frame GC allocations.
//  • No GetComponent(), Find(), FindObjectOfType(), Transform.Find(), or Camera.main
//    inside Update() or any hot path.
//  • No LINQ.
//  • No Rigidbody, no physics.
//  • No Cinemachine.
//  • Mobile-safe: no compute shaders, no Texture3D.
//  • Gyroscope: optional, gracefully disabled on unsupported devices.
//
// Controls:
//  PC       — hold Left Mouse Button + drag to look
//  Android  — single-finger drag to look
//  Gyro     — optional device orientation (disabled if unavailable)
//
// FOV is set once at Start.  No per-frame FOV modification.

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace KhwabAura.CameraSystem
{
    /// <summary>
    /// Immersive look-around camera controller for KhwabAura.
    /// Attach to Main Camera.  Provides mouse-drag on PC and
    /// single-finger drag on Android.  Optional gyroscope support.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UnityEngine.Camera))]
    [AddComponentMenu("KhwabAura/Camera/Dream Camera Controller")]
    public sealed class DreamCameraController : MonoBehaviour
    {
        // ── Inspector — Sensitivity ───────────────────────────────────────────

        [Header("Look Sensitivity")]
        [Tooltip("Mouse look sensitivity (degrees per pixel).")]
        [SerializeField, Range(0.01f, 5f)] private float _mouseSensitivity = 0.2f;

        [Tooltip("Touch look sensitivity (degrees per pixel).")]
        [SerializeField, Range(0.01f, 5f)] private float _touchSensitivity = 0.15f;

        [Tooltip("Gyroscope sensitivity multiplier (if gyro is available).")]
        [SerializeField, Range(0.1f, 5f)]  private float _gyroSensitivity  = 1.0f;

        // ── Inspector — Rotation Limits ───────────────────────────────────────

        [Header("Rotation Limits")]
        [Tooltip("Minimum pitch (look up limit, degrees).")]
        [SerializeField, Range(-90f, 0f)]  private float _pitchMin = -80f;

        [Tooltip("Maximum pitch (look down limit, degrees).")]
        [SerializeField, Range(0f, 90f)]   private float _pitchMax =  80f;

        // ── Inspector — Smoothing ─────────────────────────────────────────────

        [Header("Smoothing")]
        [Tooltip("Yaw SmoothDamp time (lower = snappier, higher = floatier).")]
        [SerializeField, Range(0.01f, 0.3f)] private float _yawSmoothTime   = 0.05f;

        [Tooltip("Pitch SmoothDamp time.")]
        [SerializeField, Range(0.01f, 0.3f)] private float _pitchSmoothTime = 0.05f;

        // ── Inspector — FOV ───────────────────────────────────────────────────

        [Header("Field of View")]
        [Tooltip("Target field of view (degrees). Applied once at Start.")]
        [SerializeField, Range(40f, 120f)] private float _fieldOfView = 65f;

        // ── Inspector — Gyroscope ─────────────────────────────────────────────

        [Header("Gyroscope (Optional)")]
        [Tooltip("Enable gyroscope look if the device supports it.")]
        [SerializeField] private bool _enableGyroscope = false;

        // ── Inspector — Camera Sway ───────────────────────────────────────────

        [Header("Camera Sway (Subtle Dream Feel)")]
        [Tooltip("Enable subtle camera sway driven by _AuraMotionIntensity.")]
        [SerializeField] private bool  _enableSway       = true;

        [Tooltip("Maximum sway amplitude in degrees.")]
        [SerializeField, Range(0f, 1f)] private float _swayAmplitude = 0.25f;

        [Tooltip("Sway oscillation frequency.")]
        [SerializeField, Range(0.05f, 1f)] private float _swayFrequency = 0.18f;

        // ── Shader global IDs (cached — zero per-frame alloc) ─────────────────
        // _AuraMotionIntensity is published by EnvironmentalMotionSystem.
        // We only READ it here as an optional sway multiplier.
        private static readonly int _idMotionIntensity = Shader.PropertyToID("_AuraMotionIntensity");

        // ── Runtime state ──────────────────────────────────────────────────────

        // Current yaw and pitch angles (degrees)
        private float _yaw;
        private float _pitch;

        // Smoothed yaw and pitch
        private float _smoothYaw;
        private float _smoothPitch;

        // SmoothDamp velocities
        private float _velYaw;
        private float _velPitch;

        // Gyroscope state
        private bool _gyroAvailable;

        // Gyroscope reference rotation for frame correction
        private Quaternion _gyroRefRotation;
        private Quaternion _gyroRotationFix;

        // Cached camera reference (no Camera.main in Update)
        private UnityEngine.Camera _camera;

        // Sway phase accumulator (no allocation — plain float)
        private float _swayPhase;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _camera = GetComponent<UnityEngine.Camera>();

            // Initialise yaw/pitch from current transform so the camera
            // doesn't snap on first frame.
            Vector3 angles = transform.eulerAngles;
            _yaw   = angles.y;
            _pitch = WrapPitch(angles.x);

            _smoothYaw   = _yaw;
            _smoothPitch = _pitch;
        }

        private void Start()
        {
            // Apply FOV once — not every frame.
            if (_camera != null)
                _camera.fieldOfView = _fieldOfView;

            InitGyroscope();
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // ── 1. Collect raw delta from active input source ──────────────────
            Vector2 inputDelta = Vector2.zero;

            if (_gyroAvailable && _enableGyroscope)
            {
                ApplyGyroscope();
                // When gyro is active, skip drag input to avoid double-counting.
                // Drag input can still be used to override gyro for extra precision.
                inputDelta = CollectDragDelta();
            }
            else
            {
                inputDelta = CollectDragDelta();
            }

            // ── 2. Accumulate yaw / pitch targets ─────────────────────────────
            float sensitivity = IsTouching() ? _touchSensitivity : _mouseSensitivity;

            _yaw   += inputDelta.x * sensitivity;
            _pitch -= inputDelta.y * sensitivity;          // invert Y: drag down → look up
            _pitch  = Mathf.Clamp(_pitch, _pitchMin, _pitchMax);

            // Yaw is unclamped: 360° continuous rotation.
            // Normalise to [-180, 180] range to avoid float drift over long sessions.
            if (_yaw >  180f) _yaw -= 360f;
            if (_yaw < -180f) _yaw += 360f;

            // ── 3. Smooth toward targets ───────────────────────────────────────
            float yst = _yawSmoothTime   > 0f ? _yawSmoothTime   : 0.001f;
            float pst = _pitchSmoothTime > 0f ? _pitchSmoothTime : 0.001f;

            _smoothYaw   = Mathf.SmoothDampAngle(_smoothYaw,   _yaw,   ref _velYaw,   yst, float.MaxValue, dt);
            _smoothPitch = Mathf.SmoothDamp      (_smoothPitch, _pitch, ref _velPitch, pst, float.MaxValue, dt);

            // ── 4. Compute final rotation ──────────────────────────────────────
            float swayOffset = ComputeSwayOffset(dt);
            float finalPitch = _smoothPitch + swayOffset;

            transform.rotation = Quaternion.Euler(finalPitch, _smoothYaw, 0f);
        }

        // ── Input helpers ──────────────────────────────────────────────────────

        /// <summary>
        /// Collects the look delta from the active pointer (mouse or first touch).
        /// Returns zero if no input is active.
        /// Zero allocations — no LINQ, no new containers.
        /// </summary>
        private Vector2 CollectDragDelta()
        {
            // ── Mouse (PC) ────────────────────────────────────────────────────
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.isPressed)
            {
                return mouse.delta.ReadValue();
            }

            // ── Touch (Android / iOS) ─────────────────────────────────────────
            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                // Only process the first active touch to avoid multi-touch chaos.
                TouchControl touch = touchscreen.primaryTouch;
                if (touch != null && touch.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Moved)
                {
                    return touch.delta.ReadValue();
                }
            }

            return Vector2.zero;
        }

        /// <summary>
        /// Returns true when a touch is currently active (used to select sensitivity).
        /// Zero allocations.
        /// </summary>
        private bool IsTouching()
        {
            Touchscreen ts = Touchscreen.current;
            if (ts == null) return false;
            UnityEngine.InputSystem.TouchPhase phase = ts.primaryTouch.phase.ReadValue();
            return phase == UnityEngine.InputSystem.TouchPhase.Moved
                || phase == UnityEngine.InputSystem.TouchPhase.Began;
        }

        // ── Gyroscope ─────────────────────────────────────────────────────────

        /// <summary>
        /// Initialises gyroscope if available and enabled.
        /// Gracefully does nothing on unsupported devices.
        /// </summary>
        private void InitGyroscope()
        {
#if !UNITY_EDITOR
            if (!_enableGyroscope) { _gyroAvailable = false; return; }

            if (SystemInfo.supportsGyroscope)
            {
                UnityEngine.Input.gyro.enabled = true;
                _gyroAvailable = true;

                // Correction quaternion: Unity gyro is in camera space with Y-up,
                // we need to map it to world-forward facing.
                _gyroRotationFix = new Quaternion(0.5f, 0.5f, -0.5f, 0.5f);

                Debug.Log("[DreamCameraController] Gyroscope initialised.");
            }
            else
            {
                _gyroAvailable = false;
                Debug.Log("[DreamCameraController] Gyroscope not available on this device. Touch/mouse input active.");
            }
#else
            // Gyroscope is not used in the Editor.
            _gyroAvailable = false;
#endif
        }

        /// <summary>
        /// Applies device gyroscope to camera rotation.
        /// Only called when _gyroAvailable is true.
        /// </summary>
        private void ApplyGyroscope()
        {
#if !UNITY_EDITOR
            Quaternion deviceRotation = UnityEngine.Input.gyro.attitude;
            // Convert from right-hand gyro space to Unity left-hand world space.
            Quaternion worldRotation = _gyroRotationFix
                * new Quaternion(deviceRotation.x, deviceRotation.y,
                                 -deviceRotation.z, -deviceRotation.w);

            // Extract yaw/pitch from worldRotation and blend with drag target.
            Vector3 euler = worldRotation.eulerAngles;
            // Update targets (gyro completely overrides when no drag input).
            _yaw   = euler.y * _gyroSensitivity;
            _pitch = Mathf.Clamp(WrapPitch(euler.x) * _gyroSensitivity, _pitchMin, _pitchMax);
#endif
        }

        // ── Camera sway ────────────────────────────────────────────────────────

        /// <summary>
        /// Computes a subtle sway offset (degrees) using _AuraMotionIntensity.
        /// Reads the shader global set by EnvironmentalMotionSystem.
        /// Returns 0 if sway is disabled or amplitude is zero.
        /// Zero allocations.
        /// </summary>
        private float ComputeSwayOffset(float dt)
        {
            if (!_enableSway || _swayAmplitude <= 0f) return 0f;

            // Read advisory global set by EnvironmentalMotionSystem.
            // Falls back to 0 gracefully if the system is not running.
            float motionIntensity = Shader.GetGlobalFloat(_idMotionIntensity);

            // Advance phase accumulator — no allocation.
            _swayPhase += dt * _swayFrequency * Mathf.PI * 2f;
            if (_swayPhase > Mathf.PI * 2f) _swayPhase -= Mathf.PI * 2f;

            // Sway is purely a sin oscillation scaled by environment intensity.
            // Amplitude is intentionally tiny so it never causes nausea.
            return Mathf.Sin(_swayPhase) * _swayAmplitude * motionIntensity;
        }

        // ── Utility ────────────────────────────────────────────────────────────

        /// <summary>
        /// Wraps a Unity eulerAngles.x value (0-360) to the (-180, 180) pitch range.
        /// </summary>
        private static float WrapPitch(float angle)
        {
            if (angle > 180f) angle -= 360f;
            return angle;
        }
    }
}
