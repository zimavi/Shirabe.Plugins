using System.Net;

using Shirabe.Plugins;

namespace OwnServerLyrics;

/// <summary>
/// Lyrics from a server the user runs: <c>GET &lt;address&gt;/lyrics?title=...&amp;artist=...</c> answers with LRC, TTML or
/// plain text, or 404 when it has none. Shows a lyrics provider, a server-address setting (its host becomes a network
/// permission the user allows) and web requests through the host.
/// </summary>
public sealed class OwnServerLyricsPlugin : ShirabePlugin
{
    private const string ServerKey = "server";

    protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        await Host.Settings.DeclareAsync(
        [
            SettingFields.ServerAddress(ServerKey, "Server address",
                "Asked as <address>/lyrics?title=...&artist=... for songs without lyrics."),
        ], cancellationToken);

        Host.Register(new Provider(Host));
    }

    private sealed class Provider(IPluginHost host) : ILyricsProvider
    {
        private const int MaxLength = 1024 * 1024;

        // Throwing is fine: Shirabe logs it and treats the song as having no lyrics here.
        public async Task<LyricsText?> FindAsync(TrackInfo track, CancellationToken cancellationToken)
        {
            if (await host.Settings.GetServerAddressAsync(ServerKey, cancellationToken) is not { } server) return null;

            using var response = await host.Http.GetAsync(Address(server, track), HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();

            // Read no more than lyrics can sensibly be, whatever the server sends.
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
            var buffer = new char[MaxLength + 1];
            var length = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken);
            return length is 0 or > MaxLength ? null : new LyricsText(new string(buffer, 0, length), server.Host);
        }

        private static Uri Address(Uri server, TrackInfo track)
        {
            var query = "title=" + Uri.EscapeDataString(track.Title);
            foreach (var artist in track.Artists) query += "&artist=" + Uri.EscapeDataString(artist);
            if (track.Album is { } album) query += "&album=" + Uri.EscapeDataString(album);
            if (track.Duration is { } duration) query += "&duration=" + (long)Math.Round(duration.TotalSeconds);
            return new Uri($"{server.GetLeftPart(UriPartial.Path).TrimEnd('/')}/lyrics?{query}");
        }
    }
}
