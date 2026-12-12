# ClipDrop 4.4 Preview

Close ClipDrop and run ClipDrop_v4.4_windows-x64_setup.exe (or extract
ClipDrop_v4.4_windows-x64_portable.zip) over your installation. Clips, panels,
settings and custom icon overrides carry forward.

## Highlights in 4.4 Preview

- **Strict Achromatic Monochrome (`R=G=B`) & Line Icons:** Graphite, Paper, and
  Midnight (`#080808`) render with equal RGB channels across WPF and Chrome
  companion UI (`@media (prefers-color-scheme: dark)` for Chrome 120+). Legacy
  colored accents, shell icons, and custom PNG icons display in grayscale while
  preserving original RGB values for export. 28 crisp vector line icons (plus
  alternate Save and Downloads variants) and a neutral monochrome `ClipDrop.ico`
  replace colored glass artwork and emoji fallbacks.
- **RU/EN Physical Shortcuts & Snapshot Review:** `Ctrl+Shift+C` /
  `Ctrl+Shift+V` copy and review portable settings in both Settings and Chrome
  popup (using layout-independent virtual keys and `KeyboardEvent.code`),
  `Backups → Import settings…` previews file imports, candidate validation stays
  atomic, and later edits cleanly invalidate stale undo state.
- **DPI, Motion, Transfers & Native Host Hardening:** Coalesced per-monitor DPI
  reflow (`WindowPlacement.OnScaleChanged` / `FitToMonitor`), reduced-motion
  settling, 64 KiB streaming `VirtualFileReader` with partial rollback, strict
  UTF-8/duplicate-key JSON (`SnapshotJson`), hardened `ClipDrop.BrowserHost.exe`
  (512 KiB cap, 15s pipe timeout, named mutex, drive-qualified path checks), and
  serialized MV3 worker scheduling/pause clearing. See [ASTRA_CHANGES.md](../ASTRA_CHANGES.md).
