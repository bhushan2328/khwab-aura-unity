// KhwabAura — Atmospheric Phase
// Defines the named discrete phases of the sky cycle.
// All phase-threshold constants live here as the single source of truth.
// No other script in the project should define or re-derive these boundaries.

namespace KhwabAura.Environment.Core
{
    /// <summary>
    /// Named discrete phases of the 24-hour atmospheric cycle, ordered from
    /// darkest (Night) through full Day and back.  The values map to the
    /// normalized solar-elevation axis (−1 … +1) via
    /// <see cref="AtmosphericPhaseThresholds"/>.
    /// </summary>
    public enum AtmosphericPhase
    {
        /// <summary>Sun well below horizon. No twilight glow.</summary>
        Night = 0,

        /// <summary>Astronomical twilight — stars still fully visible.</summary>
        Astronomical = 1,

        /// <summary>Nautical twilight — horizon tint begins, brighter stars visible.</summary>
        Nautical = 2,

        /// <summary>Civil twilight — pre-dawn / post-dusk warm glow, no sun disk.</summary>
        CivilTwilight = 3,

        /// <summary>Sunrise / Sunset — sun disk crosses the horizon, deep orange/red band.</summary>
        Sunrise = 4,

        /// <summary>Morning sky — sun climbing, colour warming from dawn gold.</summary>
        MorningSky = 5,

        /// <summary>Full daylight — neutral blue sky, maximum brightness.</summary>
        Day = 6,

        /// <summary>Afternoon sky — sun descending, slight colour shift begins.</summary>
        AfternoonSky = 7,

        /// <summary>
        /// Sunset — mirrors Sunrise on the descending arc.
        /// Shared enum value with <see cref="Sunrise"/>; callers can distinguish
        /// via <see cref="EnvironmentState.TimeOfDay"/> if needed.
        /// </summary>
        Sunset = 8,
    }

    /// <summary>
    /// Centralised threshold constants for <see cref="AtmosphericPhase"/>.
    /// All values are in <b>normalised solar elevation</b> (−1 = nadir, 0 = horizon, +1 = zenith).
    /// <para>
    /// ARCHITECTURE RULE: These are the canonical thresholds for the entire project.
    /// No consumer script is permitted to duplicate or override these boundaries.
    /// </para>
    /// </summary>
    public static class AtmosphericPhaseThresholds
    {
        // ── Twilight band lower bounds (normalised elevation) ─────────────────
        // Night:          elevation < ASTRONOMICAL_START
        // Astronomical:   ASTRONOMICAL_START  ≤ elevation < NAUTICAL_START
        // Nautical:       NAUTICAL_START       ≤ elevation < CIVIL_START
        // CivilTwilight:  CIVIL_START          ≤ elevation < HORIZON (0)
        // Sunrise/Sunset: HORIZON              ≤ elevation < MORNING_START
        // MorningSky:     MORNING_START        ≤ elevation < DAY_START
        // Day:            DAY_START            ≤ elevation < AFTERNOON_START
        // AfternoonSky:   AFTERNOON_START      ≤ elevation < SUNSET_START
        // Sunset:         SUNSET_START         ≤ elevation ≤ 1

        /// <summary>Normalised elevation below which the sky is in full Night.</summary>
        public const float NIGHT_CUTOFF       = -0.15f;

        /// <summary>Normalised elevation at which Astronomical twilight begins (ascending).</summary>
        public const float ASTRONOMICAL_START = -0.15f;

        /// <summary>Normalised elevation at which Nautical twilight begins.</summary>
        public const float NAUTICAL_START     = -0.07f;

        /// <summary>Normalised elevation at which Civil twilight begins.</summary>
        public const float CIVIL_START        = -0.03f;

        /// <summary>Horizon — 0 normalised elevation.  Sun disk crosses here.</summary>
        public const float HORIZON            =  0.00f;

        /// <summary>Elevation above which Sunrise phase transitions to MorningSky.</summary>
        public const float MORNING_START      =  0.08f;

        /// <summary>Elevation above which MorningSky transitions to full Day.</summary>
        public const float DAY_START          =  0.25f;

        /// <summary>Elevation above which Day transitions to AfternoonSky (descending).</summary>
        public const float AFTERNOON_START    =  0.75f;

        /// <summary>Elevation above which AfternoonSky transitions to Sunset.</summary>
        public const float SUNSET_START       =  0.92f;

        // ── Golden / Blue hour thresholds (raw degrees) ───────────────────────
        /// <summary>Solar elevation in degrees above which golden-hour ends.</summary>
        public const float GOLDEN_HOUR_MAX_DEG =  15.0f;

        /// <summary>Solar elevation in degrees below which blue-hour begins.</summary>
        public const float BLUE_HOUR_MIN_DEG   = -6.0f;

        // ── Sun intensity curve ───────────────────────────────────────────────
        /// <summary>Normalised elevation at which SunIntensityMult reaches its full value of 1.</summary>
        public const float SUN_FULL_INTENSITY_NORM = 0.15f;

        /// <summary>
        /// Returns the <see cref="AtmosphericPhase"/> for a given
        /// normalised solar elevation on the <b>ascending</b> arc (morning).
        /// Use <see cref="ClassifyDescending"/> for the afternoon/evening arc.
        /// </summary>
        public static AtmosphericPhase ClassifyAscending(float elevNorm)
        {
            if (elevNorm < ASTRONOMICAL_START) return AtmosphericPhase.Night;
            if (elevNorm < NAUTICAL_START)     return AtmosphericPhase.Astronomical;
            if (elevNorm < CIVIL_START)        return AtmosphericPhase.Nautical;
            if (elevNorm < HORIZON)            return AtmosphericPhase.CivilTwilight;
            if (elevNorm < MORNING_START)      return AtmosphericPhase.Sunrise;
            if (elevNorm < DAY_START)          return AtmosphericPhase.MorningSky;
            if (elevNorm < AFTERNOON_START)    return AtmosphericPhase.Day;
            if (elevNorm < SUNSET_START)       return AtmosphericPhase.AfternoonSky;
            return AtmosphericPhase.AfternoonSky; // peak — descending arc takes over
        }

        /// <summary>
        /// Returns the <see cref="AtmosphericPhase"/> for a given
        /// normalised solar elevation on the <b>descending</b> arc (afternoon/evening).
        /// </summary>
        public static AtmosphericPhase ClassifyDescending(float elevNorm)
        {
            if (elevNorm < ASTRONOMICAL_START) return AtmosphericPhase.Night;
            if (elevNorm < NAUTICAL_START)     return AtmosphericPhase.Astronomical;
            if (elevNorm < CIVIL_START)        return AtmosphericPhase.Nautical;
            if (elevNorm < HORIZON)            return AtmosphericPhase.CivilTwilight;
            if (elevNorm < MORNING_START)      return AtmosphericPhase.Sunset;
            if (elevNorm < DAY_START)          return AtmosphericPhase.AfternoonSky;
            if (elevNorm < AFTERNOON_START)    return AtmosphericPhase.Day;
            return AtmosphericPhase.AfternoonSky;
        }
    }
}
