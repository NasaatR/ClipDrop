# Changelog

## 4.7 Preview

- **Color Glass Icons Restored by Default + Optional Monochrome Line Set:** Restored the original 30 colored frosted-glass PNG icons (electric-blue Save floppy/bookmark, bright-orange Downloads arrow/folder, red-lit Keep pushpin, and full-color role artwork), colored `ClipDrop.ico`, and full-color Windows file & custom PNG icons as the default. Kept the 30 monochrome vector line icons as an instant 1-click option in **Settings → Icons → Built-in set** (`Color glass` / `Line (monochrome)`), persisted in appearance presets, defaults, and portable snapshots while keeping all window chrome strictly neutral monochrome.
- **Chrome Companion MV3 Popup Width Fix:** Prevented Chrome MV3 AutoResize from clamping the popup width to 320 px on 25×25 / 100×100 bootstrap frames (`popup.html` / `popup.css` / `popup.mjs`).

## 4.6 Preview

- The native host checks UTF-8 frames and confirms the saved revision. The companion retries busy hosts and shows pending or incomplete syncs. Site sharing is off until you enable it.
- In **Settings → Naming & Routing** choose an image folder and a rule such as `{domain}_{date}_{name}`. Enable copying and share site names in Chrome. New matching images are copied with their original extension. Existing files are kept.
- **Capture**, **Hotkeys** and **Export & Import** group the main workflows. Review a snapshot, then merge or replace. A portable snapshot keeps this PC’s folder, monitor and routing settings. A full export can contain paths and domain names.
- In the Library press **Ctrl+,** for Settings, **Ctrl+Shift+P** for a preview, or **Alt+Right** for row actions. Status, format and destination badges use color. The interface stays neutral and thumbnails keep the original colors.

## 4.5 Preview

Library caches group choices and ordered tabs while you type. File path matches,
live counts and an immediate quick-paste refresh keep results in sync. Switches
and buttons settle when motion is disabled. The Chrome popup retains keyboard
focus across syncs, distinguishes recent matches from the catalog total and
validates settings before import. A standalone companion ZIP shares the desktop
payload. The host test supports both Windows PowerShell 5.1 and PowerShell 7.
See [Round 2](ASTRA_CHANGES_R2.md) for the source overlay and verification.

## 4.4 Preview

- **Strict Achromatic Monochrome UI & Vector Line Icons:** Projected Midnight (`#080808`), custom accents, backgrounds, picker previews, shell file icons, and custom PNG icons to strict neutral `R=G=B` grayscale (preserving saved RGB values for export), replaced legacy colored glass PNGs and emoji fallbacks with 28 crisp monochrome line-icon geometries (plus alternate Save/Downloads variants) and monochrome `ClipDrop.ico`, and removed all colored vertical borders and non-gray companion CSS values (`@media (prefers-color-scheme: dark)` for Chrome 120+ parity).
- **RU/EN Physical Shortcuts, Settings Snapshots & Motion/DPI Hardening:** Unified layout-independent virtual-key shortcut handling (`Shortcuts.Read`) across Library, Downloads, Settings, and Icons; added `Ctrl+Shift+C` (copy portable settings) and `Ctrl+Shift+V` (review clipboard JSON) in Settings and Chrome popup, file-based `Backups → Import settings…`, edit-invalidated undo, and Chrome profile-only import diff review; added per-monitor DPI coalescing (`WindowPlacement.OnScaleChanged` / `FitToMonitor`), keyboard press feedback, and reduced-motion animation settling.
- **Persistence, Clipboard/OLE, Native Messaging & Packaging Hardening:** Added strict UTF-8 / duplicate-key / future-schema validation (`SnapshotJson`), ~51.6% lower `StateStore.ReadSnapshot` allocation, 64 KiB streaming `VirtualFileReader` with partial-file rollback and HGLOBAL padding removal, non-owning stream reads in `TransferService`, in-flight thumbnail/shell-icon deduplication, hardened `BrowserHost` + `BrowserDownloads.SaveFromChrome` (512 KiB frame cap, 15s stalled-pipe timeout, named mutex, expanded DOS device + drive-qualified path checks), MV3 worker serialization/pause-clear safety, and NSIS setup lock + PerMonitorV2 DPI + literal uninstall manifest validation. See [ASTRA_CHANGES.md](ASTRA_CHANGES.md).

## 4.3 Preview

