// KhwabAura — CloudLayerRenderer
// Per-layer component that owns a procedurally-generated cloud quad mesh,
// accumulates wind-driven UV offset, and applies environment-driven visual
// parameters through a cached MaterialPropertyBlock (zero GC per frame).
//
// Lives on: [CLOUDS]/Clouds_High, Clouds_Mid, Clouds_Low
//
// ARCHITECTURE RULES:
//  • Receives all environment data from CloudSystem — never from EnvironmentState directly.
//  • Does NOT calculate time, solar elevation, or atmospheric phase.
//  • Does NOT instantiate materials per frame.

using UnityEngine;

namespace KhwabAura.Environment.Cloud
{
    /// <summary>
    /// Which atmospheric layer this renderer represents.
    /// </summary>
    public enum CloudLayer { Low = 0, Mid = 1, High = 2 }

    /// <summary>
    /// Per-layer cloud renderer.  Manages the flat cloud plane mesh, wind movement,
    /// and per-frame visual parameters pushed via <see cref="MaterialPropertyBlock"/>.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    [AddComponentMenu("KhwabAura/Environment/Cloud Layer Renderer")]
    public sealed class CloudLayerRenderer : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Layer Identity")]
        [Tooltip("Which atmospheric layer this is.")]
        [SerializeField] private CloudLayer _layer = CloudLayer.Low;

        [Tooltip("Altitude of the cloud plane above scene origin (scene units).")]
        [SerializeField] private float _altitude = 300f;

        [Tooltip("World-space radius of the cloud plane (half-extent).")]
        [SerializeField] private float _planeRadius = 900f;

        [Tooltip("Number of quad grid subdivisions per axis (1 = minimal, 8 = detail mesh).")]
        [SerializeField] private int _meshSubdivisions = 1;

        [Header("Wind")]
        [Tooltip("Base wind direction (normalised XZ plane vector).")]
        [SerializeField] private Vector2 _windDir = new Vector2(1f, 0.15f);

        [Tooltip("Wind speed in world units per second (maps to UV space).")]
        [SerializeField] private float _windSpeed = 0.012f;

        [Header("Layer Defaults")]
        [Tooltip("Default cloud coverage for this layer (overridden at runtime by CloudSystem).")]
        [Range(0f, 1f)]
        [SerializeField] private float _defaultCoverage = 0.55f;

        [Tooltip("Default density multiplier.")]
        [Range(0f, 2f)]
        [SerializeField] private float _defaultDensity = 1f;

        // ── Shader property ID cache (static — shared across all instances) ──
        private static readonly int _idLayerType       = Shader.PropertyToID("_LayerType");
        private static readonly int _idAltitude        = Shader.PropertyToID("_Altitude");
        private static readonly int _idOctaveBlend     = Shader.PropertyToID("_OctaveBlend");
        private static readonly int _idCoverage        = Shader.PropertyToID("_Coverage");
        private static readonly int _idDensityMult     = Shader.PropertyToID("_DensityMult");
        private static readonly int _idWindOffset      = Shader.PropertyToID("_WindOffset");
        private static readonly int _idCloudTopColor   = Shader.PropertyToID("_CloudTopColor");
        private static readonly int _idCloudBaseColor  = Shader.PropertyToID("_CloudBaseColor");
        private static readonly int _idSunColor        = Shader.PropertyToID("_SunColor");
        private static readonly int _idSunDirection    = Shader.PropertyToID("_SunDirection");
        private static readonly int _idSunIntensity    = Shader.PropertyToID("_SunIntensity");
        private static readonly int _idSilverLining    = Shader.PropertyToID("_SilverLiningStr");
        private static readonly int _idNightDimming    = Shader.PropertyToID("_NightDimming");
        private static readonly int _idAtmHaze         = Shader.PropertyToID("_AtmosphericHaze");
        private static readonly int _idNoiseScaleMult  = Shader.PropertyToID("_BaseScale");

        // ── Runtime state ─────────────────────────────────────────────────────
        private MeshRenderer   _meshRenderer;
        private MeshFilter     _meshFilter;
        private MaterialPropertyBlock _mpb;

        // Accumulated wind UV offset — updated each frame
        private Vector2 _uvOffset;

        // Normalised wind direction (cached, avoids per-frame Normalize call)
        private Vector2 _windDirNorm;

        // Public read access for CloudSystem
        public CloudLayer Layer     => _layer;
        public float      Altitude  => _altitude;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            _meshRenderer = GetComponent<MeshRenderer>();
            _meshFilter   = GetComponent<MeshFilter>();
            _mpb          = new MaterialPropertyBlock();

            _windDirNorm = _windDir.sqrMagnitude > 0f
                ? _windDir.normalized
                : Vector2.right;

            // Build the cloud plane mesh procedurally.
            _meshFilter.sharedMesh = BuildCloudMesh(_meshSubdivisions, _planeRadius);

