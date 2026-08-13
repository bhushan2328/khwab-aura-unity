// KhwabAura — IWeatherConsumer
// Contract for systems that respond to WeatherState changes.
// Mirrors the IEnvironmentConsumer pattern.

namespace KhwabAura.Environment.Weather
{
    /// <summary>
    /// Contract for any KhwabAura subsystem that responds to weather changes.
    /// Consumers are registered with <see cref="WeatherSystem"/> and notified
    /// when the active <see cref="WeatherState"/> changes.
    /// </summary>
    public interface IWeatherConsumer
    {
        /// <summary>
        /// Called by <see cref="WeatherSystem"/> when the weather state changes
        /// or on the first frame after registration.
        /// </summary>
        void OnWeatherStateChanged(in WeatherState state);
    }
}
