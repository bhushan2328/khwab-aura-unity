// KhwabAura — WeatherState
// Defines the WeatherType enum and WeatherState struct used throughout
// the KhwabAura weather architecture.
// No MonoBehaviour — pure data definitions consumed by all weather subsystems.

namespace KhwabAura.Environment.Weather
{
    /// <summary>
    /// Named weather conditions supported by the KhwabAura environment.
    /// </summary>
    public enum WeatherType
    {
        /// <summary>Clear sky, full sun or starlight.</summary>
        Clear       = 0,

        /// <summary>Partial cloud cover, pleasant conditions.</summary>
        Cloudy      = 1,

        /// <summary>Full cloud cover, diffuse light, no precipitation.</summary>
        Overcast    = 2,

        /// <summary>Light to moderate rainfall.</summary>
        Rain        = 3,

        /// <summary>Heavy rainfall, strong wind.</summary>
        HeavyRain   = 4,

        /// <summary>Light to moderate snowfall.</summary>
        Snow        = 5,

        /// <summary>Thick ground fog, very low visibility.</summary>
        Fog         = 6,

        /// <summary>Severe storm with lightning, heavy rain, high wind.</summary>
        Storm       = 7,
    }

    /// <summary>
    /// Snapshot of the current weather state distributed to all
    /// <see cref="IWeatherConsumer"/> implementations each time weather changes.
    /// Immutable value type — passed with <c>in</c> modifier to avoid copies.
    /// </summary>
    public readonly struct WeatherState
    {
        /// <summary>Current weather type.</summary>
        public readonly WeatherType Type;

        /// <summary>Cloud coverage 0–1 target for this weather type.</summary>
        public readonly float CloudCoverage;

        /// <summary>Precipitation intensity 0–1 (rain/snow amount).</summary>
        public readonly float PrecipitationIntensity;

        /// <summary>Fog/visibility reduction 0–1 (0 = clear, 1 = pea-soup fog).</summary>
        public readonly float FogIntensity;

        /// <summary>Wind speed multiplier 0–1.</summary>
        public readonly float WindStrength;

        /// <summary>Wind direction in degrees (0 = North, 90 = East).</summary>
        public readonly float WindDirection;

        /// <summary>Whether lightning can occur (storms only).</summary>
        public readonly bool LightningEnabled;

        /// <summary>Overall lighting mood multiplier (1 = normal, < 1 = darker overcast).</summary>
        public readonly float LightingMood;

        public WeatherState(
            WeatherType type,
            float cloudCoverage,
            float precipitationIntensity,
            float fogIntensity,
            float windStrength,
            float windDirection,
            bool  lightningEnabled,
            float lightingMood)
        {
            Type                   = type;
            CloudCoverage          = cloudCoverage;
            PrecipitationIntensity = precipitationIntensity;
            FogIntensity           = fogIntensity;
            WindStrength           = windStrength;
            WindDirection          = windDirection;
            LightningEnabled       = lightningEnabled;
            LightingMood           = lightingMood;
        }

        /// <summary>Returns a default clear-weather state.</summary>
        public static WeatherState Clear() => new WeatherState(
            WeatherType.Clear, 0.3f, 0f, 0f, 0.2f, 270f, false, 1.0f);

        /// <summary>Returns the preset WeatherState for a given WeatherType.</summary>
        public static WeatherState ForType(WeatherType type, float windDir = 270f)
        {
            switch (type)
            {
                case WeatherType.Clear:
                    return new WeatherState(type, 0.25f, 0f,   0f,   0.15f, windDir, false, 1.00f);
                case WeatherType.Cloudy:
                    return new WeatherState(type, 0.60f, 0f,   0.05f, 0.25f, windDir, false, 0.90f);
                case WeatherType.Overcast:
                    return new WeatherState(type, 0.90f, 0f,   0.15f, 0.30f, windDir, false, 0.70f);
                case WeatherType.Rain:
                    return new WeatherState(type, 0.80f, 0.45f, 0.20f, 0.40f, windDir, false, 0.60f);
                case WeatherType.HeavyRain:
                    return new WeatherState(type, 0.95f, 0.85f, 0.35f, 0.70f, windDir, false, 0.45f);
                case WeatherType.Snow:
                    return new WeatherState(type, 0.85f, 0.55f, 0.25f, 0.35f, windDir, false, 0.65f);
                case WeatherType.Fog:
                    return new WeatherState(type, 0.70f, 0f,   0.80f, 0.10f, windDir, false, 0.55f);
                case WeatherType.Storm:
                    return new WeatherState(type, 1.00f, 1.00f, 0.40f, 1.00f, windDir, true,  0.35f);
                default:
                    return Clear();
            }
        }
    }
}