- **Diagnostics Redaction, Preset Cap Merge & Chrome Companion Focus Polish:** Fixed `Diagnostics.Sanitize` so user-profile and `%USERPROFILE%\...` subpaths redact completely to `[path]` (and empty profile paths never throw), updated `SettingsBundle.MergeSavedStyles` to preserve incoming `IsDefault` presets over non-default additions when merging near the 20-preset cap, normalized `Key.System` + AltGr filtering on `SettingsNavigation` `Ctrl+F`, and hardened `browser/chrome/popup.mjs` with `Shift+Enter` folder error handling, accurate JSON editor focus return across `Copy settings` / `Apply JSON`, and storage-failure checks on snapshot apply/restore.

## 4.2 Preview

- **Atomic Snapshot Rollback & Focus/Keyboard Edge Cases:** Added atomic `_settings` rollback when `Paste & set default` hits the 20-preset cap without an existing `IsDefault` slot in `SettingsTransferSection.CommitImportedPackage` and `AppearanceActions.Import` (with matching `"Paste & set default appearance"` prompt copy), allowed `Alt+1`–`Alt+4` tab switching directly from Library `SearchBox`, normalized IME/system keys and restored `Find settings` input focus when closing results with `Escape` in `SettingsWindow`, surfaced `Ctrl+A` / `Shift+Enter` / `Ctrl+Shift+C` gesture hints in `DownloadsWindow` menus, and prevented `popup.mjs` row `Enter` handling from hijacking focused child action buttons or `contentEditable`/`<select>` fields.

## 4.1 Preview

- **Power-User Keyboard Workflows & Search Clarity:** Added `Ctrl+K` (toggle Keep after use), `Ctrl+P` (pin/unpin to active dock), `Ctrl+Shift+N` (save selection as panel), `Ctrl+Shift+F` + contextual **To Figma** action for selected images, `Alt+1`–`Alt+4` tab switching, inline `24×24` `×` **Clear search** button, and filtered `matched / total` count display in `MainWindow`; added `Shift+Enter` (Show in folder), `Ctrl+Shift+C` (copy paths), and `Ctrl+A` (select all) parity in `DownloadsWindow`; hardened `browser/chrome/popup.mjs` with layout-independent `KeyboardEvent.code` (`Slash` / `KeyF` / `KeyC`) for Russian/non-US keyboard layouts plus `Home` / `End` list navigation.
- **Settings Snapshot Promotion, Style Merge & Diagnostic Export:** Added 1-click **`Paste & set default`** and **Keep existing saved styles (merge up to 20 presets)** (`SettingsBundle.MergeSavedStyles`) in `SettingsTransferSection`, fixed stale inline color error persistence in `ColorFieldControl.SyncInlineHex`, hardened `Diagnostics.Sanitize` so path filtering preserves adjacent context and `[URL]` markers across both `Record` and `Note`, enriched diagnostic reports with sanitized runtime context (`Theme`, `Panels`, `Trash`, `Downloads`, `ShareX`, `Displays`, `Hotkeys`), and added **`Export diagnostics…`** (TXT) + busy-clipboard dialog fallback in `Settings → App`.

## 4.0 Preview

- **Performance & Memory/Listener Lifecycle:** Added idempotent hook attachment/detachment guards in `DownloadRowView` (`Loaded`/`Unloaded`) and `MainWindow` geometry events, avoided redundant `PositionNearDock()` layout passes and history array materializations during Library search/filter keystrokes, switched `ThumbnailCache` and `ShellFileIcons` from full-cache wipes to bounded LRU/expiration trimming, added clean timer/owner-binding teardown on `SettingsWindow.Closed`, and cached `Intl.DateTimeFormat` + monotonic save revisions with error recovery in `popup.mjs`.
- **WCAG 2.2 AA Accessibility, Focus & Reflow:** Fixed narrow `320×400` Library `GroupFilter` clipping (`All groups` now wraps cleanly in a responsive `WrapPanel`), raised Library `ClipSelector` and `Find settings` `N modified` badge hit targets to `>= 24×24` px, strengthened `MenuItem` keyboard focus border contrast to `ControlStroke` (`>= 3:1`), added `AutomationProperties.ItemStatus` on active Library/Panels filters and active format names on `ColorPickerView`'s `FormatToggle`, and hardened `browser/chrome/popup.css` + `popup.mjs` with `@media (forced-colors: active)`, non-overlapping recent-row action surfaces, and exact Escape focus restoration.
- **Docs & Release Sync:** Updated `README.md`, `README.ru.md`, `docs/HISTORY.md`, `docs/HISTORY.ru.md`, `docs/RELEASE.md`, and `PROJECT_STATE.md` with the 4.0 rollover and full snapshot copy/paste/promotion matrix.

