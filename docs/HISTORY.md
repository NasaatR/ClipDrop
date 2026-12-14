# ClipDrop Release History

Detailed version-by-version notes moved from [README.md](../README.md). See also [CHANGELOG.md](../CHANGELOG.md).

## New in 4.7 Preview

- Restored the 30 colored frosted-glass PNG icons (electric-blue Save floppy/bookmark, bright-orange Downloads arrow/folder, red-lit Keep pushpin, and full-color role artwork), colored `ClipDrop.ico`, and full-color Windows shell & custom PNG icons as the default.
- Kept the 30 monochrome vector line icons as an instant 1-click optional set in **Settings → Icons → Built-in set** (`Color glass` / `Line (monochrome)`), persisted in appearance presets, defaults, and portable snapshots while window chrome stays strictly neutral monochrome.
- Fixed Chrome MV3 popup AutoResize clamping to 320 px on initial 25×25 / 100×100 bootstrap frames.

## New in 4.6 Preview

- The native host checks UTF-8 frames and confirms the saved revision. The companion retries busy hosts and shows pending or incomplete syncs. Site sharing is off until you enable it.
- In **Settings → Naming & Routing** choose an image folder and a rule such as `{domain}_{date}_{name}`. Enable copying and share site names in Chrome. New matching images are copied with their original extension. Existing files are kept.
- **Capture**, **Hotkeys** and **Export & Import** group the main workflows. Review a snapshot, then merge or replace. A portable snapshot keeps this PC’s folder, monitor and routing settings. A full export can contain paths and domain names.
- In the Library press **Ctrl+,** for Settings, **Ctrl+Shift+P** for a preview, or **Alt+Right** for row actions. Status, format and destination badges use color. The interface stays neutral and thumbnails keep the original colors.

## New in 4.5 Preview

Library caches group choices and ordered tabs while you type. File path matches,
live counts and an immediate quick-paste refresh keep results in sync. Switches
and buttons settle when motion is disabled. The Chrome popup retains keyboard
focus across syncs, distinguishes recent matches from the catalog total and
validates settings before import. A standalone companion ZIP shares the desktop
payload. The host test supports both Windows PowerShell 5.1 and PowerShell 7.
See [Round 2](../ASTRA_CHANGES_R2.md) for the source overlay and verification.

## New in 4.4 Preview

Astra Round 1 hardens every layer of ClipDrop: Midnight (`#080808`), custom
colors, shell icons, custom PNG icons, and Chrome companion styles enforce
strict `R=G=B` monochrome (preserving saved RGB values on export) with 28 vector
line icons (+2 variants) and a neutral `ClipDrop.ico`; `Shortcuts.Read` and
`KeyboardEvent.code` unify RU/EN shortcuts including `Ctrl+Shift+C`/`Ctrl+Shift+V`
snapshot copy/review and profile-only Chrome import diffs; `WindowPlacement`
coalesces per-monitor DPI changes and fits short work areas; `SnapshotJson`
enforces strict UTF-8 and duplicate-key rejection; `VirtualFileReader` streams
via 64 KiB buffers with rollback; `BrowserHost` + `BrowserDownloads` enforce
512 KiB caps, 15s pipe timeouts, named mutexes, and drive-qualified paths; and
NSIS/portable packaging adds setup locks, PerMonitorV2 DPI, and literal
uninstall manifests.

## New in 4.3 Preview

Wave 5 release-lock polish closes remaining privacy, snapshot-cap, and
extension focus edge cases: `Diagnostics.Sanitize` redacts real user-profile and
`%USERPROFILE%` subpaths to `[path]` without leaking relative filenames,
`SettingsBundle.MergeSavedStyles` prioritizes incoming `IsDefault` slots over
non-default candidates at the 20-preset cap, `SettingsNavigation` `Ctrl+F`
normalizes `Key.System` and ignores AltGr combinations, and the Chrome companion
popup (`popup.mjs`) adds `Shift+Enter` error guards, exact JSON editor trigger
focus return across `Copy settings` / `Apply JSON`, and storage-error feedback.

## New in 4.2 Preview

Wave 4 completion polish hardens edge-case keyboard focus and snapshot safety:
`SettingsTransferSection.CommitImportedPackage` and `AppearanceActions.Import`
roll back cleanly if `Paste & set default` hits the 20-preset cap without an
`IsDefault` slot, `Alt+1`–`Alt+4` switches Library tabs directly while
`SearchBox` stays focused, `SettingsWindow` normalizes IME/system hotkeys and
returns focus from `Find settings` results on `Escape`, `DownloadsWindow` menus
advertise `Ctrl+A`, `Shift+Enter`, and `Ctrl+Shift+C`, and the Chrome popup
avoids intercepting `Enter` on focused row action buttons.

## New in 4.1 Preview

Wave 4 focuses on power-user workflows, cross-tool keyboard consistency, and
diagnostic/snapshot reliability: Library adds `Ctrl+K` (keep), `Ctrl+P` (pin),
`Ctrl+Shift+N` (save as panel), `Ctrl+Shift+F` + contextual `To Figma`,
`Alt+1`–`Alt+4` filter tabs, an inline `×` clear button, and filtered
`matched / total` counts; Windows `DownloadsWindow` gains `Ctrl+A`, `Ctrl+Shift+C`,
and `Shift+Enter`; the Chrome companion binds `/` / `Ctrl+F` / `Ctrl+C` via
layout-independent `KeyboardEvent.code` for Russian/non-US layouts plus
`Home`/`End` row navigation; `Settings → Backups` adds **`Paste & set default`**
and optional saved-style merging; `ColorFieldControl` clears stale inline error
banners on reset/sync; and `Settings → App` gains sanitized runtime context plus
**`Export diagnostics…`** (TXT) and a busy-clipboard fallback dialog.

## New in 4.0 Preview

Wave 3 refines performance, lifecycle safety, accessibility, and narrow reflow
across both the Windows WPF shell and Chrome companion: Library filter chips wrap
cleanly at `320 px` without truncating `All groups`, list checkboxes and the
inline `N modified` badge meet `24×24` target bounds, menu focus borders meet
`>= 3:1` contrast, active filters and color formats expose screen-reader state,
`DownloadRowView` and `SettingsWindow` tear down listeners cleanly, thumbnail and
shell icon caches evict selectively instead of clearing wholesale, and the Chrome
popup adds Windows High Contrast (`forced-colors`) support and race-safe saves.

