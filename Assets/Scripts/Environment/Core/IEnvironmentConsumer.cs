// KhwabAura — IEnvironmentConsumer
// Contract that every KhwabAura environmental sub-system must implement.
// Consumers receive the authoritative EnvironmentState pushed from EnvironmentClock
// once per frame.  They must NOT independently calculate solar elevation, time of
// day, or atmospheric phase.

namespace KhwabAura.Environment.Core
{
    /// <summary>
    /// Contract for any system that needs to react to the authoritative
    /// <see cref="EnvironmentState"/> published by <see cref="EnvironmentClock"/>.
    /// <para>
    /// ARCHITECTURE RULES:
    /// <list type="bullet">
    ///   <item>Implement this interface and call <see cref="EnvironmentClock.Register"/> in
    ///         <c>OnEnable</c> and <see cref="EnvironmentClock.Unregister"/> in <c>OnDisable</c>.</item>
    ///   <item>Do NOT store a reference to the <see cref="EnvironmentState"/> across frames —
    ///         copy any required values during <see cref="OnEnvironmentStateUpdated"/>.</item>
    ///   <item>Do NOT calculate solar elevation, time of day, or atmospheric phase
    ///         independently inside a consumer implementation.</item>
    /// </list>
    /// </para>
    /// </summary>
    public interface IEnvironmentConsumer
    {
        /// <summary>
        /// Called once per frame by <see cref="EnvironmentClock"/> immediately after
        /// the new <see cref="EnvironmentState"/> has been computed.
        /// The state is passed by readonly reference to avoid stack copies of the struct.
        /// </summary>
        /// <param name="state">
        /// The fully-computed authoritative environment snapshot for this frame.
        /// </param>
        void OnEnvironmentStateUpdated(in EnvironmentState state);
    }
}
