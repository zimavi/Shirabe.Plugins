using System.Text.Json;

using Shirabe.Plugins;

namespace CoverArtArchive;

/// <summary>
/// Covers from the Cover Art Archive: the album is looked up on MusicBrainz, and the address of its front picture is handed
/// to Shirabe, which downloads it. Shows a cover provider, a network permission, and good manners towards a public service
/// (a User-Agent that names the program, at most one request a second, answers kept while the plugin runs).
/// </summary>
public sealed class CoverArtArchivePlugin : ShirabePlugin
{
    protected override Task OnStartAsync(CancellationToken cancellationToken)
    {
        Host.Register(new Provider(Host, TimeSpan.FromSeconds(1.1)));
        return Task.CompletedTask;
    }

    private sealed class Provider(IPluginHost host, TimeSpan pause) : ICoverProvider
    {
        // MusicBrainz asks for a way to reach the author here too: add yours before you publish a plugin built on this.
        private const string UserAgent = "ShirabeSample-CoverArtArchive/1.0.0";

        private const string Api = "https://musicbrainz.org/ws/2/release";

        private readonly SemaphoreSlim _turn = new(1);
        private readonly Dictionary<(string, string), CoverLink?> _known = [];
        private DateTime _nextRequest;

        // Throwing is fine: Shirabe logs it and goes on without a cover from here. A failure is not kept, so it is tried again.
        public async Task<CoverLink?> FindAsync(TrackInfo track, CancellationToken cancellationToken)
        {
            if (track.Artists.Count == 0 || string.IsNullOrWhiteSpace(track.Album)) return null;

            var album = (track.Artists[0], track.Album);
            await _turn.WaitAsync(cancellationToken);
            try
            {
                if (!_known.TryGetValue(album, out var cover))
                    _known[album] = cover = await LookUpAsync(track.Artists[0], track.Album, cancellationToken);
                return cover;
            }
            finally
            {
                _turn.Release();
            }
        }

        private async Task<CoverLink?> LookUpAsync(string artist, string album, CancellationToken cancellationToken)
        {
            var query = $"release:{Phrase(album)} AND artist:{Phrase(artist)}";
            using var search = await GetAsync($"{Api}?fmt=json&limit=1&query={Uri.EscapeDataString(query)}", cancellationToken);
            if (Releases(search).FirstOrDefault() is not { ValueKind: JsonValueKind.Object } found ||
                found.GetProperty("score").GetInt32() < 90) return null;

            // The search does not say which releases have a picture; the releases of the album do.
            var group = found.GetProperty("release-group").GetProperty("id").GetGuid();
            using var editions = await GetAsync($"{Api}?fmt=json&limit=25&release-group={group}", cancellationToken);
            foreach (var release in Releases(editions))
                if (release.TryGetProperty("cover-art-archive", out var art) && art.GetProperty("front").GetBoolean())
                    return new CoverLink($"https://coverartarchive.org/release/{release.GetProperty("id").GetGuid()}/front-500");

            return null;
        }

        private static IEnumerable<JsonElement> Releases(JsonDocument answer) =>
            answer.RootElement.GetProperty("releases").EnumerateArray();

        // A quoted phrase of the search language, so a title cannot change what is asked.
        private static string Phrase(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private async Task<JsonDocument> GetAsync(string address, CancellationToken cancellationToken)
        {
            var wait = _nextRequest - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
            _nextRequest = DateTime.UtcNow + pause;

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd(UserAgent);
            using var response = await host.Http.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
        }
    }
}
