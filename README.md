<h1 align="center">Jellyfin Playback Reporting Plugin</h1>
<h3 align="center">Part of the <a href="https://jellyfin.org">Jellyfin Project</a></h3>

<p align="center">
<img alt="Plugin Banner" src="https://raw.githubusercontent.com/jellyfin/jellyfin-ux/master/plugins/SVG/jellyfin-plugin-playbackreporting.svg?sanitize=true"/>
<br/>
<br/>
<a href="https://github.com/jellyfin/jellyfin-plugin-playbackreporting/actions?query=workflow%3A%22Test+Build+Plugin%22">
<img alt="GitHub Workflow Status" src="https://img.shields.io/github/workflow/status/jellyfin/jellyfin-plugin-playbackreporting/Test%20Build%20Plugin.svg">
</a>
<a href="https://github.com/jellyfin/jellyfin-plugin-playbackreporting">
<img alt="GPLv3 License" src="https://img.shields.io/github/license/jellyfin/jellyfin-plugin-playbackreporting.svg"/>
</a>
<a href="https://github.com/jellyfin/jellyfin-plugin-playbackreporting/releases">
<img alt="Current Release" src="https://img.shields.io/github/release/jellyfin/jellyfin-plugin-playbackreporting.svg"/>
</a>
</p>

## About

This plugin enables the collection and visualization of user and media activity on your server.
This information can be viewed as a multitude of different graphs, and can also be queried straight from the Jellyfin database.

## Using the reports

Select **Playback Reporting** in the administrator dashboard. Today’s reports refresh every 30 seconds while visible. Selecting an earlier date keeps it fixed; **Today** resumes live updates.

- **Users** shows live playback separately from recorded totals. A session can appear as Playing or Paused before the 20-second qualification period ends. **Stopped** requires matching start and stop entries in the recent activity log. Otherwise the card shows the recorded start time.
- **Stream details** shows the session connection category, media bitrate, source and output formats, and any known copy, hardware or software conversion. The connection label is not proof of a particular network route. Bitrate is not a measured download speed.
- **Playback** lets you tap a bar or pick a date, then expand a user to see that day’s plays. Removing a play affects reporting history only, not the underlying media.
- **Breakdown** compares plays and watch time by the selected grouping. **Usage** shows totals by weekday and hour, plus a tappable weekly grid. **Duration** shows five-minute intervals.

### Time and hardware limits

The selected end date is inclusive. Four weeks covers 28 calendar days in the browser’s time zone. The API also accepts a numeric UTC offset, falling back to the server’s zone when neither is available. Existing dates are read as server-local wall times; no database migration is required. A repeated local hour in old timestamps cannot be disambiguated. The pause fix applies to new sessions and does not rewrite old durations.

The administrator-only stream endpoint checks the active play session, device and transcoder. On Linux, it can show a GPU number when a CUDA/NVENC job has a single identifiable NVIDIA device open (`/dev/nvidiaN`). This is the device minor number, not necessarily the CUDA ordinal. A completed job may leave buffered media playing without an active GPU. No extra permissions, monitoring service or Docker socket are required; missing details are omitted.

## Installation

[See the official documentation for install instructions](https://jellyfin.org/docs/general/server/plugins/index.html#installing).

## Build

Use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) from the repository root:

```sh
dotnet publish Jellyfin.Plugin.PlaybackReporting --configuration Release --output bin
```

To test a local build, back up the plugin folder and reporting database. With Jellyfin stopped, copy only `Jellyfin.Plugin.PlaybackReporting.dll` and `SQLitePCL.pretty.dll` from `bin` into the plugin directory. Do not install the other assemblies. Start Jellyfin and reload the dashboard.

## Tests

`dotnet test --configuration Release` runs against temporary SQLite databases and a simulated playback clock. It does not require a live server, GPU or watch history.

For browser checks, use a test server with sample data. Compare totals across the five tabs at desktop and phone widths. Check a historical date, media filters, a user drill-down and a play that starts, pauses, resumes and stops. Only the visible current report should refresh. Verify a single recorded play and a duration that excludes the pause.

## Releasing

To release the plugin we recommend [JPRM](https://github.com/oddstr13/jellyfin-plugin-repository-manager) that will build and package the plugin.
For additional context and for how to add the packaged plugin zip to a plugin manifest see the [JPRM documentation](https://github.com/oddstr13/jellyfin-plugin-repository-manager) for more info.

## Contributing

We welcome all contributions and pull requests! If you have a larger feature in mind please open an issue so we can discuss the implementation before you start.
In general refer to our [contributing guidelines](https://github.com/jellyfin/.github/blob/master/CONTRIBUTING.md) for further information.

## Licence

This plugins code and packages are distributed under the GPLv3 License. See [LICENSE](./LICENSE) for more information.
