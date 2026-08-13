// KhwabAura — OpenMeteoWeatherProvider
// Fetches live weather data from Open-Meteo (https://open-meteo.com) — free, no API key.
// Implements IWeatherProvider.
//
// Architecture:
//  • Coroutine-based HTTP fetch via UnityWebRequest — no blocking, no allocations between polls.
//  • Parses WMO weather codes to KhwabAura WeatherType.
//  • Notifies WeatherSystem via event on new data.
//  • Falls back gracefully when no network or invalid response.
//  • Designed to be called by EnvironmentRefreshScheduler every ~5 minutes.

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using KhwabAura.Environment.Location;
using KhwabAura.Environment.Weather;

namespace KhwabAura.Environment.Weather
{
    /// <summary>
    /// Live weather provider using the Open-Meteo free API.
    /// No API key required. Attach to any persistent GameObject.
    /// </summary>
    [AddComponentMenu("KhwabAura/Environment/Open Meteo Weather Provider")]
    public sealed class OpenMeteoWeatherProvider : MonoBehaviour, IWeatherProvider
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Request Settings")]
        [Tooltip("Timeout for each weather HTTP request in seconds.")]
        [Min(5f)]
        [SerializeField] private float _requestTimeoutSeconds = 15f;

        [Tooltip("Log raw API responses to console (development only).")]
        [SerializeField] private bool _logRawResponse = false;

        // ── IWeatherProvider ──────────────────────────────────────────────────

        public bool IsAvailable { get; private set; }
        public WeatherProviderData CurrentData { get; private set; }

        public event Action<WeatherProviderData> OnWeatherDataReceived;

        // ── Runtime state ─────────────────────────────────────────────────────
        private bool _fetchInProgress;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        private void Awake()
        {
            CurrentData = WeatherProviderData.Invalid();
        }

        // ── IWeatherProvider API ──────────────────────────────────────────────

        public void RequestWeatherUpdate(GeoCoordinates location)
        {
            if (_fetchInProgress)
            {
                Debug.Log("[OpenMeteoProvider] Fetch already in progress — skipping.", this);
                return;
            }
            StartCoroutine(FetchWeather(location));
        }

        // ── Fetch coroutine ───────────────────────────────────────────────────

        private IEnumerator FetchWeather(GeoCoordinates location)
        {
            _fetchInProgress = true;

            // Open-Meteo free API — no key, generous rate limit.
            // We request:
            //   current_weather     — WMO weather code, temperature, wind speed/direction
            //   hourly cloud_cover  — to get current cloud cover fraction
            string url = $"https://api.open-meteo.com/v1/forecast" +
                         $"?latitude={location.Latitude:F4}" +
                         $"&longitude={location.Longitude:F4}" +
                         $"&current_weather=true" +
                         $"&hourly=cloud_cover,relative_humidity_2m" +
                         $"&forecast_days=1" +
                         $"&timezone=auto";

            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = Mathf.RoundToInt(_requestTimeoutSeconds);
                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[OpenMeteoProvider] Network error: {req.error}", this);
                    _fetchInProgress = false;
                    yield break;
                }

                string json = req.downloadHandler.text;
                if (_logRawResponse)
                    Debug.Log($"[OpenMeteoProvider] Response: {json}", this);

                WeatherProviderData data = ParseResponse(json, location);
                CurrentData  = data;
                IsAvailable  = data.IsValid;

