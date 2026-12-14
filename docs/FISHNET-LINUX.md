# FishNet on Shoal

Playback disables mpv configuration/scripts, implicit file references and automatic neighboring-file loading. Select subtitles explicitly. Direct HTTPS radio streams remain explicit requests; nested reference playlists, ordered chapters and reference movies are not followed automatically. This is parser hardening, not a filesystem or network sandbox; native codecs remain part of the system update and security boundary. The decoder test includes a disguised local playlist and a loopback listener that must receive no connection.

Conversion uses a 2 GiB address-space limit, 128 MiB per-allocation limit, two codec threads, the existing CPU/output limits, and local-file/pipe protocols. Cancellation bounds output readers and stops the owned tool tree. A generated child that holds inherited output pipes verifies that the timeout returns promptly. Media exceeding these resource limits can fail conversion while its source and prior destination are preserved.

Reference: FishNet Windows 0.7.0, commit `6cd033953fb39d9c42847c1e68e893c3244a05f8`. This native Avalonia edition lives in Shoal, retains FishNet's identity and original icon, and runs independently of Aquarium. It has fourteen routes: Home, Music, Videos, Photos, PDF documents, Services & apps, Podcasts, Internet radio, Playlists, Play queue, Converter, Playback tools, Now playing and Customize.

## Implemented capabilities

| Capability | Native implementation and boundary |
| --- | --- |
| Library | Explicit file/folder imports, search, missing-file relink, opt-in watched folders, catalog removal that keeps originals |
| Music/video/radio | Owned mpv process with private local IPC, explicit playback, queue/order/repeat/shuffle, pause/seek/volume/speed, remembered positions, subtitles, audio-device observations and monotonic sleep timer |
| Native video | Separate mpv window with its own fullscreen controls; Wayland window embedding is not claimed |
| Playlists | Named static and smart lists, local M3U, explicit queue management |
| Photos | Bounded raster previews, albums with multiple membership, screenshot filter, timed slideshow, zoom, content comparison, new-copy crop/rotation/brightness export omitting EXIF/GPS metadata |
| PDFs | Bounded page counts/previews, page navigation and zoom; protected PDFs use a masked per-open password sent over stdin to qpdf, with cleared decrypted PDF buffers on close. Rendered previews use private temporary files |
| MP3 metadata | TagLib review and edit, cover selection/preview, stale-source refusal, unique untouched-original backup before replacement |
| Converter | WAV, MP3, MP4, M4A, FLAC and WMV; explicit bounded batches and history, ffprobe result verification, new-file publication, cancellation. Interrupted attempts are never resumed automatically |
| Services/podcasts | Explicit HTTPS links, provider presets, RSS refresh with DTD/XXE disabled, bounded enclosure download and cached playback. No account or browser-cookie import |
| Customize | Persistent palette/spacing, optional independent corner launcher, typed local activity and explicit export |
| Moved folders | Preview known profile references, verify all reviewed source bytes, original-byte backups, journaled publication, failure rollback and explicit interrupted-repair recovery; intervening edits are preserved for review |

Conversion limits are 512 MiB source, 1 GiB output and thirty minutes per attempt. Photo display accepts up to 100 megapixels; edit export accepts sixteen megapixels. Animated inputs are bounded and previews show the first frame. The converter's fixed tools/arguments do not expose arbitrary shell commands. Media parsers still process untrusted formats and are not an OS sandbox.

FishNet `0.1.0pre1-3` makes the protected-PDF backend's stderr reader obey the same deadline/cancellation as stdout and stdin. Cleanup cancels all pipe operations and requests termination of the owned process tree while the backend is still running. A pre-cancelled operation refuses before starting a backend. Generated Linux fixtures separately exercise a live parent with a descendant holding stderr and an already exited parent whose descendant retains that pipe. Both must return within five seconds for a one-second deadline. An exited parent's orphan descendants cannot be traversed by this process-tree API; prompt pipe cancellation is not a complete descendant-containment guarantee. No unrelated processes are searched or terminated by the product. This source/package revision is newer than the previously tested ISO.

## Profiles and authentication

The default is `$XDG_DATA_HOME/FishNet`, or `~/.local/share/FishNet`. An absolute `FISHNET_DATA_ROOT` or existing explicit `FishNet.profile.json` selector can choose a separate profile. Linux versioned documents include media, playlists, radio, preferences, watches, albums, feeds, episodes, jobs, links, activity and corner preferences. Unknown JSON fields are preserved during ordinary record edits; unsupported, duplicate or malformed records are refused without replacing their bytes. Profile/record writer leases coordinate these app instances; external file changes are detected before publication.

This release does not automatically translate Windows drive letters, installed executable paths, account-protected credentials or old Windows JSON layouts. Keep the original Windows profile and enroll provider credentials separately. Local paths/URLs can appear in explicit exports and should be reviewed before sharing. The app has no remote telemetry, automatic provider refresh or automatic download. It does not provide Windows app-lock/MFA parity; PDF authentication is per open operation.

## Dependencies and evidence

Package `fishnet-shoal` uses mpv, FFmpeg/ffprobe, ImageMagick, Poppler and qpdf from the signed distribution repositories. TagLibSharp 2.3.0 is shipped as a replaceable assembly with LGPL text and a SHA256-pinned upstream matching-release source archive; this is not a claim of independently reproduced NuGet bytes. Package notices identify dependencies and the exact input sources.

Generated-fixture checks exercise native Linux playback IPC, all six conversion formats, corrupt-media refusal, source preservation, artwork/tags/backup/stale-source handling, protected-PDF wrong/correct passwords and private arguments, RSS parsing and multi-file record repair/rollback. The Xvfb workflow captures all fourteen real sections, an actual GTK picker and image viewer, compact layouts and process lifecycle. Window-manager corner restoration is checked separately in that same workflow. Inspect the exact PR-head run and retained frames rather than treating an earlier green run as evidence for later changes.

These checks do not certify physical audio/video output, controller navigation, screen-reader behavior, mixed-DPI Wayland placement, provider availability or installed-system persistence. The full Shoal image/installed-app acceptance is a separate release gate. No fixture uses the user's media or profile.

