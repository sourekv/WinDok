# WinDok – Technical Documentation

Version 0.4.15. This document explains how WinDok is built and how it talks to the radios. What the app does for the user is in [SPECIFICATION.md](SPECIFICATION.md).

## 1. Overview

WinDok has two layers and talks to the radio over the local network.

| Layer | Part | Contents |
|---|---|---|
| **WinDok.exe** (WPF, .NET 10) | Views | `MainWindow`, `RadioDialog`, `ClockDialog` (XAML and a small code-behind) |
| | ViewModels | `MainViewModel` (list of radios, discovery); `RadioViewModel` (one radio: connect, poll, commands) |
| | Services | `AppSettings`, `AppLog`, `RadioIcons`, `ThemeManager`, `UpdateChecker` |
| | Localization | `L`, `{loc:T Key}`, `Languages/*.json` |
| **WinDok.Fsapi** (class library, no UI; referenced by WinDok.exe) | `FsapiClient` | HTTP transport, session, `GET` / `SET` / `LIST_GET_NEXT` / `GET_MULTIPLE` |
| | `Radio` | typed operations, node names (`Nodes`) |
| | `RadioDiscovery` | SSDP search, `/devices`, address check, icon, identity |

The library reaches the Frontier Silicon radio over:

- HTTP port 80: FSAPI and `/devices`;
- HTTP port 8080: `dd.xml` and cover art;
- UDP multicast 239.255.255.250:1900: SSDP.

There are no NuGet packages in the app or the library. The tests use xUnit.

### 1.1 Solution layout

| Project | Kind | Purpose |
|---|---|---|
| `src/WinDok.Fsapi` | class library (`net10.0`) | FSAPI protocol, discovery. Usable without WPF (FsapiCli uses it). |
| `src/WinDok` | WPF exe (`net10.0-windows`, win-x64) | The app |
| `tests/WinDok.Tests` | xUnit | Protocol tests against FakeRadio, dictionary tests |
| `tools/FakeRadio` | console + library | Simulated radio (HTTP + SSDP) |
| `tools/FsapiCli` | console | Discovery and raw FSAPI requests for diagnostics |
| `tools/make-icon.ps1` | PowerShell 7 | Generates `src/WinDok/app.ico` |

## 2. FSAPI protocol

FSAPI is a plain HTTP GET API served by the radio, usually at `http://<ip>/fsapi/`. All answers are XML.

### 2.1 Requests

| Operation | URL | Answer |
|---|---|---|
| Open a session | `CREATE_SESSION?pin=1234` | `<fsapiResponse><status>FS_OK</status><sessionId>…</sessionId>` |
| Read a node | `GET/<node>?pin=…&sid=…` | `<status>` + `<value><u8>1</u8></value>` (types `u8`, `u16`, `u32`, `s8`, `s16`, `s32`, `c8_array`, `e8`) |
| Write a node | `SET/<node>?pin=…&sid=…&value=…` | `<status>` |
| Read a list | `LIST_GET_NEXT/<node>/<start>?pin=…&sid=…&maxItems=N` | `<item key="0"><field name="label"><c8_array>…` …, `<listend/>` at the end; `start` = key of the last item read, `-1` for the first page |
| Read several nodes | `GET_MULTIPLE?pin=…&sid=…&node=a&node=b…` | `<fsapiGetMultipleResponse>` with one `<fsapiResponse>` (`node`, `status`, `value`) per node |

### 2.2 Status values

| Status | Meaning in WinDok |
|---|---|
| `FS_OK` | success |
| `FS_FAIL` | the radio refused the value or the command |
| `FS_PACKET_BAD` | malformed request |
| `FS_NODE_DOES_NOT_EXIST` | the firmware does not have this node (used for feature detection) |
| `FS_NODE_BLOCKED` | the node is not available now (typically navigation switched off) |
| `FS_TIMEOUT` | the radio did not finish in time |
| `FS_LIST_END` | no more list items |

HTTP status codes: **403** = wrong PIN; **404** on a request with `sid` = the session is no longer valid.

### 2.3 Nodes used

