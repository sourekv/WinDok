# WinDok – Roadmap

Planned features. Nothing here is implemented yet.

## Planned

### Reordering presets

**Goal:** move a preset to another position in the list (for example with ▲ / ▼ buttons on the preset row, or by drag and drop), so the user can arrange the presets of a source without setting them up again on the radio.

**FSAPI:** newer firmware has `netRemote.nav.preset.swap.index1`, `netRemote.nav.preset.swap.index2` and `netRemote.nav.preset.swap.swap`. The names come from the strings of the vendor's phone app. The order of use is assumed and not verified: set both indexes, then trigger the swap. These nodes probably need the navigation context (`nav.state = 1`), like `nav.preset.delete`.

**Firmware findings (15 Nov 2026, read-only probe):** neither of the two radios available has the swap nodes. Both answer `FS_NODE_DOES_NOT_EXIST` with and without a session:

- Hama FS2026, V2.11.12c
- Hama FS2026, V2.14.20c

Neither has `nav.preset.delete`, but both have `play.addPreset`.

**Proposed approach:**

1. **Native:** detect `nav.preset.swap.swap` at connect time (a GET answering anything but `FS_NODE_DOES_NOT_EXIST`, as for `nav.preset.delete`). Where it exists, a move is a sequence of adjacent swaps.
2. **Fallback for firmware without swap**, built on `selectPreset` + `play.addPreset`. `addPreset` stores the station that is *playing*, so every copy goes through playback:
   - A swap or move is a cycle of slots, and needs one free slot as temporary storage besides the playing station.
   - Example, swapping A and B through an empty slot T: play A → store to T; play B → store to A; play T → store to B.
   - Afterwards T holds a duplicate. On firmware without `nav.preset.delete` it cannot be emptied again.
   - The radio audibly plays each station involved, and each store needs the station to be playing (wait for `play.status`, plus the ~800 ms the list needs to update).
   - It only works for sources where presets are stations that can be stored again (internet radio, DAB, FM). Restore the station that was playing before.
   - Ask for confirmation, explaining the side effects (stations play briefly, the temporary slot stays occupied). Refuse when there is no free slot.
3. Simulate both variants in `FakeRadio` (`--no-preset-swap`) and add tests. Verify on a real radio before release; the fallback can be verified on the two radios above.

**Open questions:**

1. Is the fallback worth its side effects, or should reordering be offered only where the firmware has swap?
2. Does `nav.preset.swap` exist on newer firmware (FS2340 / FS5332, V4.x) and how exactly is it triggered? This needs such a radio, or the firmware strings.

### Clock and sleep timer

**FSAPI:** both radios above have these nodes:

| Node | Value seen |
|---|---|
| `netRemote.sys.clock.localTime` | `HHMMSS` |
| `netRemote.sys.clock.localDate` | `YYYYMMDD` |
| `netRemote.sys.clock.mode` | 12/24 h |
| `netRemote.sys.clock.source` | index into the list `netRemote.sys.caps.clockSourceList`: DAB, FM, NETWORK, NO_UPDATE |
| `netRemote.sys.clock.utcOffset` | seconds |
| `netRemote.sys.clock.dst` | 0 / 1 |
| `netRemote.sys.sleep` | seconds left, 0 = off |

They do not have `clock.dateFormat` or `clock.timeZone`.

### Alarms

**FSAPI:** `netRemote.sys.alarm.config` (a list), `.configChanged`, `.current`, `.duration`, `.snooze`, `.snoozing`, `.status`. None of these exist on the two radios above, so alarms could only be implemented against the simulator until a radio with them is available.
