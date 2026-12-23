# WinDok – Functional Specification

Version 0.4.15 · Windows 10/11 desktop application for remote control of internet radios with a Frontier Silicon chip.

This document describes **what** the app does from the user's point of view. How it is built is in [TECHNICAL.md](TECHNICAL.md). UI texts are quoted from the English dictionary (`en.json`); the Czech texts are equivalent.

## 1. Purpose and scope

WinDok lets one Windows user control internet radios and smart speakers in the home network that use the **FSAPI** interface (Frontier Silicon chips; sold by Hama, Roberts, Medion, Revo, Sangean, Silvercrest and others). It covers the everyday functions of the manufacturers' phone remote apps:

- find radios on the network, or add one by IP address,
- switch on / standby, choose the source (internet radio, Spotify, DAB, FM, Bluetooth, AUX…),
- show what is playing and control playback,
- set volume, mute and the equalizer,
- play, store and delete presets,
- browse the radio's menus (stations, podcasts, media server) and play items from them,
- set the sleep timer, and show and set the radio's clock.

Everything runs over plain HTTP from the PC to the radio on the local network. There is no cloud service, account or vendor server. Apart from cover art, whose address comes from the radio, the only other server the app contacts is GitHub, and only when the user checks for updates (section 13.2).

**Out of scope:** multiroom (grouping speakers), alarms, radio setup (Wi-Fi, firmware update, factory reset), Spotify account linking, DAB/FM details (signal, frequency, scanning), searching in the browser, reordering presets (planned, see [ROADMAP.md](ROADMAP.md)), control from outside the home network, and radios without FSAPI (e.g. Sonos, Chromecast-only devices).

## 2. Platform and distribution

| Item | Value |
|---|---|
| OS | Windows 10 or 11, x64 |
| Technology | .NET 10, WPF |
| Distribution | One self-contained `WinDok.exe` (~60 MB), no installer and no .NET runtime needed |
| UI languages | Czech, English (section 9) |
| Theme | Light, dark, or following Windows (section 10) |
| Network | The PC and the radio in the same local network; UDP multicast allowed for discovery |

## 3. Main window

Default size 1040 × 760, minimum 760 × 520. Window title `WinDok`.

### 3.1 Sidebar (left, 260 px)

From top to bottom:

1. App name and the subtitle *Internet radio remote*.
2. **RADIOS**: the list of radios. Each row shows the radio's picture (section 3.3) and its name. Under the name, only a state appears when there is one: *Connecting…* or *Unavailable*. Hovering over a row shows the radio's details (section 3.4). An empty list shows *No radios yet*.
3. **Search network** (accent button): starts discovery (section 4.1). While it runs, a progress bar and *Searching the network for radios…* appear under the buttons.
4. **+ Add by IP…**: opens the *Add radio* dialog (section 6).
5. Status line with the result of the last search: *Radios found: {found}, new: {new}*, the hint from *ScanNothing*, or *Search failed: {message}*.
6. **Settings**: menu with *Language*, *Theme* (sections 9, 10), *Diagnostics* (section 13.1) and *Check for updates…* (section 13.2).

Selecting a radio in the list shows it in the main area. The selection is remembered and restored at the next start.

### 3.2 Main area

With no radio selected: the title *Select or add a radio* and a short explanation of FSAPI radios.

With a radio selected, from top to bottom:

1. **Header**: picture (64 px), the radio name (22 pt) and under it the state (*Connecting…* / *Unavailable*) if any. Hovering over the picture or the name shows the details (section 3.4). On the right: *Radio clock* (section 8.3; only on radios with a clock), *Edit (name, address, PIN)*, *Remove* and the round **power** button *Turn on / off* (accent when the radio is on).
2. **Error line**: the last error in words (section 11); it disappears after the next successful request.
3. **Standby panel** (radio reachable and in standby): *The radio is in standby*, *Turn it on with the power button at the top right.* Nothing else is shown.
4. When the radio is on:
   - **SOURCE**: one button for each selectable source of the radio (labels from the radio, e.g. *Internet radio*, *Spotify*, *DAB*, *FM*, *AUX in*, *Bluetooth*). The current source is highlighted. A click switches the source.
   - **NOW PLAYING** (section 5).
   - **VOLUME** (section 7).
   - **Presets / Browse** tabs (section 8).

### 3.3 Picture of the radio

Radios publish a product picture in their UPnP description. WinDok downloads the largest one (PNG preferred) at start and shows it on a white rounded tile, so it is readable in the dark theme too. The picture is cached on disk, so it also shows while the radio is off or unreachable. A radio without a picture shows a generic radio glyph.

