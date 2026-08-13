// KhwabAura — EnvironmentDebugOverlay
// Receives EnvironmentState from EnvironmentClock and renders a compact
// live HUD in Play Mode (and Development Builds).
// Implements IEnvironmentConsumer — state is pushed, never polled per-frame.
//
// Lives on: [SKY]/Sky_Controller (alongside EnvironmentClock)
//
// Script-execution order note:
//   Registration with EnvironmentClock happens in Start() (not OnEnable) to
//   guarantee that EnvironmentClock.Awake() has already assigned Instance,
//   regardless of component ordering on the same GameObject.

#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace KhwabAura.Environment.Core
{
    /// <summary>
    /// Debug overlay that displays the live EnvironmentState values
    /// in Play Mode and Development Builds.
    /// Implements IEnvironmentConsumer to receive pushed state updates.
    /// </summary>
    [AddComponentMenu("KhwabAura/Environment/Environment Debug Overlay")]
    public sealed class EnvironmentDebugOverlay : MonoBehaviour, IEnvironmentConsumer
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Display")]
        [Tooltip("Show or hide the overlay at runtime.")]
        [SerializeField] private bool _showOverlay = true;

        [Tooltip("Screen position of the overlay top-left corner (normalised 0-1).")]
        [SerializeField] private Vector2 _screenPosition = new Vector2(0.01f, 0.01f);

        [Tooltip("Width of the overlay panel in pixels.")]
        [SerializeField] private float _panelWidth = 340f;

        // ── State cache ───────────────────────────────────────────────────────

        private float            _timeOfDay;
        private float            _solarElevRaw;
        private float            _solarElevNorm;
        private float            _solarAzimuth;
        private Vector3          _sunDir;
        private bool             _isDaytime;
        private bool             _isGoldenHour;
        private bool             _isBlueHour;
        private float            _sunIntensityMult;
        private float            _lunarElevNorm;
        private Vector3          _moonDir;
        private float            _moonPhase;
        private bool             _isMoonVisible;
        private float            _starVisibility;
        private float            _atmosphericHaze;
        private AtmosphericPhase _phase;
        private AtmosphericPhase _prevPhase;
        private bool             _phaseChanged;
        private bool             _hasState;

        // GUIStyle cache — allocated once on first OnGUI to avoid per-frame allocs.
        private GUIStyle _boxStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _headerStyle;
        private GUIStyle _valueStyle;
        private bool     _stylesInitialised;

        // ── IEnvironmentConsumer ──────────────────────────────────────────────

        public void OnEnvironmentStateUpdated(in EnvironmentState state)
        {
            _timeOfDay        = state.TimeOfDay;
            _solarElevRaw     = state.SolarElevationRaw;
            _solarElevNorm    = state.SolarElevationNorm;
            _solarAzimuth     = state.SolarAzimuth;
            _sunDir           = state.SunDirection;
            _isDaytime        = state.IsDaytime;
            _isGoldenHour     = state.IsGoldenHour;
            _isBlueHour       = state.IsBlueHour;
            _sunIntensityMult = state.SunIntensityMult;
            _lunarElevNorm    = state.LunarElevationNorm;
            _moonDir          = state.MoonDirection;
            _moonPhase        = state.MoonPhase;
            _isMoonVisible    = state.IsMoonVisible;
            _starVisibility   = state.StarVisibility;
            _atmosphericHaze  = state.AtmosphericHaze;
            _phase            = state.Phase;
            _prevPhase        = state.PrevPhase;
            _phaseChanged     = state.PhaseChanged;
            _hasState         = true;
        }

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Start()
        {
            // Register in Start rather than OnEnable so EnvironmentClock.Awake()
            // is guaranteed to have already assigned EnvironmentClock.Instance.
            if (EnvironmentClock.Instance != null)
            {
                EnvironmentClock.Instance.Register(this);
            }
            else
            {
                Debug.LogWarning(
                    "[EnvironmentDebugOverlay] EnvironmentClock.Instance is null in Start(). " +
                    "Ensure EnvironmentClock is on the same or an earlier-awoken GameObject.",
                    this);
            }
        }

        private void OnDisable()
        {
            if (EnvironmentClock.Instance != null)
                EnvironmentClock.Instance.Unregister(this);
        }

        private void OnGUI()
        {
            if (!_showOverlay || !_hasState) return;

            InitStyles();

            float px     = _screenPosition.x * Screen.width;
            float py     = _screenPosition.y * Screen.height;
            float lineH  = 18f;
            float pad    = 8f;
            int   lines  = 22;
            float panelH = lines * lineH + pad * 2f + 30f;

            GUI.Box(new Rect(px, py, _panelWidth, panelH), GUIContent.none, _boxStyle);

            float y      = py + pad;
            float labelX = px + pad;
            float valueX = px + _panelWidth * 0.52f;
            float labelW = _panelWidth * 0.50f;
            float valueW = _panelWidth * 0.46f;

            void Header(string text)
            {
                GUI.Label(new Rect(labelX, y, _panelWidth - pad * 2f, lineH), text, _headerStyle);
                y += lineH + 2f;
            }

            void Row(string label, string value, Color? col = null)
            {
                GUI.Label(new Rect(labelX, y, labelW, lineH), label, _labelStyle);
                if (col.HasValue) GUI.color = col.Value;
                GUI.Label(new Rect(valueX, y, valueW, lineH), value, _valueStyle);
                GUI.color = Color.white;
                y += lineH;
            }

            Header("KhwabAura  Environment State");

            int   h  = Mathf.FloorToInt(_timeOfDay);
            int   m  = Mathf.FloorToInt((_timeOfDay - h) * 60f);
            Row("Time of Day",  h.ToString("D2") + ":" + m.ToString("D2") + "  (" + _timeOfDay.ToString("F4") + " h)");

            y += 2f;
            Header("  Solar");

            Row("Elevation (raw)",  _solarElevRaw.ToString("F2") + "\u00b0",
                _isDaytime ? Color.yellow : new Color(0.6f, 0.6f, 1f));
            Row("Elevation (norm)", _solarElevNorm.ToString("F4"));
            Row("Azimuth",          _solarAzimuth.ToString("F1") + "\u00b0");
            Row("Sun Direction",
                "(" + _sunDir.x.ToString("F2") + ", " + _sunDir.y.ToString("F2") + ", " + _sunDir.z.ToString("F2") + ")");
            Row("Intensity Mult",   _sunIntensityMult.ToString("F3"));
            Row("Is Daytime",       _isDaytime    ? "YES" : "no",
                _isDaytime    ? Color.yellow : Color.gray);
            Row("Golden Hour",      _isGoldenHour ? "YES" : "no",
                _isGoldenHour ? new Color(1f, 0.65f, 0f) : Color.gray);
            Row("Blue Hour",        _isBlueHour   ? "YES" : "no",
                _isBlueHour   ? new Color(0.4f, 0.6f, 1f) : Color.gray);

            y += 2f;
            Header("  Lunar");

            Row("Moon Elevation",  _lunarElevNorm.ToString("F4") + " (norm)");
            Row("Moon Direction",
                "(" + _moonDir.x.ToString("F2") + ", " + _moonDir.y.ToString("F2") + ", " + _moonDir.z.ToString("F2") + ")");
            Row("Moon Phase",      _moonPhase.ToString("F3") + "  (" + MoonPhaseName(_moonPhase) + ")");
            Row("Moon Visible",    _isMoonVisible ? "YES" : "no",
                _isMoonVisible ? Color.white : Color.gray);

            y += 2f;
            Header("  Atmosphere");

            Row("Star Visibility", _starVisibility.ToString("F3"));
            Row("Atm. Haze",       _atmosphericHaze.ToString("F3"));

            y += 2f;
            Header("  Phase");

            Row("Current Phase",   _phase.ToString(),     PhaseColor(_phase));
            Row("Prev Phase",      _prevPhase.ToString(), Color.gray);
            Row("Phase Changed",   _phaseChanged ? "\u25c9 YES" : "\u25cb no",
                _phaseChanged ? Color.cyan : Color.gray);
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static string MoonPhaseName(float phase)
        {
            if (phase < 0.06f || phase > 0.94f) return "New";
            if (phase < 0.19f)                  return "Waxing Crescent";
            if (phase < 0.31f)                  return "First Quarter";
            if (phase < 0.44f)                  return "Waxing Gibbous";
            if (phase < 0.56f)                  return "Full";
            if (phase < 0.69f)                  return "Waning Gibbous";
            if (phase < 0.81f)                  return "Last Quarter";
            return                               "Waning Crescent";
        }

        private static Color PhaseColor(AtmosphericPhase phase)
        {
            switch (phase)
            {
                case AtmosphericPhase.Night:         return new Color(0.2f, 0.2f, 0.5f);
                case AtmosphericPhase.Astronomical:  return new Color(0.3f, 0.3f, 0.6f);
                case AtmosphericPhase.Nautical:      return new Color(0.3f, 0.4f, 0.7f);
                case AtmosphericPhase.CivilTwilight: return new Color(0.4f, 0.5f, 0.8f);
                case AtmosphericPhase.Sunrise:       return new Color(1.0f, 0.5f, 0.2f);
                case AtmosphericPhase.MorningSky:    return new Color(1.0f, 0.8f, 0.4f);
                case AtmosphericPhase.Day:           return Color.yellow;
                case AtmosphericPhase.AfternoonSky:  return new Color(1.0f, 0.75f, 0.3f);
                case AtmosphericPhase.Sunset:        return new Color(1.0f, 0.4f, 0.1f);
                default:                             return Color.white;
            }
        }

        private void InitStyles()
        {
            if (_stylesInitialised) return;

            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = MakeTex(1, 1, new Color(0f, 0f, 0f, 0.72f)) }
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize  = 11,
                alignment = TextAnchor.MiddleLeft,
                normal    = { textColor = new Color(0.8f, 0.8f, 0.8f) }
            };

            _valueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize  = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                normal    = { textColor = Color.white }
            };

            _headerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize  = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                normal    = { textColor = new Color(0.6f, 0.85f, 1f) }
            };

            _stylesInitialised = true;
        }

        private static Texture2D MakeTex(int w, int h, Color col)
        {
            var tex = new Texture2D(w, h);
            tex.SetPixel(0, 0, col);
            tex.Apply();
            return tex;
        }
    }
}
#endif
