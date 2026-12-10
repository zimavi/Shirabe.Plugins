using System.Reflection;
using System.Text.Json;

using Xunit;

namespace Shirabe.Plugins.Tests;

public class PermissionTests
{
    [Fact]
    public void Network_permission_names_a_lower_case_host_and_reads_back()
    {
        var id = PluginPermissions.Network(" Lyrics.Example.COM ");

        Assert.Equal("network:lyrics.example.com", id);
        Assert.True(PluginPermissions.TryGetNetworkHost(id, out var host));
        Assert.Equal("lyrics.example.com", host);
        Assert.True(PluginPermissions.IsKnown(id));
    }

    [Theory]
    [InlineData("network:")]
    [InlineData("network")]
    [InlineData("lyrics.provide")]
    public void Only_a_network_permission_with_a_host_has_one(string id) =>
        Assert.False(PluginPermissions.TryGetNetworkHost(id, out _));

    [Theory]
    [InlineData("lyrics.provide", true)]
    [InlineData("queue.edit", true)]
    [InlineData("audio.dsp", true)]
    [InlineData("network:example.com", true)]
    [InlineData("network:", false)]
    [InlineData("filesystem", false)]
    public void Known_permissions(string id, bool known) => Assert.Equal(known, PluginPermissions.IsKnown(id));

    [Fact]
    public void Denied_exception_names_the_permission()
    {
        var ex = new PermissionDeniedException(PluginPermissions.QueueEdit);

        Assert.Equal("queue.edit", ex.Permission);
        Assert.Contains("queue.edit", ex.Message);
    }

    [Fact]
    public void Api_version_is_major_dot_minor() =>
        Assert.Matches(@"^\d+\.\d+$", PluginApi.Version);
}

public class DspContractTests
{
    [Fact]
    public void Real_time_safe_goes_on_methods_and_constructors_only()
    {
        var usage = typeof(RealTimeSafeAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;

        Assert.Equal(AttributeTargets.Method | AttributeTargets.Constructor, usage.ValidOn);
    }

    [Fact]
    public void An_effect_delays_the_sound_by_nothing_unless_it_says_so()
    {
        IDspProcessor processor = new NoDelay();

        Assert.Equal(0, processor.LatencyFrames);
    }

    private sealed class NoDelay : IDspProcessor
    {
        public void Prepare(DspFormat format, int maxFrames) { }

        [RealTimeSafe]
        public void Process(Span<float> interleaved) { }

        [RealTimeSafe]
        public void Reset() { }

        public void Dispose() { }
    }

    [Fact]
    public void Trusted_code_says_why()
    {
        Assert.Equal("pure arithmetic", new RealTimeTrustedAttribute("pure arithmetic").Reason);
    }

    [Theory]
    [InlineData(nameof(IDspProcessor.Process))]
    [InlineData(nameof(IDspProcessor.Reset))]
    public void The_audio_thread_members_of_a_processor_are_marked(string member) =>
        Assert.NotNull(typeof(IDspProcessor).GetMethod(member)!.GetCustomAttribute<RealTimeSafeAttribute>());

    [Fact]
    public void Prepare_is_not_marked_because_it_may_allocate() =>
        Assert.Null(typeof(IDspProcessor).GetMethod(nameof(IDspProcessor.Prepare))!.GetCustomAttribute<RealTimeSafeAttribute>());

    [Fact]
    public void Stages_run_in_signal_order()
    {
        var stages = Enum.GetValues<DspStage>();

        Assert.Equal(stages.OrderBy(s => (int)s), stages);
        Assert.Equal(DspStage.Input, stages[0]);
        Assert.Equal(DspStage.PostProcessing, stages[^1]);
    }
}

// The contract must stay serializable as JSON so a plugin can later live in another process.
public class SerializationTests
{
    private static T RoundTrip<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    [Fact]
    public void Track_and_snapshot_survive_json()
    {
        var track = new TrackInfo("Title", ["A", "B"], "Album", TimeSpan.FromSeconds(185));
        var snapshot = new PlaybackSnapshot(track, PlaybackState.Playing, TimeSpan.FromSeconds(3), track.Duration, 1.25,
            0.5);

        var back = RoundTrip(snapshot);

        Assert.Equal(snapshot.State, back.State);
        Assert.Equal(snapshot.Position, back.Position);
        Assert.Equal(snapshot.Speed, back.Speed);
        Assert.Equal(["A", "B"], back.Track!.Artists);
        Assert.Equal(track.Duration, back.Track.Duration);
    }

    [Fact]
    public void Queue_entry_and_settings_survive_json()
    {
        var entry = RoundTrip(new QueueEntry("q1", new TrackInfo("T", []), true));
        var field = RoundTrip(new SettingField("mode", SettingKind.Choice, "Mode", "Which", "a",
            [new SettingChoice("a", "A"), new SettingChoice("b", "B")]));

        Assert.True(entry.IsCurrent);
        Assert.Equal("q1", entry.Id);
        Assert.Equal(SettingKind.Choice, field.Kind);
        Assert.Equal(["a", "b"], field.Choices!.Select(c => c.Id));
    }

    [Fact]
    public void Provider_results_survive_json()
    {
        Assert.Equal("[00:01.00]hi", RoundTrip(new LyricsText("[00:01.00]hi", "Example")).Text);
        Assert.Equal("https://example.com/c.jpg", RoundTrip(new CoverLink("https://example.com/c.jpg")).Url);
        Assert.Equal("{}", RoundTrip(new MetadataCandidate("T", null, "{}")).DocumentJson);
    }
}
