// KhwabAura — CelestialSystem
// IEnvironmentConsumer that drives all celestial visuals:
//   • Sun_Visual  — billboard disc with corona glow
//   • Moon_Visual — billboard disc with phase shadow
//   • Stars_Root  — ParticleSystem star field
//   • Moon light  — subtle directional fill light for night scenes
//
// Lives on: [CELESTIAL]
//
// ARCHITECTURE RULES:
//  • Pure consumer — NEVER calculates solar/lunar elevation, azimuth,
//    time of day, or atmospheric phase independently.
//  • All positional/phase data comes exclusively from EnvironmentState.
//  • The existing LightingDriver owns the Directional Light — do NOT touch it.
//  • No per-frame GC allocations.
//  • Android/mobile safe: no compute shaders, no Texture3D.

using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Celestial
{
    /// <summary>
    /// Drives sun, moon and star visuals using the authoritative
    /// <see cref="EnvironmentState"/> pushed by <see cref="EnvironmentClock"/>.
    /// Attach to <b>[CELESTIAL]</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Celestial System")]
    public sealed class CelestialSystem : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector — scene references ──────────────────────────────────────

        [Header("Scene References")]
        [Tooltip("Sun_Pivot transform — rotated to aim Sun_Visual at the sun position.")]
        [SerializeField] private Transform _sunPivot;

        [Tooltip("Sun_Visual renderer — the billboard disc that draws the sun corona.")]
        [SerializeField] private Renderer _sunRenderer;

        [Tooltip("Moon_Pivot transform — rotated to aim Moon_Visual at the moon position.")]
        [SerializeField] private Transform _moonPivot;

        [Tooltip("Moon_Visual renderer — the billboard disc that draws the moon.")]
        [SerializeField] private Renderer _moonRenderer;

        [Tooltip("Stars_Root — must have a ParticleSystem component for the star field.")]
        [SerializeField] private ParticleSystem _starParticles;

        [Tooltip("Optional subtle fill light for moon illumination. Leave null to skip.")]
        [SerializeField] private Light _moonLight;

        // ── Inspector — sun settings ──────────────────────────────────────────

        [Header("Sun Visual")]
        [Tooltip("Distance from scene origin to place Sun_Visual (should be near far clip).")]
        [SerializeField] private float _celestialDistance = 950f;
        [Tooltip("World-space size of the sun billboard.")]
        [SerializeField] private float _sunSize = 60f;
        [Tooltip("How quickly the sun fades below the horizon.")]
        [SerializeField] private float _sunFadeSmoothTime = 0.4f;
        [Tooltip("Horizon tint factor at sunset/sunrise (0=none, 1=full red shift).")]
        [SerializeField] private float _sunHorizonTintMax = 0.85f;

        // ── Inspector — moon settings ─────────────────────────────────────────

        [Header("Moon Visual")]
        [Tooltip("World-space size of the moon billboard.")]
        [SerializeField] private float _moonSize = 40f;
        [Tooltip("Smoothing time for moon alpha transitions.")]
        [SerializeField] private float _moonAlphaSmoothTime = 1.2f;
        [Tooltip("Maximum alpha for the moon (1 = fully opaque at night).")]
        [Range(0f, 1f)]
        [SerializeField] private float _moonMaxAlpha = 0.95f;
        [Tooltip("How much daytime sky brightness suppresses the moon (0=no suppression, 1=full).")]
        [Range(0f, 1f)]
        [SerializeField] private float _moonDaylightSuppression = 0.9f;

        // ── Inspector — moon light settings ──────────────────────────────────

        [Header("Moon Light")]
        [Tooltip("Maximum intensity of the moon fill light at full moon.")]
        [SerializeField] private float _moonLightMaxIntensity = 0.06f;
        [Tooltip("Smoothing time for moon light intensity changes.")]
        [SerializeField] private float _moonLightSmoothTime = 2.0f;
        [Tooltip("Moon light colour (cool blue-white).")]
        [SerializeField] private Color _moonLightColor = new Color(0.55f, 0.60f, 0.80f, 1f);

        // ── Inspector — star settings ─────────────────────────────────────────

        [Header("Stars")]
        [Tooltip("Smoothing time for star visibility fade in/out.")]
        [SerializeField] private float _starFadeSmoothTime = 3.0f;
        [Tooltip("Total number of star particles emitted at full visibility.")]
        [SerializeField] private int   _starCountFull   = 1800;
        [Tooltip("Capped count on mobile for performance.")]
        [SerializeField] private int   _starCountMobile = 600;

        // ── Cached shader property IDs ────────────────────────────────────────
        private static readonly int _idAlpha        = Shader.PropertyToID("_Alpha");
        private static readonly int _idPhase        = Shader.PropertyToID("_Phase");
        private static readonly int _idHorizonTint  = Shader.PropertyToID("_HorizonTint");

        // ── Runtime state ─────────────────────────────────────────────────────
        private MaterialPropertyBlock _sunMPB;
        private MaterialPropertyBlock _moonMPB;

        // Cached child transforms — resolved once in Awake to avoid per-frame
        // Transform.name string allocations inside UpdateSun / UpdateMoon.
        private Transform _sunVisual;
        private Transform _moonVisual;

        private float _currentSunAlpha;
        private float _velSunAlpha;

        private float _currentMoonAlpha;
        private float _velMoonAlpha;

        private float _currentStarEmission;
        private float _velStarEmission;

        private float _currentMoonLightIntensity;
        private float _velMoonLightIntensity;

        private bool  _starSystemInitialised;
        private bool  _isMobile;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _isMobile = IsMobileTier();

            _sunMPB  = new MaterialPropertyBlock();
            _moonMPB = new MaterialPropertyBlock();

            // Cache child transforms once — eliminates per-frame string allocs
            // from Transform.name comparisons in UpdateSun / UpdateMoon.
            _sunVisual  = _sunPivot  != null ? FindChild(_sunPivot,  "Sun_Visual")  : null;
            _moonVisual = _moonPivot != null ? FindChild(_moonPivot, "Moon_Visual") : null;

            // Size billboards once — they never change size at runtime.
            SetBillboardSize(_sunVisual,  _sunSize);
            SetBillboardSize(_moonVisual, _moonSize);

            // Moon light — start at zero intensity.
            if (_moonLight != null)
            {
                _moonLight.color     = _moonLightColor;
                _moonLight.intensity = 0f;
                _moonLight.enabled   = false;
            }
        }

        private void OnEnable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
        }

        private void Start()
        {
            // Fallback: register if OnEnable fired before EnvironmentClock.Awake.
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);

            // Ensure stars are seeded on first frame.
            InitStarSystem();
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            float dt = Time.deltaTime;

            UpdateSun(in state, dt);
            UpdateMoon(in state, dt);
            UpdateStars(in state, dt);
            UpdateMoonLight(in state, dt);
        }

        // ── Sun ───────────────────────────────────────────────────────────────

        private void UpdateSun(in EnvironmentState state, float dt)
        {
            if (_sunPivot == null && _sunRenderer == null) return;

            // Position pivot to face the authoritative sun direction.
            // Sun_Pivot is rotated so its child Sun_Visual sits along SunDirection.
            if (_sunPivot != null && state.SunDirection.sqrMagnitude > 1e-6f)
            {
                // Rotate pivot so its forward (+Z) points toward the sun.
                _sunPivot.rotation = Quaternion.LookRotation(state.SunDirection, Vector3.up);

                // Place Sun_Visual at distance along the pivot forward.
                // Use cached _sunVisual (resolved in Awake) — zero per-frame string allocs.
                if (_sunVisual != null)
                    _sunVisual.localPosition = new Vector3(0f, 0f, _celestialDistance);
            }

            // Alpha: visible when sun is above (or near) horizon, fade below.
            float targetSunAlpha = Mathf.Clamp01(
                Mathf.InverseLerp(-8f, 3f, state.SolarElevationRaw));

            _currentSunAlpha = Mathf.SmoothDamp(
                _currentSunAlpha, targetSunAlpha,
                ref _velSunAlpha, _sunFadeSmoothTime,
                float.MaxValue, dt);

            // Horizon tint: redder when sun is near horizon.
            float horizonTint = _sunHorizonTintMax * Mathf.Clamp01(
                1f - Mathf.Abs(state.SolarElevationRaw) / 15f);

            if (_sunRenderer != null)
            {
                _sunRenderer.GetPropertyBlock(_sunMPB);
                _sunMPB.SetFloat(_idAlpha,       _currentSunAlpha);
                _sunMPB.SetFloat(_idHorizonTint,  horizonTint);
                _sunRenderer.SetPropertyBlock(_sunMPB);
            }
        }

        // ── Moon ──────────────────────────────────────────────────────────────

        private void UpdateMoon(in EnvironmentState state, float dt)
        {
            if (_moonPivot == null && _moonRenderer == null) return;

            // Position: rotate moon pivot to aim child at MoonDirection.
            if (_moonPivot != null && state.MoonDirection.sqrMagnitude > 1e-6f)
            {
                _moonPivot.rotation = Quaternion.LookRotation(state.MoonDirection, Vector3.up);

                // Use cached _moonVisual (resolved in Awake) — zero per-frame string allocs.
                if (_moonVisual != null)
                    _moonVisual.localPosition = new Vector3(0f, 0f, _celestialDistance);
            }

            // Alpha: visible when above horizon, suppressed during daylight.
            float horizonAlpha = state.IsMoonVisible
                ? Mathf.Clamp01(state.LunarElevationNorm * 10f)  // fade in as it rises
                : 0f;

            // Suppress moon during daytime (sky too bright).
            // Use StarVisibility as a proxy: 0=day, 1=full night.
            float nightness = state.StarVisibility;
            float suppressedAlpha = horizonAlpha
                * Mathf.Lerp(1f - _moonDaylightSuppression, 1f, nightness);

            float targetMoonAlpha = Mathf.Clamp01(suppressedAlpha) * _moonMaxAlpha;

            _currentMoonAlpha = Mathf.SmoothDamp(
                _currentMoonAlpha, targetMoonAlpha,
                ref _velMoonAlpha, _moonAlphaSmoothTime,
                float.MaxValue, dt);

            if (_moonRenderer != null)
            {
                _moonRenderer.GetPropertyBlock(_moonMPB);
                _moonMPB.SetFloat(_idAlpha,  _currentMoonAlpha);
                _moonMPB.SetFloat(_idPhase,  state.MoonPhase);
                _moonRenderer.SetPropertyBlock(_moonMPB);
            }
        }

        // ── Stars ─────────────────────────────────────────────────────────────

        private void UpdateStars(in EnvironmentState state, float dt)
        {
            if (_starParticles == null) return;

            if (!_starSystemInitialised)
                InitStarSystem();

            // Target emission rate from authoritative StarVisibility (0=day, 1=night).
            int maxCount = _isMobile ? _starCountMobile : _starCountFull;
            float targetEmission = state.StarVisibility * maxCount;

            _currentStarEmission = Mathf.SmoothDamp(
                _currentStarEmission, targetEmission,
                ref _velStarEmission, _starFadeSmoothTime,
                float.MaxValue, dt);

            // Drive emission rate.
            var emission = _starParticles.emission;
            emission.rateOverTime = _currentStarEmission;

            // Also modulate startColor alpha for a smooth fade (no allocation: value type).
            var main = _starParticles.main;
            float alphaScale = Mathf.Clamp01(state.StarVisibility);

            // Use startColor as a MinMaxGradient with a colour that has visibility-scaled alpha.
            // Keep existing RGB, just modify alpha via the color.
            var col = main.startColor;
            // MinMaxGradient with a single colour
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(col.color.r, col.color.g, col.color.b, alphaScale));

            // Play/stop to save GPU when completely invisible.
            if (!_starParticles.isPlaying && targetEmission > 0.5f)
                _starParticles.Play();
            else if (_starParticles.isPlaying && _currentStarEmission < 0.5f && targetEmission < 0.5f)
                _starParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        private void InitStarSystem()
        {
            if (_starSystemInitialised || _starParticles == null) return;
            _starSystemInitialised = true;

            // Configure the particle system for a static, randomised star field.
            // All setup done once — no per-frame allocations after this.
            int maxCount = _isMobile ? _starCountMobile : _starCountFull;

            var main = _starParticles.main;
            main.loop               = true;
            main.playOnAwake        = false;
            main.maxParticles       = _starCountFull; // always allocate PC max, capped by emission
            main.startLifetime      = 1e6f;           // essentially infinite — stars don't die
            main.startSpeed         = 0f;             // no movement
            main.startSize          = new ParticleSystem.MinMaxCurve(0.3f, 1.2f);
            main.startRotation      = new ParticleSystem.MinMaxCurve(0f, 360f * Mathf.Deg2Rad);
            main.simulationSpace    = ParticleSystemSimulationSpace.World;
            main.gravityModifier    = 0f;

            // Cool white to warm white range for varied star colours.
            var gradient = new Gradient();
            gradient.SetKeys(
                new GradientColorKey[]
                {
                    new GradientColorKey(new Color(0.80f, 0.85f, 1.00f), 0.0f), // blue-white
                    new GradientColorKey(new Color(1.00f, 1.00f, 1.00f), 0.4f), // white
                    new GradientColorKey(new Color(1.00f, 0.95f, 0.78f), 0.7f), // warm white
                    new GradientColorKey(new Color(1.00f, 0.80f, 0.55f), 1.0f), // yellow-orange
                },
                new GradientAlphaKey[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f),
                });
            main.startColor = new ParticleSystem.MinMaxGradient(gradient);

            // Emission: controlled dynamically via rateOverTime.
            var emission = _starParticles.emission;
            emission.rateOverTime = 0f;

            // Shape: emit from a sphere shell so stars surround the viewer.
            // Using a large sphere guarantees uniform sky coverage.
            var shape = _starParticles.shape;
            shape.enabled      = true;
            shape.shapeType    = ParticleSystemShapeType.Sphere;
            shape.radius       = _celestialDistance * 0.98f;
            shape.radiusThickness = 0f; // emit only from surface (hollow sphere)

            // Renderer settings for mobile-safe additive blending.
            var renderer = _starParticles.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                // Use URP Particles Unlit with additive blend for bright, non-lit stars.
                var starMat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                if (starMat.shader != null && starMat.shader.isSupported)
                {
                    // Set blending to Additive for star glow.
                    starMat.SetFloat("_Surface",    1f);   // Transparent
                    starMat.SetFloat("_Blend",      4f);   // Additive
                    starMat.SetFloat("_SrcBlend",  (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    starMat.SetFloat("_DstBlend",  (float)UnityEngine.Rendering.BlendMode.One);
                    starMat.SetFloat("_ZWrite",    0f);
                    starMat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    renderer.material = starMat;
                }
                renderer.sortingOrder = -1;
            }

            // Noise module for subtle twinkle — very cheap on mobile.
            var noise = _starParticles.noise;
            noise.enabled         = true;
            noise.strengthX       = 0f;
            noise.strengthY       = 0f;
            noise.strengthZ       = 0f;
            // Size oscillation for twinkle.
            noise.sizeAmount      = new ParticleSystem.MinMaxCurve(0.25f);
            noise.frequency       = 0.5f;
            noise.scrollSpeed     = 0.3f;
            noise.quality         = ParticleSystemNoiseQuality.Low;
            noise.octaveCount     = 1;

            _starParticles.Play();

            // Immediately populate the sky with an initial burst so stars appear
            // at once when starting/snapping to a night time state instead of
            // slowly accumulating over ~97 seconds at the rateOverTime emission rate.
            // The burst count is set to the maximum possible so the sky is fully
            // populated on frame 1. Alpha is still controlled per-frame via
            // startColor, so the stars fade in/out correctly.
            _starParticles.Emit(maxCount);
        }

        // ── Moon Light ────────────────────────────────────────────────────────

        private void UpdateMoonLight(in EnvironmentState state, float dt)
        {
            if (_moonLight == null) return;

            // Intensity: scale by lunar elevation and phase fullness.
            // Full moon at zenith = _moonLightMaxIntensity.
            // New moon = 0. Below horizon = 0.
            float lunarElev  = Mathf.Clamp01(state.LunarElevationNorm);  // 0 at horizon, 1 at zenith
            // Phase fullness: distance from 0.5 (full) → 0 at new, 1 at full.
            float phaseFull  = 1f - Mathf.Abs(state.MoonPhase - 0.5f) * 2f;
            float nightness  = state.StarVisibility;  // 0=day, 1=night — from EnvironmentState

            float targetIntensity = state.IsMoonVisible
                ? _moonLightMaxIntensity * lunarElev * phaseFull * nightness
                : 0f;

            _currentMoonLightIntensity = Mathf.SmoothDamp(
                _currentMoonLightIntensity, targetIntensity,
                ref _velMoonLightIntensity, _moonLightSmoothTime,
                float.MaxValue, dt);

            bool shouldBeActive = _currentMoonLightIntensity > 0.001f;
            if (_moonLight.enabled != shouldBeActive)
                _moonLight.enabled = shouldBeActive;

            if (shouldBeActive)
            {
                _moonLight.intensity = _currentMoonLightIntensity;

                // Point the moon light toward the scene (from moon direction).
                if (state.MoonDirection.sqrMagnitude > 1e-6f)
                    _moonLight.transform.rotation = Quaternion.LookRotation(
                        -state.MoonDirection, Vector3.up);
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// Set the local scale of the named child so it acts as a billboard
        /// of the given world-space size.
        /// </summary>
        private static void SetBillboardSize(Transform child, float size)
        {
            if (child == null) return;
            child.localScale = new Vector3(size, size, 1f);
        }

        /// <summary>
        /// Find a direct child by name; returns null if not found.
        /// Cached per-frame via a simple ref — no string alloc per call.
        /// </summary>
        private static Transform FindChild(Transform parent, string childName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                if (parent.GetChild(i).name == childName)
                    return parent.GetChild(i);
            }
            return null;
        }

        private static bool IsMobileTier()
        {
            string q = QualitySettings.names.Length > 0
                ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                : "PC";
            return q.ToUpperInvariant().Contains("MOBILE");
        }
    }
}
