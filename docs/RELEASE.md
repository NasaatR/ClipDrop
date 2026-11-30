# ClipDrop 4.3 Preview

Close ClipDrop and run ClipDrop_v4.3_windows-x64_setup.exe over the current
installation. Clips, panels, settings and custom icon overrides carry forward.

## Highlights in 4.3 Preview

- **Diagnostics Privacy Hardening:** `Diagnostics.Sanitize` now strips
  user-profile and `%USERPROFILE%` subpaths completely to `[path]`, preventing
  relative filenames from leaking in `Copy diagnostics` / `Export diagnostics…`.
- **20-Preset Cap Merge Safety:** `SettingsBundle.MergeSavedStyles` keeps
  incoming `IsDefault` presets ahead of non-default candidates near the 20-preset
  limit while preserving atomic rollback when 20 non-default local presets exist.
- **Chrome Companion & Settings Navigation Polish:** `browser/chrome/popup.mjs`
  handles `Shift+Enter` folder errors cleanly, preserves JSON fallback editor
  focus back to `Copy settings` / `Paste settings` / `Paste & set default`, and
  guards `storage.local.set` errors; `SettingsNavigation` `Ctrl+F` normalizes
  `Key.System` and ignores AltGr chords.
- **Includes all 4.2 & 4.1 Preview features:** Atomic snapshot rollback,
  `Alt+1`–`Alt+4` tab switching from Search, `Ctrl+K`/`Ctrl+P`/`Ctrl+Shift+N`/
  `Ctrl+Shift+F` (`To Figma`), `ClearSearchButton`, layout-independent Chrome
  companion shortcuts, and sanitized TXT diagnostics export.