## 3.9 Preview

- **Keyboard-first Library & Quick-Paste:** Added `Ctrl+1`–`Ctrl+9` quick-paste from top visible Library rows (even directly from `SearchBox`), `Ctrl+Shift+C` plain-text/path copy, `ArrowDown` / `ArrowUp` navigation between `SearchBox` and `ItemList`, and `TabNavigationMode.Once` + `Arrow` / `Home` / `End` selection on `SegmentedControl`.
- **Settings UX & Pre-Flight Diffs:** Added an inline `N modified` quick-filter chip and clear (`×`) button inside `Find settings`, live pre-flight `current → incoming` change previews in `SettingsTransferSection` before importing snapshots (`SettingsBundle.DescribeChanges`), `Ctrl+S` committing valid focused numeric and inline color edits (`CommitIfFocused`), boundary interaction recovery on extended slider rails, and zero-flicker `ResetToDefault` focus guards.
- **Color Formats (`HEX / RGB / HSL`):** Added `hsl(h, s%, l%)` and space-separated `rgb(r g b)` parsing/formatting (`ColorValues`) plus an interactive `HEX / RGB / HSL` format toggle in `ColorPickerView`.
- **Chrome Companion (MV3) Upgrades & Hardening:** Expanded recent synced preview to 25 items with live `/` / `Ctrl+F` filtering, `ArrowUp` / `ArrowDown` keyboard navigation, `Show in folder` (`chrome.downloads.show`), `Paste & set default`, paste diff summaries, extended `< 10` rail feedback, and fixed `commitNumericInput` persistence + empty-draft validation.
- **CI Maintenance:** Updated GitHub Actions workflow steps (`checkout@v7`, `setup-dotnet@v6`, `setup-node@v7`, `upload-artifact@v7`, `download-artifact@v8`) for native Node 24 support.

## 3.8 Preview

- Enforce strict `R=G=B` neutral monochrome across Graphite (`#111111`), Paper (`#F5F5F5`), interactive control boundaries (`ControlStroke` >= 3:1 contrast), themed modal dialogs (`ThemedDialog`), Windows 11 DWM dark/light window chrome (`DwmWindowChrome`), and the Chrome MV3 companion popup.
- Upgrade control semantics across Settings, Display mirroring, and Backup comparison views: segmented `RadioButton` controls for 2–4 mutually exclusive choices, square checkboxes for multi-select/filter items, inline HEX input on `ColorFieldControl`, and extended numeric input ranges (`MotionDuration` up to 2000 ms, `DockMaxWidth` up to 3840 px) with extended-rail visual feedback.
- Harden double-click slider reset focus/timer ordering (`ScrubSlider` + `NumberField`), add `SettingsBundle.Decode` support for `ClipDrop.SettingsDefaults` + path-preserving `ApplyDefaults`, add `Paste settings`, `Reset all settings…`, `Paste & set default`, `Ctrl+S` save, and `modified` search filtering in `Find settings`.
- Upgrade the Chrome MV3 companion (`browser/chrome/`): switch toggle, status badge, recent synced files preview with middle-truncated names and path copy, segmented auto-sync cadence (`1m / 5m / 15m / Manual`), max-entries slider + numeric input with double-click reset, and portable JSON settings copy/paste/default actions.
- Refactor `README.md` and `README.ru.md` into concise landing guides and archive detailed release notes in `docs/HISTORY.md` and `docs/HISTORY.ru.md`.

## 3.7 Preview

- First GitHub preview of the combined ShareX, backup recovery, appearance and Figma changes developed since 1.7.
- Exercise the NSIS installer against both historical and recent Inno releases, preserving the existing installation and library (including custom Inno install paths).
- Harden Core persistence, backup/settings bundle validation, panel/stack synchronization, ShareX/Downloads path guards, SSRF/HTML image hint parsing, and O(n) collection hot paths.
- Harden WPF services and views: exact monitor DPI scaling and shake probe timing, Figma helper pipe cancellation and capture dedupe, clipboard retry and COM drag guards, async image preview decoding, themed Expander controls, and keyboard/accessibility polish.
- Fix Chrome companion download retry status and bounded BrowserHost error reply timeout.

## 3.6 Preview

