namespace Shirabe.Plugins;

/// <summary>
/// A starting point for a plugin: keeps the host, gives a token that is cancelled when the plugin stops, and removes every
/// event handler added through <see cref="Listen(Action{EventHandler}, Action{EventHandler}, EventHandler)"/> or the
/// <c>When...</c> methods when the plugin stops. A handler left behind keeps the plugin in memory, so Shirabe cannot unload it.
/// </summary>
/// <remarks>
/// Threads, timers and tasks the plugin starts are still its own to end: watch <see cref="StoppingToken"/>, or end them in
/// <see cref="OnStopAsync"/>.
/// </remarks>
public abstract class ShirabePlugin : IShirabePlugin
{
    private readonly List<Action> _unsubscribe = [];
    private readonly CancellationTokenSource _stopping = new();
    private IPluginHost? _host;
    private int _stopped;

    /// <summary>The host, once the plugin has started.</summary>
    protected IPluginHost Host => _host ?? throw new InvalidOperationException("The plugin has not been started yet.");

    /// <summary>Cancelled as soon as the plugin is asked to stop.</summary>
    protected CancellationToken StoppingToken => _stopping.Token;

    /// <summary>Register providers, declare settings, subscribe to events and return; do not block.</summary>
    protected abstract Task OnStartAsync(CancellationToken cancellationToken);

    /// <summary>End what <see cref="OnStartAsync"/> started. Event handlers added through this class are removed afterwards.</summary>
    protected virtual ValueTask OnStopAsync() => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public async Task StartAsync(IPluginHost host, CancellationToken cancellationToken)
    {
        _host = host;
        await OnStartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1) return;

        _stopping.Cancel();
        try
        {
            await OnStopAsync().ConfigureAwait(false);
        }
        finally
        {
            for (var i = _unsubscribe.Count - 1; i >= 0; i--)
            {
                try
                {
                    _unsubscribe[i]();
                }
                catch (ObjectDisposedException)
                {
                    // The host is already gone, and with it the handler.
                }
            }

            _unsubscribe.Clear();
            _stopping.Dispose();
        }
    }

    /// <summary>Adds <paramref name="handler"/> to an event (<paramref name="add"/>) and removes it when the plugin stops.</summary>
    protected void Listen(Action<EventHandler> add, Action<EventHandler> remove, EventHandler handler)
    {
        add(handler);
        _unsubscribe.Add(() => remove(handler));
    }

    /// <summary>Adds <paramref name="handler"/> to an event (<paramref name="add"/>) and removes it when the plugin stops.</summary>
    protected void Listen<TEventArgs>(Action<EventHandler<TEventArgs>> add, Action<EventHandler<TEventArgs>> remove,
        EventHandler<TEventArgs> handler)
    {
        add(handler);
        _unsubscribe.Add(() => remove(handler));
    }

    /// <summary>Calls <paramref name="handler"/> when <see cref="IPlayback.Changed"/> is raised, until the plugin stops.</summary>
    protected void WhenPlaybackChanges(EventHandler<PlaybackChangedEventArgs> handler) =>
        Listen<PlaybackChangedEventArgs>(h => Host.Playback.Changed += h, h => Host.Playback.Changed -= h, handler);

    /// <summary>Calls <paramref name="handler"/> when <see cref="IQueue.Changed"/> is raised, until the plugin stops.</summary>
    protected void WhenQueueChanges(EventHandler<QueueChangedEventArgs> handler) =>
        Listen<QueueChangedEventArgs>(h => Host.Queue.Changed += h, h => Host.Queue.Changed -= h, handler);

    /// <summary>Calls <paramref name="handler"/> when a setting changes, until the plugin stops.</summary>
    protected void WhenSettingChanges(EventHandler<SettingEventArgs> handler) =>
        Listen<SettingEventArgs>(h => Host.Settings.Changed += h, h => Host.Settings.Changed -= h, handler);

    /// <summary>Calls <paramref name="handler"/> when a settings button is pressed, until the plugin stops.</summary>
    protected void WhenButtonClicked(EventHandler<SettingEventArgs> handler) =>
        Listen<SettingEventArgs>(h => Host.Settings.ButtonClicked += h, h => Host.Settings.ButtonClicked -= h, handler);

    /// <summary>Calls <paramref name="handler"/> when the interface language changes, until the plugin stops.</summary>
    protected void WhenLanguageChanges(EventHandler handler) =>
        Listen(h => Host.LanguageChanged += h, h => Host.LanguageChanged -= h, handler);

    /// <summary>Calls <paramref name="handler"/> when the user switches a permission, until the plugin stops.</summary>
    protected void WhenPermissionsChange(EventHandler handler) =>
        Listen(h => Host.Permissions.Changed += h, h => Host.Permissions.Changed -= h, handler);
}
