using System.Text.Json;
using System.Text.Json.Nodes;

using Shirabe.Plugins;

namespace MusicBrainzMetadata;

/// <summary>
/// Metadata from MusicBrainz: the recordings matching a song's title and artist, each offered as a community document of the
/// Shirabe Metadata Format for the user to preview and apply. Shows a metadata provider, writing a document with its
/// provenance, and good manners towards a public service (a User-Agent that names the program, at most one request a second).
/// </summary>
public sealed class MusicBrainzPlugin : ShirabePlugin
{
    protected override Task OnStartAsync(CancellationToken cancellationToken)
    {
        Host.Register(new Provider(Host, TimeSpan.FromSeconds(1.1)));
        return Task.CompletedTask;
    }

    private sealed class Provider(IPluginHost host, TimeSpan pause) : IMetadataProvider
    {
        // MusicBrainz asks for a way to reach the author here too: add yours before you publish a plugin built on this.
        private const string UserAgent = "ShirabeSample-MusicBrainz/1.0.0";

        private const int Offered = 5;

        private readonly SemaphoreSlim _turn = new(1);
        private DateTime _nextRequest;

        // Throwing is fine: Shirabe logs it and shows nothing from here.
        public async Task<IReadOnlyList<MetadataCandidate>> FindAsync(TrackInfo track, CancellationToken cancellationToken)
        {
            if (track.Artists.Count == 0) return [];

            var query = $"recording:{Phrase(track.Title)} AND artist:{Phrase(track.Artists[0])}";
            var found = new List<JsonElement>();
            // With the album first; its name in the file may differ from MusicBrainz's, so then without it.
            if (!string.IsNullOrWhiteSpace(track.Album))
                found = await SearchAsync($"{query} AND release:{Phrase(track.Album)}", cancellationToken);
            if (found.Count == 0) found = await SearchAsync(query, cancellationToken);

            // Live takes, videos and the like carry a comment saying so: the plain recording is more likely the one meant.
            return found.OrderBy(r => Text(r, "disambiguation") is null ? 0 : 1)
                .Take(Offered).Select(r => Candidate(r, track.Album)).ToList();
        }

        private async Task<List<JsonElement>> SearchAsync(string query, CancellationToken cancellationToken)
        {
            await _turn.WaitAsync(cancellationToken);
            try
            {
                var wait = _nextRequest - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
                _nextRequest = DateTime.UtcNow + pause;

                using var request = new HttpRequestMessage(HttpMethod.Get,
                    "https://musicbrainz.org/ws/2/recording/?fmt=json&limit=25&query=" + Uri.EscapeDataString(query));
                request.Headers.UserAgent.ParseAdd(UserAgent);
                using var response = await host.Http.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                    cancellationToken: cancellationToken);
                return json.RootElement.GetProperty("recordings").EnumerateArray()
                    .Where(r => r.GetProperty("score").GetInt32() >= 90).Select(r => r.Clone()).ToList();
            }
            finally
            {
                _turn.Release();
            }
        }

        private static MetadataCandidate Candidate(JsonElement recording, string? album)
        {
            var id = recording.GetProperty("id").GetGuid().ToString();
            var title = recording.GetProperty("title").GetString()!;

            var credits = new JsonArray();
            var names = new List<string>();
            var featured = false;
            foreach (var credit in Items(recording, "artist-credit"))
            {
                var name = credit.GetProperty("name").GetString()!;
                var artist = new JsonObject { ["name"] = name };
                if (credit.TryGetProperty("artist", out var known) && known.TryGetProperty("id", out var artistId))
                    artist["identifiers"] = Identifiers("musicbrainz.artist", artistId.GetString()!);
                credits.Add(new JsonObject { ["role"] = featured ? "featured" : "artist", ["artist"] = artist });
                names.Add(name);
                // "feat." between two names: those after it are guests.
                featured |= Text(credit, "joinphrase")?.Contains("feat", StringComparison.OrdinalIgnoreCase) == true;
            }

            var fields = new JsonObject { ["title"] = title };
            if (credits.Count > 0) fields["credits"] = credits;

            var description = new List<string>();
            if (Release(recording, album) is { } release)
            {
                var entry = new JsonObject { ["title"] = Text(release, "title") };
                var date = Text(release, "date");
                if (date is not null) entry["date"] = date;
                if (Items(release, "media").FirstOrDefault() is { ValueKind: JsonValueKind.Object } disc &&
                    disc.TryGetProperty("position", out var position) && disc.TryGetProperty("track-offset", out var offset))
                {
                    entry["disc"] = position.GetInt32();
                    entry["track"] = offset.GetInt32() + 1;
                }

                fields["releases"] = new JsonArray(entry);
                description.Add(date is null ? Text(release, "title")! : $"{Text(release, "title")} ({date})");
            }

            if (Text(recording, "disambiguation") is { } comment) description.Add(comment);

            var document = new JsonObject
            {
                ["format"] = "shirabe.metadata",
                ["version"] = "0.1",
                // Shirabe's own identifier is not told to plugins; MusicBrainz's serves, and is named as what it is too.
                ["subject"] = new JsonObject { ["type"] = "recording", ["id"] = id, ["identifiers"] = Identifiers("musicbrainz.recording", id) },
                ["layer"] = "community",
                ["source"] = new JsonObject
                {
                    ["kind"] = "import",
                    ["name"] = "MusicBrainz",
                    ["origin"] = "https://musicbrainz.org/recording/" + id,
                    ["created"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                },
                ["revision"] = 1,
                ["fields"] = fields,
            };

            return new MetadataCandidate($"{title} - {string.Join(", ", names)}",
                description.Count == 0 ? null : string.Join(" · ", description), document.ToJsonString());
        }

        // The release to name: the one called as the album is, else any; official ones and early dates first.
        private static JsonElement? Release(JsonElement recording, string? album) =>
            Items(recording, "releases").Where(r => Text(r, "title") is not null)
                .OrderBy(r => string.Equals(Text(r, "title"), album, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(r => Text(r, "status") == "Official" ? 0 : 1)
                .ThenBy(r => Text(r, "date") ?? "9999", StringComparer.Ordinal)
                .Select(r => (JsonElement?)r).FirstOrDefault();

        private static JsonArray Identifiers(string scheme, string value) =>
            new(new JsonObject { ["scheme"] = scheme, ["value"] = value });

        private static IEnumerable<JsonElement> Items(JsonElement of, string name) =>
            of.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

        private static string? Text(JsonElement of, string name) =>
            of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { Length: > 0 } text
                ? text
                : null;

        // A quoted phrase of the search language, so a title cannot change what is asked.
        private static string Phrase(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
