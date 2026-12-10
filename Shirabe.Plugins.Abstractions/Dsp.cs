namespace Shirabe.Plugins;

// DSP runs on the audio thread, inside the output device's callback. A block that takes longer than the device buffer
// holds, or a pause caused by a garbage collection, is heard as a dropout. So the members that run there are marked
// [RealTimeSafe], and the analyzer that ships with Shirabe.Plugins.Sdk checks the code behind each mark.

/// <summary>Where in the signal flow an effect runs. Lower stages run first; inside a stage the user's plugin order decides.</summary>
public enum DspStage
{
    /// <summary>Decoded sound before any other processing.</summary>
    Input = 0,

    /// <summary>Corrective processing, normalization and corrective equalization.</summary>
    PreProcessing = 100,

    /// <summary>Tonal shaping, equalization, saturation and harmonic effects.</summary>
    Character = 200,

    /// <summary>Compression, expansion and other dynamic range processing.</summary>
    Dynamics = 300,

    /// <summary>Stereo image, crossfeed, spatial effects and reverberation.</summary>
    Spatial = 400,

    /// <summary>Master gain, balance and final effects.</summary>
    PostProcessing = 500,
}

/// <summary>What a processor is run at. Fixed while the app runs.</summary>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Channels">Samples per frame; the samples of a block are interleaved.</param>
public readonly record struct DspFormat(int SampleRate, int Channels);

/// <summary>
/// Marks a method that runs on the audio thread: it must not block, allocate, wait or call anything that might. The
/// analyzer in <c>Shirabe.Plugins.Sdk</c> checks the body: a marked method may call only other marked methods,
/// <see cref="RealTimeTrustedAttribute"/> code and a short list of known-safe framework members. Shirabe refuses an effect
/// whose <see cref="IDspProcessor.Process"/> or <see cref="IDspProcessor.Reset"/> lacks it.
/// </summary>
/// <remarks>
/// This is a quality check, not a security measure: it does not stop code that was built without the analyzer, and a
/// method with no allocation can still be paused by a collection another thread starts. Marking a method says "I meant
/// this to be real-time safe", which is what the host and the user can rely on.
/// </remarks>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = false, Inherited = false)]
public sealed class RealTimeSafeAttribute : Attribute;

/// <summary>
/// Tells the analyzer that code it cannot look into (another library, native code) has been checked by hand and may be
/// called from a <see cref="RealTimeSafeAttribute"/> method. The reason is required: it is what a reviewer reads.
/// </summary>
/// <param name="reason">Why the code is safe on the audio thread, e.g. "pure arithmetic, no allocation, version 2.1 read through".</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly,
    AllowMultiple = false, Inherited = false)]
public sealed class RealTimeTrustedAttribute(string reason) : Attribute
{
    /// <summary>Why the code is safe on the audio thread.</summary>
    public string Reason { get; } = reason;
}

/// <summary>
/// One effect on the sound. Shirabe creates it through its <see cref="IDspProcessorFactory"/>, prepares it, and then runs
/// it on the audio thread. A parameter the user changes (a plugin setting, say) is handed over through a volatile field,
/// not by rebuilding the processor. The host calls <see cref="IDisposable.Dispose"/> off the audio thread, once the audio
/// thread can no longer reach the processor.
/// </summary>
public interface IDspProcessor : IDisposable
{
    /// <summary>
    /// Called once, on a thread that may block, before the processor is used. Make every buffer and table here.
    /// </summary>
    /// <param name="format">What <see cref="Process"/> will be given.</param>
    /// <param name="maxFrames">The most frames one <see cref="Process"/> call gets.</param>
    void Prepare(DspFormat format, int maxFrames);

    /// <summary>
    /// How many frames this effect delays the sound by (a lookahead, a linear-phase filter). Shirabe reads it once, after
    /// <see cref="Prepare"/>, takes it off the playback position so that lyrics stay in step with what is heard, and does
    /// not expect it to change. An effect that delays nothing leaves it at 0. Needs a Shirabe that knows it; an older one
    /// ignores it.
    /// </summary>
    int LatencyFrames => 0;

    /// <summary>Changes one block in place, on the audio thread. Do not keep the span.</summary>
    /// <param name="interleaved">At most <c>maxFrames * Channels</c> samples; whole frames only.</param>
    [RealTimeSafe]
    void Process(Span<float> interleaved);

    /// <summary>
    /// Clears delay lines and other history after a jump (seek, stop, a new song). Runs on the audio thread, never during
    /// <see cref="Process"/>, so the same rules apply. It must leave no trace of earlier sound.
    /// </summary>
    [RealTimeSafe]
    void Reset();
}

/// <summary>
/// Offers an effect. Register it with <see cref="IPluginHost.Register(IDspProcessorFactory)"/>. Shirabe asks for a new
/// processor whenever it needs one (the plugin is enabled again, or a processor was switched off for failing).
/// </summary>
public interface IDspProcessorFactory
{
    /// <summary>What the user sees, e.g. "Low-pass filter".</summary>
    string Name { get; }

    /// <summary>Where the effect sits in the chain.</summary>
    DspStage Stage { get; }

    /// <summary>A new processor. Called on a thread that may block; the processor is not shared.</summary>
    IDspProcessor Create();
}