### 3.4 Radio details

The details are hidden from the header and the list and shown in a tooltip (list row, header picture and name) and in the *Edit radio* dialog, one per line:

```
Address: 192.168.1.20
Firmware: ir-mmi-FS2026-0500-0416_V2.11.12c.EX65964-1B2
Radio ID: 002261A1B2C3
FSAPI: http://192.168.1.20/fsapi
```

*Firmware* and *Radio ID* are read from every radio in the list at start, without taking over its control session (section 12). They are remembered in the settings, so they show for a radio that is off. A line is left out when the value is not known yet.

## 4. Finding and adding radios

### 4.1 Search network

- Runs automatically at the first start, when the radio list is empty, and on **Search network**.
- Takes about 6 s. Radios are added to the list as soon as each one answers, so the first ones appear before the search ends.
- It searches on every active network adapter at once (Ethernet, Wi-Fi, VPN).
- A radio already in the list is not added again. If its FSAPI address changed, the stored address is updated silently.
- The first radio found is selected if nothing was selected.
- Result line: *Radios found: {found}, new: {new}*, or the hint that nothing answered (radio on or in standby, same network, or add it by IP).

A radio in standby still answers. A radio that is fully off (unplugged, or in "network off" standby) does not.

### 4.2 Add by IP

See section 6. The address can be:

- an IP address: `192.168.1.20`,
- a host name, optionally with a port: `radio.local`, `192.168.1.20:8080`,
- a full FSAPI URL: `http://192.168.1.20/fsapi`.

## 5. Now playing and playback

- **Cover art** (square, 132 px): the station logo or album cover sent by the radio. A music-note placeholder shows when there is none.
- **Title**: the station or track name. When the radio sends no name, the name of the current source is shown.
- **Text**: the station's info text (current song, programme).
- **Artist – Album**, when the radio sends them.
- **State**: *Idle*, *Buffering…*, *Playing*, *Paused*, *Playback error*, *Stopped*. When the radio sends its own description of a playback problem, that text is shown instead. The radio often sends none, e.g. for a DAB station that is not on air it only reports *Stopped*.
- **Progress** bar with `m:ss / m:ss` for tracks with a known length (media player, podcasts). Live streams have none.
- **Buttons**: *Previous*, *Play / pause*, *Stop*, *Next*. The radio reports which of them the current source and station allow (`play.caps`). *Play / pause* and *Stop* are always shown: what the source cannot do now is greyed out, and the accent colour marks the button that makes sense. *Previous* / *Next* move through stations or tracks and are shown only where the source allows them.

| Source (Hama DIR3600MBT, FS2026 V2.11) | While playing | When stopped |
|---|---|---|
| Internet radio (live stream) | *Stop* accented, *Play* greyed out (a live stream cannot pause) | *Play* accented, *Stop* greyed out. *Play* starts the stream again; like the UNDOK app, WinDok sends the radio's stop command for this, which these radios treat as play / stop. |
| DAB | *Play* and *Stop* greyed out, *Previous* and *Next* available (a broadcast can neither pause nor stop; turn the volume down, mute it, or switch the source) | |
| Music player and other sources that report it | *Pause* accented, *Stop*, *Previous* and *Next* available | *Play* accented |
| Radios that do not report it (older firmware) | everything available | *Play* accented |

## 6. Add / Edit radio dialog

Title *Add radio* or *Edit radio*. Fields:

| Field | Notes |
|---|---|
| *IP address or host name of the radio* | Required. Hint: *E.g. 192.168.1.20. Add a port after a colon if it is not 80.* |
| *Name (optional, otherwise from the radio)* | Shown in the app instead of the radio's own name. Empty means the radio's name. |
| *PIN* | Default `1234`. Hint: on the radio it is in the network settings (NetRemote PIN). Empty means `1234`. |
| *DETAILS* | Edit only: the read-only, selectable details from section 3.4. |

**Add** / **Save** checks the address first (*Checking the radio…*). The address is accepted when the radio answers as FSAPI, even if the PIN is wrong (the wrong PIN is then reported in the panel). Otherwise the dialog stays open with *No FSAPI radio answers at {host}.* or the network error. **Cancel** / Esc closes without changes.

- Adding an address that is already in the list replaces that radio's settings instead of adding a duplicate.
- Saving an edit reconnects with the new address and PIN.

**Remove** asks *Remove the radio “{name}” from the list?* and also deletes its cached picture. The radio itself is not changed.

