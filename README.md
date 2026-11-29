# ClipDrop

A fast, local Windows floating shelf for files, images, text, links, and Chrome downloads. Collect items once, switch apps, then paste or drag anywhere — zero cloud sync, accounts, or telemetry. Made by Nasaat.

[Инструкция на русском](README.ru.md) · [Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md)

## Download & Quick Start

- **Current release:** **3.9 Preview** · [Windows x64 installer](https://github.com/NasaatR/ClipDrop/releases/tag/v3.9) (self-contained .NET 10, per-user NSIS setup, unsigned preview).
- **Upgrading:** Quit ClipDrop from the tray and run the installer over your existing directory — clips, saved panels, settings, and custom icons stay intact.
- **Core flow:** Click **Save** (or drop items) to collect onto the compact dock. Click a clip to paste into your previous window, or drag out to copy. Unprotected clips move to recoverable **Trash** (`Ctrl+Z` restores); toggle the corner **Keep pin** to keep items permanently.

## Key Features

- **Floating Dock & Saved Panels:** Auto-collapsing Save capsule (`20%` idle opacity, click-through transparent space), center-drop **Clip Stacks**, independent floating **Saved Panel** windows, multi-display mirroring or free movement, and optional **Shake to show**.
- **Searchable Library & History:** Instant search (`Down` jumps directly to results), `Ctrl+1`–`Ctrl+9` quick-paste from visible rows, `Ctrl+Shift+C` plain-text/path copy, group filters, checkboxes + `Drag N` batch transfers, middle-truncated filenames preserving extensions, video thumbnails + muted preview player, and opt-in **Auto-save clipboard** in History.
- **Chrome Downloads Companion (MV3):** Tracks completed downloads across any Chrome Save As folder (up to 200 entries/profile, local stdio host, zero page/history/cookie access). Popup includes a live `Share` switch, up to 25 recent synced files with instant filter (`/` / `Ctrl+F`), keyboard navigation, **Show in folder** (`Shift+Enter`), 1-click path copy, segmented auto-sync interval (`1m / 5m / 15m / Manual`), slider + exact numeric max-entries control with double-click reset, and snapshot diff/copy/paste/`Paste & set default`.
- **ShareX & Figma Integration:** Local ShareX folder watcher or direct Action intake (`--import-sharex`), Figma Desktop PNG capture via **Save**, and batch **Send to Figma** (up to 20 images via [Send to Figma 1.3.1+](https://github.com/NasaatR/Send_to_Figma)).
- **Strict Neutral Monochrome (`R=G=B`) & Glass Icons:** Pure achromatic **Graphite** (`#111111`) and **Paper** (`#F5F5F5`) themes (plus **Midnight**), DWM theme-matched Windows 11 title bars, 28 frosted-glass icons with custom PNG paste/overrides, and WCAG-verified interactive borders.

## Settings Controls, Snapshots & Shortcuts

- **Fast, precise controls:** Segmented radio pills with single-stop `Tab` and `Arrow`/`Home`/`End` navigation for 2–4 exclusive choices, sliders paired with exact numeric inputs (accepting extended values beyond slider rails), **double-click any slider** to reset its parameter, and inline color fields + themed HSV picker supporting **HEX**, **RGB**, and **HSL** format cycling.
- **Settings Snapshots & Defaults Promotion:**
  - **Appearance (`Settings → Appearance`):** `Copy appearance`, `Paste appearance`, `Export/Import .clipdrop-appearance.json`, `Use as my default`, and one-click **`Paste & set default`**.
  - **Portable Preferences (`Settings → Backups`):** `Copy settings` (`ClipDrop.SettingsDefaults` — strips local paths and screen positions), `Paste settings` (previews a live `current → incoming` diff before applying while keeping your workstation folders and monitors intact), `Copy full backup`, `Export/Import .clipdrop-settings.json`, `Reset all settings…`, and full verified `.clipdrop.zip` backup/restore with conflict diffing.
  - **Search (`Ctrl+F`):** Jump directly to any setting (supports EN/RU keywords, `modified` / `custom`, and a one-click **`N modified`** chip inside the search bar); `Ctrl+S` commits focused valid edits and saves immediately.

| Shortcut | Action |
| --- | --- |
| `Ctrl+Alt+Space` | Show / hide dock on the active app's display |
| `Ctrl+Alt+L` | Open Library |
| `Ctrl+1`–`Ctrl+9` | Quick-paste top matching clip from Library |
| `Ctrl+V` / `Ctrl+C` | Save clipboard to Library / copy selection |
| `Ctrl+Shift+C` | Copy selected clips as plain text or file paths |
| `Ctrl+O` / `Ctrl+F` | Add files / focus search (and `Find settings` in Settings) |
| `Enter` / `Space` | Paste selection / preview clip |
| `Delete` / `Ctrl+Z` | Move to Trash / undo removal |
| `Escape` | Clear search / dismiss popups / hide |

## Build & Verification

On Windows with **.NET 10 SDK**, **Node.js 22+**, and **Python 3**:

```powershell
node --test tests/browser/downloads.test.mjs
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --ui-audit-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
dotnet run --project src/ClipDrop.Windows
```

Local portable packaging: `python scripts/package-portable.py`. Full installer & Chrome-for-Testing E2E CI runs on GitHub Actions (`windows-2022`) — see [Actions](https://github.com/NasaatR/ClipDrop/actions).

## Documentation & License

- [Detailed Release History](docs/HISTORY.md) · [Changelog](CHANGELOG.md) · [Roadmap](docs/ROADMAP.md)
- [ShareX Setup](docs/SHAREX.md) · [Backup & Restore](docs/BACKUP_RESTORE.md) · [Versioning Policy](docs/VERSIONING.md)
- Data directory: `%LOCALAPPDATA%\NasaatR\ClipDrop` (Schema 15, automatic migration backups)
- License: **MIT** · Maintained at <https://github.com/NasaatR/ClipDrop>
