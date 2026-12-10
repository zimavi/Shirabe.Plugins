# Sample plugins

Small plugins to read and copy. Each folder builds on its own with the published `Shirabe.Plugins.Sdk`:

```
dotnet build samples/NowPlayingFile
```

The build writes a `.shplugin` next to the assembly. Install it in Shirabe under Settings > Plugins, or add the build
output folder there as a developer folder.

| Sample | Shows | Permissions |
|---|---|---|
| [`NowPlayingFile`](NowPlayingFile) | Playback events and controls, settings. Writes the playing song to `now-playing.txt` in the plugin's data folder. | `playback.observe`, `playback.control` |
| [`LowPass`](LowPass) | An effect on the sound, checked for real-time safety as it builds: `[RealTimeSafe]`, the analyzer, a setting that reaches the audio thread. Needs full access (`"isolation": "inprocess"`). | `audio.dsp` |
| [`OwnServerLyrics`](OwnServerLyrics) | A lyrics provider, a server-address setting, web requests. | `lyrics.provide`, plus the host of your server |
| [`CoverArtArchive`](CoverArtArchive) | A cover provider for a public service: MusicBrainz and the Cover Art Archive. Sends them the artist and album names. | `cover.provide`, `musicbrainz.org`, `coverartarchive.org` |
| [`MusicBrainzMetadata`](MusicBrainzMetadata) | A metadata provider: offers MusicBrainz recordings as community documents, with their provenance. Sends the title, first artist and album. | `metadata.provide`, `musicbrainz.org` |

## Using CoverArtArchive

Shirabe asks it for songs that have no cover of their own (with "Download linked artwork" on) and for the Discord card
(with "Look up album covers online" on). The plugin only names an address; Shirabe downloads the picture, and only from a
server listed under `network` that the user allows, so list your picture host there too. MusicBrainz
asks for a contact in the User-Agent of programs that use it, so add yours before you publish something built on this.

## Using MusicBrainzMetadata

Open a song's properties in Shirabe and press "Find metadata...". Each result is a community document: preview it, and
apply it if it is the right recording. As above, add a contact to the User-Agent before you publish something built on it.

## A server for OwnServerLyrics

It asks `GET <address>/lyrics?title=...&artist=...&album=...&duration=...` (`artist` repeats; `album` and `duration`, in
seconds, are sent when known). Answer with the lyrics as LRC, TTML or plain text, or with 404 when there are none. An
`http://` address works after you accept the warning Shirabe shows.

Only serve lyrics you are allowed to share.
