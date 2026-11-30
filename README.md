# ClipDrop

[![Windows CI](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml/badge.svg)](https://github.com/NasaatR/ClipDrop/actions/workflows/windows.yml)
[![Release](https://img.shields.io/badge/release-v4.3%20Preview-111111)](https://github.com/NasaatR/ClipDrop/releases/tag/v4.3)
![Platform](https://img.shields.io/badge/.NET%2010-Windows%20x64-242424)
![Companion](https://img.shields.io/badge/Chrome-MV3-333333)
[![License: MIT](https://img.shields.io/badge/license-MIT-444444)](LICENSE)

A fast, local Windows floating shelf for files, images, text, links, and Chrome downloads. Collect items once, switch apps, then paste or drag anywhere — zero cloud sync, accounts, or telemetry. Made by Nasaat.

[Инструкция на русском](README.ru.md) · [Release Notes](docs/RELEASE.md) · [Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md)

## Download & Quick Start

- **Current release:** **4.3 Preview** · [Windows x64 installer](https://github.com/NasaatR/ClipDrop/releases/tag/v4.3) (self-contained .NET 10, per-user NSIS setup, unsigned preview) or portable ZIP.
- **Upgrading:** Quit ClipDrop from the tray and run the installer over your existing directory — clips, saved panels, settings, and custom icons stay intact.
- **Core flow:** Click **Save** (or drop items) to collect onto the compact dock. Click a clip to paste into your previous window, or drag out to copy. Unprotected clips move to recoverable **Trash** (`Ctrl+Z` restores); toggle the corner **Keep pin** (`Ctrl+K`) to keep items permanently.

## Key Features

- **Floating Dock & Saved Panels:** Auto-collapsing Save capsule (`20%` idle opacity, click-through transparent space), center-drop **Clip Stacks**, independent floating **Saved Panel** windows, multi-display mirroring or free movement, and optional **Shake to show**.
- **Keyboard-First Library & History:** Instant search with inline `×` clear and `matched / total` counts (`Down` jumps straight to results), `Ctrl+1`–`Ctrl+9` quick-paste (even from search), `Alt+1`–`Alt+4` tab switching, `Ctrl+K` keep-after-use, `Ctrl+P` pin/unpin, `Ctrl+Shift+N` save selection as panel, `Ctrl+Shift+F` & contextual **To Figma** for selected images, `Ctrl+Shift+C` plain-text/path copy, responsive filter wrap down to `320 px`, checkboxes + `Drag N` batch transfers, middle-truncated filenames, video thumbnails + muted preview player, and opt-in **Auto-save clipboard** in History.
- **Chrome Downloads Companion (MV3) & Windows Downloads Stack:** Tracks completed downloads across any Chrome Save As folder (up to 200 entries/profile via local stdio host, zero page/history/cookie access). Popup provides a live `Share` switch, up to 25 recent synced files with layout-independent `/` / `Ctrl+F` filter (works on Russian & non-US layouts), `ArrowUp`/`ArrowDown`/`Home`/`End` navigation, `Ctrl+C` path copy, **Show in folder** (`Shift+Enter`), segmented auto-sync cadence (`1m / 5m / 15m / Manual`), slider + exact numeric limit with double-click reset, Windows High Contrast (`forced-colors`) support, and snapshot copy/paste/default actions. The Windows Downloads stack shares keyboard parity (`Ctrl+A`, `Ctrl+Shift+C`, `Shift+Enter`).
- **ShareX & Figma Integration:** Local ShareX folder watcher or direct Action intake (`--import-sharex`), Figma Desktop PNG capture via **Save**, and batch **Send to Figma** (`Ctrl+Shift+F` or **To Figma**, up to 20 images via [Send to Figma 1.3.1+](https://github.com/NasaatR/Send_to_Figma)).
- **Strict Neutral Monochrome (`R=G=B`), WCAG 2.2 AA & Diagnostics:** Pure achromatic **Graphite** (`#111111`) and **Paper** (`#F5F5F5`) themes (plus **Midnight**), DWM theme-matched Windows 11 title bars, 28 frosted-glass icon roles (30 assets with alternate Save/Downloads styles) with custom PNG paste/overrides, 24×24 minimum target sizing, >= 3:1 control/focus contrast, and sanitized **`Copy diagnostics`** / **`Export diagnostics…`** TXT reports in `Settings → App`.

## Settings Controls & Snapshot Copy/Paste Workflow

- **Fast, precise controls:** Segmented radio pills with single-stop `Tab` and `Arrow`/`Home`/`End` navigation for 2–4 exclusive choices, sliders paired with exact numeric inputs (accepting extended values beyond slider rails), **double-click any slider** to reset its parameter, and inline color fields + themed HSV picker supporting **HEX**, **RGB**, and **HSL** format cycling.
- **Search (`Ctrl+F`) & Commit (`Ctrl+S`):** Jump to any setting using EN/RU keywords, `modified` / `custom`, or the inline **`N modified`** chip inside `Find settings`; `Ctrl+S` commits focused valid numeric/color edits and saves immediately.

| Snapshot Scope | Where | Copy / Export | Paste / Promote Workflow |
| --- | --- | --- | --- |
| **Appearance pack** | `Settings → Appearance` | `Copy appearance` / `Export file…` (`ClipDrop.Appearance` + PNG icons) | `Paste appearance`, `Import file…`, `Use as my default`, or 1-click **`Paste & set default`** with `Undo appearance change` |
| **Portable defaults** | `Settings → Backups` | `Copy settings` (`ClipDrop.SettingsDefaults` — strips local folders & monitor coords) | `Paste settings` / **`Paste & set default`** previews a **`current → incoming`** diff, offers **Merge vs Replace saved styles** (20-preset cap with atomic rollback), keeps local folders & monitors intact, and promotes personal default |
| **Full workstation backup** | `Settings → Backups` | `Copy full backup` / `Export settings…` / `Create backup` (`.clipdrop.zip`) | `Import settings…` (with pre-flight diff, optional style merge & `Undo import`), `Reset all settings…`, or selective `.clipdrop.zip` clip restore |
| **Chrome companion** | Extension → `Preferences & snapshots` | `Copy settings` (`ClipDrop.ChromeCompanion` — strips `profileId` & paths) | `Paste settings` / **`Paste & set default`** shows live diff summary, promotes `defaultPrefs`, and clears invalid drafts |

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
| Downloads (`Shift+Enter` / `Ctrl+Shift+C` / `Ctrl+A`) | Show in folder · copy path(s) · select all (Chrome & Windows stack) |

## Build & Verification

On Windows with **.NET 10 SDK**, **Node.js 22+**, and **Python 3**:

```powershell
node --test tests/browser/downloads.test.mjs
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --ui-audit-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
dotnet run --project src/ClipDrop.Windows
```

Use `--ui-audit-only` on locked Windows sessions (`CopyFromScreen` requires an unlocked interactive desktop). Local portable packaging: `python -B scripts/package-portable.py`. Full installer & Chrome-for-Testing E2E CI runs on GitHub Actions (`windows-2022`) — see [Actions](https://github.com/NasaatR/ClipDrop/actions).

## Documentation & License

- [Release Notes (4.3 Preview)](docs/RELEASE.md) · [Detailed Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md) · [Roadmap](docs/ROADMAP.md)
- [ShareX Setup](docs/SHAREX.md) · [Backup & Restore](docs/BACKUP_RESTORE.md) · [Versioning Policy](docs/VERSIONING.md)
- Data directory: `%LOCALAPPDATA%\NasaatR\ClipDrop` (Schema 15, automatic migration backups)
- License: **MIT** · Maintained at <https://github.com/NasaatR/ClipDrop>
