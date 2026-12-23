# Queue, a Jellyfin plugin

A dashboard page for work that Jellyfin does not show elsewhere. Scheduled tasks are left out, as they already have their own page.

| Section | What it shows |
|---|---|
| Scanning now | Libraries you are scanning by hand, and single folders you refresh (such as one album or season), with progress, time so far and estimated time left. Single films, episodes and tracks you refresh, with time so far |
| Waiting to refresh | Queued items, in no particular order. A user's own view or playlist shows the user's name. A queued video that lacks a subtitle is marked with the missing languages |
| Subtitle results | Downloads you start yourself (under way, downloaded or failed), subtitles found for videos that had none, and failures Jellyfin reports |
| Finished scans and refreshes | Scans and refreshes finished since Jellyfin started |

> **No support.** This is a personal project, shared in case someone can use it. Issues and requests will not be followed up. Use it at your own risk.

## Install

Needs Jellyfin 12.3 or newer. Tested on 12.3 and 12.4; a later version may need a new build.

1. In Jellyfin's dashboard, under **Plugins**, add this repository address:

   `https://raw.githubusercontent.com/Mifgan/jellyfin-queue/main/manifest.json`

2. Install **Queue** from the catalogue.
3. Restart Jellyfin. **Queue** appears in the dashboard menu, under **Plugins**, for administrators.

You do not need to build anything: the repository address installs the ready-made plugin.

### Manual install

Only if you prefer not to add a repository. A manual install does not update itself.

1. Download `Jellyfin-Queue-vX.Y.Z.zip` from the [latest release](https://github.com/Mifgan/jellyfin-queue/releases/latest).
2. Unpack it into a new folder named `Queue_X.Y.Z.0` (matching the version) inside the `plugins` folder of Jellyfin's data folder.
3. Restart Jellyfin.

## Updates

Jellyfin's **Update Plugins** task runs at startup and every 24 hours and downloads new versions by itself. A new version takes effect at the next restart. After an update, press **Ctrl+F5** on the Queue page.

Changes per version are in [CHANGELOG.md](CHANGELOG.md).

## Limits

- Jellyfin has no subtitle download queue. Videos that are only missing a subtitle are not listed, and a queued video marked as missing one may not get it.
- A queued series or library is one entry, so the videos inside it are not marked.
- A failed automatic search, or a daily limit used up during automatic downloads, is not reported by Jellyfin.
- Uploading your own subtitle file is not listed.
- Missing subtitles are checked in the background a minute after start, every 15 minutes and after such a video changes. **Subtitle results** depends on this check.
- While the scheduled library scan runs, library scan progress is hidden.
- Jellyfin does not report when a single film, episode or track is done, so for each one the plugin adds an empty entry at the back of the refresh queue and watches for Jellyfin to reach it. If several refreshes are waiting, the item can be listed as refreshing a little too long. A failed refresh is listed as finished like any other; Jellyfin's log has the reason.
- A library with several folders shows an approximate overall percentage.
- Time left is a rough estimate from the pace over the last ten minutes. It disappears briefly when a scan moves to its next stage, and can change a lot, as some stages are much slower than others.
- The refresh queue has one estimate for the whole queue. It appears once a few items have finished while the page is open. Queued items wait while a library scan runs.
- Nothing is saved to disk, so results are cleared when Jellyfin restarts.
- Built for Jellyfin 12.3 and tested on 12.3 and 12.4. A later Jellyfin version may need a new build.

## Building from source

Only needed if you want to change the plugin; ready-made zips are on the [releases page](https://github.com/Mifgan/jellyfin-queue/releases). Needs Docker Desktop on Windows; no .NET SDK. Run `.\build.ps1`: it runs the unit checks, builds the plugin and writes the zip to `release/`. The source is in `src/`. The scripts in `tests/` expect a throwaway Jellyfin server in a container named `queue-test` on `127.0.0.1:8097`; never point them at a real server. To publish your own build, give it a new GUID in `src/Plugin.cs` and `build.ps1`.

## Privacy

The plugin sends nothing anywhere. What it lists is kept in memory and cleared when Jellyfin restarts, and only administrators can see it.

## AI disclosure

This plugin, its tests and this README were written by Claude, an AI model by Anthropic, using Claude Code, at the request of the repository owner. It was tried on a throwaway Jellyfin server, but has had no independent code review. Check it before you rely on it or build on it.