## New in 3.9 Preview

Wave 2 adds `Ctrl+1`–`Ctrl+9` quick-paste straight from Library search,
`Ctrl+Shift+C` plain-text/path copy, seamless `ArrowDown`/`ArrowUp` focus flow,
single-stop `Tab` + arrow navigation on segmented controls, an inline
`N modified` filter chip, pre-flight `current → incoming` diffs before importing
settings snapshots, `Ctrl+S` commit/save, `HEX / RGB / HSL` color parsing and
picker cycling, and a 25-item searchable Chrome companion popup with `Show in
folder` and `Paste & set default`.

## New in 3.8 Preview

Wave 1 establishes strict `R=G=B` neutral monochrome across Graphite, Paper,
DWM window chrome, themed dialogs (`ThemedDialog`), and the Chrome popup,
upgrades Settings/Display/Backup controls to segmented radio pills and square
checkboxes, adds inline HEX editing, extended numeric limits (`MotionDuration`
2000 ms, `DockMaxWidth` 3840 px), portable `ClipDrop.SettingsDefaults` export,
`Paste settings`, `Reset all settings…`, and the upgraded Chrome MV3 popup.

## New in 3.7 Preview

First GitHub release unifying ShareX intake, verified `.clipdrop.zip` clip
restoration, appearance packs, and Send to Figma delivery, verified across both
historical and recent Inno → NSIS upgrades while hardening O(n) collection hot
paths, path guards, DPI scaling, shake probe timing, and BrowserHost timeouts.

## New in 3.6 Preview

Choose Floppy disk or Bookmark in Settings → Icons → Save clipboard. Both use
blue light behind matte glass. Keep after use uses the pushpin silhouette with
red light. The Save choice travels with appearance packs and personal defaults.