- Add the blue glass Bookmark alternative for Save Clipboard and preserve the floppy disk default.
- Use a red-lit pushpin for Keep after use.
- Send selected local images to a connected Figma Desktop collection using the installed Send to Figma helper.
- Keep queue status and confirmed insertion separate, and preserve clips and the clipboard during sending.

## 3.5 Preview

- Redraw Save Clipboard as a blue-lit floppy disk and brighten Show in Explorer.
- Add the orange folder as a selectable built-in Downloads variant.
- Preserve the Downloads variant in appearance packs and defaults.

## 3.4 Preview

- Refresh the Save Clipboard and Downloads artwork for small dock sizes.
- Open the Icons page directly on its gallery with a compact editing toolbar.
- Show readable group labels and avoid rebuilding the current settings section.

## 3.3 Preview

- Re-rendered all 28 icons with a single partially occluded light disc behind the glass.
- Save uses electric blue and Downloads uses bright orange.
- Simplified the dock silhouettes and refreshed the application and tray art.

## 3.2 Preview

- Added 28 distinct frosted-glass PNGs, plus matching Windows and tray artwork.
- Keep each user override, and offer per-role restoration of the bundled glass artwork.
- Share frozen decoded icon sources and skip resource updates for unchanged roles.
- Use the same glass icon family in the Settings sidebar.

## 3.1 Preview

- Redesigned settings navigation and added a dedicated multi-column Icons page.
- Paste clipboard images into an icon tile, with live updates and PNG normalization.
- Copy, paste and export appearance with embedded icons and save a personal default.

## 3.0 Preview

- Wait for fresh Figma PNG exports, including slow or delayed clipboard rendering.
- Pin Figma captures to the original dock and enable Keep after use by default.
- Read native PNG bytes first, cache them off the UI thread, and reuse identical assets.

## 2.9 Preview

- Clear the current dock with one middle click on Save and restore its order
  and stacks from the dock menu.
- Save Figma Desktop selections as PNG with the existing Save button.
- Keep rounded clipping and anchored motion during reveal and conceal.
- Group Save and clip controls separately in Dock settings.

## 2.8 Preview

- Reveal the dock on explicit startup and retry until Windows reports a display.
- Upgrade existing NSIS installations in place.
- Copy complete restorable settings or shareable defaults from Backups.
- Refresh Downloads defaults and extend hover ranges. Remove fixed dock spacing.
- Animate the tray and clip reveal from the anchored Save button.

## 2.7 Preview

- Add independent tile and artwork rounding with linked Downloads, live previews, reset and preset support.
- Tune shake sensitivity against physical travel, direction, time and deliberate rearming. Add a live gesture test.
- Improve settings hierarchy, give focus feedback at the slider thumb, and reduce the color popover footprint.

## 2.6 Preview

- Match the entire resting Dock tile to Downloads. Reveal the drop tray from
  Save in either direction, with reversible clipping and a reduced-motion path.
- Compare opening/current colors, revisit recent colors, and use the large color plane.
- Indicate the visible settings group and keep each page's scroll position.
- Skip unchanged clip reconciliation during appearance edits.


## 2.5 Preview · 2026-11-18

Shared or separate panel sizing, contextual Settings entry points, group
navigation, and simpler source-specific settings. Current color and HEX are
visible with a unified palette and more precise keyboard adjustment. Preview
and palette updates avoid redundant work.


## 2.4 Preview · 2026-11-17

Square icon-only scoped resets; full-surface numeric entry; wider color editor
with precise low-range HSV rails and Shift fine control. Configurable hover zoom,
response, independent inactive icon/text visibility and fade; dock idle timing.
Streaming two-axis shake recognition with mode/sensitivity/placement/fullscreen
controls. Search and responsive settings navigation. Schema12 preserves exact11
recovery bytes; older presets preserve newer interaction customizations.


## 2.3 Preview — 2026-11-17

- Reflow Settings into aligned full-width rows and six destinations; combine Style/icons/Library typography and Dock/displays. Compact chrome, concise copy, last-destination persistence and existing recovery actions.
- Distinct Custom color control and palette presets; visible hue/saturation/brightness gradients, exact numeric values/units and canonical inherited channel defaults. Preserve invalid drafts, current-preview copy and theme/preset cancellation.
- WPF UI4.3.0 numeric primitives with scoped ClipDrop styling. Reset buttons for numeric/choice/toggle/display values, slider double-click reset, retained input selection and pending-gesture cancellation.
- Auto/Left/Right clip expansion with stable Save anchors, right-side compact surface, preserved logical clip ordering and transfer controls. Per-monitor work areas and DPI remain local.
- Schema11 preserves immutable exact schema10 recovery bytes; older backups/settings remain compatible. Original install/update identity retained.
- Core406 and Node8 checks pass; native UI/locking/install execution remains unverified here.

