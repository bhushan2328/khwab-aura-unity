// KhwabAura — EnvironmentalMotionSettings
// ScriptableObject configuration for EnvironmentalMotionSystem.
// Provides inspector-tunable parameters without hard-coding values.
//
// Create via: Assets/Settings/Environment/EnvironmentalMotionSettings.asset

using UnityEngine;

namespace KhwabAura.Environment.Motion
{
    /// <summary>
    /// Inspector-configurable settings for <see cref="EnvironmentalMotionSystem"/>.
    /// Create one asset at <c>Assets/Settings/Environment/EnvironmentalMotionSettings.asset</c>
    /// and assign it in the Inspector.
    /// </summary>
    [CreateAssetMenu(
        fileName = "EnvironmentalMotionSettings",
        menuName  = "KhwabAura/Environment/Environmental Motion Settings",
        order     = 300)]
    public sealed class EnvironmentalMotionSettings : ScriptableObject
    {
        [Header("Global Strength")]
        [Tooltip("Master multiplier for all environmental motion. " +
                 "Keep very low (0.1–0.4) for a calm, cinematic feel.")]
        [Range(0f, 1f)]
        public float globalMotionStrength = 0.25f;

        [Tooltip("Additional multiplier applied on Mobile to keep motion budget low.")]
        [Range(0f, 1f)]
        public float mobileMultiplier = 0.6f;

        [Header("Day/Night Response")]
        [Tooltip("Motion intensity during full daylight (sun high above horizon).")]
        [Range(0f, 1f)]
        public float dayMultiplier = 1.0f;

        [Tooltip("Motion intensity at golden hour (warm, calmer feel).")]
        [Range(0f, 1f)]
        public float goldenHourMultiplier = 0.7f;

        [Tooltip("Motion intensity during blue hour (still, cool).")]
        [Range(0f, 1f)]
        public float blueHourMultiplier = 0.5f;

        [Tooltip("Motion intensity during night (calm, slow).")]
        [Range(0f, 1f)]
        public float nightMultiplier = 0.4f;

        [Header("Weather Response")]
        [Tooltip("Motion intensity for Clear weather.")]
        [Range(0f, 1f)]
        public float clearWindResponse = 0.15f;

        [Tooltip("Motion intensity for Cloudy weather.")]
        [Range(0f, 1f)]
        public float cloudyWindResponse = 0.25f;

        [Tooltip("Motion intensity for Overcast weather.")]
        [Range(0f, 1f)]
        public float overcastWindResponse = 0.35f;

        [Tooltip("Motion intensity for Rain weather.")]
        [Range(0f, 1f)]
        public float rainWindResponse = 0.5f;

        [Tooltip("Motion intensity for HeavyRain weather.")]
        [Range(0f, 1f)]
        public float heavyRainWindResponse = 0.7f;

        [Tooltip("Motion intensity for Snow weather (slow drift, not strong).")]
        [Range(0f, 1f)]
        public float snowWindResponse = 0.3f;

        [Tooltip("Motion intensity for Fog weather (very calm).")]
        [Range(0f, 1f)]
        public float fogWindResponse = 0.1f;

        [Tooltip("Motion intensity for Storm weather (controlled maximum).")]
        [Range(0f, 1f)]
        public float stormWindResponse = 1.0f;

        [Header("Smoothing")]
        [Tooltip("SmoothDamp time for motion intensity transitions (seconds). " +
                 "Higher = slower/smoother response to weather changes.")]
        [Min(0.1f)]
        public float smoothingTime = 2.0f;
    }
}
