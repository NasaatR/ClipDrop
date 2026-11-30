# ClipDrop 4.0 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release completes Wave 3 (Performance,
Memory/Listener Lifecycle, WCAG 2.2 AA Accessibility/Reflow, Docs, and Release
Artifact Sync) on top of 3.9 Preview (Wave 2) and retains the per-user
application identity, saved panels, library, and appearance overrides. Current
data schema: 15.

- **Performance & Lifecycle:** Idempotent `DownloadRowView` hook guard,
  `SettingsWindow.Closed` teardown for collapsed `NumberField`/`ColorFieldControl`
  timers and window hooks, targeted `ThumbnailCache`/`ShellFileIcons` LRU trim,
  search-keystroke fast path in `MainWindow.Refresh`, and cached
  `Intl.DateTimeFormat` + monotonic `persistPrefs` revision in Chrome `popup.mjs`.
- **WCAG 2.2 AA & Reflow:** Responsive `WrapPanel` filter strip at `320×400`
  preventing `GroupFilter` clipping, `24×24` hit targets on `ClipSelector` and
  `N modified` chip, `ControlStroke` menu focus contrast, screen-reader
  `ItemStatus`/`Name` states for filters and `HEX/RGB/HSL` toggle, and
  `@media (forced-colors: active)` + clean row-action background in `popup.css`.
- **Docs & Release:** `README.md`, `README.ru.md`, `CHANGELOG.md`,
  `docs/HISTORY.md`, `docs/HISTORY.ru.md`, and `docs/RELEASE.md` synced to 4.0
  Preview (`4.0.0` rollover from `3.9.0` per `docs/VERSIONING.md`).
