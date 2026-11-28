# beatpicker

An offline Windows app for finding the right drum one-shot. Explore a hexagonal sound map, inspect waveforms, compare eight candidates, and export the original WAV.

**Windows MVP 1.0** · C# / WPF · .NET Framework 4.8 · English interface

[Download Windows MVP 1.0](https://github.com/windalike5114/beatpicker/releases/tag/v1.0.0)

![beatpicker hex map with drum samples and eight comparison slots](docs/images/hex-map.png)

## Features

- **Hex map:** browse samples within each drum category by brightness and decay. Brighter sounds appear to the right; longer tails appear higher. Scroll to zoom, drag empty space to pan, and use **Fit** to reset.
- **Wave wall:** compare actual waveforms on a shared time scale within each category.
- **Eight comparison slots:** drag samples into the shortlist and press **1–8** to audition them from the beginning. Slot positions stay fixed when another slot is cleared.
- **Separate selection and playback:** compare candidates while keeping the sample selected for export.
- **Local library:** search, filter sources, mark favorites, correct drum categories, and revisit the last 20 successful auditions.
- **Incremental scans:** reuse analysis by content hash, handle overlapping folders, and report missing or unsupported files.
- **Original-file export:** copy the selected WAV byte for byte, with explicit choices when a destination file already exists.
- **Built-in demo:** try 112 original, synthesized percussion samples, including 56 snares.

## Run on Windows

Target platform: **Windows 10 22H2 or Windows 11, x64, with .NET Framework 4.8**. An audio output device is needed for auditioning. Running the app requires no account, network connection, Python, or Node.js.

Download the MSI or portable ZIP from [GitHub Releases](https://github.com/windalike5114/beatpicker/releases/tag/v1.0.0), or build from source using the instructions below:

- **Installer:** run `beatpicker-1.0.0-windows.msi`. It installs for the current user in `%LOCALAPPDATA%\Programs\beatpicker` and adds a Start menu shortcut.
- **Portable:** run `portable\beatpicker.exe` from the distribution. Keep `categories.tsv` beside the executable. The library index is still stored in your Windows user profile.

The MSI payload has been verified against the tested executable. Installation on a separate target machine remains to be verified; see [Current status](#current-status).

## Pick your first snare

1. Click **Add folder** and choose a folder of WAV one-shots, or click **Open demo kit** to try the bundled sounds.
2. Choose **Snare**. Click a tile in **Hex map** to select and audition it. Use search and source filters to narrow the visible samples.
3. Switch to **Wave wall** to inspect waveforms. Files still being analyzed can be auditioned here when decoding succeeds; missing, corrupt, or unsupported files show their status.
4. Drag a tile into an empty slot, or select a sample and click **＋ Slot**. Press **1–8** to compare candidates. Adding the same sample again highlights its existing slot. Replacing an occupied slot requires confirmation.
5. Watch **NOW PLAYING** in the bottom player to see the sound submitted to the audio device. After playback, it becomes **LAST AUDITION**. Use **❮** to revisit a previous audition or **View history** for the last 20.
6. Click a tile, or a slot's **Select** button, to choose the export sample. Confirm its name under **SELECTED SAMPLE**, then click **Use this sound**. Auditioning another slot preserves this export selection. Use **··· → Show original in Explorer** to locate the source file.

![beatpicker wave wall showing sample waveforms and comparison slots](docs/images/wave-wall.png)

## Controls

| Action | Control |
| --- | --- |
| Audition a candidate from the start | **1–8**, including the numeric keypad |
| Play or stop | **Space** or the bottom player button |
| Zoom / pan the hex map | Mouse wheel / drag empty space |
| Reset the map view | **Fit** |
| Select multiple samples for category edits | **Ctrl + click** |
| Add the selected sample to a slot | **＋ Slot** |
| Clear a slot | Its **×** button |
| Toggle a favorite | **☆** |

Keyboard playback shortcuts do not intercept typing in text boxes.

## Library and audio support

Categories are inferred from file and folder names using `categories.tsv`: Kick, Snare, Clap, Closed Hat, Open Hat, Tom, Rim/Stick, Cymbal, and Unclassified. Right-click a sample, or use **··· → Set drum category**, to override detection. Use **Ctrl + click** for batch edits and **Use name detection** to restore automatic classification.

**Rescan library** checks for new, changed, and missing files. Favorites, manual categories, slots, history, and analysis are stored locally in:

```text
%LOCALAPPDATA%\beatpicker\Library\samples.sqlite3
```

Source WAVs stay in their original folders. Exporting creates a copy at the destination you choose.

Supported input is RIFF/WAVE integer PCM at 8, 16, 24, or 32 bits; IEEE float at 32 or 64 bits; and the corresponding WAVE_FORMAT_EXTENSIBLE subformats. Preview audio is converted to 44.1 kHz stereo, 16-bit PCM. Export preserves the input file's original bytes.

This MVP is intended for short one-shots. Decoding is limited to 32 million channel samples per file, and preview buffers to 16 million stereo frames. Other audio formats and compressed WAV encodings are not supported.

## Build from source

Use Windows PowerShell, Python 3 (standard library only), and the x64 .NET Framework 4.8 compiler under `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`. Visual Studio and NuGet packages are not required. The app uses Windows' built-in SQLite and audio APIs.

From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1
python tools/verify_package.py
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test.ps1
```

The build generates the embedded demo kit, compiles `build\beatpicker.exe`, copies `build\categories.tsv`, and creates `dist\beatpicker-1.0.0-windows.msi`. To build only the app:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build.ps1 -SkipInstaller
.\build\beatpicker.exe
```

Keep `build\categories.tsv` beside the executable when copying it elsewhere.

### Acceptance checks

The test harness exercises the compiled application, WPF controls, scanning, classification, map placement, slots, persistence, audio submission, and safe file export. It creates isolated profiles and fixtures under `build\accept-*` instead of using your normal library. Audio-specific checks require a working Windows audio endpoint; when unavailable, the default suite checks that failed playback is excluded from history.

For additional real-file import, playback, and Windows Save dialog checks, provide a dedicated test folder containing at least three valid WAVs that can be inferred as **Snare**:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test.ps1 -SnareFolder "D:\TestPacks\Snares"
```

The current publication check passed **30 checks**, including three real snare WAVs and byte-for-byte export after auditioning a different candidate. MSI extraction also confirmed that the packaged executable and category dictionary match the build. Details are recorded in [the verification notes](docs/verification.md).

## Source layout

| Path | Purpose |
| --- | --- |
| `src/Main.xaml`, `src/Main.cs`, `src/Actions.cs` | Desktop UI, shared session, slots, category editing, and export |
| `src/Surface.cs`, `src/Layout.cs` | Waveform rendering, hex-map interaction, brightness/decay layout, and local timbre ordering |
| `src/Audio.cs`, `src/Player.cs` | WAV decoding, silence-trimmed features, audio playback, and candidate-aware caching |
| `src/Database.cs`, `src/Scan.cs`, `src/Model.cs` | SQLite index, background scanning, session state, and safe original-file copying |
| `src/categories.tsv` | Category names and comma-separated aliases, separated by a tab |
| `tools/` | Build, demo synthesis, MSI packaging, and package verification scripts |
| `tests/Acceptance.cs` | Application and Windows UI acceptance harness |

Generated builds, local test libraries, and distribution archives are excluded from source control.

## Current status

This is a Windows MVP. Automated acceptance checks and MSI payload verification pass. Independent first-use testing, installation on a separate target machine, and listening-panel evaluation of real A/B/C sample neighborhoods remain pending. Local timbre weights are initial values.

An earlier administrative installation attempt returned Windows Installer errors **2503/2502** while writing installation transaction state. Payload extraction and hash checks verify package contents; they do not establish that installation succeeds on another machine.

The bundled demo sounds are generated by `tools/demo_kit.py`. Three [Dirt-Samples 808sd](https://github.com/tidalcycles/Dirt-Samples/tree/master/808sd) WAVs (`SD0000.WAV`, `SD0010.WAV`, and `SD0050.WAV`) were used only as local acceptance inputs and are not included in this repository.
