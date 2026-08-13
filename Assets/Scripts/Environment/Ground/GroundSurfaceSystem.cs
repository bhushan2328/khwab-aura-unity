// KhwabAura — GroundSurfaceSystem
// IEnvironmentConsumer + IWeatherConsumer that drives the KhwabAura ground
// surface shader via MaterialPropertyBlock.
//
// Lives on: [ENVIRONMENT]/Terrain_Root
//
// ARCHITECTURE RULES:
//  • Pure consumer — NEVER calculates solar elevation, azimuth, time of day,
//    atmospheric phase, or any astronomical value independently.
//  • All environmental data comes exclusively from EnvironmentState (via clock push).
//  • All weather data comes exclusively from WeatherState (via weather push).
//  • Global _Aura* shader properties published by EnvironmentalMotionSystem are
//    READ by the KhwabAura/Ground shader directly — NOT re-derived here.
//  • No per-frame material allocation.
//  • No hot-path GetComponent / FindObjectOfType / Transform.Find.
//  • MaterialPropertyBlock reused across all frames.
//  • All Shader.PropertyToID values cached as static readonly fields.
//  • Zero per-frame GC allocations.
//  • Mobile-safe: no depth texture, no compute, no Texture3D.
//
// Registration:
//  OnEnable  → EnvironmentClock.Register(this), WeatherSystem.Register(this)
//  Start     → Fallback registration if clocks not yet awake
//  OnDisable → Unregister from both