## 2.2 Preview — 2026-11-14

- Complete selected-clip backup restoration: streamed verified staging, rebased owned assets and original clipboard formats. Existing conflicts/Trash default to keep; new clips enter Library.
- Preserve current appearance, preferences, panels/stacks, external originals and live ShareX configuration/journals. Reject duplicate screenshot receipts and full libraries.
- Queue-bound exact disk revision check, durable before/after recovery snapshots, atomic metadata commit and guarded Undo restoration. Cancel/disposal/stale UI changes never apply an obsolete plan.
- Windows read leases hold prepared assets through commit without a second large synchronous hash/copy pass; all archive IO and staging remain off the dispatcher.
- New executed Core restore checks and compiled native UI/locking probes. Schema10, per-user installer/update identity and MIT/NasaatR provenance retained.

## 2.1 Preview — 2026-11-14

- Faster critically damped Downloads hover and a shared reversible matrix-clock path for filenames/icons; adaptive fast dimming and immediate reduced-motion cleanup.
- Unified Style color controls, combined Dock/Library/Downloads sample and optional legacy per-surface overrides; shared edits relink all surfaces.
- One-click themed HSV picker, adjacent presets/Paste, optional exact HEX/RGB, keyboard/automation access, opening/theme reset and retained invalid drafts. Remove the Windows ColorDialog path.
- Coalesced live preview with final flush before copy/export/preset; cancel stale color work after theme/reset changes.
- Near-black Graphite defaults, preserved explicit custom colors and effective color metadata in appearance snapshots. Schema10/install identity unchanged.
- Owner attests2.0 works; new2.1 native GUI/runtime remains unverified on this Linux host.

## 2.0 Preview — 2026-11-14

- Native cached Windows file icons and actual executable icons in Downloads; extension badges for unassociated files. Keep media previews.
- Filename hover scaling, neighboring-content dimming, inline short timestamps, shared time/folder trailing space and compact tooltips.
- Safe one-click appearance clipboard/file snapshots with complete visual layout, PNGs, scope, units and acknowledged/pending state.
- Complete named appearance presets, default visual reset and undo, without modifying clips, paths, capture policy or positions.
- Opt-in recursive ShareX screenshot folder bridge, new-file baseline, durable accepted-file journal, bounded batched intake, recoverable errors and shared identity with direct Actions.
- Schema 10 with exact schema-9 backup; old settings export compatibility. Existing installer identity and user data paths retained.

## 1.9 Preview — 2026-11-14

- Measured middle filename elision with Unicode-safe boundaries and preserved endings/extensions across Downloads, Library and stack members.
- Clearer Downloads names, tighter timestamps, larger stable folder targets and wrapped full-name/path tooltips.
- Copy exact file names/paths for single or multiple selections; Downloads keyboard context-menu entry.
- Middle-click a stack member to remove only that clip, respecting the preference and existing Trash/Undo.
- Build a genuine self-contained Windows installer through a native cross-platform NSIS compiler, retaining the app/data/registry identity and startup choice. Historical Inno packaging retained separately.

## 1.8 Preview — 2026-11-14

- Portable all-preference export/import with embedded, verified PNG icons,
  exact zero/false values, saved styles, position/folder preferences and Undo import.
  Clarify that full backups already contain settings and icons.
- Explicit every-display clip mode, retaining selected-display exclusions and
  per-screen positions; include newly attached screens. Downloads stays independent.
- Optional middle-click removal of only the pointed clip/stack; retain left/right
  actions, Trash/Undo and the History removal policy. Bound expanded clip menus
  to the screen and restore keyboard focus after expanding More.
- Opt-in ShareX receiver: validate local image bytes, create a durable bounded
  owned-image/receipt queue, exit without waiting for the desktop session; the
  single writer persists before acknowledgement. Durable pause, idempotent retry,
  recoverable errors, original-byte retention and background startup.
- Schema9 adds explicit screenshot origin/receipt identity, with immutable legacy
  backups. Add ShareX setup/status/destination and History source filtering.
- Core tests and Windows cross-compilation are available; Windows-native input,
  real ShareX, physical monitors and installer update remain unverified here.
  No GitHub publication. Pixel-based clipboard/ShareX reconciliation remains open.

