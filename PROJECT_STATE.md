# ClipDrop 3.9 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release builds on 3.8 Preview (Wave 1) and
retains the per-user application identity, saved panels, library, and appearance
overrides. Current data schema: 15.

- **Keyboard-First Library & Quick-Paste:** `Ctrl+1`–`Ctrl+9` quick-paste from
  visible Library rows, `Ctrl+Shift+C` plain-text/path copy, `SearchBox` ↔
  `ItemList` `ArrowDown` / `ArrowUp` flow, and WAI-ARIA single-stop `Tab` +
  `Arrow` / `Home` / `End` navigation on `SegmentedControl`.
- **Settings Pre-Flight Diff & Stress Hardening:** Inline `N modified` badge +
  clear button in `Find settings`, `SettingsBundle.DescribeChanges` pre-flight
  diffs before import, `Ctrl+S` commit of valid focused numeric/color fields,
  extended-rail boundary recovery on `ScrubSlider`, and monotonic reset guards.
- **HEX / RGB / HSL Color Editing:** `ColorValues` + `ColorFieldControl` +
  `ColorPickerView` format cycling across `HEX`, comma/space `RGB`, and `HSL`.
- **Chrome MV3 Companion:** 25-item recent preview with instant `/` / `Ctrl+F`
  filtering, keyboard row navigation, **Show in folder** (`chrome.downloads.show`),
  `Paste & set default`, diff feedback, extended `< 10` rail indicator, and
  fixed `commitNumericInput` persistence.
- **CI:** Updated GitHub Actions to native Node 24 action majors (`checkout@v7`,
  `setup-dotnet@v6`, `setup-node@v7`, `upload-artifact@v7`, `download-artifact@v8`).
