using System.Net;

using CoverArtArchive;

using NowPlayingFile;

using OwnServerLyrics;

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