## 0.15.0 — 2026-10-30

- Compact Downloads: 34-DIP one-line rows, 24-DIP previews, short times and full
  tooltip details; remove the checkbox column and persistent action footer.
  Keep optional Ctrl/Shift groups, direct file drags and contextual actions.
- Replace hidden click-to-latch with transient hover/click opening, prompt idle
  collapse, immediate outside-click/after-transfer dismissal and a visible Close
  action. Temporary observers dispose when compact/hidden; OLE/menu/move holds
  preserve the operation. Main dock timing/preferences stay independent.
- Stage 5a1 backup export: capture current metadata on the dispatcher, stream
  referenced owned assets/raw clipboard blobs/style icons off-thread, verify the
  full archive, then publish a new filename. Never overwrite any existing file;
  this also prevents directory aliases from bypassing source protection.
- Settings Backups exposes creation/progress/cancel. Missing/corrupt managed
  assets fail honestly; external originals remain references. Restore preview
  and conflict-safe import remain stage 5a2. Data schema remains7.

## 0.14.0 — 2026-10-30

- Chrome downloads from all Save As folders through a local MV3 companion and
  per-user native messaging host. Manual one-time extension setup; old completed
  entries still in Chrome history and new events are both included. Separate
  bounded per-profile catalogs, stale-revision rejection and pause/reconnect.
- Drag any Downloads row directly without a preliminary selection/click. Optional
  group selection remains; original files, Library and Trash are unchanged by
  outgoing downloads transfers. Existing folder mode stays available.
- A stacked clip inherits Keep after use from the target. Kept images/stacks
  protect all incoming members; unkept targets create unkept stacks. Legacy mixed
  targets normalize consistently when extended.
- Add local protocol/extension behavior checks, real Windows direct/group/cancel
  transfers, published host pipe tests and disposable Chrome for Testing coverage.
  Source preference persists separately from styles; schema 7 remains compatible.

## 0.13.0 — 2026-10-30

- Classify WebP/common raster files consistently, including existing references and
  browser virtual files. Bundle SkiaSharp 4.154.0 for WebP/alpha and scaled previews;
  preserve encoded originals and include the exact decoder/dependency licenses.
- Explicit browser image drops can resolve HTML img/srcset or a direct public image
  URL in bounded background work. Keep the link until ready, upgrade the same row,
  retain failures and never resurrect removed clips. Ordinary clipboard saves keep
  their source formats; page-only Pinterest URLs remain links.
- Center-drop clip stacks with a count/plus cue; edge drops insert separately.
  Open members, copy/drag all or split without deleting payloads. Flat per-panel
  references retain scoped windows, ordering, protection and Trash restoration.
- Reuse cached tile projection/containers and thumbnail paths; update a preview
  when its pending image completes. Batch pin movement uses an index rather than
  repeated item searches. Bound the member popup and keep grouping metadata separate
  from the Library's original clips.
- Schema 7 migrates 1–6 with immutable original bytes and validates stack structure.
  The optional Chrome companion and backup/version UI remain separate planned work.

## 0.12.0 — 2026-10-30

- Opt-in Downloads stack: separate hover capsule, recent files, persistent placement
  and native checkbox/range group transfer without cluttering the main dock.
- Resolve the redirected Windows Downloads known folder or watch one custom folder.
  Filter temporary/empty/nested files, settle fresh entries and reject active writers.
- Coalesce watcher events; keep one bounded background scan, stable rows/selections
  and shared thumbnail caching. Missing folders and watcher errors remain recoverable.
- Native FileDrop copy/drags and explicit Library save preserve source files.
  Folder-view transfers never consume Library/Trash entries or synthesize clip IDs.
- Size short expanded lists to content; keep unused native pixels click-through
  and the selection action area stable. Show an explicit held-open capsule state.
- Reuse the Library selector style and honor list-row padding through the shared
  template. Downloads preferences stay separate from appearance presets; schema 6
  and existing clip/window/clipboard data remain unchanged.

## 0.11.0 — 2026-10-29

- Compact idle Save capsule with delayed collapse, immediate hover/drop expansion
  and menu/selection/drag holds. Keep native geometry/content containers in place,
  hide unused painted content and allow real input through alpha-zero pixels.
- Saved collapse behavior and shared compact preview; presets preserve behavior,
  animations stop with motion disabled and no hover polling is introduced.
