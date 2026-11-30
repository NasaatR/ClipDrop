# ClipDrop 4.2 Preview

Close ClipDrop and run ClipDrop_v4.2_windows-x64_setup.exe over the current
installation. Clips, panels, settings and custom icon overrides carry forward.

## Highlights in 4.2 Preview

- **Atomic Snapshot & Default Promotion Safety:** `Paste & set default` in
  `Settings → Backups` and `Settings → Appearance` now rolls back atomically if
  the 20-preset cap is reached without an existing `IsDefault` entry.
- **Keyboard & Focus Polish:** `Alt+1`–`Alt+4` switches Library tabs directly
  from `SearchBox` while keeping the search query, `SettingsWindow` restores
  focus from `Find settings` results to the input on `Escape` and normalizes
  IME/system shortcut keys, `DownloadsWindow` menus display `Ctrl+A` /
  `Shift+Enter` / `Ctrl+Shift+C` hints, and the Chrome companion lets focused
  row buttons handle `Enter` natively.
- **Includes all 4.1 Preview features:** `Ctrl+K`, `Ctrl+P`, `Ctrl+Shift+N`,
  `Ctrl+Shift+F` (`To Figma`), `ClearSearchButton`, `matched / total` counts,
  Russian-layout `KeyboardEvent.code` shortcuts, saved-style merging on import,
  and sanitized TXT **`Export diagnostics…`**.
