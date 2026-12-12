# ClipDrop 4.4 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release integrates GPT-6.3 Astra Round 1
hardening across WPF monochrome UI/DPI, persistence/transfers, Chrome MV3
companion, native host, and NSIS/portable packaging while retaining the
per-user application identity, saved panels, library, and appearance overrides.
Current data schema: 15.

- **Strict Monochrome (`R=G=B`), Line Icons & DPI/Motion:** Projects Midnight
  (`#080808`), custom colors, picker previews, shell icons, and custom PNGs into
  neutral grayscale (preserving saved RGB on export), replaces colored glass
  icons/emojis with 28 monochrome vector geometries (+2 variants) and neutral
  `ClipDrop.ico`, adds `WindowPlacement.OnScaleChanged` / `FitToMonitor`, and
  settles in-flight animations when reduced motion is enabled.
- **RU/EN Shortcuts & Snapshot Review:** Shared `Shortcuts.Read` (WPF) and
  `KeyboardEvent.code` (Chrome MV3) power layout-independent shortcuts including
  `Ctrl+Shift+C` / `Ctrl+Shift+V` snapshot copy/review, atomic candidate
  validation, edit-invalidated undo, and Chrome profile-only import diffs.
- **Persistence, OLE, Native Messaging & Packaging:** Strict UTF-8/duplicate-key
  JSON (`SnapshotJson`), 64 KiB streaming `VirtualFileReader` with partial
  rollback, bounded non-owning stream reads, hardened `BrowserHost` (512 KiB
  cap, 15s pipe timeout, named mutex, `SaveFromChrome` local-path enforcement),
  serialized MV3 worker scheduling/pause clearing, and NSIS PerMonitorV2 +
  literal uninstall manifest checks.
- **Verification & Release Lock:** Zero-warning `Release` builds, Core suite
  (`tests/ClipDrop.Core.Tests`, 560 checks on Windows), Windows focused UI audit
  (`tests/ClipDrop.Windows.Tests -- --ui-audit-only`, 115 checks, 0 non-gray
  pixels across all 10 rendered captures), Chrome MV3 suite
  (`tests/browser/downloads.test.mjs`, 27 tests), Python packaging/achromatic
  checks (`tests/test_packaging.py`), live Windows `BrowserHost.exe` pipe probe
  (`scripts/test-browser-host.ps1`), and `4.4 Preview` portable release synced
  to `D:\YandexDisk\GitHub\ClipDrop`.
