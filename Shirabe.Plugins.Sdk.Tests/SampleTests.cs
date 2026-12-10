using System.Net;

using CoverArtArchive;

using MusicBrainzMetadata;

using LowPass;

using NowPlayingFile;

using OwnServerLyrics;

using Shirabe.Metadata;

using Xunit;

namespace Shirabe.Plugins.Sdk.Tests;

/// <summary>The sample plugins do what their README says.</summary>
public class SampleTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "shirabe-sample-test-" + Guid.NewGuid().ToString("N"));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SampleTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Playback(PlaybackSnapshot snapshot) : IPlayback
    {
        public event EventHandler<PlaybackChangedEventArgs>? Changed;

        public void Raise(PlaybackSnapshot next) => Changed?.Invoke(this, new PlaybackChangedEventArgs(next, PlaybackChangeReason.Loaded));

        public Task<PlaybackSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(snapshot);

        public Task PlayPauseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NextAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task PreviousAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SeekAsync(TimeSpan position, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetVolumeAsync(double volume, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static PlaybackSnapshot Playing(string title, params string[] artists) =>
        new(new TrackInfo(title, artists), PlaybackState.Playing, TimeSpan.Zero, null, 1, 1);

    [Fact]
    public async Task The_now_playing_file_follows_the_player_and_is_emptied_on_stop()
    {
        var permissions = new FakePermissions();
        permissions.Granted.Add(PluginPermissions.PlaybackObserve);
        var playback = new Playback(Playing("First", "A", "B"));
        var host = new FakeHost(permissions, new FakeSettings([])) { FakePlayback = playback, DataFolder = _folder };
        var file = Path.Combine(_folder, NowPlayingPlugin.FileName);
        var plugin = new NowPlayingPlugin();

        await plugin.StartAsync(host, Ct);
        Assert.Equal("A, B - First", File.ReadAllText(file)); // loaded before the plugin started

        playback.Raise(Playing("Second"));
        Assert.Equal("Second", File.ReadAllText(file));

        await plugin.DisposeAsync();
        Assert.Equal("", File.ReadAllText(file));
    }

    // A sine of the given frequency through the effect, a block at a time; the root mean square of the last block.
    private static float Through(IDspProcessor effect, double hertz, int rate = 48_000)
    {
        var block = new float[512 * 2];
        var phase = 0;
        for (var round = 0; round < 40; round++)
        {
            for (var frame = 0; frame < 512; frame++, phase++)
                block[frame * 2] = block[frame * 2 + 1] = (float)Math.Sin(2 * Math.PI * hertz * phase / rate);
            effect.Process(block);
        }

        return (float)Math.Sqrt(block.Sum(x => x * x) / block.Length);
    }

    [Fact]
    public async Task LowPass_turns_high_frequencies_down_and_follows_its_setting()
    {
        var values = new Dictionary<string, string?> { [LowPassPlugin.CutoffKey] = "1000" };
        var settings = new FakeSettings(values);
        var host = new FakeHost(new FakePermissions(), settings);
        await using var plugin = new LowPassPlugin();

        await plugin.StartAsync(host, Ct);

        var factory = Assert.Single(host.DspFactories);
        Assert.Equal(DspStage.Character, factory.Stage);
        using var effect = factory.Create();
        effect.Prepare(new DspFormat(48_000, 2), 512);

        var low = Through(effect, 100);
        effect.Reset();
        var high = Through(effect, 10_000);
        Assert.InRange(low, 0.65f, 0.72f); // a sine of amplitude 1 has an RMS of 0.707: let through
        Assert.True(high < low * 0.2f, $"{high} should be well below {low}");

        // The cutoff moves while the effect runs, with no rebuilding.
        effect.Reset();
        var before = Through(effect, 1_000);
        values[LowPassPlugin.CutoffKey] = "200";
        settings.Change(LowPassPlugin.CutoffKey);
        effect.Reset();
        var after = Through(effect, 1_000);
        Assert.True(after < before / 2, $"{after} should be well below {before}");
    }

    [Fact]
    public async Task LowPass_cutoff_the_user_types_is_made_safe()
    {
        var values = new Dictionary<string, string?> { [LowPassPlugin.CutoffKey] = "-5" };
        var host = new FakeHost(new FakePermissions(), new FakeSettings(values));
        await using var plugin = new LowPassPlugin();
        await plugin.StartAsync(host, Ct);
        using var effect = Assert.Single(host.DspFactories).Create();
        effect.Prepare(new DspFormat(48_000, 2), 512);

        var level = Through(effect, 100);

        Assert.True(float.IsFinite(level) && level < 0.72f);
    }

    [Fact]
    public async Task LowPass_reset_leaves_nothing_of_earlier_sound_and_processing_allocates_nothing()
    {
        var host = new FakeHost(new FakePermissions(), new FakeSettings([]));
        await using var plugin = new LowPassPlugin();
        await plugin.StartAsync(host, Ct);
        using var effect = Assert.Single(host.DspFactories).Create();
        effect.Prepare(new DspFormat(48_000, 2), 512);
        var loud = Enumerable.Repeat(1f, 1024).ToArray();
        var silence = new float[1024];

        effect.Process(loud);
        effect.Reset();
        effect.Process(silence);
        Assert.All(silence, x => Assert.Equal(0f, x));

        effect.Process(loud); // warm
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) effect.Process(loud);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    private sealed class Server(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static async Task<(LyricsText? Lyrics, Uri? Asked)> Ask(string? address, HttpStatusCode status, string body)
    {
        var server = new Server(status, body);
        var host = new FakeHost(new FakePermissions(), new FakeSettings(new() { ["server"] = address }))
        {
            Client = new HttpClient(server),
        };
        await using var plugin = new OwnServerLyricsPlugin();
        await plugin.StartAsync(host, Ct);
        var lyrics = await Assert.Single(host.LyricsProviders)
            .FindAsync(new TrackInfo("A & B", ["X", "Y"], "Al", TimeSpan.FromSeconds(61.6)), Ct);
        return (lyrics, server.Asked);
    }

    [Fact]
    public async Task Lyrics_are_asked_from_the_users_server_with_the_song_escaped()
    {
        var (lyrics, asked) = await Ask("https://music.example/api/", HttpStatusCode.OK, "[00:01.00]la");

        Assert.Equal("https://music.example/api/lyrics?title=A%20%26%20B&artist=X&artist=Y&album=Al&duration=62", asked!.AbsoluteUri);
        Assert.Equal(new LyricsText("[00:01.00]la", "music.example"), lyrics);
    }

    // Answers in the shape MusicBrainz gives them: the search, then the releases of the album found.
    private sealed class MusicBrainz(int score, bool front) : HttpMessageHandler
    {
        public List<(Uri Address, string Agent)> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add((request.RequestUri!, request.Headers.UserAgent.ToString()));
            var json = request.RequestUri!.Query.Contains("query=")
                ? $$"""{ "releases": [ { "score": {{score}}, "release-group": { "id": "1b022e01-4da6-387b-8658-8678046e4cef" } } ] }"""
                : $$"""
                    { "releases": [ { "id": "11111111-1111-1111-1111-111111111111", "cover-art-archive": { "front": false } },
                      { "id": "3c19711b-b9df-495b-a610-634b1fc48763", "cover-art-archive": { "front": {{(front ? "true" : "false")}} } } ] }
                    """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private static async Task<ICoverProvider> CoverProvider(CoverArtArchivePlugin plugin, HttpMessageHandler web)
    {
        var host = new FakeHost(new FakePermissions(), new FakeSettings([])) { Client = new HttpClient(web) };
        await plugin.StartAsync(host, Ct);
        return Assert.Single(host.CoverProviders);
    }

    [Fact]
    public async Task A_cover_is_the_front_of_a_release_that_has_one_and_the_album_is_asked_about_once()
    {
        var web = new MusicBrainz(score: 100, front: true);
        await using var plugin = new CoverArtArchivePlugin();
        var provider = await CoverProvider(plugin, web);
        var song = new TrackInfo("Song", ["A \"B\""], "Al & Bum");

        var cover = await provider.FindAsync(song, Ct);

        Assert.Equal("https://coverartarchive.org/release/3c19711b-b9df-495b-a610-634b1fc48763/front-500", cover!.Url);
        Assert.Equal(2, web.Asked.Count);
        Assert.All(web.Asked, asked => Assert.Equal(("musicbrainz.org", "ShirabeSample-CoverArtArchive/1.0.0"), (asked.Address.Host, asked.Agent)));
        Assert.Contains("release:\"Al & Bum\" AND artist:\"A \\\"B\\\"\"", Uri.UnescapeDataString(web.Asked[0].Address.Query));

        Assert.Equal(cover, await provider.FindAsync(song with { Title = "Another" }, Ct));
        Assert.Equal(2, web.Asked.Count);
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(100, false)]
    public async Task A_poor_match_or_an_album_without_a_picture_gives_no_cover(int score, bool front)
    {
        await using var plugin = new CoverArtArchivePlugin();
        var provider = await CoverProvider(plugin, new MusicBrainz(score, front));

        Assert.Null(await provider.FindAsync(new TrackInfo("Song", ["Artist"], "Album"), Ct));
    }

    [Fact]
    public async Task A_song_without_an_artist_or_album_asks_nobody()
    {
        var web = new MusicBrainz(100, true);
        await using var plugin = new CoverArtArchivePlugin();
        var provider = await CoverProvider(plugin, web);

        Assert.Null(await provider.FindAsync(new TrackInfo("Song", [], "Album"), Ct));
        Assert.Null(await provider.FindAsync(new TrackInfo("Song", ["Artist"]), Ct));
        Assert.Empty(web.Asked);
    }

    // A recording search in the shape MusicBrainz answers it, cut down to what the sample reads.
    private const string Recordings = """
        { "recordings": [
          { "id": "5d4a91e1-d76d-4bc8-bcad-6e9e7fe48906", "score": 100, "title": "Song", "disambiguation": "live",
            "artist-credit": [ { "name": "A" } ] },
          { "id": "22222222-2222-2222-2222-222222222222", "score": 95, "title": "Song",
            "artist-credit": [ { "name": "A", "joinphrase": " feat. ", "artist": { "id": "5b11f4ce-a62d-471e-81fc-a69a8278c7da" } }, { "name": "B" } ],
            "releases": [
              { "title": "A Compilation", "status": "Official", "date": "1990" },
              { "title": "Album", "status": "Official", "date": "2021-12-11" },
              { "title": "Album", "status": "Official", "date": "1991-09-24", "media": [ { "position": 1, "track-offset": 4 } ] } ] },
          { "id": "33333333-3333-3333-3333-333333333333", "score": 40, "title": "Something else", "artist-credit": [] } ] }
        """;

    private sealed class Search(Func<string, string> answer) : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            Queries.Add(query);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(query)) });
        }
    }

    private static async Task<IReadOnlyList<MetadataCandidate>> Metadata(HttpMessageHandler web, TrackInfo song)
    {
        var host = new FakeHost(new FakePermissions(), new FakeSettings([])) { Client = new HttpClient(web) };
        await using var plugin = new MusicBrainzPlugin();
        await plugin.StartAsync(host, Ct);
        return await Assert.Single(host.MetadataProviders).FindAsync(song, Ct);
    }

    [Fact]
    public async Task Recordings_are_offered_as_valid_community_documents_the_plain_one_first()
    {
        var found = await Metadata(new Search(_ => Recordings), new TrackInfo("Song", ["A"], "Album"));

        Assert.Equal(["Song - A, B", "Song - A"], found.Select(c => c.Title));
        Assert.Equal(["Album (1991-09-24)", "live"], found.Select(c => c.Description));
        foreach (var candidate in found)
        {
            Assert.True(MetadataDocument.TryParseFile(candidate.DocumentJson, out var documents, out var error), error);
            var document = Assert.Single(documents);
            Assert.Equal("community", document.Layer);
            Assert.DoesNotContain(document.Validate(), problem => problem.IsError);
        }

        Assert.True(MetadataDocument.TryParseFile(found[0].DocumentJson, out var first, out _));
        var said = Resolution.Resolve(first);
        Assert.Equal(("Song", "A & B", "Album", 1991, 1, 5), (said.Title, said.Artist, said.Album, said.Year, said.Disc, said.Track));
        Assert.Equal(["artist", "featured"], said.Artists.Select(a => a.Role));
    }

    [Fact]
    public async Task An_album_MusicBrainz_does_not_know_is_left_out_of_a_second_search()
    {
        var web = new Search(query => query.Contains("release:") ? """{ "recordings": [] }""" : Recordings);

        var found = await Metadata(web, new TrackInfo("Song", ["A"], "My \"Rip\""));

        Assert.Equal(2, found.Count);
        Assert.Equal(2, web.Queries.Count);
        Assert.Contains("recording:\"Song\" AND artist:\"A\" AND release:\"My \\\"Rip\\\"\"", web.Queries[0]);
        Assert.DoesNotContain("release:", web.Queries[1]);
    }

    [Fact]
    public async Task A_song_without_an_artist_asks_MusicBrainz_nothing()
    {
        var web = new Search(_ => Recordings);

        Assert.Empty(await Metadata(web, new TrackInfo("Song", [])));
        Assert.Empty(web.Queries);
    }

    [Fact]
    public async Task No_address_not_found_empty_and_oversized_answers_mean_no_lyrics()
    {
        Assert.Null((await Ask(null, HttpStatusCode.OK, "x")).Asked);
        Assert.Null((await Ask("https://music.example", HttpStatusCode.NotFound, "x")).Lyrics);
        Assert.Null((await Ask("https://music.example", HttpStatusCode.OK, "")).Lyrics);
        Assert.Null((await Ask("https://music.example", HttpStatusCode.OK, new string('x', 1024 * 1024 + 1))).Lyrics);
        await Assert.ThrowsAsync<HttpRequestException>(() => Ask("https://music.example", HttpStatusCode.InternalServerError, "x"));
    }
}
