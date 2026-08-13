// KhwabAura — Phase 10: Interfaces for future GPS/Location/Weather providers
// These interfaces define the contracts for real-world data integration.
// Current implementation uses mock data exclusively.
// Future: replace mock implementations with GPS + weather API without
// touching any visual/rendering subsystem.

using System;

namespace KhwabAura.Environment.Location
{
    /// <summary>
    /// Geographic coordinates as a value type.
    /// </summary>
    public readonly struct GeoCoordinates
    {
        /// <summary>Latitude in decimal degrees. Positive = North.</summary>
        public readonly float Latitude;
        /// <summary>Longitude in decimal degrees. Positive = East.</summary>
        public readonly float Longitude;
        /// <summary>Altitude above sea level in metres.</summary>
        public readonly float AltitudeMetres;

        public GeoCoordinates(float latitude, float longitude, float altitudeMetres = 0f)
        {
            Latitude       = latitude;
            Longitude      = longitude;
            AltitudeMetres = altitudeMetres;
        }

        /// <summary>Default location (Islamabad, Pakistan — KhwabAura home city).</summary>
        public static GeoCoordinates Default() => new GeoCoordinates(33.7f, 73.0f, 507f);

        public override string ToString() =>
            $"({Latitude:F4}°N, {Longitude:F4}°E, {AltitudeMetres:F0}m)";
    }

    /// <summary>
    /// Contract for any component that can provide the device's geographic location.
    /// Implement this interface to provide real GPS data on Android/iOS.
    /// </summary>
    public interface IGeoProvider
    {
        /// <summary>Whether the provider is currently ready and providing valid data.</summary>
        bool IsAvailable { get; }

        /// <summary>The current geographic coordinates.</summary>
        GeoCoordinates Coordinates { get; }

        /// <summary>
        /// Request location updates.  Implementations should handle permissions gracefully.
        /// </summary>
        void RequestLocation();

        /// <summary>Stop location updates to save battery.</summary>
        void StopLocation();
    }

    /// <summary>
    /// Raw weather data snapshot from an external provider.
    /// </summary>
    public readonly struct WeatherProviderData
    {
        public readonly Weather.WeatherType Type;
        public readonly float               TemperatureCelsius;
        public readonly float               WindSpeedKmh;
        public readonly float               WindDirectionDegrees;
        public readonly float               Humidity;           // 0-1
        public readonly float               CloudCoverFraction; // 0-1
        public readonly bool                IsValid;
        public readonly string              SourceName;

        public WeatherProviderData(
            Weather.WeatherType type,
            float tempC, float windKmh, float windDir,
            float humidity, float cloudCover,
            bool valid, string source)
        {
            Type                 = type;
            TemperatureCelsius   = tempC;
            WindSpeedKmh         = windKmh;
            WindDirectionDegrees = windDir;
            Humidity             = humidity;
            CloudCoverFraction   = cloudCover;
            IsValid              = valid;
            SourceName           = source;
        }

        public static WeatherProviderData Invalid() =>
            new WeatherProviderData(Weather.WeatherType.Clear, 20f, 10f, 270f,
                                    0.5f, 0.3f, false, "None");
    }

    /// <summary>
    /// Contract for any weather data provider (mock, API, or device sensor).
    /// Implement this to feed real weather data into <see cref="Weather.WeatherSystem"/>.
    /// </summary>
    public interface IWeatherProvider
    {
        /// <summary>Whether fresh weather data is currently available.</summary>
        bool IsAvailable { get; }

        /// <summary>The most recent weather data from this provider.</summary>
        WeatherProviderData CurrentData { get; }

        /// <summary>Event fired when new weather data arrives.</summary>
        event Action<WeatherProviderData> OnWeatherDataReceived;

        /// <summary>Request a fresh weather update for the given location.</summary>
        void RequestWeatherUpdate(GeoCoordinates location);
    }
}
