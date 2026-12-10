using Shirabe.Plugins;

namespace LowPass;

/// <summary>
/// Offers one effect, a low-pass filter, and a cutoff setting for it. Shows how an effect is registered, how a setting
/// reaches the audio thread, and what a real-time safe processor looks like (see <see cref="LowPassProcessor"/>).
/// </summary>
public sealed class LowPassPlugin : ShirabePlugin
{
    public const string CutoffKey = "cutoff";
    public const double DefaultCutoffHz = 4000;

    // What the user's setting is handed over in: the settings page changes it, every processor reads it.
    private readonly LowPassParameters _parameters = new();

    protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        await Host.Settings.DeclareAsync(
        [
            SettingFields.Number(CutoffKey, "Cutoff (Hz)", DefaultCutoffHz, "Sound above this frequency is turned down."),
        ], cancellationToken);
        await RefreshAsync();

        WhenSettingChanges((_, _) => _ = RunAsync(RefreshAsync));

        // Shirabe creates the processor, when the plugin is enabled and the user has allowed audio.dsp.
        Host.Register(new LowPassFactory(_parameters));
    }

    private async Task RefreshAsync()
    {
        var cutoff = await Host.Settings.GetNumberAsync(CutoffKey, DefaultCutoffHz, StoppingToken);

        // Anything the user can type has to be made safe here, off the audio thread: a negative or NaN cutoff would
        // make the filter blow up, and the processor does not check.
        _parameters.CutoffHz = (float)Math.Clamp(double.IsFinite(cutoff) ? cutoff : DefaultCutoffHz, 20, 20_000);
    }

    // For work nobody awaits (event handlers): a failure goes to the plugin's log instead of getting lost.
    private async Task RunAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Host.Log(ex.Message);
        }
    }
}

/// <summary>Makes <see cref="LowPassProcessor"/>s. Shirabe asks for a new one whenever it needs one.</summary>
public sealed class LowPassFactory(LowPassParameters parameters) : IDspProcessorFactory
{
    public string Name => "Low-pass filter";

    // Tonal shaping. A limiter would say PostProcessing, a corrective filter PreProcessing.
    public DspStage Stage => DspStage.Character;

    public IDspProcessor Create() => new LowPassProcessor(parameters);
}
