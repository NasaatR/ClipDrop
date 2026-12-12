# ClipDrop

[![Windows CI](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml/badge.svg)](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml)
[![Release](https://img.shields.io/badge/source-v4.6%20Preview-111111)](https://github.com/NasaatR/ClipDrop/releases)
![Platform](https://img.shields.io/badge/.NET%2010-Windows%20x64-242424)
![Companion](https://img.shields.io/badge/Chrome-MV3-333333)
[![License: MIT](https://img.shields.io/badge/license-MIT-444444)](LICENSE)

A fast, local Windows floating shelf for files, images, text, links, and Chrome downloads. Collect items once, switch apps, then paste or drag anywhere — zero cloud sync, accounts, or telemetry. Made by Nasaat.

[Инструкция на русском](README.ru.md) · [Release Notes](docs/RELEASE.md) · [Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md)

## Download & Quick Start

- **4.6 Preview for Windows x64** · Run `ClipDrop_v4.6_windows-x64_setup.exe` from the delivery archive. [Published versions](https://github.com/NasaatR/ClipDrop/releases) are separate.
- **Upgrading:** Quit ClipDrop from the tray and run the installer over your existing directory — clips, saved panels, settings, and custom icons stay intact.
- **Core flow:** Click **Save** (or drop items) to collect onto the compact dock. Click a clip to paste into your previous window, or drag out to copy. Unprotected clips move to recoverable **Trash** (`Ctrl+Z` restores); toggle the corner **Keep pin** (`Ctrl+K`) to keep items permanently.

## Key Features

- **Floating Dock & Saved Panels:** Auto-collapsing Save capsule (`20%` idle opacity, click-through transparent space), center-drop **Clip Stacks**, independent floating **Saved Panel** windows, multi-display mirroring or free movement, and optional **Shake to show**.
- **Keyboard-First Library & History:** Instant search with inline `×` clear and `matched / total` counts (`Down` jumps straight to results), `Ctrl+1`–`Ctrl+9` quick-paste (even from search), `Alt+1`–`Alt+4` tab switching, `Ctrl+K` keep-after-use, `Ctrl+P` pin/unpin, `Ctrl+Shift+N` save selection as panel, `Ctrl+Shift+F` & contextual **To Figma** for selected images, `Ctrl+Shift+C` plain-text/path copy, responsive filter wrap down to `320 px`, checkboxes + `Drag N` batch transfers, middle-truncated filenames, video thumbnails + muted preview player, and opt-in **Auto-save clipboard** in History.
- **Chrome Downloads Companion (MV3) & Windows Downloads Stack:** Tracks completed downloads from local drive-letter paths (up to 200 entries/profile via local stdio host, zero page/history/cookie access). Popup provides a live `Share` switch, up to 25 recent synced files with layout-independent `/` / `Ctrl+F` filter (works on Russian & non-US layouts), `ArrowUp`/`ArrowDown`/`Home`/`End` navigation, `Ctrl+C` path copy, **Show in folder** (`Shift+Enter`), segmented auto-sync cadence (`1m / 5m / 15m / Off`), slider + exact numeric limit with double-click reset, Windows High Contrast (`forced-colors`) support, and snapshot copy/paste/default actions. The Windows Downloads stack shares keyboard parity (`Ctrl+A`, `Ctrl+Shift+C`, `Shift+Enter`).
- **ShareX & Figma Integration:** Local ShareX folder watcher or direct Action intake (`--import-sharex`), Figma Desktop PNG capture via **Save**, and batch **Send to Figma** (`Ctrl+Shift+F` or **To Figma**, up to 20 images via [Send to Figma 1.3.1+](https://github.com/NasaatR/Send_to_Figma)).
- **Monochrome UI and diagnostics.** Graphite, Paper and Midnight use equal R, G and B channels. Legacy style colors, system icons and custom PNGs appear in grayscale. Export retains the source color values. The default set has 28 line icons and two variants for Save and Downloads. Copy or export a sanitized report under `Settings → App`.

## Settings Controls & Snapshot Copy/Paste Workflow

- **Fast, precise controls:** Segmented radio pills with single-stop `Tab` and `Arrow`/`Home`/`End` navigation for 2–4 exclusive choices, sliders paired with exact numeric inputs (accepting extended values beyond slider rails), **double-click any slider** to reset its parameter, and inline color fields + themed HSV picker supporting **HEX**, **RGB**, and **HSL** format cycling.
- **Search (`Ctrl+F`) & Commit (`Ctrl+S`):** Jump to any setting using EN/RU keywords, `modified` / `custom`, or the inline **`N modified`** chip inside `Find settings`; `Ctrl+S` commits focused valid numeric/color edits and saves immediately.

In Settings, outside a text editor, use `Ctrl+Shift+C` to copy portable preferences and `Ctrl+Shift+V` to review clipboard JSON. Choose `Export & Import → Import settings…` to review a file. Undo remains available until the next edit or until Settings closes. The same key positions work with English and Russian layouts.

The Chrome popup uses a separate profile format. `Ctrl+Shift+C` copies preferences and `Ctrl+Shift+V` opens the JSON review form outside text fields and download rows. On a download row `Ctrl+Shift+C` copies its path. `Off` disables the timer while download events still trigger updates. Turn off `Share` to pause. If the host is offline, reconnect and choose `Sync now` to clear the desktop list.

| Snapshot Scope | Where | Copy / Export | Paste / Promote Workflow |
| --- | --- | --- | --- |
| **Appearance pack** | `Settings → Appearance` | `Copy appearance` / `Export file…` (`ClipDrop.Appearance` + PNG icons) | `Paste appearance`, `Import file…`, `Use as my default`, or 1-click **`Paste & set default`** with `Undo appearance change` |
| **Portable defaults** | `Settings → Export & Import` | `Copy settings` (`ClipDrop.SettingsDefaults`) | `Paste settings` previews changes and offers to merge or replace styles, up to 20 presets. `Paste & set default` also sets the personal default style. |
| **Full workstation backup** | `Settings → Export & Import` | `Copy full backup` / `Export settings…` / `Create backup` (`.clipdrop.zip`) | `Import settings…` (with pre-flight diff, optional style merge & `Undo import`), `Reset all settings…`, or selective `.clipdrop.zip` clip restore |
| **Chrome companion** | `Preferences & snapshots` | `Copy settings` (`ClipDrop.ChromeCompanion`) | `Import settings` previews changes before applying. `Paste settings` immediately applies a valid clipboard snapshot. `Paste & set default` also updates profile defaults. |

## Keyboard Shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+Alt+Space` / `Ctrl+Alt+L` | Show / hide dock on active display · open Library |
| `Alt+1`–`Alt+4` | Switch Library tab (`All` / `Pinned` / `History` / `Trash`) |
| `Ctrl+1`–`Ctrl+9` | Quick-paste top matching clip from Library |
| `Ctrl+K` / `Ctrl+P` | Toggle Keep after use / Pin or unpin selected clips |
| `Ctrl+Shift+N` / `Ctrl+Shift+F` | Save selection as panel / Send selected images to Figma |
| `Ctrl+V` / `Ctrl+C` / `Ctrl+Shift+C` | Save clipboard · copy selection · copy plain text or paths |
| `Ctrl+O` / `Ctrl+F` / `Ctrl+S` | Add files · focus search (`Find settings`) · commit & save Settings |
| `Enter` / `Space` / `F2` | Paste (or restore Trash) · preview clip · rename/group |
| `Delete` / `Ctrl+Z` / `Escape` | Move to Trash · undo removal · clear search / revert draft / hide |
| Downloads (`Shift+Enter` / `Ctrl+Shift+C`) | Show in folder · copy path(s). `Ctrl+A` selects all in the Windows Downloads stack. |

## What's new in 4.6 Preview

- The native host checks UTF-8 frames and confirms the saved revision. The companion retries busy hosts and shows pending or incomplete syncs. Site sharing is off until you enable it.
- In **Settings → Naming & Routing** choose an image folder and a rule such as `{domain}_{date}_{name}`. Enable copying and share site names in Chrome. New matching images are copied with their original extension. Existing files are kept.
- **Capture**, **Hotkeys** and **Export & Import** group the main workflows. Review a snapshot, then merge or replace. A portable snapshot keeps this PC’s folder, monitor and routing settings. A full export can contain paths and domain names.
- In the Library press **Ctrl+,** for Settings, **Ctrl+Shift+P** for a preview, or **Alt+Right** for row actions. Status, format and destination badges use color. The interface stays neutral and thumbnails keep the original colors.

### Refresh the Chrome companion

Run either `python -B scripts/package-chrome.py` or `.\scripts\package.ps1 -ChromeOnly`. The standalone build needs only Python 3. It writes the ZIP and SHA-256 checksum under `artifacts/release`. Use a fresh `--output` directory with the Python command for repeat local builds.

For first use, choose **Settings → Downloads → Connect Chrome** in ClipDrop. Extract the ZIP and select its `chrome` folder with **Load unpacked** at `chrome://extensions`. For an update, copy the contents of `chrome` into the previously loaded folder. Choose **Reload**, then **Sync now**. Keep the extension installed to preserve profile settings. See [4.6 installation and checks](ASTRA_CHANGES.md).

## Build & Verification

On Windows with **.NET 10 SDK**, **Node.js 22+**, and **Python 3**:

```powershell
node --test tests/browser/downloads.test.mjs
python -B -m unittest discover -s tests -p test_packaging.py -v
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --round2-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --ui-audit-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
dotnet run --project src/ClipDrop.Windows
```

Use `--ui-audit-only` on locked Windows sessions (`CopyFromScreen` requires an unlocked interactive desktop). Local portable packaging: `python -B scripts/package-portable.py`. Full installer & Chrome-for-Testing E2E CI runs on GitHub Actions (`windows-2022`) — see [Actions](https://github.com/NasaatR/ClipDrop/actions).

On Windows, `--round2-only` tests Library, motion and neutral rendering without injecting input or accessing the real clipboard. After the installer build, run `scripts/test-browser-host.ps1` in Windows PowerShell 5.1 and PowerShell 7.

## Documentation & License

- [Release Notes (4.6 Preview)](docs/RELEASE.md) · [Detailed Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md) · [Roadmap](docs/ROADMAP.md)
- [ShareX Setup](docs/SHAREX.md) · [Backup & Restore](docs/BACKUP_RESTORE.md) · [Versioning Policy](docs/VERSIONING.md)
- Data directory: `%LOCALAPPDATA%\NasaatR\ClipDrop` (Schema 15, automatic migration backups)
- License: **MIT** · Maintained at <https://github.com/NasaatR/ClipDrop>
