namespace Shirabe.Plugins;

// Providers answer when Shirabe asks. Each call can be cancelled and is given about ten seconds; a provider that throws, or
// returns null, has nothing to offer for that song. A provider must not keep what it returns: Shirabe decides what is stored.

/// <summary>Lyrics for a song. Asked only while the lyrics panel is open, and only when the song has none of its own.</summary>
/// <param name="Text">LRC (timed), TTML (timed, word by word) or plain text; Shirabe tells them apart by content.</param>
/// <param name="Attribution">Who the lyrics are from, for the user to see (a site, a licence).</param>
public sealed record LyricsText(string Text, string? Attribution = null);

/// <summary>A picture of a song's cover, by address.</summary>
/// <param name="Url">An <c>https</c> address of an image (at most 10 MiB), on a server the plugin lists under
/// <c>network</c> and the user allows.</param>
/// <param name="Sha256">The picture's SHA-256 as 64 hexadecimal characters; when given, a picture that differs is thrown away.</param>
public sealed record CoverLink(string Url, string? Sha256 = null);

/// <summary>One result of a metadata search, for the user to choose from.</summary>
/// <param name="Title">What the list shows, e.g. the song and album as the source names them.</param>
/// <param name="Description">A second line, e.g. the year or the source.</param>
/// <param name="DocumentJson">A Shirabe Metadata Format document (<c>.shirabe.json</c>) for the song. Its layer must be <c>community</c>; anything else is refused. The user sees a preview before it is applied.</param>
public sealed record MetadataCandidate(string Title, string? Description, string DocumentJson);

/// <summary>Finds lyrics. Register it with <see cref="IPluginHost.Register(ILyricsProvider)"/>.</summary>
public interface ILyricsProvider
{
    /// <returns>The lyrics, or null when there are none.</returns>
    Task<LyricsText?> FindAsync(TrackInfo track, CancellationToken cancellationToken);
}

/// <summary>Finds covers. Register it with <see cref="IPluginHost.Register(ICoverProvider)"/>.</summary>
public interface ICoverProvider
{
    /// <returns>The cover, or null when there is none.</returns>
    Task<CoverLink?> FindAsync(TrackInfo track, CancellationToken cancellationToken);
}

/// <summary>Finds metadata documents. Register it with <see cref="IPluginHost.Register(IMetadataProvider)"/>.</summary>
public interface IMetadataProvider
{
    /// <returns>The candidates, best first; empty when there are none.</returns>
    Task<IReadOnlyList<MetadataCandidate>> FindAsync(TrackInfo track, CancellationToken cancellationToken);
}
