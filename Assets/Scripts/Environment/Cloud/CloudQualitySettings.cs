// KhwabAura — CloudQualitySettings
// ScriptableObject holding Mobile and PC cloud quality tier definitions.
// Loaded once by CloudSystem; no per-frame runtime cost.

using UnityEngine;

namespace KhwabAura.Environment.Cloud
{
    /// <summary>
    /// Defines the visual and performance parameters for a single cloud quality tier.
    /// </summary>
    [System.Serializable]
    public struct CloudQualityTier
    {
        [Tooltip("Whether the High (Cirrus) cloud layer is active on this tier.")]
        public bool enableHighLayer;

        [Tooltip("Whether the Mid (Altocumulus) cloud layer is active on this tier.")]
        public bool enableMidLayer;

        [Tooltip("Whether the Low (Cumulus) cloud layer is active on this tier.")]
        public bool enableLowLayer;

        [Tooltip("FBM detail octave blend weight (0 = 1 octave / mobile, 1 = 2 octaves / PC).")]
        [Range(0f, 1f)]
        public float octaveBlend;

        [Tooltip("Base noise scale multiplier relative to the material default.")]
        [Range(0.5f, 2f)]
        public float noiseScaleMult;

        [Tooltip("Whether soft-particle depth fade is enabled (PC only — requires camera depth texture).")]
        public bool softParticles;
    }

    /// <summary>
    /// Authoritative quality settings asset for the KhwabAura cloud system.
    /// Consumed by <see cref="CloudSystem"/> on initialisation.
    /// Do NOT reference this asset per-frame; read once in Awake/Start.
    /// </summary>
    [CreateAssetMenu(
        menuName = "KhwabAura/Environment/Cloud Quality Settings",
        fileName = "CloudQualitySettings")]
    public sealed class CloudQualitySettings : ScriptableObject
    {
        [Header("Mobile Tier  (Quality Level 0)")]
        public CloudQualityTier mobile = new CloudQualityTier
        {
            enableHighLayer  = false,
            enableMidLayer   = true,
            enableLowLayer   = true,
            octaveBlend      = 0f,
            noiseScaleMult   = 0.85f,
            softParticles    = false,
        };

        [Header("PC Tier  (Quality Level 1+)")]
        public CloudQualityTier pc = new CloudQualityTier
        {
            enableHighLayer  = true,
            enableMidLayer   = true,
            enableLowLayer   = true,
            octaveBlend      = 1f,
            noiseScaleMult   = 1f,
            softParticles    = true,
        };

        /// <summary>
        /// Returns the quality tier appropriate for the current
        /// <see cref="QualitySettings.GetQualityLevel"/> value.
        /// Level 0 = Mobile, any higher level = PC.
        /// </summary>
public CloudQualityTier GetCurrentTier()
        {
            // Check by name first so it works correctly regardless of index ordering.
            // Falls back to index 0 = Mobile if no name matches.
            string qualName = QualitySettings.names.Length > 0
                ? QualitySettings.names[QualitySettings.GetQualityLevel()]
                : "Mobile";
            bool isMobile = qualName.ToUpperInvariant().Contains("MOBILE");
            return isMobile ? mobile : pc;
        }
    }
}
