namespace Shirabe.Plugins;

/// <summary>The version of this contract. A plugin's manifest names the one it was built for.</summary>
public static class PluginApi
{
    /// <summary>
    /// <c>major.minor</c>. A plugin runs when its major matches the host's and its minor is not above the host's. While the
    /// major is 0 every minor may break the contract and there is no such promise.
    /// </summary>
    public const string Version = "0.1";
}

/// <summary>
/// The entry point of a plugin. The plugin assembly has exactly one public, non-abstract class with a public parameterless
/// constructor that implements this interface; the manifest's <c>entry</c> names the assembly.
/// </summary>
/// <remarks>
/// <see cref="IAsyncDisposable.DisposeAsync"/> is how the plugin is stopped: when the user disables or reloads it, and when
/// the app closes. It must end every thread, timer and event subscription the plugin started, or the plugin cannot be
/// unloaded from memory until the app restarts.
/// </remarks>
public interface IShirabePlugin : IAsyncDisposable
{
    /// <summary>
    /// Called once after the user has enabled the plugin and answered the permission prompt. Do not block: register
    /// providers, subscribe to events and return. Startup that takes more than a few seconds is cancelled.
    /// </summary>
    Task StartAsync(IPluginHost host, CancellationToken cancellationToken);
}