- Independent named-set windows with scoped save/membership/reorder, per-window
  display-relative layout, hide/show, closed-window restore and reconnect recovery.
- Cross-set internal Copy adds target membership while retaining source clips.
  Main/mirrored docks keep their shared active set; Library actions use the invoking
  set's context. Shared payloads/Trash/protection retain prior semantics.
- Reuse per-revision pin/item indexes across windows and reduce passive feedback
  popups. One store/session/clipboard service and thumbnail cache remain.
- Schema 6 preserves window records against old releases, migrates 1–5 and keeps
  immutable pre-upgrade bytes; no automatic history or Figma integration.


## 0.10.0 — 2026-10-29

- Reduce the resting dock to Save and clip content. Remove grip, permanent utility
  buttons and eye; use a compact right-click command menu and background double-
  click Library access. Preserve background movement and non-activating paste.
- Move dock selection entry to its menu, with contextual selected-count/Done text
  controls. Increase the content viewport to up to 12 clips.
- Library collects directly without auto-pinning: clipboard, picker and external
  drops. Newly added clips are selected immediately and expose Drag N; checkbox
  selection avoids Ctrl. Batch selection refreshes the action bar once.
- Native group drag works from selected rows or a counted footer control; internal
  dock-to-Library drops acknowledge existing clips without consuming/reimporting.
- Simplify Library header/footer; move infrequent actions into More. Compact menu
  glyph columns collapse when unused; check states remain visible.
- Plan a separate optional Send_to_Figma adapter after inspecting its actual
  queue/auth/receiver contracts. No integration or network behavior is introduced.
- Data schema remains 5; original files, format bytes, saved panels and recovery
  behavior are retained.


## 0.9.0 — 2026-10-29

- Reconcile and cache Library rows instead of rebuilding every list on a shared
  change; retain containers/selection on unchanged refresh, debounce search and
  notify selection/insertion properties without refreshing metadata. Bounded
  background availability checks replace synchronous file stats in row bindings.
- Serialize immutable autosave snapshots to an ordered background disk queue;
  drain on explicit save/quit, retain recovery/atomic replacement semantics.
- Fit fallback emoji by their full line box, inset images, correct icon-button
  padding and prevent hover growth beyond zero-gap cards. Reuse dock resources
  and remove its blurred subtree effect.
- Named panel manager: empty/current/selected captures, rename/open, ordered
  deduplicated combine keeping sources, close and Recently closed restore. One
  shared active set across mirrored docks; clip payloads remain in Library/Trash.
- Schema 5 migrates 1–4 with immutable backups and protects panel memberships
  from old builds. Clear keeps references in open/recently closed sets.
- Updated staged plan: independent set windows, content versions/backups and
  opt-in clipboard history remain separate releases.

## 0.8.0 — 2026-10-29

- Whole dock defaults to 20% idle visibility and reveals on hover/menu/transfer;
  saved 5–100% appearance control, idle preview, short interruptible fades and no
  continuous hover polling. Background opacity remains separate.
- Compact Delete/Keep/Copy/More clip menu with secondary actions on request.
  Temporary outside-click/foreground/Escape observation fixes non-activating menus
  that otherwise remain open over the same external foreground window. Observers
  detach on close; hiding/moving closes popups and only one menu remains open.
- Single-click tray toggle for enabled docks, no double-toggle on double-click,
  small Hide button and direct minimized restore. Targeted hotkeys are retained.
- Dock background Hide/Undo removal/Library menu gives quick batch recovery.
- Updated staged plan; data schema 4, clipboard payloads and original files remain
  unchanged. Named/recently closed sets and clipboard history stay separate.

## 0.7.0 — 2026-10-28

- Dispatched paste and accepted external Copy drops archive unprotected clips to
  persistent Trash. Copy, cancellation, failed input/focus and internal reorder keep
  clips. No originals or managed payload files are deleted.
- Per-clip corner keep pin and shared Library context action; protection survives
  restart and restore. Dock membership remains a separate property.
- Transient per-view select mode, Ctrl/Shift range/toggle selection, group context
  actions and one-batch deletion with a visible count/exit control.
- Native OLE internal single/group reorder, insertion line, edge scrolling and
  shared order across mirrored docks. Active session tokens prevent internal drops
  from triggering use cleanup. Library clips can be inserted into the dock.
- Schema 4 with immutable migration backups from 1/2/3; schema-3 order and monitor
  records are retained. Older releases refuse the new schema.
