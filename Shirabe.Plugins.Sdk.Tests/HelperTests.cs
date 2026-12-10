using Xunit;

namespace Shirabe.Plugins.Sdk.Tests;

internal sealed class FakePermissions : IPermissions
{
    public HashSet<string> Granted { get; } = [];

    public bool IsGranted(string id) => Granted.Contains(id);

    public event EventHandler? Changed;

    public void Grant(string id)
    {
        Granted.Add(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Listeners => Changed?.GetInvocationList().Length ?? 0;
}

internal sealed class FakeSettings(Dictionary<string, string?> values) : IPluginSettings
{
    public Task DeclareAsync(IReadOnlyList<SettingField> fields, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(values.GetValueOrDefault(key));

    public event EventHandler<SettingEventArgs>? Changed;

    public event EventHandler<SettingEventArgs>? ButtonClicked;

    public void Press(string key) => ButtonClicked?.Invoke(this, new SettingEventArgs(key));

    public void Change(string key) => Changed?.Invoke(this, new SettingEventArgs(key));

    public int Listeners => (Changed?.GetInvocationList().Length ?? 0) + (ButtonClicked?.GetInvocationList().Length ?? 0);
}

// Only what the tests touch; the rest of the host is not needed to test the helpers.
internal sealed class FakeHost(FakePermissions permissions, FakeSettings settings) : IPluginHost
{
    public IPlayback? FakePlayback { get; init; }

    public HttpClient? Client { get; init; }

    public List<ILyricsProvider> LyricsProviders { get; } = [];

    public List<ICoverProvider> CoverProviders { get; } = [];

    public List<IMetadataProvider> MetadataProviders { get; } = [];
    public List<IDspProcessorFactory> DspFactories { get; } = [];
    public IPermissions Permissions => permissions;

    public IPluginSettings Settings => settings;

    public IPlayback Playback => FakePlayback ?? throw new NotSupportedException();

    public IQueue Queue => throw new NotSupportedException();

    public ISecrets Secrets => throw new NotSupportedException();

    public HttpClient Http => Client ?? throw new NotSupportedException();

    public string DataFolder { get; init; } = "";

    public string Language => "en";

    public event EventHandler? LanguageChanged;

    public void RaiseLanguageChanged() => LanguageChanged?.Invoke(this, EventArgs.Empty);

    public bool HasLanguageListener => LanguageChanged is not null;

    public void Log(string message) { }

    public void Notify(string message) { }

    public void Register(ILyricsProvider provider) => LyricsProviders.Add(provider);

    public void Register(ICoverProvider provider) => CoverProviders.Add(provider);

    public void Register(IMetadataProvider provider) => MetadataProviders.Add(provider);

    public void Register(IDspProcessorFactory factory) => DspFactories.Add(factory);
}

public class ShirabePluginTests
{
    private sealed class Probe : ShirabePlugin
    {
        public int Started, Stopped, Clicks, Languages;
        public CancellationToken TokenAtStop;
        public CancellationToken Token => StoppingToken;
        public IPluginHost TheHost => Host;

        protected override Task OnStartAsync(CancellationToken cancellationToken)
        {
            Started++;
            WhenButtonClicked((_, _) => Clicks++);
            WhenSettingChanges((_, _) => { });
            WhenLanguageChanges((_, _) => Languages++);
            WhenPermissionsChange((_, _) => { });
            return Task.CompletedTask;
        }

        protected override ValueTask OnStopAsync()
        {
            Stopped++;
            TokenAtStop = StoppingToken;
            return ValueTask.CompletedTask;
        }
    }

    private static (Probe Plugin, FakeHost Host, FakePermissions Permissions, FakeSettings Settings) Make()
    {
        var permissions = new FakePermissions();
        var settings = new FakeSettings([]);
        return (new Probe(), new FakeHost(permissions, settings), permissions, settings);
    }

    [Fact]
    public async Task The_host_is_there_only_after_start()
    {
        var (plugin, host, _, _) = Make();

        Assert.Throws<InvalidOperationException>(() => plugin.TheHost);
        await plugin.StartAsync(host, CancellationToken.None);

        Assert.Same(host, plugin.TheHost);
    }

    [Fact]
    public async Task Handlers_work_while_running_and_every_one_is_removed_on_stop()
    {
        var (plugin, host, permissions, settings) = Make();
        await plugin.StartAsync(host, CancellationToken.None);

        settings.Press("go");
        host.RaiseLanguageChanged();
        Assert.Equal(1, plugin.Clicks);
        Assert.Equal(1, plugin.Languages);
        Assert.Equal(2, settings.Listeners);
        Assert.Equal(1, permissions.Listeners);

        await plugin.DisposeAsync();

        Assert.Equal(0, settings.Listeners);
        Assert.Equal(0, permissions.Listeners);
        Assert.False(host.HasLanguageListener);
        settings.Press("go");
        Assert.Equal(1, plugin.Clicks);
    }

    [Fact]
    public async Task Stopping_cancels_the_token_first_and_runs_once()
    {
        var (plugin, host, _, _) = Make();
        await plugin.StartAsync(host, CancellationToken.None);
        var token = plugin.Token;

        await plugin.DisposeAsync();
        await plugin.DisposeAsync();

        Assert.True(token.IsCancellationRequested);
        Assert.True(plugin.TokenAtStop.IsCancellationRequested);
        Assert.Equal(1, plugin.Stopped);
    }

    [Fact]
    public async Task A_handler_that_cannot_be_removed_because_the_host_is_gone_does_not_stop_the_rest()
    {
        var plugin = new Probe();
        var permissions = new FakePermissions();
        var host = new ThrowingHost(permissions);
        await plugin.StartAsync(host, CancellationToken.None);

        await plugin.DisposeAsync();

        Assert.Equal(1, plugin.Stopped);
        Assert.Equal(0, permissions.Listeners); // removed even though the language event's removal threw
    }

    private sealed class ThrowingHost(FakePermissions permissions) : IPluginHost
    {
        public IPermissions Permissions => permissions;
        public IPluginSettings Settings { get; } = new FakeSettings([]);
        public IPlayback Playback => throw new NotSupportedException();
        public IQueue Queue => throw new NotSupportedException();
        public ISecrets Secrets => throw new NotSupportedException();
        public HttpClient Http => throw new NotSupportedException();
        public string DataFolder => "";
        public string Language => "en";

        public event EventHandler? LanguageChanged
        {
            add { }
            remove => throw new ObjectDisposedException("host");
        }

        public void Log(string message) { }
        public void Notify(string message) { }
        public void Register(ILyricsProvider provider) { }
        public void Register(ICoverProvider provider) { }
        public void Register(IMetadataProvider provider) { }
        public void Register(IDspProcessorFactory factory) { }
    }
}

public class SettingsHelperTests
{
    private static IPluginSettings With(string key, string? value) => new FakeSettings(new() { [key] = value });

    [Fact]
    public async Task Typed_readers_parse_and_fall_back()
    {
        var s = new FakeSettings(new()
        {
            ["on"] = "true", ["off"] = "false", ["junk"] = "maybe", ["n"] = "2.5", ["comma"] = "2,5",
            ["server"] = "https://music.example.com:8443/api", ["ftp"] = "ftp://example.com",
        });

        Assert.True(await s.GetBoolAsync("on", false, TestContext.Current.CancellationToken));
        Assert.False(await s.GetBoolAsync("off", true, TestContext.Current.CancellationToken));
        Assert.True(await s.GetBoolAsync("junk", true, TestContext.Current.CancellationToken));
        Assert.True(await s.GetBoolAsync("missing", true, TestContext.Current.CancellationToken));
        Assert.Equal(2.5, await s.GetNumberAsync("n", 0, TestContext.Current.CancellationToken));
        Assert.Equal(7, await s.GetNumberAsync("comma", 7, TestContext.Current.CancellationToken)); // the stored text is invariant; a comma is not a number
        Assert.Equal("music.example.com", (await s.GetServerAddressAsync("server", TestContext.Current.CancellationToken))!.Host);
        Assert.Null(await s.GetServerAddressAsync("ftp", TestContext.Current.CancellationToken));
        Assert.Null(await s.GetServerAddressAsync("missing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Number_reading_ignores_the_current_culture()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("uk-UA");
        try
        {
            Assert.Equal(0.5, await With("n", "0.5").GetNumberAsync("n", 9, TestContext.Current.CancellationToken));
            Assert.Equal("0.5", SettingFields.Number("n", "N", 0.5).Default);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Field_factories_set_kind_and_default()
    {
        Assert.Equal(SettingKind.Bool, SettingFields.Bool("a", "A", true).Kind);
        Assert.Equal("true", SettingFields.Bool("a", "A", true).Default);
        Assert.Equal("false", SettingFields.Bool("a", "A").Default);
        Assert.Equal(SettingKind.Secret, SettingFields.Secret("k", "K").Kind);
        Assert.Equal(SettingKind.Button, SettingFields.Button("b", "B").Kind);
        Assert.Equal(SettingKind.ServerAddress, SettingFields.ServerAddress("s", "S", @default: "https://x.example").Kind);

        var choice = SettingFields.Choice("c", "C", [new SettingChoice("a", "A")], "a");
        Assert.Equal("a", choice.Default);
        Assert.Single(choice.Choices!);
    }
}

public class PermissionHelperTests
{
    [Fact]
    public void Require_throws_the_denied_exception_only_when_not_granted()
    {
        var permissions = new FakePermissions();
        permissions.Granted.Add(PluginPermissions.QueueRead);

        permissions.Require(PluginPermissions.QueueRead);
        var ex = Assert.Throws<PermissionDeniedException>(() => permissions.Require(PluginPermissions.QueueEdit));

        Assert.Equal("queue.edit", ex.Permission);
    }

    [Fact]
    public async Task Waiting_completes_at_once_when_already_granted()
    {
        var permissions = new FakePermissions();
        permissions.Granted.Add("secrets");

        await permissions.WaitForGrantAsync("secrets", TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(0, permissions.Listeners);
    }

    [Fact]
    public async Task Waiting_completes_when_the_user_grants_and_unsubscribes()
    {
        var permissions = new FakePermissions();
        var wait = permissions.WaitForGrantAsync("secrets", TestContext.Current.CancellationToken);

        permissions.Grant("notifications"); // another permission: still waiting
        Assert.False(wait.IsCompleted);
        permissions.Grant("secrets");
        await wait.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(0, permissions.Listeners);
    }

    [Fact]
    public async Task Waiting_can_be_cancelled_and_unsubscribes()
    {
        var permissions = new FakePermissions();
        using var cts = new CancellationTokenSource();
        var wait = permissions.WaitForGrantAsync("secrets", cts.Token);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Equal(0, permissions.Listeners);
    }
}