| Area | Node | Use |
|---|---|---|
| Info | `netRemote.sys.info.friendlyName`, `.version`, `.radioId` | name, firmware, ID |
| System | `netRemote.sys.power` | 0 standby, 1 on |
| | `netRemote.sys.mode`, `netRemote.sys.caps.validModes` | current source; list of sources (`id`, `label`, `selectable`) |
| Audio | `netRemote.sys.audio.volume`, `netRemote.sys.caps.volumeSteps` | volume 0…steps−1 |
| | `netRemote.sys.audio.mute` | 0 / 1 |
| | `netRemote.sys.audio.eqPreset`, `netRemote.sys.caps.eqPresets` | EQ preset; list (`label`) |
| Playback | `netRemote.play.status` | 0 idle, 1 buffering, 2 playing, 3 paused, 4 rebuffering, 5 error, 6 stopped |
| | `netRemote.play.control` | 0 stop, 1 play, 2 pause, 3 next, 4 previous |
| | `netRemote.play.caps` | bit mask of what the current source and station allow (see 2.6); read with the status |
| | `netRemote.play.errorStr` | the radio's own description of a playback problem, usually empty; shown instead of the state when present |
| | `netRemote.play.info.name`, `.text`, `.artist`, `.album`, `.graphicUri`, `.duration` | now playing (duration in ms) |
| | `netRemote.play.position` | position in ms |
| Navigation | `netRemote.nav.state` | must be set to 1 before any other `nav.*` request; the radio resets it on every source change |
| | `netRemote.nav.status` | 0 waiting, 1 ready, 2 fail, 3 fatal, 4 ready at root |
| | `netRemote.nav.list`, `netRemote.nav.depth` | items of the current folder (`name`, `type`); depth |
| | `netRemote.nav.action.navigate` | open folder by key; `0xFFFFFFFF` = up |
| | `netRemote.nav.action.selectItem` | play an item |
| Sleep | `netRemote.sys.sleep` | seconds until standby; 0 = off; SET starts or stops the timer |
| Clock | `netRemote.sys.clock.localTime`, `.localDate` | `HHMMSS`, `YYYYMMDD` (`c8_array`) |
| | `netRemote.sys.clock.mode` | 1 = 24-hour, 0 = 12-hour |
| | `netRemote.sys.clock.source`, `netRemote.sys.caps.clockSourceList` | time source; list (`source`: DAB, FM, NETWORK, NO_UPDATE) |
| | `netRemote.sys.clock.utcOffset` | seconds (`s32`) |
| | `netRemote.sys.clock.dst` | 0 / 1 |
| Presets | `netRemote.nav.presets` | list of the current source (`name`), key = slot (0-based) |
| | `netRemote.nav.action.selectPreset` | play slot |
| | `netRemote.play.addPreset` | store the playing station into slot (overwrites) |
| | `netRemote.nav.preset.delete` | empty slot (newer firmware only) |

`nav.list` item types: 0 directory, 1 playable item, 2 search directory, 3 unknown, 4 form item, 5 message, 6 Amazon login, 7 fetch error. Types 0 and 2 are folders in WinDok.

### 2.4 Sessions

The radio holds **one** session. `CREATE_SESSION` invalidates the previous one, so another controller's requests then fail with HTTP 404. `FsapiClient` handles it like this:

1. It creates a session lazily, before the first request. If the radio does not support sessions, it carries on with the PIN alone. A wrong PIN (403) is not swallowed.
2. HTTP 404 with a session: it opens a new session and repeats the request **once**.
3. A dropped connection (`HttpRequestException` with an inner `IOException`, a stale keep-alive) on a non-`SET` request is repeated **once**. `SET` is never repeated, so a command is never sent twice.

Requests that need no state (`GET` of info nodes) also work with `?pin=` and no `sid`, and do not take the session over. `RadioDiscovery.ReadIdentityAsync` uses this to read the firmware and ID of radios that are not selected.

### 2.5 Firmware differences handled