## 7. Volume, equalizer and sleep timer

- **Mute** button (speaker icon; crossed out when muted).
- **Slider** from 0 to the radio's maximum (the radio reports its number of steps, typically 20–32). The value is shown next to it. Changes are sent while dragging, about every 150 ms. The radio's own value does not overwrite the slider for 3 s after a change, so it does not jump back.
- **Equalizer {preset}**: a drop-down menu of the radio's EQ presets (e.g. *Normal*, *Flat*, *Jazz*, *Rock*, *Movie*, *Classic*, *Pop*, *News*, *My EQ*), with the current one ticked. Hidden on radios without EQ presets.
- **Sleep** button (moon icon): *Off*, or the minutes left (rounded up, e.g. *25 min*); highlighted while the timer runs. Its menu: *Turn off* (only while running), *15 min*, *30 min*, *45 min*, *60 min*, *90 min*. When the time is up the radio goes into standby. The timer runs on the radio, so it also works when WinDok is closed, and a timer set on the radio itself shows here too. Hidden on radios without a sleep timer.

## 8. Presets and browsing

Two tabs: **Presets** and **Browse**. On the right: *Reload*; for *Browse* also *Back to top* and *Up one level*. A progress bar shows while a list loads. The list is reloaded when the source changes or the radio is switched on. After such a change it shows as loading for about 2 s, because the radio first keeps sending the presets of the previous source.

### 8.1 Presets

- The presets of the **current source** (each source has its own presets on the radio), numbered from 1, including empty slots shown as *(empty)*.
- A click on a preset plays it. Empty slots cannot be clicked.
- *Store the station playing now here* on every row stores the station playing now into that slot. An occupied slot asks first: *Replace preset {number} “{name}” with “{station}”?*. Disabled when nothing is playing.
- *Delete preset* on occupied rows asks *Delete preset {number} “{name}”?*. It is shown only on firmware that can delete presets. Older firmware (e.g. V2.11 and V2.14 on FS2026) cannot; presets there can only be overwritten.
- A source without presets shows *This source has no presets.*

### 8.2 Browse

- The radio's own menu for the current source: for internet radio e.g. *Local*, *Stations*, *Podcasts*, *My favourites*; for a media server its folders.
- The path is shown above the list (*Top › Stations › …*).
- Folders show a folder icon; a click opens them (the radio may take a few seconds). Items show a play icon; a click plays them.
- *Up one level* and *Back to top* move around.
- A source with nothing to browse shows *Nothing to browse here.*

### 8.3 Radio clock

The clock button in the header opens the *Radio clock* dialog. The button is shown only on radios that report a clock.

- **TIME ON THE RADIO**: the radio's time (large, with seconds) and its date in words, read when the dialog opens and then ticking. The time follows the format switch below as a preview.
- *24-hour clock*: switch; off = 12-hour clock on the radio's display.
- *Daylight saving time (+1 hour)*: switch.
- *Time update*: where the radio takes its time from. Choices come from the radio, e.g. *From DAB*, *From FM (RDS)*, *From the internet*, *No update*.
- *Time zone*: UTC offset, every half hour from UTC−12:00 to UTC+14:00 plus UTC+05:45, +08:45 and +12:45. The radio's own value is always in the list.
- Hint: *The radio sets its time itself from the chosen source. Changes are sent to the radio when you click Save.*
- **Save** sends only the settings that changed; **Cancel** / Esc sends nothing.

Settings the radio does not have are hidden. Setting the time by hand is not offered: the radio sets it from the chosen source.

## 9. Languages

- Czech and English. The default is the Windows display language, or English if it is not supported.
- *Settings*, *Language*: *Use Windows setting (current)* (default), a separator, then *Čeština*, *English*. The first item shows the language Windows currently resolves to, e.g. *Use Windows setting (English)* / *Podle Windows (Čeština)*. Choosing it removes the saved language. The change applies at once, without a restart, and is saved. Only one item is checked.

## 10. Theme

- *Settings*, *Theme*: *Use Windows setting (current)* (default), a separator, then *Light*, *Dark*. The first item shows the current Windows app mode in lower case, e.g. *Use Windows setting (dark)* / *Podle Windows (tmavý)*, and updates when Windows switches. The change applies at once and is saved. Only one item is checked.
- With *Use Windows setting*, the app follows a change of the Windows app mode while it runs.

## 11. State, refresh and errors

- Only the selected radio is connected and refreshed, every 2 s (including the sleep timer). Other radios in the list are not contacted, apart from the picture and the details at start (section 3.4).
- After every command the state is read again at once.
- Errors are shown in words in the error line:

