# ClipDrop 4.3 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release completes Wave 5 final polish,
diagnostics/cap hardening, and release lock on top of 4.2 Preview and retains
the per-user application identity, saved panels, library, and appearance
overrides. Current data schema: 15.

- **Diagnostics & Cap Hardening:** `Diagnostics.Sanitize` redacts
  `Environment.SpecialFolder.UserProfile` and `%USERPROFILE%` subpaths cleanly
  to `[path]` (without leaking relative filenames or throwing on empty profile
  strings); `SettingsBundle.MergeSavedStyles` prioritizes incoming `IsDefault`
  slots over non-default candidates near the 20-preset cap while keeping atomic
  rollback when 20 non-default presets block promotion.
- **Chrome Companion & Keyboard Parity:** `browser/chrome/popup.mjs` wraps
  `Shift+Enter` folder opens in error handling and avoids falling back to path
  copy when `Shift` is held, restores JSON fallback editor focus accurately to
  `Copy settings` / `Paste settings` / `Paste & set default` across `Escape`,
  `Close`, and `Apply`, and validates `chrome.storage.local.set` return status;
  `SettingsNavigation` normalizes `Key.System` and excludes AltGr on `Ctrl+F`.
- **Verification & Release Lock:** Zero-warning `Release` builds (`AnalysisLevel=latest`),
  Core suite (`tests/ClipDrop.Core.Tests`, 526 checks), Windows UI audit
  (`tests/ClipDrop.Windows.Tests -- --ui-audit-only`, 99 focused checks; full
  Windows/Chrome/installer pipeline in `.github/workflows/windows.yml`), Chrome
  MV3 companion tests (`tests/browser/downloads.test.mjs`, 15 checks), and
  `4.3 Preview` release packaging synced to `D:\YandexDisk\GitHub\ClipDrop`.