| Difference | Handling |
|---|---|
| No `GET_MULTIPLE` (404, 400, `FS_PACKET_BAD` or a wrong root element) | `FsapiClient` remembers it and sends one `GET` per node from then on; missing nodes are left out of the result |
| No `nav.status` | `WaitNavReadyAsync` returns at once on `FS_NODE_DOES_NOT_EXIST` |
| Navigation switched off behind the app's back (source changed on the radio) | `WithNavAsync` catches `FS_NODE_BLOCKED`, sets `nav.state = 1` again and repeats once |
| No `nav.preset.delete` | detected at connect time (see below); the delete button is hidden |
| No `volumeSteps` | 21 steps assumed |
| Pause refused on live streams | the buttons follow `play.caps` (2.6); `TogglePlayAsync` still falls back to stop where pause is refused |
| Play ignored on a stopped or idle live stream (Hama DIR3600MBT, FS2026 V2.11, answers `FS_OK` and does nothing; stop works as a toggle and starts the stream) | `StartPlaybackAsync` reads `play.caps` first. With Stop and without Pause (a live stream) it sends stop at once, like UNDOK (see below). Otherwise it sends play, reads `play.status` after `PowerCheckDelay` (1.5 s) and sends stop when the radio still stands |
| Lists lag behind a source change (DIR3600MBT V2.11: `sys.mode` shows the new source at once, but `nav.presets` returns the previous source's presets for 0.5 to 1.5 s; measured 15 Nov 2026) | after a source change or power on, `LoadListAfterSourceChangeAsync` empties the list, shows it as loading and loads it after `ListSettleDelay` (2 s). The first load after connecting is not delayed |
| No `play.caps` (older firmware) | `RadioStatus.Caps` is null and every transport button is shown |

**Stop as a play toggle.** In UNDOK 3.3.36 (source 2 in section 12) the handler of the play button reads `play.caps`: when the station reports Stop it sends `play.control = 0` (stop), otherwise 1 (play); pause has a button of its own. The firmware therefore treats stop on a stopped live stream as "start", and this is not a quirk of one model. WinDok follows the same rule for sources without Pause.

**Feature detection by GET.** Action nodes such as `nav.preset.delete` or `play.addPreset` answer a `GET` with some value when they exist. Only `FS_NODE_DOES_NOT_EXIST` means "not supported"; any other FSAPI status counts as supported (`Radio.SupportsPresetDeleteAsync`). This does not work for **list** nodes (`nav.presets`, `sys.caps.validModes`…): they answer a `GET` with `FS_NODE_DOES_NOT_EXIST` even when they exist, so probe them with `LIST_GET_NEXT`.

### 2.6 Playback capabilities (`netRemote.play.caps`)

The radio reports in `play.caps` which playback operations the current source and station allow. It refuses (`FS_FAIL`) the operations whose bit is missing. Before 0.4.5 this showed up as a seemingly random *The radio refused the command*: it depended on the source that was playing.

The bit order comes from the UNDOK app (source 2 in section 12): the enum `NodePlayCaps.Operation`, where the bit is `1 << ordinal`.

| Bit | Value | Operation | | Bit | Value | Operation |
|---|---|---|---|---|---|---|
| 0 | 1 | Pause | | 9 | 512 | ApplyFeedback |
| 1 | 2 | Stop | | 10 | 1024 | Scrobbling |
| 2 | 4 | SkipNext | | 11 | 2048 | AddPreset |
| 3 | 8 | SkipPrevious | | 12 | 4096 | ThumbsUp |
| 4 | 16 | FastForward | | 13 | 8192 | ThumbsDown |
| 5 | 32 | Rewind | | 14 | 16384 | SkipForward |
| 6 | 64 | Shuffle | | 15 | 32768 | SkipBackward |
| 7 | 128 | Repeat | | 16 | 65536 | RepeatOne |
| 8 | 256 | Seek | | | | |

Play has no bit; it is always possible when nothing plays.

**Measured on Hama DIR3600MBT (FS2026, V2.11.12c), radio A, 15 Nov 2026:**

| Source | `play.caps` | Bits | Pause | Stop | Next / previous |
|---|---|---|---|---|---|
| Internet radio, live stream playing | 2050 | Stop, AddPreset | refused | works | not offered |
| Internet radio, buffering | 2048 | AddPreset | not offered | not offered | not offered |
| DAB | 2060 | SkipNext, SkipPrevious, AddPreset | refused | refused | works |

Both refusals were checked by sending the command: the radio answered `FS_FAIL` and kept playing.

**In the app:**

- *Play / pause* and *Stop* are always shown. A button the source cannot use now is disabled (`PlayEnabled`, `StopEnabled`), and the accent colour marks the one that makes sense (`PlayAccent`, `StopAccent`):
  - nothing plays: *Play* is accented, *Stop* is disabled;
  - a source with Pause plays: *Pause* is accented, *Stop* is enabled;
  - a live stream plays (Stop, no Pause): *Play* is disabled, *Stop* is accented;
  - DAB plays (neither): both are disabled.
- *Previous* and *Next* are shown only with their bits (`ShowPrevious`, `ShowNext`).
- While a station buffers, the radio reports no transport bits at all. Then the last caps of the same source are kept, so the buttons do not blink away.
- Not verified yet: the music player, Spotify and Bluetooth, the sources where pausing should work.

### 2.7 Playback errors

The radio can describe a playback problem in `play.errorStr`. WinDok reads it with the status and shows it in place of the state text; when it is empty, the state is shown as usual and WinDok adds no guess of its own.

**Measured on the Hama DIR3600MBT, V2.11.12c (15 Nov 2026):** a DAB preset that does not play (CRo-VYSOCINA) reports `play.status` = 6 (stopped) and an empty `errorStr`. `play.signalStrength` does not tell such a station apart: 217 for that station, 201 to 210 for a station that plays (CRo-WAVE). So WinDok does not show the signal strength.

## 3. Discovery (`RadioDiscovery`)

### 3.1 SSDP search

1. One UDP socket per active IPv4 adapter that supports multicast (loopback excluded); multicast TTL 2, multicast interface set to the adapter.
2. `M-SEARCH` to `239.255.255.250:1900`, `MX: 2`, for three search targets:
   - `urn:schemas-frontier-silicon-com:undok:fsapi:1`
   - `urn:schemas-frontier-silicon-com:fs_reference:fsapi:1`
   - `urn:schemas-upnp-org:device:MediaRenderer:1` (many radios only answer this one)
3. Sent 3 times, 800 ms apart, because UDP gets lost and radios in standby answer slowly. Answers are received until the duration (6 s in the app) runs out.
4. Each new `LOCATION` host is confirmed in the background (below); a radio is reported through the `found` callback as soon as it is confirmed. Duplicates are removed by FSAPI host:port.

### 3.2 Confirming an answer

1. `GET http://<host>/devices` (and `http://<host>:<location port>/devices`) returns `<netRemote><friendlyName>…</friendlyName><webfsapi>http://<host>:80/fsapi</webfsapi></netRemote>`. This gives the real FSAPI URL and name.
2. If `/devices` does not answer but the SSDP answer had a Frontier Silicon search target: the name is read from the UPnP description (`LOCATION`, `friendlyName`), and the FSAPI URL is derived from the host.
3. A plain DLNA renderer without `/devices` is ignored, so TVs and other renderers do not show up.

### 3.3 Checking a typed address (`ProbeHostAsync`)

`/devices` first, then `GET <fsapi>/GET/netRemote.sys.info.friendlyName?pin=…`. An `fsapiResponse` root confirms FSAPI. So does **HTTP 403**: the device speaks FSAPI and only the PIN is wrong.

### 3.4 Picture and identity

- `GetIconUrlAsync(host)` reads `http://<host>:8080/dd.xml` (and the custom port if one was given), takes the `iconList` entry with the largest `width`, PNG preferred, and resolves its URL against the description. Hama radios publish `/icon.png` (48 px) and `/icon2.png` (120 px).
- `RadioIcons` (app) decodes the picture at 160 px width and caches the raw bytes in `%APPDATA%\WinDok\icons\<host>.img`. The host is sanitized to letters, digits, `.` and `-`. The cache is shown at once on start and replaced when a download succeeds.
- `ReadIdentityAsync(fsapiUrl, pin)` reads `version` and `radioId` without a session (section 2.4).

## 4. Application layer

### 4.1 Start-up (`App`)

1. Global `DispatcherUnhandledException` handler: shows the message and keeps the app running.
2. `AppSettings.Load()`.
3. Language: `WINDOK_LANG` if set and supported, else the saved one, else the Windows UI language, else English.
4. `ThemeManager.Start(saved theme)`.
5. `MainWindow`: if the radio list is empty, discovery starts on `Loaded`.

### 4.2 MainViewModel

- `Radios`: one `RadioViewModel` per `RadioConfig`, in the order of the settings file.
- `Selected`: the selected radio. It calls `Deactivate()` on the old one and `Activate()` on the new one, and saves `SelectedHost`.
- `ScanAsync`: runs `RadioDiscovery.DiscoverAsync` (6 s). `AddOrUpdate` is marshalled to the UI thread: a known host or FSAPI URL only updates the stored URL; a new radio is added, saved and selected if nothing is.
- Add / Edit: through `ShowRadioDialog(config, details)`, set by the window. `Replace` swaps the `RadioConfig` in the settings and creates a fresh `RadioViewModel` (new connection, new PIN); the old one is disposed.
- Remove: after confirmation; it disposes the view model and deletes the cached icon.

### 4.3 RadioViewModel lifecycle

| When | What happens |
|---|---|
| Constructor (all radios, once) | loads the cached icon, then `RefreshIconAsync()`; `RefreshIdentityAsync()` reads firmware and ID without a session |
| `Activate()` (the radio is selected) | starts a `DispatcherTimer` with a 2 s interval; each tick runs `TickAsync`, which calls `ConnectAsync` when not connected and `PollAsync` when connected |
| `Deactivate()` (another radio is selected) | stops the timer; the connection object is kept |
| `Dispose()` (radio removed or replaced, app closing) | stops the timer, cancels list loads, disposes `FsapiClient` |

**ConnectAsync** creates `Radio` / `FsapiClient` with the configured FSAPI URL and PIN, then:

1. `GetInfoAsync` (name, version, ID, volume steps) sets `VolumeMax = steps − 1`. The radio's name and identity are saved to the config when they changed.
2. `GetModesAsync` fills the source buttons (selectable ones only).
3. `GetEqPresetsAsync` fills the EQ menu (errors mean "no EQ").
4. `SupportsPresetDeleteAsync`.
5. `GetClockAsync` sets `HasClock` (the clock button). A radio without `clock.localTime` has no clock.
6. The first `PollAsync`.

Any failure leaves the radio not connected; the next tick tries again.

**PollAsync** reads the 14 status nodes (including `sys.sleep`) in one `GET_MULTIPLE` (`Radio.GetStatusAsync`; a missing `power` counts as a failure) and applies them:

- source and EQ highlight, now-playing texts, state, progress;
- volume, except within 3 s of the user's own change (`_volumeHoldUntil`), so the slider does not jump back;
- cover art: downloaded when `graphicUri` changes, decoded at 320 px width; a stale download is dropped if the URI changed meanwhile;
- when the source or power changes and the radio is on: the browse path is reset and the list reloaded.

Overlapping polls are skipped (`_polling`).

**Commands** go through `RunAsync`: run the action, clear or show the error, then poll at once (except volume and presets). The error line is cleared on a successful poll only when no command is running.

**Online / offline.** `Fail` shows the error text. An FSAPI refusal (an `FsapiException` without an HTTP status) keeps the radio online.

Transport errors (no answer, connection dropped) are counted:

- A single one is only logged, with its inner cause; the player stays visible.
- Two in a row set `IsOnline = false`.
- Any successful poll or command resets the count.
- A failed connect and an HTTP error such as 403 go offline at once.

Some radios drop a single HTTP connection now and then, e.g. around stopping a live stream.

**Lists.** `LoadListAsync` loads the open tab. A version counter (`_listVersion`) drops results of an older load when the user switched tab or source meanwhile. An FSAPI error on the list means "this source has none", not a failure. Folder navigation calls `Radio.OpenFolderAsync` / `GoUpAsync` / `GoToRootAsync`, keeps the path of names locally, and reloads the list.

**Sleep timer.** `HasSleep` / `SleepText` come from `RadioStatus.SleepSeconds` (−1 when the node is missing, so the button hides). The menu sends `SET sys.sleep = minutes × 60`; *Turn off* sends 0.

**Clock.** `OpenClockAsync` reads `GetClockAsync` and `GetClockSourcesAsync` fresh, shows `ClockDialog` through the static `ShowClockDialog` (set by the window), and sends only the values that differ from what it read. The dialog ticks the time locally from the value read (no polling while it is open).

**Presets.**

- *Store*: confirmation when the slot is occupied (`RadioViewModel.Confirm`, a static set by the window), then `SET play.addPreset = key`, an 800 ms wait (the radio updates its list late), then a reload.
- *Delete*: confirmation, then `SET nav.preset.delete = key` within the navigation context, then a reload.

### 4.4 Navigation context (`Radio`)

`EnsureNavAsync` reads `sys.mode` and sets `nav.state = 1` only when the mode differs from the one navigation was last enabled in (`_navMode`; `SetModeAsync` clears it). After enabling it waits for `nav.status` 1 or 4, polling every 300 ms up to 15 s. Status 2 or 3 fails with *could not open the folder*. Every preset and browse operation runs inside `WithNavAsync`, which retries once on `FS_NODE_BLOCKED`.

### 4.5 Requests and threading

- `FsapiClient` serializes all requests to one radio with a `SemaphoreSlim`. Radios handle parallel requests badly, and the session logic must not interleave.
- HTTP: `SocketsHttpHandler` with `PooledConnectionIdleTimeout = 4 s` (radios drop idle keep-alive connections early), 8 s timeout. Discovery and identity use a separate client with a 4 s timeout; cover art uses one with an 8 s timeout.
- The library uses `ConfigureAwait(false)`; view models run on the UI thread (`DispatcherTimer`, `async` command handlers). Discovery callbacks are marshalled with `Dispatcher.Invoke`.

## 5. Settings

`%APPDATA%\WinDok\settings.json` (or `WINDOK_SETTINGS`), System.Text.Json, indented:

```json
{
  "Language": null,
  "Theme": null,
  "Radios": [
    {
      "Host": "192.168.1.20",
      "FsapiUrl": "http://192.168.1.20/fsapi",
      "Name": null,
      "RadioName": "MyRadio",
      "Firmware": "ir-mmi-FS2026-0500-0416_V2.11.12c.EX65964-1B2",
      "RadioId": "002261A1B2C3",
      "Pin": "1234"
    }
  ],
  "SelectedHost": "192.168.1.20"
}
```

| Field | Meaning |
|---|---|
| `Language`, `Theme` | `null` = follow Windows; `"cs"`/`"en"`, `"light"`/`"dark"` |
| `Logging` | `true` = write `winDok.log` (`AppLog.Enabled`); `false` by default, then `AppLog.Write` does nothing |
| `Host` | what the user typed or discovery found; the key of the radio |
| `FsapiUrl` | from `/devices`; `null` = derived from `Host` (`ResolveFsapiUrl`) |
| `Name` | the user's name; `null` = `RadioName` |
| `RadioName`, `Firmware`, `RadioId` | last values reported by the radio, shown while it is offline |
| `Pin` | plain text |
| `SelectedHost` | radio selected at exit |

Saving writes `settings.json.tmp` and then moves it over the file, so a crash cannot leave half a file. Unknown or broken content loads as defaults.

### 5.1 Diagnostic log (`AppLog`)

| Item | Detail |
|---|---|
| File | `AppLog.FilePath` = the folder of `AppSettings.FilePath` + `winDok.log`, normally `%APPDATA%\WinDok\winDok.log`. With `WINDOK_SETTINGS` the log moves next to that settings file, so test runs do not write into the real log. |
| Switch | `AppLog.Enabled`, loaded from `AppSettings.Logging` in `App.OnStartup` before the first line, and changed by the *Diagnostics* item of the settings menu (`MainWindow.SettingsButton_Click`). When it is false, `Write` returns at once. |
| Format | one line per entry: local time `yyyy-MM-dd HH:mm:ss.fff`, two spaces, text; UTF-8 |
| Size | `Trim` before every write: over 256 kB (`MaxBytes`) the file is cut to its last 128 kB |
| Threads | a lock around trim and append; I/O errors and missing rights are swallowed, logging never breaks the app |

**What writes to it:**

- `App`: start (version, process id), exit (code), `SessionEnding`, `DispatcherUnhandledException` (the app keeps running and shows a message), `AppDomain.UnhandledException` (*FATAL*, the process ends), `TaskScheduler.UnobservedTaskException`.
- `RadioViewModel.Fail`: transport errors with the inner cause and the count in a row (`HttpRequestException (1x): …`); FSAPI refusals once per new error text.
- The settings menu: *Log switched on* / *Log switched off*.

### 5.2 Update check (`UpdateChecker`)

`MainViewModel.CheckUpdatesAsync` (the *Check for updates…* item) calls `GET https://api.github.com/repos/sourekv/WinDok/releases/latest` with a 10 s timeout and reads the version from `tag_name` (`v0.4.15`). It is compared with the assembly version as numbers, always in three parts. The request carries only the app name as `User-Agent`, which GitHub requires. The page opened in the browser is a constant, never taken from the answer. Any failure shows one message and its cause goes to the diagnostic log.

GitHub allows 60 requests per hour from one address without signing in; over the limit, the check reports a failure.

## 6. UI implementation

- **MVVM without a framework.** `ObservableObject` (`Set`, `OnPropertyChanged`) and `RelayCommand` are in `ViewModels/Mvvm.cs`. Converters: `BoolToVis` (WPF built-in), `InvBoolToVis` and `NullToVis` (`Views/Converters.cs`; `NullToVis` also hides empty strings).
- **Styles** in `App.xaml`: `Section` cards, `AccentButton`, `FlatButton`, `IconButton`, `RoundButton` (`Tag=True` = accent; needs the `True` `sys:Boolean` resource because `Tag="True"` would be a string), `ListRow`, `SectionTitle`, `Hint`. The icon font is Segoe Fluent Icons with Segoe MDL2 Assets as the fallback.
- **Colours** are `DynamicResource` brushes (`BgBrush`, `SurfaceBrush`, `TextBrush`, `MutedBrush`, `AccentBrush`, `DangerBrush`, `PowerOffBrush`, …). `ThemeManager.Apply(dark)` replaces them in the application resources.
- **Theme:** `ThemeManager` reads `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` and listens to `SystemEvents.UserPreferenceChanged` while following Windows; its `SystemThemeChanged` event also refreshes the "Use Windows setting (dark)" text of an open settings menu. `WINDOK_THEME` overrides it for tests. The title bar follows the theme through DWM immersive dark mode.
- **Menus** (settings, EQ) are built in code-behind as `ContextMenu`s, so they always reflect the current language and state.
- **Dialogs:** `RadioDialog` is modal and owned by the main window. Yes/no questions use `MessageBox`.
- **Accessibility:** icon buttons have `AutomationProperties.Name` equal to their tooltip, so UI Automation and screen readers see a name.

## 7. Localization

- Dictionaries: `Languages/cs.json`, `Languages/en.json` (flat key to text, `{placeholder}` for values), and `languages.json` (list and fallback `en`). All are embedded resources.
- `L` (`Localization/L.cs`) gives typed access: properties for plain texts, methods for texts with values (`ConfirmOverwritePreset(number, name, station)`, `ScanFound(found, fresh)`…), `PlayState(state)`, `DescribeError(ex)`. A missing key shows as `[Key]`; the tests make sure that never ships.
- XAML uses `{loc:T Key}`, a binding that updates when `L.Current` changes (`L.LanguageChanged`), so switching the language needs no restart. View models re-raise their texts on that event.
- Composed keys (`Play.<PlayState>`) are covered by a test that every enum value has a text.

**Adding a language:** add `xx.json` with all keys of `en.json` and an entry in `languages.json`, and mark it as `EmbeddedResource` (the csproj includes `Languages\*.json`). `LanguageTests` fail if keys are missing or extra, or if placeholders differ.

## 8. Testing

### 8.1 Automated (`dotnet test`)

| Area | What is checked |
|---|---|
| Client | session creation, wrong PIN (403), session takeover followed by a new session and a retry, `GET_MULTIPLE` and the fallback without it, paged lists, URL building |
| Radio | info, status, power, modes, volume, mute, EQ, sleep timer (set, read, off, standby when it runs out), clock (read, set every setting, radio without a clock, date/time parsing), play/pause/stop/next, stop as the fallback for a refused pause, stop as the toggle for live streams and as the fallback when play is ignored, `play.caps` (per source, missing on old firmware), presets (list, select, store, delete supported / unsupported), browsing (open, up, root, play), navigation after a source change on the radio |
| Discovery | address check (`/devices`, FSAPI answer, other HTTP servers rejected); identity read without a session. The SSDP part is verified manually against the simulator and real radios. |
| Updates | version read from the release data, numeric comparison, answers without a version rejected |
| Languages | same keys and placeholders in all dictionaries, every typed `L` member and every key used in XAML and code exists, composed keys exist, language resolution order |

Each test starts its own `FakeRadioServer` on a unique free port (avoids reuse issues after an `HttpListener` closes).

### 8.2 FakeRadio

`tools/FakeRadio` implements FSAPI on `HttpListener` (`http://localhost:<port>/`):

- sessions and PIN, `GET` / `SET` / `LIST_GET_NEXT` / `GET_MULTIPLE`;
- sources with separate presets, `addPreset`, optional `nav.preset.delete`;
- a folder tree with `nav.status` delays;
- cover art (`/art/N.bmp`), `/devices`, `dd.xml` with `iconList`;
- an SSDP responder.

Test hooks: `StealSession()` (simulates another controller), `ChangeModeLocally()` (source change on the radio), `Log` (requests received).

It also simulates the clock (local time from UTC + offset + DST, mode, source list, offset, DST) and the sleep timer, which puts the radio into standby when it runs out.

`StopTogglesLiveStream` imitates the Hama DIR3600MBT (FS2026 V2.11), where play is ignored on a stopped live stream and stop starts it. It reports `play.caps` like that radio and refuses the commands that are missing:

- internet radio: stop;
- DAB / FM: next / previous;
- music player: everything.

Command-line options: `--pin`, `--name`, `--no-multiple`, `--no-preset-delete`, `--no-clock`, `--no-play-caps`, `--no-ssdp`.

### 8.3 FsapiCli

`scan`, `ssdp`, `info`, `icon`, `status`, `modes`, `presets`, `nav`, `eq`, `clock`, `get`, `list`, `set` against any host, with `--pin`. Use it to see what a specific radio really sends before changing the app.

### 8.4 Real hardware verified

Two Hama DIR3600MBT radios on FS2026 firmware, V2.11.12c (radio A) and V2.14.20c (radio B). Radio B is a later hardware revision; its physical changes are cosmetic. Its firmware adds the source *Amazon Music* (`AIRABLE_AMAZON_MP`).

| Radio | Firmware | Sources (`sys.caps.validModes`, read 15 Nov 2026) |
|---|---|---|
| Radio A | `ir-mmi-FS2026-0500-0416_V2.11.12c.EX65964-1B2` | IR, Spotify, DMR, MP, DAB, FM, AUXIN, BLUETOOTH |
| Radio B | `ir-mmi-FS2026-0500-0723_V2.14.20c.EX73804-1A19` | IR, AIRABLE_AMAZON_MP, Spotify, DMR, MP, DAB, FM, AUXIN, BLUETOOTH |

Verified on both: discovery over Wi-Fi, power, sources, volume, presets (play, store), icons, the identity read without a session, and reading the clock (24 h, source FM, UTC+1, sleep timer present). Neither has `nav.preset.delete`, `nav.preset.swap.*` or `sys.alarm.*`. Changing the clock settings and the sleep timer has been verified on the simulator only.

## 9. Build and release

```
dotnet build
dotnet test
dotnet publish src/WinDok/WinDok.csproj -c Release -o publish
```

The release is self-contained, single-file and compressed (`win-x64`), written to `publish/WinDok.exe`. The version is `<Version>` in `src/WinDok/WinDok.csproj`; raise it with every user-visible change.

Environment variables for testing (never saved): `WINDOK_SETTINGS`, `WINDOK_LANG`, `WINDOK_THEME`.

## 10. Extending

| Feature | Starting point |
|---|---|
| Reorder presets | see ROADMAP.md |
| Push updates | `GET_NOTIFIES?sid=…` long poll instead of the 2 s timer; it needs a session, so it competes with phone apps |
| Alarms | `netRemote.sys.alarm.*` (not on the tested radios, see ROADMAP.md) |
| Multiroom | `netRemote.multiroom.*` (group membership, client volumes) |
| Search in browse | `netRemote.nav.searchTerm` on items of type 2 (search directory) |
| DAB / FM details | `netRemote.play.serviceIds.*`, `netRemote.play.frequency`, `netRemote.nav.action.dabScan` |

For a new node: add the name to `Nodes`, a typed method to `Radio` with feature detection where firmware varies, simulate it in `FakeRadioServer`, add a test, then the UI.

## 11. Security notes

- FSAPI is unencrypted HTTP and the PIN goes in the URL. It only protects against casual control within the LAN.
- PINs are stored in plain text in the user profile.
- The app only connects to addresses found by SSDP (and confirmed by `/devices`) or typed by the user, plus the cover-art URL the radio reports.
- No telemetry. The app contacts no external server on its own; the update check asks GitHub only when the user starts it. Cover art URLs may point to the internet (station logos); they are fetched as images only.

## 12. Sources

1. Measurements on the two Hama radios, Hama DIR3600MBT (FS2026, V2.11.12c) and the same model with V2.14.20c, with `FsapiCli` and probe programs, read-only unless a section says otherwise.
2. **UNDOK** for Android, version 3.3.36 (Frontier Smart Technologies), the vendor's phone app ([Google Play](https://play.google.com/store/apps/details?id=com.frontier_silicon.fsirc.dok2), which offers only the current version). The APK was only read: the names of FSAPI nodes (for example `nav.preset.swap.*`), the order of the `play.caps` bits (`NodePlayCaps.Operation`) and which command its play button sends (stop when the station reports Stop). No code, graphics or texts of UNDOK are used in WinDok.
3. The behaviour of UNDOK on the user's phone, as a comparison (for example the generic DAB picture when the radio sends no cover art).
4. **FsApi** by z1c0 ([github.com/z1c0/FsApi](https://github.com/z1c0/FsApi)), an open-source C# library for FSAPI. Its source was read for node names; WinDok took from it only that presets are stored with `netRemote.play.addPreset`. Last commit December 2016, tested by its author on two radios only; not maintained, but not formally archived (checked 15 Nov 2026). No code of it is used in WinDok.
5. **RadioRemote**, a Windows app in the Microsoft Store built on FsApi (named in the FsApi README). Its source is not public: the author has no such repository, and GitHub projects of the same name are unrelated. It was not used further.
