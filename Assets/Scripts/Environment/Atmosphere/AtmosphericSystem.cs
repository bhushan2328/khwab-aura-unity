// KhwabAura — AtmosphericSystem
// IEnvironmentConsumer that drives atmospheric fog, ambient colour, and
// lightweight ambient particles from the authoritative EnvironmentState.
//
// Lives on: [ENVIRONMENT]/Fog_Controller
//
// ARCHITECTURE RULES:
//  • Pure consumer — NEVER calculates solar elevation, azimuth, time, or phase.
//  • All environmental data comes exclusively from EnvironmentState.
//  • SkyboxDriver owns skybox material properties — do NOT touch those here.
//  • LightingDriver owns the Directional Light — do NOT touch it here.
//  • No per-frame GC allocations (value-type colour math, cached IDs).
//  • Android/mobile safe: no compute shaders, no depth texture reads.
//  • Future weather integration: public SetWeatherHazeMult() API exposes
//    a multiplier that WeatherSystem can call without creating a second fog system.

using UnityEngine;
using KhwabAura.Environment.Core;

namespace KhwabAura.Environment.Atmosphere
{
    /// <summary>
    /// Drives <c>RenderSettings</c> fog, ambient light colour, and optional
    /// ambient particles using the authoritative <see cref="EnvironmentState"/>
    /// pushed by <see cref="EnvironmentClock"/>.
    /// <para>
    /// Attach to <b>[ENVIRONMENT]/Fog_Controller</b>.
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Atmospheric System")]
    public sealed class AtmosphericSystem : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector — smoothing ──────────────────────────────────────────────