            // Set the static per-layer shader constants up front.
            // These never change at runtime so write them once to the MPB.
            _meshRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(_idLayerType, (float)_layer);
            _mpb.SetFloat(_idAltitude,  _altitude);
            _mpb.SetFloat(_idCoverage,  _defaultCoverage);
            _mpb.SetFloat(_idDensityMult, _defaultDensity);
            _meshRenderer.SetPropertyBlock(_mpb);
        }

        private void Start()
        {
            // Position the plane: XZ follows camera, Y = altitude.
            // Initial placement — camera may not exist yet, fall back to origin.
            UpdateTransformToCamera();
        }

        // ── Public API (called by CloudSystem) ────────────────────────────────

        /// <summary>
        /// Called once per frame by <see cref="CloudSystem"/>.
        /// Advances the wind offset and applies all visuals to the MaterialPropertyBlock.
        /// Zero allocations.
        /// </summary>
        public void UpdateLayer(
            float     dt,
            float     octaveBlend,
            float     coverage,
            float     densityMult,
            Color     cloudTopColor,
            Color     cloudBaseColor,
            Color     sunColor,
            Vector3   sunDirection,
            float     sunIntensity,
            float     silverLiningStr,
            float     nightDimming,
            float     atmosphericHaze,
            float     baseScaleOverride)
        {
            // ── Wind: frame-rate-independent UV accumulation ──────────────────
            _uvOffset += _windDirNorm * (_windSpeed * dt);

            // Wrap to prevent floating-point precision loss over long sessions.
            // Use large wrap modulus so there is no visible seam jump.
            _uvOffset.x = _uvOffset.x % 1000f;
            _uvOffset.y = _uvOffset.y % 1000f;

            // ── Camera following: no snap, just smooth assignment ─────────────
            UpdateTransformToCamera();

            // ── Write all properties to MPB in one batch ──────────────────────
            _meshRenderer.GetPropertyBlock(_mpb);

            _mpb.SetFloat(_idOctaveBlend,   octaveBlend);
            _mpb.SetFloat(_idCoverage,      coverage);
            _mpb.SetFloat(_idDensityMult,   densityMult);
            _mpb.SetVector(_idWindOffset,   new Vector4(_uvOffset.x, _uvOffset.y, 0f, 0f));
            _mpb.SetColor(_idCloudTopColor, cloudTopColor);
            _mpb.SetColor(_idCloudBaseColor,cloudBaseColor);
            _mpb.SetColor(_idSunColor,      sunColor);
            _mpb.SetVector(_idSunDirection, new Vector4(sunDirection.x,
                                                         sunDirection.y,
                                                         sunDirection.z, 0f));
            _mpb.SetFloat(_idSunIntensity,  sunIntensity);
            _mpb.SetFloat(_idSilverLining,  silverLiningStr);
            _mpb.SetFloat(_idNightDimming,  nightDimming);
            _mpb.SetFloat(_idAtmHaze,       atmosphericHaze);
            _mpb.SetFloat(_idNoiseScaleMult, baseScaleOverride);

            _meshRenderer.SetPropertyBlock(_mpb);
        }

        /// <summary>Applies the quality tier (octave count, mesh rebuild if needed).</summary>
        public void ApplyQualityTier(CloudQualityTier tier, int targetSubdivisions)
        {
            if (targetSubdivisions != _meshSubdivisions)
            {
                _meshSubdivisions = targetSubdivisions;
                // Guard: _meshFilter may be null if this is called before our Awake()
                // has run (script execution order: parent Awake before child Awake).
                // The correct subdivision will be applied in our own Awake() instead.
                if (_meshFilter != null)
                    _meshFilter.sharedMesh = BuildCloudMesh(_meshSubdivisions, _planeRadius);
            }
        }

        // ── Private helpers ───────────────────────────────────────────────────

        /// <summary>
        /// Sets this transform to follow the camera's XZ position at the
        /// configured altitude.  Rotation stays fixed (plane always horizontal).
        /// </summary>
        private void UpdateTransformToCamera()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 target = new Vector3(camPos.x, _altitude, camPos.z);

            // Only update if actually moved — avoids dirtying the transform every frame
            // when the camera is stationary.
            if (transform.position != target)
                transform.position = target;
        }

        /// <summary>
        /// Builds a flat tessellated quad mesh centred on the origin.
        /// subdivisions = 1 → 4 vertices (minimal mobile mesh).
        /// subdivisions = N → (N+1)^2 vertices.
        /// </summary>
        private static Mesh BuildCloudMesh(int subdivisions, float radius)
        {
            subdivisions = Mathf.Max(1, subdivisions);
            int   verts   = (subdivisions + 1) * (subdivisions + 1);
            int   tris    = subdivisions * subdivisions * 6;

            Vector3[] positions = new Vector3[verts];
            Vector2[] uvs       = new Vector2[verts];
            int[]     indices   = new int[tris];
            Vector3[] normals   = new Vector3[verts];

            float step = 1f / subdivisions;
            int   v    = 0;
            for (int row = 0; row <= subdivisions; row++)
            {
                for (int col = 0; col <= subdivisions; col++)
                {
                    float u = col * step;
                    float w = row * step;
                    positions[v] = new Vector3((u - 0.5f) * radius * 2f,
                                               0f,
                                               (w - 0.5f) * radius * 2f);
                    uvs[v]       = new Vector2(u, w);
                    normals[v]   = Vector3.up;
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
                    // Upper triangle
                    indices[t++] = bl; indices[t++] = tl; indices[t++] = br;
                    // Lower triangle
                    indices[t++] = br; indices[t++] = tl; indices[t++] = tr;
                }
            }

            var mesh         = new Mesh();
            mesh.name        = "CloudPlane";
            mesh.vertices    = positions;
            mesh.uv          = uvs;
            mesh.triangles   = indices;
            mesh.normals     = normals;
            mesh.bounds      = new Bounds(Vector3.zero,
                                          new Vector3(radius * 2f, 100f, radius * 2f));
            mesh.UploadMeshData(false);   // keep readable for potential later rebuild
            return mesh;
        }
    }
}