| Situation | Message |
|---|---|
| Timeout | *The radio does not respond.* |
| Network error | *Cannot connect to the radio.* |
| HTTP 403 | *The radio rejected the PIN. Correct it in the radio settings (the default is 1234).* |
| Other HTTP error | *The radio returned HTTP error {code}.* |
| Not XML, `FS_PACKET_BAD` | *The radio sent an unreadable answer.* |
| `FS_NODE_BLOCKED`, `FS_TIMEOUT` | *The radio is busy, try again in a moment.* |
| Other FSAPI status (`FS_FAIL`…) | *The radio refused the command.* |
| Anything else | *Error: {message}* |

- A refused command does not mark the radio as unavailable.
- A single dropped connection is ignored (only logged).
- Two network errors in a row mark the radio as unavailable (*Unavailable* under the name). The app keeps trying every 2 s and recovers on its own.
- Problems can be traced in the diagnostic log, which is off by default (section 13.1).

## 12. Control sessions and other controllers

A radio accepts one controlling session at a time. When the phone app (or another PC) connects, it takes the session over; WinDok then takes it back with its next request. Both remain usable, but they keep taking the session from each other. This is how FSAPI works.

Reading the details at start (section 3.4) uses the PIN alone, without a session, so it does not disturb a radio controlled from elsewhere.

## 13. Settings and data

| What | Where |
|---|---|
| Radio list, language, theme, selected radio | `%APPDATA%\WinDok\settings.json` |
| Cached pictures of the radios | `%APPDATA%\WinDok\icons\<host>.img` |
| Diagnostic log (only when switched on) | `%APPDATA%\WinDok\winDok.log` |

PINs are stored in plain text (they protect the radio in the home network only). Settings are written atomically (temp file, then replace). A broken settings file means defaults. If saving fails, the app shows *Could not save the settings: {message}* and keeps running.

### 13.1 Diagnostic log

**Location:** `%APPDATA%\WinDok\winDok.log`, that is `C:\Users\<user name>\AppData\Roaming\WinDok\winDok.log`, in the same folder as `settings.json`. To open the folder, type `%APPDATA%\WinDok` into the address bar of File Explorer or into *Run* (Win+R).

**Switching on and off:** *Settings* (the gear at the bottom left), *Diagnostics* (Czech: *Diagnostika*). It is a check item, off by default, and the choice is saved. Hovering over the item shows the full path of the file.

- **Off:** nothing is written. An existing file is left as it is; delete it by hand if it is not needed.
- **On:** the first line is *Log switched on* with the version. From then on, also after a restart, the log records:
  - start of the app (version and process number) and its exit (exit code), and the end of the Windows session;
  - unhandled errors with their full description;
  - connection failures per radio (address, kind of error, its cause, and how many in a row);
  - refused commands (*The radio refused the command* and similar), once per new message.

**Size:** when the file grows over 256 kB, it is cut back to its last 128 kB, so it never grows without limit.

**Example** (illustrative):

```
2026-11-15 16:21:04.980  Log switched on, version 0.4.9, process 34020
2026-11-15 16:25:12.311  192.168.1.20: HttpRequestException (1x): <cause reported by Windows>
2026-11-15 16:40:57.002  Exit, code 0
```

The log contains the addresses of the radios. It is meant for troubleshooting; look through it before sending it to anyone.

### 13.2 Check for updates

*Settings*, *Check for updates…* (Czech: *Zkontrolovat aktualizace…*) compares the running version with the latest release on GitHub. It runs only when the user clicks it; the app never checks on its own. While it runs, the status line in the sidebar shows *Checking for updates…*.

| Result | Message |
|---|---|
| No newer version | *You have the latest version ({current}).* |
| Newer version | *A newer version {latest} is available, you have {current}. Open the download page?* **Yes** opens the release page in the browser. |
| No connection, GitHub error | *Could not check for updates. Check your internet connection and try again later.* The app keeps running. |

Nothing is downloaded or installed, and no data about the user or the radios is sent.

## 14. Known limitations

- Polling every 2 s instead of push notifications (`GET_NOTIFIES`).
- Session takeover with other controllers (section 12).
- Firmware differs: some radios offer presets or browsing only in some sources, older firmware lacks `GET_MULTIPLE`, `nav.status` or preset deletion. The app adapts where it can.
- Discovery needs UDP multicast. If Windows Firewall blocks it, adding by IP still works.
- Not implemented yet: see the scope in section 1.