- Updated incremental roadmap; physical monitor feedback and named/recently closed
  sets remain separate work.

## 0.6.0 — 2026-10-27

- Emoji interface icons with installed Windows font colors; managed per-role PNG
  overrides, live preview, reset and deep-copied saved-style choices.
- Stable explicit pin order: preserve old visible ordering, append saves/re-pins
  right, leave duplicates in place. Reuse WPF buttons, virtualize long rows and
  scroll to newly added clips. Reset recycled media thumbnails correctly.
- Linked monitor dock preview: selected-screen mirroring, separate positions and
  visibility, shared data, screen map, native physical placement/local DIP offsets,
  reconnect fallback, routed shortcuts and tray show/hide-all. Library reattaches
  to the invoking dock without retaining old event subscriptions.
- Dedicated process command HWND keeps tray/hotkeys independent of dock lifetime.
  Debounce display/resume events and skip unchanged appearance resources.
- Schema 3 migration from 1/2 with immutable pre-upgrade metadata backup; previous
  builds refuse the new schema. No original-file or clipboard payload conversion.
- Updated staged roadmap. Physical mixed-DPI hardware acceptance remains open;
  named/recently closed panels, version/backup UI and history are separate stages.

## 0.5.0 — 2026-10-27

- Replace mixed retro/emoji toolbar and clip glyphs with one flat vector icon family.
- Add clip-scoped context menus in dock and Library, including persistent Trash and restore actions.
- Add background Windows video thumbnails, visible fallback glyphs and a shared file-change-aware cache.
- Add explicit muted video playback, pause/seek/time, codec/open timeout fallback and resource release on close.
- Publish a staged roadmap separating everyday actions/media from two-monitor mirroring and later panel sets/history.


## 0.4.0 — 2026-10-27

- Match WeavyClips dock structure: colored floppy Save, gear Settings, three-line Library, then clip icons; render the same DockStrip in Settings live preview.
- Add original app/installer/tray icon and grouped compact Settings with appearance controls.
- Stop synthesizing TXT/URL files for text/link copy or drag. Preserve original file references.
- Persist native HGLOBAL clipboard formats and restore bytes for Copy/click-paste, including HTML/RTF and opaque registered formats; report partial app-bound captures.
- Add persistent Trash, recovery after restart, editable clip names/groups and filtering.
- Migrate schema 1 to 2 with preserved backup and older-version refusal protection.
- Test upgrade from the released 0.3.1 installer, one app registration, previous directory and retained user data.


## 0.3.1 — 2026-10-27

- Keep Settings background and foreground aligned during live theme changes; verify the actual dark surface and render its preset menu.

## 0.3.0 — 2026-10-27

- Move dock and Library from empty backgrounds while preserving interactive controls and card transfers.
- Anchor Library to the dock; manual movement detaches and the link button reattaches it.
- Replace Save text and scattered icons with a consistent centered vector icon system.
- Add four built-in styles, named saved presets, independent palettes, custom RGB backgrounds/accent and compact section navigation in Settings.
- Add bounded interaction/new-pin/reveal animations with Windows and app motion preferences.
- Preserve schema-1 data, explicit zero preferences, window placement and behavior when applying styles.
- Exercise native background movement/focus, placement, style application and persistence in Windows/core checks.


## 0.2.0 — 2026-10-27

- Add non-activating floating dock with clipboard save, quick pins and copy-only drag-out.
- Keep Library separate; share one session for saves, settings and removal/undo.
- Request click-paste into a validated previous app; retain clipboard on fallback, reject changed targets and avoid automatic paste retries.
- Add dock appearance controls, bounded overflow, native receiver/focus tests and published-app startup checks.
- Preserve existing data and issued 0.1.x packages.

## 0.1.1 — 2026-10-27

- Add a visible search hint and explicit theme backgrounds for shelf/settings surfaces.
- Stabilize drop highlighting across child controls and avoid dragging from empty space.
- Correct the Alt+F4 setting label and WPF capture backgrounds.
- Skip publication from superseded commits; retain already-issued 0.1.0 assets.

## 0.1.0 — 2026-10-27

- Original C#/.NET 10 WPF Windows shelf with a separate reusable core.
- Native multi-format input/output, copy-only transfers and persistent cards.
- Multi-selection, search, pinning, preview, undo removal, tray and hotkey.
- Atomic saving, backup recovery, appearance and bounded copyable diagnostics.
- Windows checks, WPF renders, installer/portable packaging and preview releases.