                if (data.IsValid)
                {
                    OnWeatherDataReceived?.Invoke(data);
                    Debug.Log($"[OpenMeteoProvider] Weather: {data.Type}, " +
                              $"T={data.TemperatureCelsius:F1}°C, " +
                              $"Wind={data.WindSpeedKmh:F1}km/h@{data.WindDirectionDegrees:F0}°, " +
                              $"Cloud={data.CloudCoverFraction:P0}", this);
                }
            }

            _fetchInProgress = false;
        }

        // ── JSON parsing ──────────────────────────────────────────────────────

        private WeatherProviderData ParseResponse(string json, GeoCoordinates location)
        {
            try
            {
                // Open-Meteo JSON structure (simplified parser — no external JSON library needed).
                // current_weather contains: weathercode, temperature, windspeed, winddirection
                // hourly.cloud_cover contains an array — we read the first value (current hour).

                int    wmoCode      = ExtractInt(json,   "\"weathercode\":", ",");
                float  temperature  = ExtractFloat(json, "\"temperature\":",   ",");
                float  windSpeed    = ExtractFloat(json, "\"windspeed\":",      ",");
                float  windDir      = ExtractFloat(json, "\"winddirection\":",  ",");
                float  cloudCover   = ExtractFirstArrayFloat(json, "\"cloud_cover\":[");
                float  humidity     = ExtractFirstArrayFloat(json, "\"relative_humidity_2m\":[");

                // Normalise cloud cover from 0-100 to 0-1.
                if (cloudCover > 1f) cloudCover /= 100f;
                if (humidity   > 1f) humidity   /= 100f;

                WeatherType type = WmoCodeToWeatherType(wmoCode, windSpeed);

                return new WeatherProviderData(
                    type:        type,
                    tempC:       temperature,
                    windKmh:     windSpeed,
                    windDir:     windDir,
                    humidity:    humidity,
                    cloudCover:  cloudCover,
                    valid:       true,
                    source:      "open-meteo.com");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[OpenMeteoProvider] Parse error: {e.Message}", this);
                return WeatherProviderData.Invalid();
            }
        }

        // ── WMO code mapping ──────────────────────────────────────────────────

        /// <summary>
        /// Maps WMO Weather Interpretation Code to KhwabAura <see cref="WeatherType"/>.
        /// Reference: https://open-meteo.com/en/docs — WMO code table.
        /// </summary>
        private static WeatherType WmoCodeToWeatherType(int code, float windSpeedKmh)
        {
            switch (code)
            {
                case 0:                         // Clear sky
                    return WeatherType.Clear;

                case 1: case 2:                 // Mainly clear, partly cloudy
                    return WeatherType.Cloudy;

                case 3:                         // Overcast
                    return WeatherType.Overcast;

                case 45: case 48:               // Fog, depositing rime fog
                    return WeatherType.Fog;

                case 51: case 53:               // Drizzle: light/moderate
                    return WeatherType.Rain;

                case 55:                        // Drizzle: dense intensity
                    return WeatherType.Rain;

                case 56: case 57:               // Freezing drizzle (treat as light rain for visual)
                    return WeatherType.Rain;

                case 61: case 63:               // Rain: slight/moderate
                    return WeatherType.Rain;

                case 65:                        // Rain: heavy
                    return WeatherType.HeavyRain;

                case 66: case 67:               // Freezing rain
                    return WeatherType.Rain;

                case 71: case 73:               // Snow: slight/moderate
                    return WeatherType.Snow;

                case 75: case 77:               // Snow: heavy, snow grains
                    return WeatherType.Snow;

                case 80: case 81:               // Rain showers: slight/moderate
                    return WeatherType.Rain;

                case 82:                        // Rain showers: violent
                    return WeatherType.HeavyRain;

                case 85: case 86:               // Snow showers
                    return WeatherType.Snow;

                case 95:                        // Thunderstorm (slight/moderate)
                    return WeatherType.Storm;

                case 96: case 99:               // Thunderstorm with hail
                    return WeatherType.Storm;

                default:
                    // Fallback: use wind speed heuristic
                    if (windSpeedKmh > 60f) return WeatherType.Storm;
                    if (windSpeedKmh > 30f) return WeatherType.HeavyRain;
                    return WeatherType.Clear;
            }
        }

        // ── Minimal JSON field extractors (no external library) ───────────────

        /// <summary>Extracts an integer value between two string delimiters.</summary>
        private static int ExtractInt(string json, string startMarker, string endMarker)
        {
            int start = json.IndexOf(startMarker, StringComparison.Ordinal);
            if (start < 0) return 0;
            start += startMarker.Length;
            // Skip whitespace
            while (start < json.Length && (json[start] == ' ' || json[start] == '\n' || json[start] == '\r'))
                start++;
            int end = json.IndexOf(endMarker, start, StringComparison.Ordinal);
            if (end < 0) end = start + 10;
            string val = json.Substring(start, end - start).Trim();
            return int.TryParse(val, out int result) ? result : 0;
        }

        /// <summary>Extracts a float value between two string delimiters.</summary>
        private static float ExtractFloat(string json, string startMarker, string endMarker)
        {
            int start = json.IndexOf(startMarker, StringComparison.Ordinal);
            if (start < 0) return 0f;
            start += startMarker.Length;
            while (start < json.Length && (json[start] == ' ' || json[start] == '\n' || json[start] == '\r'))
                start++;
            int end = json.IndexOf(endMarker, start, StringComparison.Ordinal);
            if (end < 0) end = start + 15;
            string val = json.Substring(start, end - start).Trim();
            return float.TryParse(val, System.Globalization.NumberStyles.Float,
                                  System.Globalization.CultureInfo.InvariantCulture,
                                  out float result) ? result : 0f;
        }

        /// <summary>Extracts the first float from a JSON array like <c>"key":[1.2, 3.4, ...]</c>.</summary>
        private static float ExtractFirstArrayFloat(string json, string arrayMarker)
        {
            int start = json.IndexOf(arrayMarker, StringComparison.Ordinal);
            if (start < 0) return 0f;
            start += arrayMarker.Length;
            while (start < json.Length && (json[start] == ' ' || json[start] == '\n' || json[start] == '\r'))
                start++;
            int end = start;
            while (end < json.Length && json[end] != ',' && json[end] != ']')
                end++;
            string val = json.Substring(start, end - start).Trim();
            return float.TryParse(val, System.Globalization.NumberStyles.Float,
                                  System.Globalization.CultureInfo.InvariantCulture,
                                  out float result) ? result : 0f;
        }
    }
}
