// KhwabAura — EnvironmentState
// Single authoritative snapshot of all environmental/sky state.
// EnvironmentState.Compute() is the ONLY location in the entire project
// where solar elevation is derived from astronomical inputs.
// All other systems consume this struct rather than independently computing
// solar geometry.

using UnityEngine;

namespace KhwabAura.Environment.Core
{
    /// <summary>
    /// Immutable snapshot of the complete environmental state for one frame.
    /// Created as a value type (readonly struct) — stack-allocated, zero GC cost
    /// when passed with the <c>in</c> modifier.
    /// <para>
    /// ARCHITECTURE RULE: Obtain instances exclusively via
    /// <see cref="Compute(float, float, float, AtmosphericPhase)"/>.
    /// Do not construct manually outside of <see cref="EnvironmentClock"/>.
    /// </para>
    /// </summary>
    public readonly struct EnvironmentState
    {
        // ── Time ─────────────────────────────────────────────────────────────

        /// <summary>Time of day in hours, 0–24 (midnight = 0/24, noon = 12).</summary>
        public readonly float TimeOfDay;

        /// <summary>Fraction of the full day, 0–1 (midnight = 0/1, noon = 0.5).</summary>
        public readonly float NormalizedDay;

        /// <summary>Day of the year, 1–365.</summary>
        public readonly float DayOfYear;

        // ── Solar geometry ────────────────────────────────────────────────────

        /// <summary>
        /// Solar elevation in degrees, −90 to +90.
        /// Negative values mean the sun is below the horizon.
        /// </summary>
        public readonly float SolarElevationRaw;

        /// <summary>
        /// Solar elevation normalised to −1 … +1.
        /// −1 = nadir (straight down), 0 = horizon, +1 = zenith.
        /// Derived as <c>SolarElevationRaw / 90f</c>.
        /// </summary>
        public readonly float SolarElevationNorm;

        /// <summary>Solar azimuth in degrees, 0 = North, 90 = East, 180 = South, 270 = West.</summary>
        public readonly float SolarAzimuth;

        /// <summary>World-space unit vector pointing from the scene origin toward the sun.</summary>
        public readonly Vector3 SunDirection;

        // ── Derived solar state ───────────────────────────────────────────────

        /// <summary><c>true</c> when the sun centre is above the horizon (<see cref="SolarElevationRaw"/> &gt; 0).</summary>
        public readonly bool IsDaytime;

        /// <summary>
        /// <c>true</c> during golden hour: sun is above the horizon and below
        /// <see cref="AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG"/> degrees.
        /// </summary>
        public readonly bool IsGoldenHour;

        /// <summary>
        /// <c>true</c> during blue hour: sun between
        /// <see cref="AtmosphericPhaseThresholds.BLUE_HOUR_MIN_DEG"/> and 0 degrees.
        /// </summary>
        public readonly bool IsBlueHour;

        /// <summary>
        /// Multiplier 0–1 representing usable sun intensity.
        /// 0 when sun is at or below horizon; ramps to 1 over the first
        /// <see cref="AtmosphericPhaseThresholds.SUN_FULL_INTENSITY_NORM"/> normalised units.
        /// Lighting drivers should scale light intensity by this value.
        /// </summary>
        public readonly float SunIntensityMult;

        // ── Lunar geometry ────────────────────────────────────────────────────

        /// <summary>Lunar elevation normalised to −1 … +1, same convention as <see cref="SolarElevationNorm"/>.</summary>
        public readonly float LunarElevationNorm;

        /// <summary>World-space unit vector pointing toward the moon.</summary>
        public readonly Vector3 MoonDirection;

        /// <summary>
        /// Lunar phase, 0–1.
        /// 0 = new moon, 0.25 = first quarter, 0.5 = full moon, 0.75 = last quarter.
        /// </summary>
        public readonly float MoonPhase;

        /// <summary><c>true</c> when the moon centre is above the horizon.</summary>
        public readonly bool IsMoonVisible;

        // ── Visibility / atmosphere ───────────────────────────────────────────

        /// <summary>
        /// Star visibility, 0–1.
        /// 0 in bright daylight, 1 in full Night.
        /// Inverse of sky brightness derived from solar elevation.
        /// </summary>
        public readonly float StarVisibility;

        /// <summary>
        /// Atmospheric haze, 0–1.
        /// Peaks near the horizon (low solar elevation) and falls off toward zenith.
        /// Drives fog density and skybox haze parameters in downstream consumers.
        /// </summary>
        public readonly float AtmosphericHaze;

        // ── Phase ─────────────────────────────────────────────────────────────

        /// <summary>Current named atmospheric phase this frame.</summary>
        public readonly AtmosphericPhase Phase;

        /// <summary>Atmospheric phase from the previous frame.</summary>
        public readonly AtmosphericPhase PrevPhase;

        /// <summary>
        /// <c>true</c> exactly on the frame when <see cref="Phase"/> differs from
        /// <see cref="PrevPhase"/>.  Use for one-shot transition events.
        /// </summary>
        public readonly bool PhaseChanged;

        // ─────────────────────────────────────────────────────────────────────
        // Constructor (private — use Compute())
        // ─────────────────────────────────────────────────────────────────────

        private EnvironmentState(
            float timeOfDay, float normalizedDay, float dayOfYear,
            float solarElevRaw, float solarElevNorm, float solarAzimuth, Vector3 sunDir,
            bool isDaytime, bool isGoldenHour, bool isBlueHour, float sunIntensityMult,
            float lunarElevNorm, Vector3 moonDir, float moonPhase, bool isMoonVisible,
            float starVisibility, float atmosphericHaze,
            AtmosphericPhase phase, AtmosphericPhase prevPhase, bool phaseChanged)
        {
            TimeOfDay          = timeOfDay;
            NormalizedDay      = normalizedDay;
            DayOfYear          = dayOfYear;
            SolarElevationRaw  = solarElevRaw;
            SolarElevationNorm = solarElevNorm;
            SolarAzimuth       = solarAzimuth;
            SunDirection       = sunDir;
            IsDaytime          = isDaytime;
            IsGoldenHour       = isGoldenHour;
            IsBlueHour         = isBlueHour;
            SunIntensityMult   = sunIntensityMult;
            LunarElevationNorm = lunarElevNorm;
            MoonDirection      = moonDir;
            MoonPhase          = moonPhase;
            IsMoonVisible      = isMoonVisible;
            StarVisibility     = starVisibility;
            AtmosphericHaze    = atmosphericHaze;
            Phase              = phase;
            PrevPhase          = prevPhase;
            PhaseChanged       = phaseChanged;
        }

        // ─────────────────────────────────────────────────────────────────────
        // SINGLE SOURCE OF TRUTH — Solar / Lunar computation
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Computes and returns the authoritative <see cref="EnvironmentState"/> for the
        /// given time and astronomical parameters.
        /// <para>
        /// ⚠️ ARCHITECTURE RULE: This is the ONLY method in the entire KhwabAura project
        /// that derives solar elevation from astronomical inputs.  No other class,
        /// MonoBehaviour, or shader may replicate this calculation.
        /// </para>
        /// </summary>
        /// <param name="timeOfDay">Current time in hours (0–24).</param>
        /// <param name="dayOfYear">Current day of year (1–365).</param>
        /// <param name="latitude">Observer latitude in degrees (−90 to +90). Positive = North.</param>
        /// <param name="previousPhase">The phase value from the previous frame, used to detect transitions.</param>
        /// <returns>A fully-computed, immutable <see cref="EnvironmentState"/>.</returns>
        public static EnvironmentState Compute(
            float timeOfDay,
            float dayOfYear,
            float latitude,
            AtmosphericPhase previousPhase)
        {
            // ── 1. Time normalization ─────────────────────────────────────────
            float normalizedDay = Mathf.Repeat(timeOfDay, 24f) / 24f;

            // ── 2. Solar declination (degrees) ────────────────────────────────
            // Approximate formula: δ = −23.45° · cos(360/365 · (N + 10))
            // where N = day of year, +10 shifts to account for winter solstice offset.
            float declDeg = -23.45f * Mathf.Cos(Mathf.Deg2Rad * (360f / 365f) * (dayOfYear + 10f));

            // ── 3. Hour angle (degrees) ───────────────────────────────────────
            // Solar noon is at 12:00; each hour = 15° of rotation.
            float hourAngleDeg = (timeOfDay - 12f) * 15f;

            // ── 4. Solar altitude (elevation) ────────────────────────────────
            // sin(altitude) = sin(lat)·sin(decl) + cos(lat)·cos(decl)·cos(hourAngle)
            float latRad       = latitude    * Mathf.Deg2Rad;
            float declRad      = declDeg     * Mathf.Deg2Rad;
            float hourAngleRad = hourAngleDeg * Mathf.Deg2Rad;

            float sinAlt = Mathf.Sin(latRad) * Mathf.Sin(declRad)
                         + Mathf.Cos(latRad) * Mathf.Cos(declRad) * Mathf.Cos(hourAngleRad);
            sinAlt = Mathf.Clamp(sinAlt, -1f, 1f);

            float solarElevRaw  = Mathf.Asin(sinAlt) * Mathf.Rad2Deg;    // −90 … +90 degrees
            float solarElevNorm = solarElevRaw / 90f;                      // −1 … +1

            // ── 5. Solar azimuth (degrees, 0 = North) ────────────────────────
            // cos(azimuth) = (sin(decl) − sin(alt)·sin(lat)) / (cos(alt)·cos(lat))
            float cosAlt = Mathf.Cos(Mathf.Asin(sinAlt));
            float cosLat = Mathf.Cos(latRad);

            float azimuthRaw;
            if (cosAlt < 1e-6f || cosLat < 1e-6f)
            {
                // At poles or when sun is at zenith/nadir: azimuth is undefined, default South.
                azimuthRaw = 180f;
            }
            else
            {
                float cosAz = (Mathf.Sin(declRad) - sinAlt * Mathf.Sin(latRad))
                            / (cosAlt * cosLat);
                cosAz = Mathf.Clamp(cosAz, -1f, 1f);
                azimuthRaw = Mathf.Acos(cosAz) * Mathf.Rad2Deg;
                // Afternoon: hour angle positive → sun has passed noon, azimuth > 180°
                if (hourAngleDeg > 0f)
                    azimuthRaw = 360f - azimuthRaw;
            }
            float solarAzimuth = Mathf.Repeat(azimuthRaw, 360f);

            // ── 6. Sun world-space direction ──────────────────────────────────
            // Convert spherical (azimuth from North, elevation) to Unity world-space.
            // Unity: +X = East, +Y = Up, +Z = North
            float azRad  = solarAzimuth * Mathf.Deg2Rad;
            float elevRad = solarElevRaw * Mathf.Deg2Rad;
            float cosElev = Mathf.Cos(elevRad);
            Vector3 sunDir = new Vector3(
                cosElev * Mathf.Sin(azRad),   // East component
                Mathf.Sin(elevRad),            // Up component
                cosElev * Mathf.Cos(azRad)    // North component
            );
            if (sunDir.sqrMagnitude > 1e-6f)
                sunDir.Normalize();
            else
                sunDir = Vector3.up;

            // ── 7. Derived solar booleans / multiplier ────────────────────────
            bool isDaytime    = solarElevRaw > 0f;
            bool isGoldenHour = solarElevRaw >= 0f
                             && solarElevRaw <= AtmosphericPhaseThresholds.GOLDEN_HOUR_MAX_DEG;
            bool isBlueHour   = solarElevRaw >= AtmosphericPhaseThresholds.BLUE_HOUR_MIN_DEG
                             && solarElevRaw < 0f;

            // Intensity: 0 at horizon, ramps linearly to 1 over SUN_FULL_INTENSITY_NORM.
            float sunIntMult = Mathf.Clamp01(
                solarElevNorm / AtmosphericPhaseThresholds.SUN_FULL_INTENSITY_NORM);

            // ── 8. Lunar geometry (simplified) ───────────────────────────────
            // Moon is approximately opposite the sun on the celestial sphere,
            // offset by the lunar phase angle derived from a synodic month cycle.
            // Phase: 0 = new moon (same direction as sun), 0.5 = full moon (opposite).
            // Synodic month ≈ 29.53 days.  Use day-of-year as a rough driver.
            const float synodicMonth = 29.53f;
            float moonPhase = Mathf.Repeat(dayOfYear / synodicMonth, 1f);

            // Moon's celestial longitude offset from sun (0° = new, 180° = full).
            float moonOffsetDeg = moonPhase * 360f;

            // Simplified lunar azimuth: sun azimuth + phase offset.
            float moonAzimuth = Mathf.Repeat(solarAzimuth + moonOffsetDeg, 360f);

            // Lunar elevation: uses same formula but with hour angle shifted by phase offset.
            float moonHourAngleDeg = hourAngleDeg + moonOffsetDeg;
            float moonHourAngleRad = moonHourAngleDeg * Mathf.Deg2Rad;
            float sinMoonAlt = Mathf.Sin(latRad) * Mathf.Sin(declRad)
                             + Mathf.Cos(latRad) * Mathf.Cos(declRad) * Mathf.Cos(moonHourAngleRad);
            sinMoonAlt = Mathf.Clamp(sinMoonAlt, -1f, 1f);
            float moonElevRaw  = Mathf.Asin(sinMoonAlt) * Mathf.Rad2Deg;
            float lunarElevNorm = moonElevRaw / 90f;
            bool  isMoonVisible = moonElevRaw > 0f;

            // Moon world-space direction.
            float moonAzRad   = moonAzimuth * Mathf.Deg2Rad;
            float moonElevRad = moonElevRaw * Mathf.Deg2Rad;
            float cosMoonElev = Mathf.Cos(moonElevRad);
            Vector3 moonDir = new Vector3(
                cosMoonElev * Mathf.Sin(moonAzRad),
                Mathf.Sin(moonElevRad),
                cosMoonElev * Mathf.Cos(moonAzRad)
            );
            if (moonDir.sqrMagnitude > 1e-6f)
                moonDir.Normalize();
            else
                moonDir = Vector3.up;

            // ── 9. Visibility / haze ──────────────────────────────────────────
            // Star visibility: fully visible in Night, fades out through twilight.
            // Map: solarElevNorm ≤ NIGHT_CUTOFF → 1, HORIZON → 0.
            float starVisibility = Mathf.Clamp01(
                Mathf.InverseLerp(AtmosphericPhaseThresholds.HORIZON,
                                  AtmosphericPhaseThresholds.NIGHT_CUTOFF,
                                  solarElevNorm));

            // Atmospheric haze: peaks at elevation near horizon, falls off toward zenith/nadir.
            // Use a bell curve centred on the horizon with peak at slight elevation.
            float hazePeak    = 0.05f;   // slight above-horizon peak (sunrise/sunset glow band)
            float hazeWidth   = 0.3f;    // width of the bell in normalised elevation units
            float hazeRaw     = Mathf.Exp(-Mathf.Pow((solarElevNorm - hazePeak) / hazeWidth, 2f));
            float atmosphericHaze = isDaytime ? hazeRaw * 0.8f : hazeRaw * 0.3f;
            atmosphericHaze = Mathf.Clamp01(atmosphericHaze);

            // ── 10. Atmospheric phase ─────────────────────────────────────────
            // Use ascending/descending classifiers based on time-of-day arc.
            bool isAscending = timeOfDay < 12f;
            AtmosphericPhase phase = isAscending
                ? AtmosphericPhaseThresholds.ClassifyAscending(solarElevNorm)
                : AtmosphericPhaseThresholds.ClassifyDescending(solarElevNorm);

            bool phaseChanged = phase != previousPhase;

            // ── 11. Assemble and return ───────────────────────────────────────
            return new EnvironmentState(
                timeOfDay:          timeOfDay,
                normalizedDay:      normalizedDay,
                dayOfYear:          dayOfYear,
                solarElevRaw:       solarElevRaw,
                solarElevNorm:      solarElevNorm,
                solarAzimuth:       solarAzimuth,
                sunDir:             sunDir,
                isDaytime:          isDaytime,
                isGoldenHour:       isGoldenHour,
                isBlueHour:         isBlueHour,
                sunIntensityMult:   sunIntMult,
                lunarElevNorm:      lunarElevNorm,
                moonDir:            moonDir,
                moonPhase:          moonPhase,
                isMoonVisible:      isMoonVisible,
                starVisibility:     starVisibility,
                atmosphericHaze:    atmosphericHaze,
                phase:              phase,
                prevPhase:          previousPhase,
                phaseChanged:       phaseChanged
            );
        }

        /// <summary>Returns a default state at solar noon (timeOfDay=12, dayOfYear=172, lat=30).</summary>
        public static EnvironmentState Default()
            => Compute(12f, 172f, 30f, AtmosphericPhase.Day);
    }
}
