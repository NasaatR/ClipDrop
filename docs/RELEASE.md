# ClipDrop 4.0 Preview

Close ClipDrop and run ClipDrop_v4.0_windows-x64_setup.exe over the current
installation. Clips, panels, settings and custom icon overrides carry forward.

## Highlights in 4.0 Preview

- **Performance & Listener Lifecycle:** Bounded LRU/expiration trimming in
  `ThumbnailCache` and `ShellFileIcons`, faster Library search/filter refreshes
  without redundant layout passes, idempotent `DownloadRowView` hook cleanup,
  clean `SettingsWindow` close teardown, and cached `Intl.DateTimeFormat` +
  monotonic save tracking in the Chrome companion.
- **WCAG 2.2 AA Accessibility & Narrow Reflow:** `320 px` Library filter
  wrapping so `All groups` never truncates, `24×24` minimum targets for
  `ClipSelector` and the `N modified` chip, `ControlStroke` (`>= 3:1`) menu focus
  borders, screen-reader filter/color-format state annotations, Windows High
  Contrast (`forced-colors`) styling in the Chrome popup, and non-overlapping
  hover/focus file actions.
- **Includes all 3.8–3.9 Preview features:** Strict `R=G=B` monochrome,
  `Ctrl+1`–`Ctrl+9` quick-paste, `Ctrl+Shift+C` plain-text copy, `Ctrl+S`
  settings commit, `HEX / RGB / HSL` color input/picker cycling, pre-flight
  settings diffs, and the 25-item Chrome MV3 companion.
