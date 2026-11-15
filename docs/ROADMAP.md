# WinDok – Roadmap

Planned features. Nothing here is implemented yet.

## Planned

### Reordering presets

**Goal:** move a preset to another position in the list (for example with *Move up* / *Move down* buttons on the preset row, or by drag and drop), so the user can arrange the presets of a source without setting them up again on the radio.

**FSAPI:** newer firmware has `netRemote.nav.preset.swap.index1`, `netRemote.nav.preset.swap.index2` and `netRemote.nav.preset.swap.swap`. The names come from the strings of the UNDOK app (see the sources in TECHNICAL.md, section 12). The order of use is assumed and not verified: set both indexes, then trigger the swap. These nodes probably need the navigation context (`nav.state = 1`), like `nav.preset.delete`.

**Firmware findings (15 Nov 2026, read-only probe):** neither of the two radios available has the swap nodes. Both answer `FS_NODE_DOES_NOT_EXIST` with and without a session:

- Hama DIR3600MBT, FS2026, V2.11.12c
- Hama DIR3600MBT, FS2026, V2.14.20c (later hardware revision)

Neither has `nav.preset.delete`, but both have `play.addPreset`.

**Proposed approach:**

1. **Native:** detect `nav.preset.swap.swap` at connect time (a GET answering anything but `FS_NODE_DOES_NOT_EXIST`, as for `nav.preset.delete`). Where it exists, a move is a sequence of adjacent swaps.
2. **Fallback for firmware without swap**, built on `selectPreset` + `play.addPreset`. `addPreset` stores the station that is *playing*, so every copy goes through playback:
   - A swap or move is a cycle of slots, and needs one free slot as temporary storage besides the playing station.
   - Example, swapping A and B through an empty slot T: play A and store it to T; play B and store it to A; play T and store it to B.
   - Afterwards T holds a duplicate. On firmware without `nav.preset.delete` it cannot be emptied again.
   - The radio audibly plays each station involved, and each store needs the station to be playing (wait for `play.status`, plus the ~800 ms the list needs to update).
   - It only works for sources where presets are stations that can be stored again (internet radio, DAB, FM). Restore the station that was playing before.
   - Ask for confirmation, explaining the side effects (stations play briefly, the temporary slot stays occupied). Refuse when there is no free slot.
3. Simulate both variants in `FakeRadio` (`--no-preset-swap`) and add tests. Verify on a real radio before release; the fallback can be verified on the two radios above.

**Open questions:**

1. Is the fallback worth its side effects, or should reordering be offered only where the firmware has swap?
2. Does `nav.preset.swap` exist on newer firmware (FS2340 / FS5332, V4.x) and how exactly is it triggered? This needs such a radio, or the firmware strings.

### Artwork when the radio sends none

**Situation (15 Nov 2026):** the cover box in *Now playing* shows `netRemote.play.info.graphicUri`, the same image the UNDOK app shows (e.g. the station logo of The Jazz Groove on internet radio). For some stations the radio sends no image (`graphicUri` empty): typically DAB and FM, e.g. ČRo Radiožurnál on DAB on radio B. WinDok then shows a music-note placeholder. UNDOK shows a generic picture of the source (DAB) instead. The firmware has no other image node: `play.info.providerLogoUri` does not exist on FS2026 V2.11 / V2.14. The content of the radio's display cannot be read over FSAPI at all.

**Options:**

1. **Placeholder by source** (simple, offline): when there is no image, show an icon by the mode id from `sys.caps.validModes`: antenna for DAB / FM, globe for internet radio, the Bluetooth symbol, a note for the music player, a cable for AUX, the Spotify mode with a generic streaming icon (no Spotify logo).
2. **Station logo from radio-browser.info** (optional, online): look the station name up in the open [radio-browser.info](https://www.radio-browser.info) database (free, no account) and cache the logo like the radio icons.
   - Only the station name leaves the PC.
   - Names need tolerant matching (the radio sends `CRo-RADIOZURNAL`, the database has `ČRo Radiožurnál`): normalise diacritics, case and punctuation, and prefer a station from the same country.
   - A wrong match is worse than none, so require a close match.
   - A setting to switch it off.

Option 1 alone would match UNDOK; option 2 would go beyond it.

**Demo of option 2 (15 Nov 2026), done outside the app:**

- Query for `CRo-RADIOZURNAL`, normalised to `radiozurnal`: `https://de1.api.radio-browser.info/json/stations/search?name=radiozurnal&countrycode=CZ&hidebroken=true&order=clickcount&reverse=true`.
- 5 results:
  - *CRo Radiozurnal* (most clicks) with a logo URL on the broadcaster's own site (`radiozurnal.rozhlas.cz/…/favicon_radiozurnal.ico`);
  - *ČRo Radiožurnál* with no logo;
  - three sports ad-hoc streams.
- The logo is a 48 × 48 px favicon (PNG data despite the `.ico` name). In the 132 px cover box it would be blurry or would have to be shown small and centred.
- Choosing by click count worked here. For less known stations the best match may be missing or wrong, and many entries have no logo at all.
- It would be stored like the radio icons: `%APPDATA%\WinDok\logos\<normalised station name>.img`, downloaded from the station's site, not from radio-browser.

**Decision:** neither option will be done.

- Option 2 (online logos): the images are small, the matching is unreliable, and it adds an online dependency for little gain.
- Option 1 (placeholder by source) was implemented and then reverted before release (15 Nov 2026). The reason is the protection of the source icons. The logos of Spotify, Amazon Music, DAB+ or Bluetooth are protected marks, so the app cannot use them. Generic symbols (a broadcast icon for Spotify and Amazon) would cover only some sources properly. A partial set is not wanted, so the music-note placeholder stays for every source.

### Alarms

**FSAPI:** `netRemote.sys.alarm.config` (a list), `.configChanged`, `.current`, `.duration`, `.snooze`, `.snoozing`, `.status`. None of these exist on the two radios above (the clock and the sleep timer do, and are implemented since 0.4.0), so alarms could only be implemented against the simulator until a radio with them is available.