        [Header("Smoothing")]
        [Tooltip("SmoothDamp time for fog density transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _densitySmoothTime = 2.5f;
        [Tooltip("SmoothDamp time for fog and ambient colour transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _colorSmoothTime   = 3.0f;

        // ── Inspector — fog density ────────────────────────────────────────────

        [Header("Fog Density")]
        [Tooltip("Baseline fog density during clear Day.")]
        [SerializeField] private float _fogDensityDay       = 0.0025f;
        [Tooltip("Baseline fog density at Night.")]
        [SerializeField] private float _fogDensityNight     = 0.006f;
        [Tooltip("Peak fog density during Sunrise/Sunset golden haze.")]
        [SerializeField] private float _fogDensitySunrise   = 0.012f;
        [Tooltip("Fog density at deep Night/Astronomical.")]
        [SerializeField] private float _fogDensityDeepNight = 0.008f;
        [Tooltip("Multiplier applied on top of base density. Use for weather override. " +
                 "1 = no change, >1 = denser (e.g. foggy weather).")]
        [Min(0f)] [SerializeField] private float _weatherHazeMult   = 1.0f;
        [Tooltip("Maximum fog density cap regardless of multipliers.")]
        [SerializeField] private float _fogDensityMax       = 0.06f;

        // ── Inspector — fog mode ───────────────────────────────────────────────

        [Header("Fog Mode")]
        [Tooltip("Which Unity fog mode to use. ExponentialSquared gives natural-looking depth.")]
        [SerializeField] private FogMode _fogMode = FogMode.ExponentialSquared;

        // ── Inspector — fog colours ────────────────────────────────────────────

        [Header("Fog / Atmospheric Colours")]
        [SerializeField] private Color _fogColorNight       = new Color(0.04f, 0.05f, 0.09f);
        [SerializeField] private Color _fogColorAstronomical= new Color(0.05f, 0.06f, 0.12f);
        [SerializeField] private Color _fogColorNautical    = new Color(0.08f, 0.09f, 0.18f);
        [SerializeField] private Color _fogColorCivil       = new Color(0.14f, 0.16f, 0.26f);
        [SerializeField] private Color _fogColorSunrise     = new Color(0.62f, 0.38f, 0.20f);
        [SerializeField] private Color _fogColorMorning     = new Color(0.55f, 0.60f, 0.70f);
        [SerializeField] private Color _fogColorDay         = new Color(0.60f, 0.66f, 0.78f);
        [SerializeField] private Color _fogColorAfternoon   = new Color(0.58f, 0.62f, 0.72f);
        [SerializeField] private Color _fogColorGolden      = new Color(0.72f, 0.50f, 0.22f);
        [SerializeField] private Color _fogColorSunset      = new Color(0.65f, 0.36f, 0.18f);
        [SerializeField] private Color _fogColorBlueHour    = new Color(0.18f, 0.22f, 0.40f);

        // ── Inspector — ambient colour ─────────────────────────────────────────

        [Header("Ambient Colours")]
        [Tooltip("Ambient sky colour at Night.")]
        [SerializeField] private Color _ambientNight        = new Color(0.02f, 0.03f, 0.06f);
        [Tooltip("Ambient sky colour at full Day.")]
        [SerializeField] private Color _ambientDay          = new Color(0.18f, 0.22f, 0.28f);
        [Tooltip("Ambient sky colour at Sunrise/Sunset.")]
        [SerializeField] private Color _ambientSunrise      = new Color(0.20f, 0.14f, 0.10f);
        [Tooltip("Ambient sky colour during golden hour.")]
        [SerializeField] private Color _ambientGolden       = new Color(0.22f, 0.16f, 0.08f);
        [Tooltip("Ambient sky colour during blue hour.")]
        [SerializeField] private Color _ambientBlueHour     = new Color(0.06f, 0.08f, 0.16f);

        // ── Inspector — ambient particles ─────────────────────────────────────

        [Header("Ambient Particles")]
        [Tooltip("ParticleSystem on [ENVIRONMENT]/Ambient_Particles.")]
        [SerializeField] private ParticleSystem _ambientParticles;
        [Tooltip("Max emission rate at full day activity.")]
        [SerializeField] private float _particleRateDay     = 12f;
        [Tooltip("Max emission rate at sunrise/sunset.")]
        [SerializeField] private float _particleRateSunrise = 20f;
        [Tooltip("Max emission rate cap on mobile (overrides above if lower).")]
        [SerializeField] private float _particleRateMobile  = 6f;
        [Tooltip("SmoothDamp time for particle emission changes.")]
        [Min(0f)] [SerializeField] private float _particleSmoothTime = 2.0f;

        // ── Runtime fog state ──────────────────────────────────────────────────

        private float _curFogDensity;
        private float _velFogDensity;

        private float _curFogR, _curFogG, _curFogB;
        private float _velFogR, _velFogG, _velFogB;

        // ── Runtime ambient state ──────────────────────────────────────────────

        private float _curAmbR, _curAmbG, _curAmbB;
        private float _velAmbR, _velAmbG, _velAmbB;

        // ── Runtime particle state ─────────────────────────────────────────────

        private float _curParticleEmission;
        private float _velParticleEmission;
        private bool  _particlesInitialised;
        private bool  _isMobile;

        // ── Unity lifecycle ────────────────────────────────────────────────────

        private void Awake()
        {
            _isMobile = IsMobileTier();

            // Enable fog and set mode once.
            RenderSettings.fog     = true;
            RenderSettings.fogMode = _fogMode;

            // Switch ambient mode to Flat so that RenderSettings.ambientLight
            // (set per-frame by UpdateAmbientLight) actually drives the ambient
            // colour.  With AmbientMode.Skybox, ambientLight has no effect and
            // the carefully-computed phase-keyed ambient colours are silently
            // discarded.  Using Flat preserves our per-phase ambient and avoids
            // doubling the bright daytime skybox energy into ambience at night.
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;

            // Seed from current RenderSettings so smoothing starts from
            // the existing state rather than from zero.
            _curFogDensity = RenderSettings.fogDensity;
            var fc = RenderSettings.fogColor;
            _curFogR = fc.r; _curFogG = fc.g; _curFogB = fc.b;

            var ac = RenderSettings.ambientLight;
            _curAmbR = ac.r; _curAmbG = ac.g; _curAmbB = ac.b;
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

            InitParticleSystem();
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
        }

        // ── Public weather integration API ────────────────────────────────────

        /// <summary>
        /// Set a weather-driven haze multiplier on top of the base fog density.
        /// Call from WeatherSystem when weather changes.
        /// 1.0 = no extra haze (clear). Values above 1 increase fog (e.g. 5.0 for heavy fog).
        /// </summary>
        public void SetWeatherHazeMult(float mult)
        {
            _weatherHazeMult = Mathf.Max(0f, mult);
        }

        // ── IEnvironmentConsumer ───────────────────────────────────────────────

        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            float dt = Time.deltaTime;

            UpdateFog(in state, dt);
            UpdateAmbientLight(in state, dt);
            UpdateAmbientParticles(in state, dt);
        }

        // ── Fog ───────────────────────────────────────────────────────────────

        private void UpdateFog(in EnvironmentState state, float dt)
        {
            // ── Target density ────────────────────────────────────────────────
            float baseDensity = GetTargetFogDensity(in state);
            float targetDensity = Mathf.Clamp(baseDensity * _weatherHazeMult, 0f, _fogDensityMax);

            float denST = _densitySmoothTime > 0f ? _densitySmoothTime : 0.001f;
            _curFogDensity = Mathf.SmoothDamp(
                _curFogDensity, targetDensity,
                ref _velFogDensity, denST, float.MaxValue, dt);

            // ── Target colour ─────────────────────────────────────────────────
            Color targetFogColor = GetTargetFogColor(in state);

            float colST = _colorSmoothTime > 0f ? _colorSmoothTime : 0.001f;
            _curFogR = Mathf.SmoothDamp(_curFogR, targetFogColor.r, ref _velFogR, colST, float.MaxValue, dt);
            _curFogG = Mathf.SmoothDamp(_curFogG, targetFogColor.g, ref _velFogG, colST, float.MaxValue, dt);
            _curFogB = Mathf.SmoothDamp(_curFogB, targetFogColor.b, ref _velFogB, colST, float.MaxValue, dt);

            // ── Apply ─────────────────────────────────────────────────────────
            RenderSettings.fogDensity = _curFogDensity;
            RenderSettings.fogColor   = new Color(_curFogR, _curFogG, _curFogB, 1f);
        }

        private float GetTargetFogDensity(in EnvironmentState state)
        {
            // Blue hour / deep twilight: elevated density
            if (state.IsBlueHour)
            {
                float t = Mathf.InverseLerp(
                    AtmosphericPhaseThresholds.BLUE_HOUR_MIN_DEG,
                    AtmosphericPhaseThresholds.HORIZON,
                    state.SolarElevationRaw);
                return Mathf.Lerp(_fogDensitySunrise, _fogDensityNight, t);
            }

            // Golden hour: warm thick haze
            if (state.IsGoldenHour)
            {
                float t = Mathf.InverseLerp(
                    AtmosphericPhaseThresholds.HORIZON,
                    AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG,
                    state.SolarElevationRaw);
                return Mathf.Lerp(_fogDensitySunrise, _fogDensityDay, t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:
                    return _fogDensityDeepNight;
                case AtmosphericPhase.Astronomical:
                    return Mathf.Lerp(_fogDensityDeepNight, _fogDensityNight, 0.4f);
                case AtmosphericPhase.Nautical:
                    return Mathf.Lerp(_fogDensityNight, _fogDensitySunrise, 0.3f);
                case AtmosphericPhase.CivilTwilight:
                    return Mathf.Lerp(_fogDensityNight, _fogDensitySunrise, 0.7f);
                case AtmosphericPhase.Sunrise:
                    return _fogDensitySunrise;
                case AtmosphericPhase.MorningSky:
                    return Mathf.Lerp(_fogDensitySunrise, _fogDensityDay,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));
                case AtmosphericPhase.Day:
                    return _fogDensityDay;
                case AtmosphericPhase.AfternoonSky:
                    return _fogDensityDay;
                case AtmosphericPhase.Sunset:
                    return _fogDensitySunrise;
                default:
                    return _fogDensityDay;
            }
        }

        private Color GetTargetFogColor(in EnvironmentState state)
        {
            // Blue hour: cool palette takes priority
            if (state.IsBlueHour) return _fogColorBlueHour;

            // Golden hour: warm blend
            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(state.SolarElevationRaw / AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(_fogColorGolden, _fogColorDay, t * t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:          return _fogColorNight;
                case AtmosphericPhase.Astronomical:   return _fogColorAstronomical;
                case AtmosphericPhase.Nautical:       return _fogColorNautical;
                case AtmosphericPhase.CivilTwilight:  return _fogColorCivil;
                case AtmosphericPhase.Sunrise:        return _fogColorSunrise;
                case AtmosphericPhase.MorningSky:
                    return Color.Lerp(_fogColorSunrise, _fogColorMorning,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));
                case AtmosphericPhase.Day:            return _fogColorDay;
                case AtmosphericPhase.AfternoonSky:   return _fogColorAfternoon;
                case AtmosphericPhase.Sunset:         return _fogColorSunset;
                default:                              return _fogColorDay;
            }
        }

        // ── Ambient light ──────────────────────────────────────────────────────

        private void UpdateAmbientLight(in EnvironmentState state, float dt)
        {
            Color target = GetTargetAmbientColor(in state);

            float colST = _colorSmoothTime > 0f ? _colorSmoothTime : 0.001f;
            _curAmbR = Mathf.SmoothDamp(_curAmbR, target.r, ref _velAmbR, colST, float.MaxValue, dt);
            _curAmbG = Mathf.SmoothDamp(_curAmbG, target.g, ref _velAmbG, colST, float.MaxValue, dt);
            _curAmbB = Mathf.SmoothDamp(_curAmbB, target.b, ref _velAmbB, colST, float.MaxValue, dt);

            RenderSettings.ambientLight = new Color(_curAmbR, _curAmbG, _curAmbB, 1f);
        }

        private Color GetTargetAmbientColor(in EnvironmentState state)
        {
            if (state.IsBlueHour)  return _ambientBlueHour;
            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(state.SolarElevationRaw / AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(_ambientGolden, _ambientDay, t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:
                case AtmosphericPhase.Astronomical:
                case AtmosphericPhase.Nautical:       return _ambientNight;
                case AtmosphericPhase.CivilTwilight:
                    return Color.Lerp(_ambientNight, _ambientSunrise, 0.5f);
                case AtmosphericPhase.Sunrise:        return _ambientSunrise;
                case AtmosphericPhase.MorningSky:
                    return Color.Lerp(_ambientSunrise, _ambientDay,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));
                case AtmosphericPhase.Day:            return _ambientDay;
                case AtmosphericPhase.AfternoonSky:   return _ambientDay;
                case AtmosphericPhase.Sunset:         return _ambientSunrise;
                default:                              return _ambientDay;
            }
        }

        // ── Ambient particles ─────────────────────────────────────────────────

        private void UpdateAmbientParticles(in EnvironmentState state, float dt)
        {
            if (_ambientParticles == null) return;

            if (!_particlesInitialised) InitParticleSystem();

            // Emission target: active during daytime and golden hour.
            // Off at night (stars visible) to avoid visual noise.
            float maxRate   = _isMobile ? _particleRateMobile : _particleRateDay;
            float sunriseRate = _isMobile ? _particleRateMobile : _particleRateSunrise;

            float targetRate;
            if (!state.IsDaytime || state.StarVisibility > 0.1f)
            {
                targetRate = 0f;
            }
            else if (state.IsGoldenHour || state.Phase == AtmosphericPhase.Sunrise
                                        || state.Phase == AtmosphericPhase.Sunset)
            {
                targetRate = sunriseRate;
            }
            else
            {
                // Scale with sun intensity so particles ramp up as day brightens.
                targetRate = maxRate * state.SunIntensityMult;
            }

            float pST = _particleSmoothTime > 0f ? _particleSmoothTime : 0.001f;
            _curParticleEmission = Mathf.SmoothDamp(
                _curParticleEmission, targetRate,
                ref _velParticleEmission, pST, float.MaxValue, dt);

            var emission = _ambientParticles.emission;
            emission.rateOverTime = _curParticleEmission;

            if (!_ambientParticles.isPlaying && _curParticleEmission > 0.1f)
                _ambientParticles.Play();
            else if (_ambientParticles.isPlaying
                     && _curParticleEmission < 0.1f
                     && targetRate < 0.1f)
                _ambientParticles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        private void InitParticleSystem()
        {
            if (_particlesInitialised || _ambientParticles == null) return;
            _particlesInitialised = true;

            int maxParticles = _isMobile ? 100 : 300;

            var main = _ambientParticles.main;
            main.loop            = true;
            main.playOnAwake     = false;
            main.maxParticles    = maxParticles;
            main.startLifetime   = new ParticleSystem.MinMaxCurve(4f, 10f);
            main.startSpeed      = new ParticleSystem.MinMaxCurve(0.05f, 0.3f);
            main.startSize       = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.01f; // very slight upward drift
            // Warm dust colour — golden-white
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.9f, 0.85f, 0.70f, 0.05f),
                new Color(1.0f, 0.95f, 0.80f, 0.25f));

            var emission = _ambientParticles.emission;
            emission.rateOverTime = 0f;

            // Shape: small box around scene (local space)
            var shape = _ambientParticles.shape;
            shape.enabled    = true;
            shape.shapeType  = ParticleSystemShapeType.Box;
            shape.scale      = new Vector3(40f, 8f, 40f);

            // Fade in/out over lifetime (no allocation — curve).
            var col = _ambientParticles.colorOverLifetime;
            col.enabled = true;
            var fadeGrad = new Gradient();
            fadeGrad.SetKeys(
                new GradientColorKey[] {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new GradientAlphaKey[] {
                    new GradientAlphaKey(0f,    0f),
                    new GradientAlphaKey(1f,    0.2f),
                    new GradientAlphaKey(1f,    0.8f),
                    new GradientAlphaKey(0f,    1f)
                });
            col.color = new ParticleSystem.MinMaxGradient(fadeGrad);

            // Renderer: cheap URP unlit, additive-ish soft blend
            var renderer = _ambientParticles.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.renderMode  = ParticleSystemRenderMode.Billboard;
                renderer.sortingOrder = -2;
                // Use built-in Particles/Standard Unlit — always available
                var mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                if (mat != null && mat.shader != null && mat.shader.isSupported)
                {
                    mat.SetFloat("_Surface",  1f); // Transparent
                    mat.SetFloat("_Blend",    2f); // Alpha
                    mat.SetFloat("_ZWrite",   0f);
                    renderer.material = mat;
                }
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static bool IsMobileTier()
        {
            string q = QualitySettings.names.Length > 0
                ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                : "PC";
            return q.ToUpperInvariant().Contains("MOBILE");
        }
    }
}