Select up to 20 images in the Dock, Library, History or Downloads, then
right-click → **Send to Figma**. Set up [Send to Figma 1.3.1+](https://github.com/NasaatR/Send_to_Figma/releases/tag/v1.3.1)
and open its receiver in the editable Figma Desktop file. The receiver's
active collection is used. ClipDrop shows queued and confirmed counts and
keeps the selected clips and originals available.

## New in 3.5 Preview

Save Clipboard uses a blue-lit floppy disk. The Downloads button can use its
original down arrow or an orange folder with a down arrow. Choose under
Settings → Downloads → Choose icon. Show in Explorer is a brighter orange folder.

## New in 3.4 Preview

Save Clipboard uses a brighter open tray with blue light. Downloads uses a
brighter down arrow with orange light. The artwork remains distinct at 16 px.
The Icons settings page starts with the gallery, keeps its editing controls
visible and places pack actions below. Compact navigation uses short labels.

## New in 3.3 Preview

All 28 built-in glass icons now use one circular light source behind the
foreground glass. Save uses electric blue and Downloads uses bright orange.
A simpler inbox and stacked-tray silhouette keep the two dock actions distinct.

## New in 3.2 Preview

A set of 28 independent frosted-glass icons replaces the standard artwork in
the dock, Library, Downloads, menus and Settings. Existing custom icons still
override the bundled ones. Settings → Icons → Use default restores the artwork
for the selected role. The Windows app and tray use the new Save artwork.

## New in 3.1 Preview

Settings use a persistent sidebar, or a compact section chooser in narrow
windows. Icons have their own gallery and a sticky Paste image action. Copy or
paste an icon pack together with its appearance, or save that look as your
personal default. Full local settings backups still sit under Backups.

## New in 3.0 Preview

Figma Desktop Save waits up to 45 seconds for a fresh PNG, including delayed
clipboard rendering. It adds the image to the dock that started the capture and
enables Keep after use. Identical Figma PNGs reuse the same stored asset.

## New in 2.9 Preview

- Middle-click Save to clear the current dock. The clips stay in Library and
  other panels. The dock menu restores the original order and stacks.
- With Figma Desktop in front, click Save to copy the current selection as PNG.
  A failed or empty export leaves the dock alone. Other apps use normal clipboard save.
- The dock folds into the Save tile with rounded corners and can reverse direction
  mid-animation. Settings distinguish Save gestures from clip gestures.

## New in 2.8 Preview

**Backups → Settings only → Copy settings** copies preferences for sharing
defaults. **Copy full backup** copies the full restorable settings file.
New installations match the Dock and Downloads sizes and show five Downloads
rows with the updated hover and corner defaults. Settings retained by an
existing installation can be reset from Appearance.

## New in 2.7 Preview

In **Dock → Panel size**, set **Dock icon corners** for the tile and **Artwork corners** for the image inside it. With independent sizing, Downloads has its own tile radius. **Tray corners** in Dock layout controls the expanded backing.

In **Dock → Shake gesture**, try two quick back-and-forth movements along one line. Lower sensitivity requires longer strokes. **Test gesture** checks the current setting for six seconds without moving Dock. The compact color picker and **Live preview** switch leave more room for editing.

## New in 2.6 Preview

With **Dock → Idle behavior → Collapse when idle** enabled, only the Save tile
is visible at rest. Turn on **Dock → Panel size → Match Downloads to dock size**
to match the outer squares. Hover over Save or drag a file onto it to reveal
the drop area and pinned clips. In Settings, **Collapsed** previews the resting
sizes even if you keep the real dock expanded.

The color editor puts the saturation/brightness plane first. Click the split
swatch beside HEX to restore the opening color. Recent holds the last six colors
chosen this session. The settings group indicator follows scrolling, and
switching tabs remembers your place while the settings window stays open.

## New in 2.5 Preview

**Settings → Dock → Panel size** puts the Save button and the Downloads button
in one place. Turn on **Match Downloads to dock size** to resize both with one
slider. Turning it off restores the last separate Downloads size. Panel centers
are carried through resizing and clamped when required by the display edge.

Settings has direct group navigation and search for common English and Russian
terms. Downloads and Dock menus open their corresponding pages. Downloads shows
only the controls for the selected source. ShareX setup starts the Capture page.

Color rows show the current swatch, HEX and theme/custom state. Click to edit
with the current and opening colors, a unified palette, exact HEX, HSV and
optional RGB. Shift with arrows or a slider gives finer steps.

## New in 2.4 Preview

Reset actions use consistent square Lucide icons with named tooltips and keyboard
access. Exact-value fields accept clicks across their whole visible surface.
The wider color editor gives low saturation/brightness values more rail travel;
Shift-drag or Shift-arrow provides fine adjustment. Enter commits typed values.

Downloads → Hover feedback now controls icon/text zoom, response time, inactive
visibility, label dimming and fade duration. Dock → Idle behavior controls delay
and fade time. All visual controls join Copy appearance, named presets and reset.
Legacy presets keep their original scope and preserve newer feedback tweaks.

Dock → Shake to show recognizes accumulated horizontal or vertical strokes,
without needing the left mouse button by default. Choose the optional drag mode,
sensitivity, placement near the pointer and fullscreen pause. Three reversals
reveal the panel; a two-second cooldown prevents repeated triggers. Shake behavior
is included in settings backups, excluded from safe appearance sharing.

Find settings (Ctrl+F) jumps to actual controls without rebuilding drafts. Narrow
windows use a single destination picker. Schema12 preserves exact schema11 bytes
before its first new write. See GitHub Actions for the current native verification.

## New in 2.3 Preview

Settings uses aligned full-width rows and six logical destinations, with icons and
Library typography in Appearance and displays in Dock. WPF UI numeric fields add
precise fractional input and scoped Reset; double-click the slider rail/thumb for
the same reset. Settings reopens on its last destination.

**Custom color** opens separate hue, saturation and brightness rails with exact
values/units and inherited channel defaults. Palette presets are clearly labelled.
HEX/RGB stays optional; invalid drafts, current-preview copy and reset/preset races
are preserved. **Dock → Expand clips → Auto / Left / Right** anchors Save while
opening left near the screen's right edge. Clip order and transfer behavior remain.

Schema11 keeps an exact immutable schema10 recovery copy. Older backups/settings
remain readable. Native UI and installer checks run in the Windows workflow.

## New in 2.2 Preview

Settings → Backups → Inspect backup now offers **Restore selected clips**.
New clips go to Library, ready to pin. Conflicts and current Trash default to
keeping your version; choose Use backup or Restore from backup explicitly.
Current settings, appearance, panels and ShareX configuration are preserved.
Archived Trash and panel definitions are not imported by this selected-clip flow.
Preparation runs in the background with Cancel. Changed libraries/archives and
invalid payloads stop the operation. Exact recovery metadata is kept before an
atomic commit; **Undo restoration** is available until the library changes.
Original files and original encoded/clipboard bytes are retained. External files
remain references and need to exist at their original paths to open.

The Windows test suite includes restore UI and locking probes.

## New in 2.1 Preview

- Faster Downloads feedback: a 240ms bounded spring reaches 90% of its response
  by90ms. Filename and icon use the same reversible motion path, with one matrix
  clock per target. Neighbor dimming is quicker and adapts to palette contrast.
  Turning animations off clears text/icon/opacity clocks. Layout/hit targets stay stable.
- **Appearance → Colors** owns the Dock, Downloads, Library and menu palette.
  Choosing a shared background/accent/theme links those surfaces. Existing explicit
  overrides are kept until that edit and are grouped under one optional disclosure.
- A swatch opens the full themed visual color picker immediately. Quick presets
  and a square Paste button sit beside it. The popover offers saturation/brightness,
  hue, opening-color restore, theme reset and optional precise HEX/RGB values.
  The classic Windows color dialog and permanent HEX fields are removed.
- Color gestures update locally at a coalesced frame boundary. Copy/export/preset
  actions flush the current preview; later theme/preset changes cancel older queued
  color edits. Unfinished exact drafts survive closing/reopening their picker.
- Graphite now uses near-black **#111111**. Explicit custom colors remain intact.
- Copy appearance retains token/override values and now includes effective base
  backgrounds and accents, making continuation/default promotion unambiguous.

The owner confirmed2.0 works on their Windows machine. The new2.1 UI/picker/motion
has only cross-build/static evidence here; actual Windows interaction remains a
separate check.

## New in 2.0 Preview

- Downloads uses native Windows file associations and actual EXE/ICO/shortcut
  icons, loaded on bounded background STA workers. Extension icons are cached
  across displays; unknown associations get readable extension badges. Image and
  video thumbnails keep priority.
- Hover emphasizes the icon and filename; unselected neighboring content dims.
  Small render transforms preserve hit targets and layout, with reduced-motion
  feedback. Timestamps follow short names; folder actions reuse the trailing
  time space on hover. Tooltips are a compact name/metadata summary.
- **Settings → Appearance → Copy appearance** copies safe structured JSON with version,
  scope, units, persistence status and verified embedded PNGs. Export appearance
  is the file alternative. Paths, monitors, capture policy and clips are excluded.
- **Save preset** now includes Downloads, dock width and motion. **Restore default
  appearance** resets visual values while retaining clips, presets, connections
  and positions; **Undo appearance change** restores the previous visual state.
  Older saved styles retain their original narrower behavior.
- **Settings → Capture → ShareX → Connect screenshots folder…** receives new saved screenshots
  recursively, including monthly subfolders. There is a standard/custom-folder
  hint, a receiver test and compact status. Only images modified after connection
  are imported; handled file versions remain remembered after clip deletion.
  The direct Action remains an advanced alternative and shares the same receipt
  identity. Clipboard representations are still handled independently.
- Schema 10 preserves exact pre-upgrade bytes from schema 9. Earlier settings-only
  exports remain readable, with new folder intake disconnected by default.

See [ShareX setup](docs/SHAREX.md).
Actual Windows installation/UI, native icons and real ShareX still need execution
on Windows; cross-compilation does not establish those checks.

## New in 1.9 Preview

- Filenames in Downloads, Library and expanded stacks shorten in the middle,
  preserving the beginning, version suffix and extension. Fitting uses actual font
  width and Unicode graphemes; original names and files are unchanged.
- Downloads has clearer 13-DIP names, a narrower timestamp column and a larger
  stable folder-action target. Wrapped tooltips expose the full name/path/details.
- Downloads and expanded clip actions can copy exact file names or paths, including
  multiple selections. Shift+F10 / Menu key opens Downloads actions when focused.
- Middle-click on an expanded stack member removes just that member using the
  existing Trash/Undo policy; the quick-deletion preference is respected.
- The supplied `.exe` is a real self-contained Windows installer, built with NSIS.
  It retains the per-user app/data paths, original Windows uninstall AppId, startup
  preference, shortcuts and Chrome-host identity. It migrates an Inno1.x install
  through its known data-preserving uninstaller after requesting a normal app quit.
  Saved clips/settings are kept in the existing separate data folder.

## Included from1.8

- **Settings → Backups → Export settings** saves all preferences, saved styles and
  custom PNG icons in one `.clipdrop-settings.json`, without clips or clipboard
  payloads. Import validates the complete file and offers Undo import until
  Settings closes. The JSON includes folder paths and monitor positions; review
  it before sharing it to request different defaults. Full Create backup already
  includes all settings and custom icons alongside the library.
- **Settings → Dock → Displays → Clip panel → Duplicate on every display** keeps linked
  clip panels on all attached monitors, including newly connected ones. Selected
  displays remains available; positions and previous exclusions are retained.
- **Middle-click** removes only the pointed clip; on a dock stack it removes its
  members to Trash. Undo removal/Trash restores them. In History it follows the
  existing Remove from History command. Disable in Settings → Dock if needed.
- **Settings → Capture → ShareX** exposes the opt-in receiver and exact installed path/
  arguments. Default destination is dock + History; History only is optional.
  History's source collection selector includes **Screenshots → ShareX**.

ShareX setup: add the displayed ClipDrop executable under Task settings → Actions,
arguments `--import-sharex "$input"`, Hidden window enabled, output extension empty,
Delete input disabled, extensions `png,jpg,jpeg,webp,bmp,gif,avif,heif`. Enable Save
image to file and Perform actions only in intended screenshot workflows; retain
existing task overrides and put ClipDrop after image processors. Originals remain
untouched. The receiver exits after durable receipt; the main app persists the
clip without foreground activation. Pause also blocks closed-app intake.

Windows-native UI/input,
installer upgrade and real ShareX capture checks are still required. Clipboard
auto-save may independently retain a second representation of a screenshot;
ambiguous captures/native formats are deliberately preserved. Pixel-based
cross-path/re-encoded reconciliation remains a future step.

## Features

**Library → History** keeps saved clips visible after use, including clips now in
Trash. Search, Ctrl/Shift selection, Delete to remove selected history, drag/copy/
paste and **To panel** reuse the original payloads. **Clear…** confirms a scoped
clear; Library/panel/Trash clips remain available. Unused auto-only records are
removed from metadata; original files and exported payloads stay on disk.

Left-click **Save** creates a normal clip. Right-click appends to the last visible
clip/stack in that panel; repeated right-clicks extend the same flat collection.
The target's keep-after-use flag is inherited. Shift+right-click Save or right-
click free space opens the existing options; double-click free space opens Library.

**Auto-save clipboard** in History is optional and off by default. It captures
new copies locally while ClipDrop runs, keeps them out of the dock/All Library,
skips its own Copy/Paste and Windows-marked private content, and can be paused.
An event-driven listener coalesces rapid updates (180ms); intermediate copies
can be superseded before they are read. Busy clipboard retries are bounded.
Duplicate content is one history record with its latest capture time. There is
no automatic expiration. At the existing 5,000 active-item storage limit auto-save
pauses with a message; clear unused history to free space, then enable it again.
History and capture preferences survive restart; schema-7 source bytes are kept
in an immutable migration backup, and old backup archives still verify.


Settings now groups shared theme/background/accent colors with quick swatches,
HEX and the Windows picker. Dock/Library previews stay visible while scrolling;
narrow windows keep sliders in one wide column. Explicit surface colors are kept
until **Use shared colors everywhere** is selected. Long help is expandable.
Restore-plan checks also inventory unique owned assets/bytes without extracting.


- Delete is the final clip action, including after More expands. Dock clip menus
  anchor above the click point on their card when space permits; WPF fits them at constrained edges.
- Downloads reserves8DIP for its vertical scrollbar instead of12. The3DIP thumb
  face expands to5 on hover/drag inside a transparent8DIP grab area. The Settings
  file preview shares it; other scrollbars retain their normal sizes.
- Check restore plan re-verifies payload checksums, content identity, the current
  library snapshot and legal complete choices. A changed archive/library or a
  choice edit during IO cannot leave an obsolete successful result. Read-only
  preflight only; asset staging and recoverable restore execution remain next.

- Immediate whole-card Downloads feedback with a softly settling, critically
  damped icon response. Mid-flight reversals preserve position and velocity;
  12% scale and a1-DIP lift share one native WPF matrix clock. No added per-frame
  UI event loop, layout animation, inset wash or stripe. Reduced motion resets it.
- Inactive rows allocate no hover transforms. Same-path image revalidation keeps
  the visible preview; concurrent requests share file stats and image decoding.
  Changed/deleted files still get immediate fresh validation, with no stale TTL.
- Inspect backup now compares active clip IDs with a captured library snapshot:
  new IDs, identical metadata, changed metadata and IDs already in Trash. The
  read-only list names each differing clip and its changed metadata fields, with
  an option to include identical clips. Per-clip restore choices now preview the
  planned adds/replacements/Trash restores; actual restore execution remains next.

- Understandable releases: **1.9 Preview**, then 2.0. Native package
  version 1.9.0, display 1.9 Preview, tag v1.9 and assets ClipDrop_v1.9 are derived
  from one authority; old 0.x releases and app/data identity remain intact.
- Downloads anchors its **icon center**, independently of panel size. Move it near
  the top to open downward, or near the bottom to open upward. Newest files always
  sit at the end nearest the icon. Auto fits available space on either side.
- Subtle icon lift/scale and row tint respond to hover/focus while scrolling,
  with immediate reduced-motion/disabled-animation cleanup. No layout growth.

- A right-side **Show in Explorer** folder button appears on download-row hover or
  keyboard focus without moving the filename. Both this button and the context
  menu open the containing folder in the system default file manager; explicit
  Windows Explorer file selection is available in Settings.
- Downloads Settings has a persistent 1:1 sample above the scrolling controls,
  using the same row component as the floating panel. Row spacing (0–12, default4),
  completion-time visibility and an always-visible folder action update live.

- Drag the dock by Save as well as free space; drag Downloads by its icon or
  header actions. A short release clicks normally; a drag cancels the action.
  Clip cards and download rows continue to transfer content to other applications.
- One Downloads icon surface, a narrower 272-DIP default list, adjustable width,
  visible rows, density and icon size. Main-panel width is capped at 640 DIP by
  default with configurable overflow; it remains movable between screens.
- Settings shows one selected section at a time. Large sliders capture a drag
  anywhere on the rail, follow the pointer continuously and preview changes at a
  bounded rate. Exact numeric entry and keyboard control remain: Enter applies,
  Escape restores; invalid drafts do not overwrite saved values.
- Idle opacity fades continuously from the displayed value, including interrupted
  transitions; content fades out before compacting. Captured presses keep it open.
- Soft or Spring hover reveal with configurable 100–600 ms duration, subtle rise,
  scale/settle and smooth expansion of the dock surface; disabled/system reduced
  motion remains respected. Window geometry stays stable while revealing.
- Freely move one clip panel between screens; Settings → Dock → Displays independently
  chooses clip copies and Downloads copies. Downloads defaults to every display.
- Stable drag geometry through size changes, deferred display refresh, separate
  saved positions/visibility and one shared Downloads catalog for all copies.
- Bundled WebP previews/alpha, consistent image classification and background
  retrieval of an actual image URL supplied by an explicit browser drop.
- Clip stacks: drop at the center to combine, drop at an edge to insert separately;
  open members, drag/copy together or split without deleting clips.
- Compact Downloads: single-line rows, more visible files, direct dragging,
  optional Ctrl/Shift groups and predictable outside-click/after-transfer close.
- Verified backup export of current clips, Trash, panels, raw clipboard payloads
  and styles, streamed off-thread to a fresh archive.
- Compact idle Save capsule with immediate hover/drop expansion and click-through
  empty space; existing transparency remains adjustable separately.
- Independent named-set windows, scoped collection/order and closed-window restore
  alongside the main dock/mirrors. One shared Library and original payload store.

- Save-only resting dock, contextual utility menu and double-click Library access.
- Library-only intake, automatic selection of new clips, checkboxes and a counted
  group-drag control; no need to add everything to the dock first.
- Simpler Library navigation and selection-only action bar.

- Saved named panels: create empty, save the dock or Library selection, rename,
  switch, combine without duplicates, close and restore from Recently closed.
- Large-Library stability: cached rows, minimal collection updates, debounced
  search, bounded background availability checks and queued background autosave.
- Full-bound emoji/PNG fitting, enough toolbar padding, zero-gap-safe feedback
  and a lighter translucent dock without a blurred subtree effect.

- One-use clips: dispatched paste / accepted outgoing Copy drop moves unprotected cards
  to persistent Trash; a corner pin keeps a clip after use. Originals stay intact.
- Dock select mode from its menu, Ctrl/Shift selection, batch removal and group context menus.
- Drag inside a linked dock to reorder one clip or a selected group, with an insertion
  line and edge scrolling. Drag out to transfer. Reordering never consumes clips.
- Low-distraction dock: 20% whole-panel idle visibility by default, full on hover,
  menu or transfer. Settings → Dock changes idle visibility with a live preview.
- Compact four-row clip menu: Delete, Keep/Use once, Copy, More. Outside click,
  Escape, hiding or moving the owner dismisses it. More reveals secondary actions.
- Single left tray click shows/hides enabled docks together; double-click does not
  double-toggle. Hide/available Undo are in the dock menu, with direct minimized
  restore. Ctrl+Alt+Space keeps its per-display behavior.
- Compact non-activating dock plus resizable Library, shared state and tray access.
- Click-paste into the validated previous app; safe copy-only fallback when focus/input is unavailable.
- Drag the dock by free space or Save; short clicks retain their action. Clip cards, Library editors and resize grips keep their gestures.
- Library opens next to the dock and follows it. Drag Library to detach; its link button reattaches.
- Four appearance presets, named saved styles, independent dock/Library palettes,
  custom RGB backgrounds/accent and live preview. Existing visual values are kept on update.
- Dock button size, spacing, corner radius and background-only opacity controls.
- Fast button feedback, new-pin entrance and panel reveal; respects Windows animation settings and an app toggle.
- File/folder references, Unicode text, links, PNG/bitmap and virtual-file inputs.
- Text and links stay text/URLs: copying or dragging never manufactures TXT/URL files.
- Save clipboard retains available native memory formats (Unicode, HTML, RTF,
  PNG/DIB and opaque registered formats); Copy/click-paste restores their bytes.
  Process/owner-bound formats cannot always be persisted; partial captures are reported.
- Original files remain file references, including TXT files; file-copy intent is copy-only.
- Multi-selection, search, pinning, preview, editable names/groups and persistent Trash with restore/undo after restart.
- Emoji icons with actual Windows font colors, optional managed PNG replacements per role,
  shared live dock preview and grouped Settings. Set them in Settings → Appearance → Icons.
- New pins append at the right; duplicates stay put. Existing button instances are reused,
  with a virtualized horizontal row and wheel scrolling for longer shelves.
- Linked monitor docks (preview): Settings → Dock → Displays enables selected displays,
  shared clips, separate positions/visibility, display map, Show all / Hide all,
  reconnect fallback and singleton Library/Settings.
- Per-clip context menus in dock/Library, preserving the clicked target and multi-selection.
- Video thumbnails from Windows, plus an explicit muted player with pause/seek and an open-in-app fallback.
- Custom application/installer/tray icon.
- Dark/light themes, text size, row spacing from 0, corner radius.
- Coalesced autosave, atomic replacement, previous-save backup and corruption
  recovery without silently resetting unreadable/newer data.
- Experimental mouse-shake summon, off by default.
- Copyable diagnostics: version/environment and bounded sanitized error history,
  without recording item contents.
- Local storage; no accounts, subscription, telemetry or
  cloud sync. Only an explicit browser image drop can request an image URL.

## Saved panels and combining

The dock context menu → **Saved panels**, or Library → **Panels**, opens one manager. **New empty** starts
an empty set; **Save dock** takes the current live pin order into another set.
To save a Library selection, use **Panels** or clip **More → Save as panel…**,
then **Save selection** in the manager. The Library keeps original clips.

Select two or more open sets with Ctrl/Shift, enter a name and choose **Combine
selected**. It creates and opens a new set, keeping the source sets; first-seen
order is preserved and shared clip IDs appear once. Rename/Open work on one set.
**Close panel** puts it in **Recently closed**; **Restore & open** returns it,
including after restart. Closing the last open panel creates an empty Main.
Up to 100 open/recently closed sets are retained; nothing is silently pruned.

Mirrored docks share the active set. Membership/order is separate per set, while
payloads and Trash remain shared: deleting or consuming an unprotected clip
removes it from every visible set until restored. Use the corner keep pin for
repeated use. **Clear** preserves clips belonging to any open or closed saved set.
Choose **Open window** for a separate floating dock for that set; **Use in dock**
switches the main dock/mirrors. One window per set, up to 12 open. Windows display
their set name; Save/drop and membership/order actions affect that set. Internal
cross-set drops add target membership while retaining source clips.

Dock menu → **Close window** keeps its saved set and position. **Recently closed →
Restore window** returns that window without switching the main dock. Hide keeps
it open; tray Show/Hide all includes it. Drag independent windows across displays;
temporary missing-display placement preserves the original layout for reconnect.

## Collect directly in Library

Drop into Library, use **Add files**, or save its clipboard with Save / Ctrl+V.
These new clips stay in Library instead of filling the active dock. New captures
are selected immediately; **Drag N** transfers them together. Check/uncheck rows
to adjust the group without holding Ctrl. Dragging any selected row also works.
Infrequent actions are in the header **More** and selection **More** menus.

Dock Save/drop still adds to the active dock. Re-saving a duplicate into Library
does not unpin an existing dock clip. Dropping your dock clips back into Library
acknowledges that they are already saved; it does not consume or reimport them.
Clipboard formats, copy-only original file references, protection and recoverable
use cleanup are the same from either surface.

## Browser images and WebP

Local and virtual image files use one extension classification and preview path.
WebP decoding and alpha support are bundled through SkiaSharp, including scaled
thumbnails; no separate WebP codec installation is required. Existing saved WebP
file references are reclassified on load. PNG/JPEG/GIF/BMP/TIFF/ICO keep their
existing decoding path; AVIF/HEIF and uncommon formats still depend on available
decoders. Previews show one frame; this is not animated-image playback. Missing or
undecodable originals keep a visible fallback and can still transfer as files.

For a browser drop, image bytes/files take priority. If the browser supplies an
HTML `img`/`srcset` source or a direct raster-image URL, ClipDrop saves a link first,
then retrieves the actual public image in the background and upgrades the same
card. It preserves original encoded bytes and exposes normal image formats when
copying. Removing the pending card prevents a late result from resurrecting it.
Unavailable/authenticated images keep their link and report the failure.

**Settings → Dock → Fetch image URLs on drop** controls this behavior, default on.
It applies to explicit drops; saving an ordinary clipboard item keeps its original
formats. Requests have bounded bytes/pixels, two workers, a short queue, timeout
and redirects; they do not use browser cookies, proxy credentials or private/local
addresses. A source image may still require access that a standalone app lacks.

A Pinterest pin-page URL alone does not identify its underlying image. That drop
remains a link; use the browser's **Copy image** or save/drop the actual file.
A Chrome image context-menu/optional hover companion is planned as a separate
image delivery feature. The current companion handles Chrome downloads only;
native messaging registration is included with the Windows installer.
Actual Pinterest/Reddit browser execution remains a manual compatibility check;
the native checks exercise representative OLE/HTML payloads and HTTP outcomes.

## Clip stacks inside a panel

Drop onto the **center** of a clip to combine it into one counted stack. The plus
highlight marks that target. Drop at the **left/right edge** or between cards to
insert separately, with the usual line cue. New saves still append on the right.
This is separate from **Saved panels → Combine selected**, which combines sets.

Click a stack to open its members; clicking a member uses that clip. Drag the stack
to transfer all live members, or use **Copy all**. **Split stack** is available in
the opened list or right-click → More; it restores separate cards without deleting
payloads. The popup bounds its member list; large stacks also link to Library.
Library continues to show the original individual clips.

Stacks are flat per-panel references, not nested files or duplicate assets. Saved
panel snapshots/combines copy their structure without sharing mutable group IDs.
New members inherit the drop target’s **Keep after use** state. A kept target
creates/extends a kept stack; an unkept target creates an unkept stack. Existing
mixed target stacks with any kept member are normalized to kept. Protection is
shared with the underlying clip in other panels. Normal use-to-Trash behavior
applies per member after explicit protection changes; Trash restoration
returns the same stack/order. An edge move of an individual member from Library
can separate it from its stack; moving the whole stack keeps its structure.

## Downloads stack

The icon center stays fixed when width, row count, density or spacing changes.
Drag the icon near the top of a screen to open down; near the bottom it opens up.
**Settings → Downloads → List opens** chooses Auto, Above or Below (space limits
can override the preference). Newest files remain adjacent to the icon in both
orientations; opening starts there. Arrivals follow that edge while you are there,
and keep your place when browsing older files or holding the scrollbar. Preview
has its own **Preview icon at top** toggle. Saved positions migrate from old window
offsets without changing file data; reset and display selection include anchors.


Shift+right-click Save, or right-click free dock space → **Downloads**, or use the tray's **Downloads**
command. One icon appears near the bottom-right of every attached display by
default. **Settings → Dock → Displays → Downloads on every display** turns duplication
off for one freely movable window. Clip-panel duplication is a separate choice.
Copies share the catalog but keep separate selection, position and visibility.
Hover or click the capsule to reveal the recent files; it never latches the list
open. The list closes promptly when the pointer leaves, immediately on an outside
click, **Close**, or after a transfer/action. Menus, an actual drag and window
movement hold it open. Downloads has its own transient behavior even if main-dock
collapse is disabled. Its capsule remains available; blank space passes clicks
through. Drag the icon itself, a header action, or free background to move it;
a drag never also clicks. Files retain their normal outgoing drag. The list
defaults to **272 DIP** wide and ten visible rows. **Settings → Downloads**
changes width (220–480), rows (4–20), row height (28–52) and icon size (32–64),
plus spacing (0–12), completion-time visibility and an always-visible folder action.
The layout reset preserves source, display modes and file-manager preference. Every
copy updates live and fits its own work area. A pinned synthetic sample stays
visible while controls scroll or the floating panel is hidden. It shows 1–3 rows
at actual size plus the configured full geometry/row limit, without reading your
files or launching applications.

Default rows are **34 DIP** with a **4-DIP gap**, a 24-DIP preview, filename and
optional short completion time. A reserved right-side folder action appears on
hover/focus, so names do not shift. Its icon can be replaced in Settings → Icons.
The normal-sized window fits at least ten rows; scroll to older files. Full path,
size and timestamp are in the tooltip. There is no checkbox column or permanent
bottom action bar. The list reuses unchanged rows and the shared thumbnail cache.

Drag any file row directly to another app: no preliminary click or selection.
For a group, click then Ctrl/Shift-click other rows and drag a selected row.
Right-click the capsule → **Select all** also works without selection widgets.
Dragging an unselected row transfers only that row. Double-click opens a file;
right-click offers **Copy**, **Save to Library**, **Open** and **Show in Explorer**.
**Show in Explorer** opens the parent folder through the configured Windows folder
handler, including File Pilot when registered for folder opening. It does not run
the downloaded file. Third-party file selection has no generic shell contract;
choose **Windows Explorer · select file** in Settings → Downloads if needed.
ClipDrop does not change system associations.

Copy keeps native file clipboard formats, and Save adds Library references without
pinning. Originals remain in place. Downloads never applies clip-use Trash cleanup.

**Chrome · all save locations** is the default source. Connect once:

1. In **Settings → Downloads**, choose **Connect Chrome**. It registers the local
   connector and opens the extension folder plus a setup guide.
2. In Google Chrome open `chrome://extensions`, enable **Developer mode**, choose
   **Load unpacked**, and select the opened `chrome` folder.
3. Open the **ClipDrop Downloads** extension popup and choose **Sync now**.
   Repeat in each Chrome profile you use. No Web Store account/subscription needed.

The Windows installer includes/registers the native host for the current user;
portable users use **Connect Chrome**, also after moving the app. The extension
must be loaded manually. Keep its folder in place and reload it after updating.
The Chrome companion files are included in the installed `browser/chrome` folder.

The companion reads Chrome's completed-download list, including downloads made
before connecting when they remain in Chrome history, across any Save As folder.
It sends only local paths and completion times, never page contents, URLs or
cookies. Each connected profile sends up to 200 recent completed entries; the
floating list shows the newest 40 currently available paths across up to 16
profiles. Order follows browser completion time, not filesystem timestamps.
Incognito, interrupted/unfinished and blocked downloads are omitted; completed
zero-byte files are supported. Removing Chrome history entries updates the list;
renaming/moving originals outside Chrome makes their old paths unavailable.

Events update a small atomic local catalog even when ClipDrop is closed; a
five-minute extension alarm reconciles missed events, and **Sync now** retries
immediately. ClipDrop refreshes off-thread from catalog changes and hover; it does
not scan all drives or open/copy Chrome's History database. Pause sharing in the
popup to clear that profile's local catalog after acknowledgement. Removing the
extension stops updates; the last received catalog stays in `browser-downloads`
inside the data folder until cleared. No automatic Library import occurs.

**One watched folder** remains available in **Settings → Downloads**. Choosing a
folder or **Use Windows Downloads** switches to it; existing custom-folder
preferences survive upgrade. This mode watches only that folder, showing up to 40
recent nonempty ready files, omitting temporary/nested/hidden/reparse entries and
active writers. It cannot identify Chrome downloads saved elsewhere. Hover or
**Refresh** retries unavailable files/folders. Closing the Downloads view stops
its watchers; the separately enabled Chrome extension continues sharing locally.
Position, source and global show/hide survive restart, independently of styles.

## Backup export and inspection

**Settings → Backups → Create backup** creates a `.clipdrop.zip` archive of the
current UI snapshot, including unsaved metadata, clips, Trash, saved panels/windows,
raw clipboard payloads, owned images/virtual files and current/saved-style PNGs.
External originals remain path references: they are not copied into the archive.
Disposable Chrome catalogs and unreferenced caches are excluded.

Choose a new filename outside the data folder. Export never overwrites an existing
file; default names include seconds. Streaming and checksum verification run in
the background. **Cancel** or closing Settings abandons the temporary archive.
Completion is reported only after the finished archive passes path, membership,
length and SHA256 checks and is published. A failure keeps source data untouched.

**Inspect backup** verifies an existing archive in the background and shows clip,
Trash, panel and managed-asset counts. It also compares active clip IDs with the
library snapshot captured at check start: new, identical recorded metadata, changed
metadata or already in Trash. The compact list shows differing clips and changed
fields; **Include identical** reveals matching entries. Session-only choices
preview Add/Skip, Keep current/Use backup and Leave in Trash/Restore actions.
Conflicts default to keeping current data. Changing filters preserves choices;
reinspection resets them. This is a preview only, with no Apply/Restore execution.
**Check restore plan** repeats archive verification against the captured content
identity, checks the latest library snapshot and validates every chosen action.
Changes during checking discard the result; inspect again after archive/library
changes. This is read-only preflight, not permission for a later unchecked write.
It does not extract files or change the library. Cancel or closing Settings stops the check.

This stage provides export and read-only inspection. Conflict-safe restore and
import/merge are the next separate increment. Format 1 supports up to 512 MiB per
managed asset, 8 GiB total payload, 50,000 metadata/payload entries and 64 MiB
of ZIP directory metadata. Directory bounds are checked before entry allocation.

## Visibility and compact actions

By default the dock becomes a small Save capsule after the pointer leaves, while
fading to **20% visibility**. Hover expands immediately; supported drops, menus,
selection and movement hold it open. Blank space beside the capsule passes input
to other apps, and Save stays at the same position.
Menus and transfers keep it visible. **Settings → Dock → Idle visibility** controls
this (5–100%); **Preview idle visibility** shows it in Settings.
**Settings → Dock → Collapse when idle** can keep the whole row visible.
**Preview compact state** shows the actual capsule; appearance presets preserve
the collapse preference. **Opacity** remains
background-only. The dock menu → **Hide dock** fully hides it; one tray click restores it.
A minimized dock also restores directly. **Ctrl+Alt+Space** toggles the target screen.

Right-click a clip for Delete, Keep/Use once, Copy and More. Advanced actions expand
only when requested. Outside click and Esc close the menu. Right-click a free
area or Save for Library, saved panels, selection, settings and Hide; **Undo removal**
appears when Trash has entries. Undo returns the last deletion batch.

## Temporary clips and selection

- Click a clip to paste. A dispatched request moves it into Trash; click its corner
  pin first to keep it after use. The pin appears on hover and stays visible when on.
- Copy, a failed/cancelled transfer and clipboard-only fallback keep the clip.
- Dock menu → **Select clips** enters selection mode: plain clicks toggle clips. Ctrl toggles
  individual members and Shift selects a range. Use the selected-count menu → Delete to remove
  the group; **Done** returns to click-paste. Right-click acts on the group.
- Drag a clip/group inside a dock to change its position; the line shows where it
  will land. All linked docks share the order. An external accepted drop sends
  unprotected members to Trash. Use Esc during dragging to cancel.
- Manual deletion can remove a kept clip too. **Library → Trash → Restore** or
  Ctrl+Z in Library recovers a batch, including after restart, with protection intact.

## Shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+Space | Show/hide dock on the external app’s display, pointer fallback |
| Ctrl+Alt+L | Open Library |
| Enter | Paste Library selection into previous app |
| Ctrl+V / Ctrl+C | Paste into shelf / copy selection, outside text fields |
| Ctrl+O / Ctrl+F | Add files / search |
| Ctrl+A | Select visible cards |
| Space / double-click | Preview / open |
| Delete / Ctrl+Z | Remove cards / undo removal |
| Escape | Clear search, then hide |

Click the tray icon once to show/hide enabled docks. Double-click performs one toggle. Its menu opens Library/Settings and provides **Show all docks**, **Hide all docks** and **Quit ClipDrop**.
Shortcut conflicts are reported; tray access still works.

## Compatibility and limits

Target: Windows x64, primarily Windows 11. The installer accepts Windows 10
1809+, but Windows 10 is not manually verified; supported editions also depend
on Microsoft's .NET support policy. No macOS/Linux build.

This is a functional foundation preview. The destination must accept a provided
format. A dropped HTML image source/direct raster URL can be fetched from a public
server in the background; a page-only URL or inaccessible image remains a link.
Browser cookies are not reused. Bitmap-only sources may already have lost alpha.
Internal Photoshop layers / Figma nodes are not kept as editable objects.
Elevated apps, secure desktops and exclusive fullscreen have Windows restrictions.
Automatic edge docking, content-version editing and backup
import UI are not included. Shake can also trigger
during left-button text selection or window movement.

PNG/bitmap/virtual imports and inline image output: 64 MB. Decoded images:
64 megapixels. Up to 64 virtual files/drop and 5,000 cards. Ordinary large files
transfer by path without full copies. Mixed selections offer the original file paths and text representations; the
target chooses what it accepts. Copy a single saved clipboard item to retain
all its source formats. Native snapshots are bounded to 128 formats / 64 MB.

Data lives at `%LOCALAPPDATA%\NasaatR\ClipDrop`. `shelf.json` is current metadata;
`shelf.json.bak` is the previous save. Assets/exports remain on disk so delayed
readers and clipboard payloads stay valid. No automatic cache reclamation yet.
Original references break if files move. Uninstall preserves this data folder.
To delete ClipDrop data, quit and remove that folder; external originals remain.
Back it up before manual modifications.

The installer upgrades the existing per-user installation using its permanent AppId and previous directory; no uninstall is needed. Quit from the tray before updating. Portable ZIPs are extracted separately. No automatic
updater or signing service is configured.

## Build and verification

On Windows with .NET 10 SDK:

```powershell
node --test tests/browser/downloads.test.mjs
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
dotnet run --project src/ClipDrop.Windows
```

`scripts/package.ps1` uses Python 3 and NSIS 3. Actions runs core/recovery and
Windows/native clipboard checks, renders dark/light/narrow/open-settings WPF
views, builds the self-contained installer and smoke-tests silent
installation/uninstallation before creating a new preview release. Check the
[actual workflow result](https://github.com/NasaatR/ClipDrop/actions).
Native tests verify native format bytes through restart, text without file output, persistent Trash, group editing, the live preview, and drag dock backgrounds without activation, exercise attached/detached Library placement and style save/restore, and deliver a physical dock click into a separate Windows editor process.
A separate disposable Chrome for Testing verifies an actual custom-folder WebP
download through the published native messaging host. These checks do not automate
Pinterest/Reddit page drags or Photoshop/Figma applications. The dock reports
"Paste requested" because input submission cannot prove that every app consumed
the content. The request archives one-use clips into recoverable Trash. OLE cleanup
uses the target’s Copy acknowledgement; it does not delete source files. It leaves the clipboard ready for manual Ctrl+V and never restores it
on a short timer. Ctrl+Alt+L provides a keyboard-accessible Library alternative.

Metadata schema 15 migrates older libraries and keeps an immutable `shelf.json.schema-<old>-before-v15.bak` before the first write. Old releases refuse newer metadata instead of resetting it.

Core owns models/persistence; Windows owns WPF and native adapters. Add transfer
formats in TransferService, not card UI handlers. Do not delete originals or time-delete exported payloads. Accepted transfers archive
unprotected clip references to recoverable Trash; internal/cancelled drags keep them.
Research and manual acceptance: [foundation notes](docs/FOUNDATION.md).
Incremental stages and the two-monitor mirror design: [roadmap](docs/ROADMAP.md).
Monitor mirroring is a preview. Native window checks and simulated topologies pass
through CI; physical mixed-DPI dual-monitor, sleep/reconnect testing remains open.
In **Settings → Dock → Displays**, choose **One movable panel** to drag the main dock
freely between displays; the destination and offset are saved on release.
**Duplicate on selected displays** shows shared clips in separate per-screen
copies; each copy moves within its screen. Per-screen opt-outs survive changing
mode. Independent named-set windows remain individually movable. Downloads
duplication defaults on, independently of clip mode. Show all / Hide all includes
every copy, including saved visibility for disconnected displays. Up to 64 layout
records per surface are retained; additional screens use reachable temporary
positions without erasing older records. Their live positions survive refresh
but are not added to the full persistent record list.
Backup/version UI and an optional Send to Figma image adapter remain planned;
the latter is not enabled in this release. PNG icons: ≤5 MB, ≤2048 × 2048;
managed copies render at bounded size. A missing custom PNG falls back to the bundled glass icon.
Video frames/playback depend on installed Windows providers/codecs. No FFmpeg or codec installer is bundled.

MIT · Maintained at <https://github.com/NasaatR/ClipDrop>.