using UnityEngine;
using KhwabAura.Environment.Core;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Ground
{
    /// <summary>
    /// Drives the KhwabAura/Ground shader parameters using the authoritative
    /// <see cref="EnvironmentState"/> pushed by <see cref="EnvironmentClock"/>
    /// and <see cref="WeatherState"/> pushed by <see cref="WeatherSystem"/>.
    /// Attach to <b>[ENVIRONMENT]/Terrain_Root</b>.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("KhwabAura/Environment/Ground Surface System")]
    public sealed class GroundSurfaceSystem : MonoBehaviour,
                                              IEnvironmentConsumer,
                                              IWeatherConsumer
    {
        // ── Inspector — scene references ──────────────────────────────────────

        [Header("Scene References")]
        [Tooltip("The ground plane MeshRenderer. Assign Ground_Surface child.")]
        [SerializeField] private MeshRenderer _groundRenderer;

        [Header("Ground Plane")]
        [Tooltip("Half-extent of the ground plane in world units. " +
                 "Should be slightly less than camera far clip to avoid hard edge.")]
        [SerializeField] private float _groundRadius  = 900f;
        [Tooltip("Subdivisions per axis for the ground mesh (1=mobile minimal, 4=PC).")]
        [SerializeField] private int   _meshSubdivisions = 4;
        [Tooltip("World Y position of the ground plane.")]
        [SerializeField] private float _groundY = 0f;

        [Header("Phase Ground Colours")]
        [SerializeField] private Color _colorDay         = new Color(0.36f, 0.33f, 0.28f, 1f);
        [SerializeField] private Color _colorNight       = new Color(0.06f, 0.07f, 0.10f, 1f);
        [SerializeField] private Color _colorSunrise     = new Color(0.42f, 0.28f, 0.18f, 1f);
        [SerializeField] private Color _colorGoldenHour  = new Color(0.42f, 0.32f, 0.18f, 1f);
        [SerializeField] private Color _colorBlueHour    = new Color(0.12f, 0.14f, 0.22f, 1f);
        [SerializeField] private Color _colorMorning     = new Color(0.32f, 0.28f, 0.24f, 1f);
        [SerializeField] private Color _colorAfternoon   = new Color(0.34f, 0.31f, 0.26f, 1f);
        [SerializeField] private Color _colorTwilight    = new Color(0.14f, 0.15f, 0.20f, 1f);
        [SerializeField] private Color _colorOvercast    = new Color(0.26f, 0.26f, 0.28f, 1f);

        [Header("Horizon Fade Colour")]
        [Tooltip("The colour the horizon fades toward. Should match fog/sky colour at noon.")]
        [SerializeField] private Color _horizonFadeColor = new Color(0.60f, 0.66f, 0.78f, 1f);

        [Header("Snow")]
        [SerializeField] private Color _snowColor = new Color(0.88f, 0.90f, 0.92f, 1f);

        [Header("Smoothing")]
        [Tooltip("SmoothDamp time for ground colour transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _colorSmoothTime    = 2.0f;
        [Tooltip("SmoothDamp time for wetness transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _wetnessSmoothTime  = 3.5f;
        [Tooltip("SmoothDamp time for snow coverage transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _snowSmoothTime     = 5.0f;
        [Tooltip("SmoothDamp time for atmospheric/haze transitions (seconds).")]
        [Min(0f)] [SerializeField] private float _hazeSmoothTime     = 2.5f;

        [Header("Detail")]
        [Tooltip("Scale of the procedural surface variation noise.")]
        [SerializeField] private float _surfaceScale = 8.0f;
        [Tooltip("Base roughness of the ground surface (higher=matte).")]
        [Range(0.3f, 1f)] [SerializeField] private float _roughness = 0.85f;
        [Tooltip("Specular strength of the dry surface.")]
        [Range(0f, 0.3f)] [SerializeField] private float _specularStrength = 0.05f;
        [Tooltip("Additional specular boost when wet.")]
        [Range(0f, 1f)] [SerializeField] private float _wetnessSpecBoost = 0.35f;

        [Header("Horizon Fade")]
        [Tooltip("Normalised radial distance at which horizon fade begins (0-1).")]
        [Range(0.1f, 1f)] [SerializeField] private float _horizonFadeRadius = 0.65f;
        [Tooltip("Power curve of the horizon fade.")]
        [Range(1f, 4f)] [SerializeField] private float _horizonFadePow = 2.2f;

        // ── Shader property ID cache (static — zero per-frame alloc) ──────────
        private static readonly int _idGroundTint        = Shader.PropertyToID("_GroundTint");
        private static readonly int _idWetness           = Shader.PropertyToID("_Wetness");
        private static readonly int _idSnowCoverage      = Shader.PropertyToID("_SnowCoverage");
        private static readonly int _idSnowColor         = Shader.PropertyToID("_SnowColor");
        private static readonly int _idAtmosphericHaze   = Shader.PropertyToID("_AtmosphericHaze");
        private static readonly int _idFogIntensity      = Shader.PropertyToID("_FogIntensity");
        private static readonly int _idHorizonFadeColor  = Shader.PropertyToID("_HorizonFadeColor");
        private static readonly int _idHorizonFadeRadius = Shader.PropertyToID("_HorizonFadeRadius");
        private static readonly int _idHorizonFadePow    = Shader.PropertyToID("_HorizonFadePow");
        private static readonly int _idSurfaceScale      = Shader.PropertyToID("_SurfaceScale");
        private static readonly int _idRoughness         = Shader.PropertyToID("_Roughness");
        private static readonly int _idSpecularStrength  = Shader.PropertyToID("_SpecularStrength");
        private static readonly int _idWetnessSpecBoost  = Shader.PropertyToID("_WetnessSpecBoost");
        private static readonly int _idQualityTier       = Shader.PropertyToID("_QualityTier");

        // ── Runtime state — smoothed values ──────────────────────────────────
        // Ground tint (smoothed per channel — no Color alloc)
        private float _curTintR, _curTintG, _curTintB;
        private float _velTintR, _velTintG, _velTintB;

        // Wetness [0..1]
        private float _curWetness;
        private float _velWetness;

        // Snow coverage [0..1]
        private float _curSnow;
        private float _velSnow;

        // Atmospheric haze [0..1]
        private float _curHaze;
        private float _velHaze;

        // Fog intensity [0..1]
        private float _curFog;
        private float _velFog;

        // ── Weather targets (cached from last OnWeatherStateChanged) ──────────
        private float _targetWetness    = 0f;
        private float _targetSnow       = 0f;
        private float _targetFog        = 0f;
        private float _weatherLightMood = 1f;   // overcast darkening

        // ── Cached references (resolved in Awake — never searched per frame) ─
        private MaterialPropertyBlock _mpb;
        private Camera                _mainCamera;
        private Transform             _groundTransform;
        private bool                  _isMobile;
        private int                   _cachedQualityLevel = -1;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _cachedQualityLevel = QualitySettings.GetQualityLevel();
            _isMobile           = CheckIsMobileTier(_cachedQualityLevel);

            _mpb             = new MaterialPropertyBlock();
            _mainCamera      = Camera.main;

            // Build the ground mesh and GameObject the first time.
            EnsureGroundGeometry();

            if (_groundTransform != null)
            {
                _groundTransform.position = new Vector3(
                    _mainCamera != null ? _mainCamera.transform.position.x : 0f,
                    _groundY,
                    _mainCamera != null ? _mainCamera.transform.position.z : 0f);
            }

            // Seed smoothed values from inspector defaults so first frame is
            // already at a reasonable state, not lerping from black.
            _curTintR = _colorDay.r;
            _curTintG = _colorDay.g;
            _curTintB = _colorDay.b;
            _curWetness = 0f;
            _curSnow    = 0f;
            _curHaze    = 0f;
            _curFog     = 0f;

            // Write static properties (set once, never change at runtime).
            if (_groundRenderer != null)
            {
                _groundRenderer.GetPropertyBlock(_mpb);
                _mpb.SetColor(_idSnowColor,         _snowColor);
                _mpb.SetColor(_idHorizonFadeColor,   _horizonFadeColor);
                _mpb.SetFloat(_idHorizonFadeRadius,  _horizonFadeRadius);
                _mpb.SetFloat(_idHorizonFadePow,     _horizonFadePow);
                _mpb.SetFloat(_idSurfaceScale,       _surfaceScale);
                _mpb.SetFloat(_idRoughness,          _roughness);
                _mpb.SetFloat(_idSpecularStrength,   _specularStrength);
                _mpb.SetFloat(_idWetnessSpecBoost,   _wetnessSpecBoost);
                _mpb.SetFloat(_idQualityTier,        _isMobile ? 0f : 1f);
                _groundRenderer.SetPropertyBlock(_mpb);
            }
        }

        private void OnEnable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void Start()
        {
            // Fallback: register if OnEnable fired before Awake of clock/weather.
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Register(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Register(this);
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
            if (WeatherSystem.Instance != null)
                WeatherSystem.Instance.Unregister(this);
        }

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        /// <summary>
        /// Called once per frame by <see cref="EnvironmentClock"/>.
        /// Smoothly drives the ground shader from EnvironmentState values.
        /// Zero allocations.
        /// </summary>
        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            // Refresh mobile flag only when quality level changes (cheap int compare).
            int level = QualitySettings.GetQualityLevel();
            if (level != _cachedQualityLevel)
            {
                _cachedQualityLevel = level;
                _isMobile           = CheckIsMobileTier(level);
                // Update quality tier in shader
                if (_groundRenderer != null)
                {
                    _groundRenderer.GetPropertyBlock(_mpb);
                    _mpb.SetFloat(_idQualityTier, _isMobile ? 0f : 1f);
                    _groundRenderer.SetPropertyBlock(_mpb);
                }
            }

            float dt = Time.deltaTime;

            // ── Ground follows camera horizontally (XZ only) ──────────────────
            // Camera reference is cached in Awake — no Find/GetComponent per frame.
            if (_groundTransform != null && _mainCamera != null)
            {
                Vector3 cam = _mainCamera.transform.position;
                Vector3 cur = _groundTransform.position;
                // Only update if camera moved — avoids dirtying transform every frame.
                if (cur.x != cam.x || cur.z != cam.z)
                    _groundTransform.position = new Vector3(cam.x, _groundY, cam.z);
            }

            // ── Compute target ground tint from EnvironmentState ──────────────
            // All values consumed directly from the pushed state — NO astronomical
            // calculations performed here.
            Color targetTint = GetTargetGroundTint(in state);

            // Apply overcast/weather mood darkening from cached weather target.
            targetTint.r *= _weatherLightMood;
            targetTint.g *= _weatherLightMood;
            targetTint.b *= _weatherLightMood;

            // ── Smooth toward targets ─────────────────────────────────────────
            float cst = _colorSmoothTime  > 0f ? _colorSmoothTime  : 0.001f;
            float wst = _wetnessSmoothTime > 0f ? _wetnessSmoothTime : 0.001f;
            float sst = _snowSmoothTime   > 0f ? _snowSmoothTime   : 0.001f;
            float hst = _hazeSmoothTime   > 0f ? _hazeSmoothTime   : 0.001f;

            _curTintR = Mathf.SmoothDamp(_curTintR, targetTint.r, ref _velTintR, cst, float.MaxValue, dt);
            _curTintG = Mathf.SmoothDamp(_curTintG, targetTint.g, ref _velTintG, cst, float.MaxValue, dt);
            _curTintB = Mathf.SmoothDamp(_curTintB, targetTint.b, ref _velTintB, cst, float.MaxValue, dt);

            _curWetness = Mathf.SmoothDamp(_curWetness, _targetWetness, ref _velWetness, wst, float.MaxValue, dt);
            _curSnow    = Mathf.SmoothDamp(_curSnow,    _targetSnow,    ref _velSnow,    sst, float.MaxValue, dt);

            // Haze: blend EnvironmentState.AtmosphericHaze with weather fog
            float targetHaze = state.AtmosphericHaze;
            _curHaze = Mathf.SmoothDamp(_curHaze, targetHaze, ref _velHaze, hst, float.MaxValue, dt);
            _curFog  = Mathf.SmoothDamp(_curFog,  _targetFog, ref _velFog,  hst, float.MaxValue, dt);

            // ── Apply to MaterialPropertyBlock ────────────────────────────────
            if (_groundRenderer == null) return;

            // Horizon fade colour: match the current atmospheric fog colour
            // (driven by AtmosphericSystem from EnvironmentState) so that the
            // ground-to-horizon seam is coherent at all times of day and weather.
            // RenderSettings.fogColor is already the authoritative, smoothed value —
            // reading it here requires no new system or calculation.
            Color horizonFade = RenderSettings.fogColor;

            _groundRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(_idGroundTint,       new Color(_curTintR, _curTintG, _curTintB, 1f));
            _mpb.SetColor(_idHorizonFadeColor,  horizonFade);
            _mpb.SetFloat(_idWetness,          _curWetness);
            _mpb.SetFloat(_idSnowCoverage,     _curSnow);
            _mpb.SetFloat(_idAtmosphericHaze,  _curHaze);
            _mpb.SetFloat(_idFogIntensity,     _curFog);
            _groundRenderer.SetPropertyBlock(_mpb);
        }

        // ── IWeatherConsumer ──────────────────────────────────────────────────

        /// <summary>
        /// Called by <see cref="WeatherSystem"/> when weather changes.
        /// Caches weather-driven targets; smoothing happens in
        /// <see cref="OnEnvironmentStateUpdated"/> each frame.
        /// </summary>
        public void OnWeatherStateChanged(in WeatherState state)
        {
            // Map weather type to wetness and snow targets.
            // Values are targets only — actual transition is smoothed per-frame.
            switch (state.Type)
            {
                case WeatherType.Clear:
                    _targetWetness    = 0f;
                    _targetSnow       = 0f;
                    _weatherLightMood = 1.0f;
                    break;

                case WeatherType.Cloudy:
                    _targetWetness    = 0f;
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.92f;
                    break;

                case WeatherType.Overcast:
                    _targetWetness    = 0.05f;
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.82f;
                    break;

                case WeatherType.Rain:
                    // PrecipitationIntensity drives wetness magnitude
                    _targetWetness    = Mathf.Lerp(0.35f, 0.65f, state.PrecipitationIntensity);
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.75f;
                    break;

                case WeatherType.HeavyRain:
                    _targetWetness    = Mathf.Lerp(0.65f, 0.90f, state.PrecipitationIntensity);
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.60f;
                    break;

                case WeatherType.Storm:
                    _targetWetness    = Mathf.Lerp(0.80f, 1.00f, state.PrecipitationIntensity);
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.50f;
                    break;

                case WeatherType.Snow:
                    _targetWetness    = 0f;
                    _targetSnow       = Mathf.Lerp(0.40f, 0.85f, state.PrecipitationIntensity);
                    _weatherLightMood = 0.88f;
                    break;

                case WeatherType.Fog:
                    _targetWetness    = 0.15f;
                    _targetSnow       = 0f;
                    _weatherLightMood = 0.78f;
                    break;

                default:
                    _targetWetness    = 0f;
                    _targetSnow       = 0f;
                    _weatherLightMood = 1.0f;
                    break;
            }

            // Cache fog intensity for the haze/fog blend in OnEnvironmentStateUpdated.
            _targetFog = state.FogIntensity;
        }

        // ── Target value selector ─────────────────────────────────────────────

        /// <summary>
        /// Returns the target ground tint colour derived from the authoritative
        /// <see cref="EnvironmentState"/>.
        /// Reads ONLY pre-computed state values — no astronomical calculations.
        /// </summary>
        private Color GetTargetGroundTint(in EnvironmentState state)
        {
            // Blue hour: cool palette takes priority over golden check.
            if (state.IsBlueHour)
                return _colorBlueHour;

            // Golden hour: warm blend proportional to elevation.
            if (state.IsGoldenHour)
            {
                float t = Mathf.Clamp01(
                    state.SolarElevationRaw / AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG);
                return Color.Lerp(_colorGoldenHour, _colorDay, t * t);
            }

            switch (state.Phase)
            {
                case AtmosphericPhase.Night:
                case AtmosphericPhase.Astronomical:
                    return _colorNight;

                case AtmosphericPhase.Nautical:
                    return Color.Lerp(_colorNight, _colorTwilight, 0.5f);

                case AtmosphericPhase.CivilTwilight:
                    return _colorTwilight;

                case AtmosphericPhase.Sunrise:
                case AtmosphericPhase.Sunset:
                    return _colorSunrise;

                case AtmosphericPhase.MorningSky:
                    return Color.Lerp(_colorSunrise, _colorMorning,
                        Mathf.InverseLerp(
                            AtmosphericPhaseThresholds.MORNING_START,
                            AtmosphericPhaseThresholds.DAY_START,
                            state.SolarElevationNorm));

                case AtmosphericPhase.Day:
                    // Overcast tints toward grey when cloud coverage is high.
                    // (CloudCoverage influence cached as _weatherLightMood is already applied above.)
                    return _colorDay;

                case AtmosphericPhase.AfternoonSky:
                    return _colorAfternoon;

                default:
                    return _colorDay;
            }
        }

        // ── Ground geometry ───────────────────────────────────────────────────

        /// <summary>
        /// Creates the Ground_Surface child GameObject with a flat tessellated
        /// mesh and the KhwabAura/Ground material.  Called once in Awake.
        /// If the child already exists it is reused.
        /// </summary>
        private void EnsureGroundGeometry()
        {
            // Look for an existing child named "Ground_Surface".
            Transform existing = null;
            for (int i = 0; i < transform.childCount; i++)
            {
                if (transform.GetChild(i).name == "Ground_Surface")
                {
                    existing = transform.GetChild(i);
                    break;
                }
            }

            GameObject go;
            if (existing != null)
            {
                go = existing.gameObject;
            }
            else
            {
                go         = new GameObject("Ground_Surface");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>();
                go.AddComponent<MeshRenderer>();
            }

            _groundTransform = go.transform;
            _groundTransform.localPosition = Vector3.zero;
            _groundTransform.localRotation = Quaternion.identity;
            _groundTransform.localScale    = Vector3.one;

            // Assign (or rebuild) the mesh.
            var meshFilter = go.GetComponent<MeshFilter>();
            int subs = _isMobile ? 1 : _meshSubdivisions;
            meshFilter.sharedMesh = BuildGroundMesh(subs, _groundRadius);

            // Assign the renderer reference.
            _groundRenderer = go.GetComponent<MeshRenderer>();

            // Assign the KhwabAura/Ground material.
            // We load by shader name so no hard asset path dependency.
            Shader groundShader = Shader.Find("KhwabAura/Ground");
            if (groundShader != null)
            {
                // Only create a new material once — assign as sharedMaterial
                // so all instances share it. Runtime parameters go through MPB.
                if (_groundRenderer.sharedMaterial == null ||
                    _groundRenderer.sharedMaterial.shader != groundShader)
                {
                    var mat = new Material(groundShader);
                    mat.name = "Ground_Surface";
                    _groundRenderer.sharedMaterial = mat;
                }
            }
            else
            {
                Debug.LogWarning("[GroundSurfaceSystem] KhwabAura/Ground shader not found. " +
                                 "Ensure the shader compiles correctly.", this);
            }
        }

        /// <summary>
        /// Builds a flat tessellated quad mesh centred on the origin,
        /// extending ±<paramref name="radius"/> on the XZ plane.
        /// Identical pattern to CloudLayerRenderer.BuildCloudMesh() — proven approach.
        /// </summary>
        private static Mesh BuildGroundMesh(int subdivisions, float radius)
        {
            subdivisions = Mathf.Max(1, subdivisions);
            int verts = (subdivisions + 1) * (subdivisions + 1);
            int tris  = subdivisions * subdivisions * 6;

            var positions = new Vector3[verts];
            var uvs       = new Vector2[verts];
            var indices   = new int[tris];
            var normals   = new Vector3[verts];

            float step = 1f / subdivisions;
            int v = 0;
            for (int row = 0; row <= subdivisions; row++)
            {
                for (int col = 0; col <= subdivisions; col++)
                {
                    float u = col * step;
                    float w = row * step;
                    positions[v] = new Vector3(
                        (u - 0.5f) * radius * 2f,
                        0f,
                        (w - 0.5f) * radius * 2f);
                    uvs[v]     = new Vector2(u, w);
                    normals[v] = Vector3.up;
                    v++;
                }
            }

            int t = 0;
            for (int row = 0; row < subdivisions; row++)
            {
                for (int col = 0; col < subdivisions; col++)
                {
                    int bl = row * (subdivisions + 1) + col;
                    int br = bl + 1;
                    int tl = bl + (subdivisions + 1);
                    int tr = tl + 1;
                    indices[t++] = bl; indices[t++] = tl; indices[t++] = br;
                    indices[t++] = br; indices[t++] = tl; indices[t++] = tr;
                }
            }

            var mesh      = new Mesh();
            mesh.name     = "GroundPlane";
            mesh.vertices = positions;
            mesh.uv       = uvs;
            mesh.triangles = indices;
            mesh.normals  = normals;
            mesh.bounds   = new Bounds(Vector3.zero,
                                       new Vector3(radius * 2f, 1f, radius * 2f));
            mesh.UploadMeshData(false);
            return mesh;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        /// <summary>
        /// Determines whether the given quality level corresponds to a Mobile tier.
        /// Accepts the level index so callers can cache and only recompute on change.
        /// Matches the pattern used by CelestialSystem, AtmosphericSystem, etc.
        /// </summary>
        private static bool CheckIsMobileTier(int level)
        {
            if (QualitySettings.names.Length == 0) return false;
            int idx = Mathf.Clamp(level, 0, QualitySettings.names.Length - 1);
            return QualitySettings.names[idx].IndexOf(
                "mobile", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
