# ClipDrop — incremental delivery plan

Updated 2026-10-31. Windows first. Each stage ends with a runnable installer,
portable package, targeted checks and user feedback before expanding its scope.
Main is the working branch. This plan supersedes the older future-stage lists
in FOUNDATION.md; those sections also document historical releases.

| Stage | Scope | Boundary |
| --- | --- | --- |
| 1 · Daily actions | Per-clip actions, modern compact surfaces | Delivered in 0.5; emoji/PNG revised in 0.6 |
| 2 · Basic video | Background video thumbnails, explicit Play/Pause, seek, muted start, open-in-app fallback | Delivered in 0.5 |
| 3a · Icons and linked monitors | Emoji/PNG roles, append-right pins, one linked dock per selected screen | 0.6 preview; automated acceptance below |
| 3c · Temporary shelf workflow | Use → Trash, keep-after-use pin, selection/batch removal, drag reorder | Delivered in 0.7 |
| 3d · Low-distraction daily use | Idle visibility, compact/dismissible menus, single-click tray, hide/restore and quick undo | Delivered in 0.8 |
| 3e · Responsiveness | Stable Library rows, bounded background file checks, background autosave, fitted icons | Delivered in 0.9 |
| 3f · Collect and transfer | Save-only dock, contextual commands, direct Library intake, checkbox selection and group drag | Delivered in 0.10 |
| 3g · Compact idle state | Save capsule, immediate hover/drop expansion, click-through empty area and preview | Delivered in 0.11 |
| 3b · Monitor stabilization | Movable single dock, independent Downloads copies, native gesture/topology checks | Delivered in 0.16; physical mixed-DPI/sleep gate remains open |
| 4a · Saved panels | Create/name/switch, save selection, combine sets, close/restore | Delivered in 0.9 |
| 4b · Independent views | Simultaneous windows showing different sets, positions and closed-window recovery | Delivered in 0.11 |
| 4c · Downloads stack | Separate hover capsule, recent ready files, native group transfers and explicit Library save | Delivered in 0.12 |
| 4d · Images and clip stacks | WebP decoding, browser image source intake, center-stack/edge-insert gestures and recovery | Delivered in 0.13 |
| 4e · Chrome downloads and consistent Keep | All save folders through an optional companion, direct row drag and target-owned protection | Delivered in 0.14 |
| 4f · Compact Downloads | Dense one-line rows, contextual actions and reliable transient dismissal | Delivered in 0.15 |
| 5a1 · Backup export | Current metadata and referenced payloads, streamed and verified to a fresh archive | Delivered in 0.15 |
| 5a2a · Backup inspection | Read-only integrity and archive summary | Delivered in 0.18 |
| 5a2b · Backup restore | Conflict preview, safe import/merge and recovery boundaries | Next separate increment |
| 5 · Library depth | Content editing/version restore, backup export/import, explicit cache cleanup | Separate changes with migration/recovery checks |
| 6 · Clipboard history | Saved/used History, opt-in capture/pause, Windows private-format exclusions, deduplication, selected/scoped clear | Delivered in1.7; per-app exclusions remain a later extension |
| 7 · Send to Figma | Optional local image delivery through the existing helper/receiver | Planned; no integration in 0.14 |

## Stage 1: complete daily actions

Use the WeavyClips interaction principles with a consistent current visual
language: emoji by user request in 0.6, optional per-role PNG replacements, restrained
surfaces and visible hover/focus. Keep existing themes,
custom palettes, saved styles and the shared live preview.

Right-click acts on the clicked clip. Right-clicking an unselected Library row
selects it; right-clicking a selected row keeps the multi-selection. Menu actions
capture that selection, so later focus changes cannot delete or paste a different
item. Include Copy, Paste, plain text, Preview, Open in app, Show in Explorer,
Pin/Unpin, Rename/group and Move to Trash; Trash offers Restore. Actions never
remove originals. Closing a menu or right-clicking a pin must not trigger paste.
Keyboard menus remain available in Library. Do not add modal confirmation to
reversible removal; recovery is in persistent Trash.

Acceptance: real mouse right-click on dock/Library; correct target and selection;
copy/paste without TXT conversion; remove/restore only the requested clip;
keyboard/focus, light/dark menus, narrow Library and existing saves intact.

## Stage 2: basic video preview

Identify videos by file type while retaining their original file representation.
Request native Windows thumbnail providers off the dispatcher, with bounded
workers/queue, request timeout, a frozen bitmap cache and file-change invalidation.
Keep an emoji video symbol if no frame is available. Image decode failures also
keep a visible fallback. Use the same preview pipeline in dock and Library.

Space, double-click or Preview opens a player. Playback starts only on Play,
muted; expose pause, position/duration and seeking. Closing/hiding stops playback
and releases the file. Missing files, unsupported codecs and stalled opening have
an explicit fallback to the user's default app. No transcoding, codec installer,
FFmpeg bundle, network download, hover playback or rewrite of originals.

Acceptance: a synthetic MP4 fixture exercises native thumbnail/playback when the
Windows runner provides them; otherwise require a bounded, visible fallback.
Verify original file bytes, no autoplay, close/release and missing/invalid input.
Codec-specific compatibility remains manual. Background provider timeouts must
not replace hung workers with unlimited new threads.

## Stage 3a: icons, stable order and two-monitor mirror — 0.6 preview

**Product choice:** a mirrored dock shows the same pinned clips on both screens.
Saving/removing/pinning on either screen updates both. This is a shared shelf,
not two separately saved libraries. Independent named panel contents belong to
stage 4, so the two behaviors are not mixed.

Delivered implementation:

- Emoji defaults in toolbar, menus and file/card fallbacks. System font COLR/CPAL
  layers provide colors without bundling fonts or artwork. Missing layers use the
  system text glyph. Settings → Icons selects each role, imports a bounded PNG,
  previews it live or resets to emoji. Managed copies survive source moves;
  saved styles deep-copy choices. Native app/tray/install ICO remains Windows branding.
- Explicit pin order: preserve existing visual order on migration, append new saves
  and re-pins on the right, deduplicate without reordering. A virtualized horizontal
  row keeps existing button instances and scrolls to newly appended pins.
- The following boundaries are implemented; physical hardware acceptance remains
  open for the preview, rather than being inferred from simulated topologies:


- Add a DockCoordinator that owns view instances and display assignments. Keep
  exactly one ShelfSession/StateStore, clipboard service, foreground tracker,
  thumbnail cache, tray and hotkey registration in the process.
- Default remains one dock. Settings adds selected-screen mirroring with screen
  labels and previews; users explicitly enable the second view.
- Each view stores its own position, visibility and screen identity. Migrate the
  existing DockLeft/Top into the primary record. Use stable display identity and
  work-area-relative placement, not a monitor list index.
- One Library and one Settings window remain. Library attaches to the most
  recently invoked dock; detach subscriptions from the previous anchor before
  attaching another one. Manual Library movement still detaches it.
- The global shortcut toggles the dock for the active external app's screen,
  falling back to the pointer screen. Tray provides explicit Show all / Hide all.
  Hiding a single dock never hides another or quits the application.
- Handle negative desktop coordinates, per-monitor DIP/physical transforms and
  mixed DPI. Clamp after size/display changes, with debounced display events.
- On disconnect, retain the missing-screen layout record, suppress its view and
  keep a reachable dock on the remaining screen. Reconnect restores a view only
  when mirroring is enabled. Avoid duplicate views after sleep/reconnect.
- Valuable new display/panel records require schema 3 with preserved migration
  backup and explicit refusal by older schema-2 builds, rather than ignored data.

Stage 3b acceptance gate before removing the monitor-preview label:

| Setup/action | Expected result |
| --- | --- |
| Two screens, 100% / 150% scale | Both docks remain sharp, clickable and reachable |
| Secondary left/above primary | Negative origins do not shift or lose panels |
| Save on A, copy/remove on B | One shared item/change and one Trash entry |
| Move/resize one view | Other view keeps its own position |
| Open Library from either | Correct anchor; no duplicated event handlers |
| Disconnect/reconnect/sleep | No lost layout, duplicate window or invisible-only dock |
| Changed foreground during paste | Copy-only fallback; no paste into an unintended app |

Core layout/migration checks use negative origins, mixed-DPI projection, repeated
reconnect and immutable pre-upgrade backup. Windows checks instantiate two real
WPF dock HWNDs against logical monitor assignments on the runner's one display,
exercise shared changes/Trash, separate visibility, shortcut routing and anchor
subscription cleanup, and verify the native placement boundary. These do not
prove physical two-screen/DPI behavior; the table above needs a real acceptance pass.

## Stage 3c: temporary shelf workflow — 0.7

User priority on 2026-10-28 supersedes the old "always keep cards after drag" rule.
The clipboard/original file payload remains copy-only; only ClipDrop references
move into its recoverable Trash.

1. A dispatched click-paste or accepted external OLE Copy drop archives unprotected
   clips immediately as one persistent deletion batch. A paste request is input
   submission, not proof the destination saved its document. A target's OLE Copy
   result is its acknowledgement. Do not infer acceptance from pointer release.
2. Copy, clipboard-only paste fallback, focus/input failure, Esc/cancel, failed drag
   construction and internal drag keep clips. Originals/managed payload files are
   never deleted or reclaimed on a timer. Full Trash keeps clips and reports it.
3. `KeepAfterUse` is independent of `IsPinned` (membership in the dock). A small
   corner pin appears on hover and stays visible while protection is on. It does
   not paste or start a drag. Library context menus support the same flag for a
   selection. Explicit manual deletion can remove a kept clip; restore retains it.
4. Select button enters a mode where plain clicks toggle clips without inserting.
   Ctrl toggles members; Shift selects a contiguous range. A visible count, one
   Trash action and Exit selection make batch removal available without a keyboard.
   Right-click acts on the selected group; unselected right-click switches target.
5. Drag within any linked dock inserts at a visible line, preserving group order.
   Scroll near the edge for long rows. A session-scoped active token distinguishes
   internal reorder from an outgoing transfer, and suppresses use cleanup. Dragging
   from Library into the dock can insert previously unpinned clips at that slot.
   Selection is per view; order and protection are shared across mirrored views.
6. Schema 4 preserves the new protection flag and prevents old builds from erasing
   it. Migrate schemas 1/2/3 with an immutable pre-upgrade copy, retaining schema-3
   monitor records and explicit order. Do not remigrate schema-3 pin ordering.

Acceptance: real native click-paste to an external process; native OLE copy,
protected drop, Esc cancellation, Ctrl/Shift selection, corner pin without paste,
group reorder/no archive, batch deletion + restore, persistent protection and
migration backup. Repeat on linked dock views. Continue physical DPI feedback as
stage 3b; do not bundle saved-set/history work into this interaction iteration.

## Stage 3d: low-distraction daily use — 0.8

- Whole dock fades to 20% visibility away from the pointer; hover, menu, source
  dragging and incoming drops hold it fully visible. Short interrupted fades obey
  motion preferences; no perpetual polling for hover. Explicit show briefly reveals
  the dock. Idle visibility (5–100%) is a saved appearance value with live preview;
  background opacity remains a separate control. Fully hide via the dock/tray.
- Clip context menu starts with Delete, Keep/Use once, Copy, More. Secondary actions
  expand only on request; omit unavailable rows. Preserve captured targets/groups.
  A temporary pointer-down observer closes a menu even if the external foreground
  window never changed. Release observers on close/hide/move; one popup at a time.
- Single left tray click toggles enabled docks together; native double-click does
  not cause a second toggle. Hide/show intent includes disconnected layouts. Right-click retains tray commands. Shortcut targets
  remain per active external display. Restore minimized/hidden docks directly.
- Small Hide control and background menu (Hide, Undo removal, Library) provide
  quick exits and recovery without new persistent content models.

Acceptance: real outside click into an already-used external receiver, Escape,
More expansion, no lingering observers, active/idle/menu opacity, live preview,
native NotifyIcon callback sequences, minimized restore and quick dock undo.
Single-display CI does not establish physical mixed-DPI acceptance. Saved sets and
clipboard history stay separate; this iteration stabilizes the current shelf.

## 0.9 implementation slice: responsiveness and saved panels

Use the existing C#/WPF surfaces. Keep one Library and one shared active set
across mirrored docks; do not introduce independent-window state in this slice.

- [x] Reproduce unchanged refresh/selection churn on a 5,000-clip Library and
  constrained emoji/PNG layouts. Keep row/container identity and scroll/selection;
  notify only changed selection properties. Reuse unchanged dock resources.
- [x] Move debounced disk flushes off the dispatcher using an immutable encoded
  state snapshot; serialize writes and drain pending work on explicit save/quit.
  Keep atomic replacement, recovery and pre-migration backup behavior.
- [x] Fit fallback emoji by their measured full text bounds; leave hover/press
  feedback within zero-spacing card bounds. Inspect actual WPF captures.
- [x] Add `PanelSet`/`PanelSets` in Core. Each set owns ordered unique clip IDs;
  Library/Trash keep the original clip payloads. Schema 5 migrates schema 1–4
  pins into Main with an immutable backup; reject malformed/newer data.
- [x] Add a compact Saved panels manager from dock/Library. Create empty or save
  current/selected clips, rename, open, combine two or more into a new set in
  stable order without duplicates; leave source sets available. Close is reversible
  in Recently closed, separate from clip Trash. Restore after restart.
- [x] Run core, native Windows gesture/render, 5,000-row stability and upgrade
  checks. Review captures and publish a new version only after they pass.

Review focus: an autosave finishing after a newer edit must not mark it saved;
merge must not rewrite content or discard source panels; closing the active/last
panel must leave a reachable open panel; Trash restore must respect the active
set membership; minimum icon size/spacing and long names must remain usable.

## Saved-panel data boundary

Build named sets as one separate release: a set owns an
ordered list of clip IDs while the Library owns clips. Closing a set creates a
persistent recently-closed entry, not Trash. Restore returns its membership and
layout. Start with create/name/switch/close/restore in one dock; add independent
simultaneous sets only after those data/migration journeys pass. Keep mirrored
views of one set distinct from views of independent sets.

## Validation and next slice

The large-Library regression first failed on 0.8: even unchanged refreshes rebuilt
rows and lost realized containers. The 0.9 preflight retains row/container/selection
identity with 5,000 clips and passes native combine/close/restore gestures, tiny
fallback rendering, background snapshots and installer upgrade. Full workflow
results and actual UI captures remain in Actions; timings describe that runner,
not a universal performance guarantee.

User feedback prioritizes 3f before 4b: keep only Save and clip content permanently
visible in the dock. Remove the move grip, eye and separate settings/library/panel/
selection buttons. A compact contextual menu provides Library, saved panels,
selection, clipboard-to-Library, settings, hide and available undo. Right-click
Save/background opens it; double-click free background opens Library. Keep ordinary
background dragging and non-activating click-paste. Selection-only text controls
appear only while choosing clips. The Settings preview must use the same surface.

Library intake (drop, Add files, clipboard) saves directly to the shared Library,
without appending every capture to the active dock. Existing membership is never
removed by re-saving a duplicate. Add checkboxes for selection without Ctrl and a
counted Drag selection control; dragging any selected row still transfers the group.
Keep original formats, copy-only external OLE, accepted-transfer cleanup, cancel/
fallback recovery and per-clip protection. Library menu holds infrequent commands;
footer actions appear only for a selection. An internal dock-to-Library drop is
acknowledged without importing/archiving the same clips again.

Acceptance: actual right-click navigation/dismissal, double-click free background,
unchanged drag/paste gestures, library-only text/files, checkbox toggles, native
multi-file group drag and cancellation, no originals changed, narrow/light/dark
captures, existing 5,000-row stability and installer upgrade. No schema change. Native Windows checks cover this slice, including an actual
OS-composited narrow/light Library capture; timings remain runner-specific.

Stage 4b follows in 0.11 below: independent simultaneous set windows, scoped
collection/order, per-window placement and close/restore. Continue the physical
two-screen acceptance table with user hardware feedback; its gate remains open.
User priority on 2026-10-30 puts stage 4c first: a Downloads stack. Stage 5a then
adds explicit backup export/import with manifest validation, a restore preview
and conflict-safe merge. Content editing/version restore follows as 5b;
opt-in clipboard monitoring stays in stage 6.

## Delivered 0.11 slice: compact presence and independent windows

- [x] Keep a stable native geometry/Save anchor and shrink the painted/hit-testable
  surface into a capsule after 650 ms away. Retain the virtualized content layout
  hidden in place; transparent pixels pass mouse input to underlying applications.
  Hover/drop/menu/source transfer/movement/selection reveals the content immediately.
  Avoid per-frame native resize/reposition and permanent input polling/hooks.
- [x] Save Collapse when idle as a behavior setting, default on. Style presets and
  appearance reset preserve it; provide actual shared compact/idle previews.
- [x] Add independent window records per named set (one per set, at most 12 open),
  with visibility, display-relative placement and recently-closed timestamp.
  Schema 6 migrates 1–5 without changing existing membership/order/layout, keeps
  immutable before-v6 bytes and prevents old releases from discarding window data.
- [x] Scope save/drop/membership/reorder to the invoked set without changing the
  main active set. Keep one shared Library, clipboard service, store and media cache.
  Cross-set internal drop copies membership into the destination, keeping sources;
  global Trash/use cleanup and KeepAfterUse remain shared payload behavior.
- [x] Saved panels offers Use in dock and Open window. Close window preserves the
  set/payload and its position; Recently closed restores the same independent view.
  Closing a logical set also closes its independent view. Mirroring still shows the
  shared main active set; tray Show/Hide all includes open independent views.
- [x] Reconcile missing/reconnected screens without duplicate views or overwriting
  the absent display layout. Permit explicit independent-window movement across
  screens; keep the existing assigned-display behavior for mirrored main docks.
- [x] Verify scoped order/membership, migration/restart/closed recovery, real
  click-through behind the collapsed area, hover and supported drops, no false
  paste while opening, menu/selection/drag holds, two independent HWNDs alongside
  mirrored views, native scoped/cross-set OLE, geometry stability and installer upgrade.

Windows preflight passed 89 Core and 180 native checks, published startup/shutdown
and previous-version installer upgrade/uninstall. Real screen captures cover
compact/expanded surfaces and named windows; native input confirms blank-area
click-through. These checks do not prove physical mixed-DPI or target-app gestures.

Physical mixed-DPI hardware feedback stays open. Backup/version UI, opt-in history
and Send to Figma remain later releases; do not add them to this data/UI slice.

## Delivered 0.12 slice: Downloads stack

- [x] Separate opt-in floating capsule. Dock/tray → Downloads opens it without
  adding another permanent button to the main dock. A short list sizes its painted
  surface to its content, leaving unused native pixels click-through. Hover expands recent files;
  a click holds it open. Keep original cursor/geometry and alpha-zero pass-through.
- [x] Resolve the Windows Downloads known folder (including redirection), or watch
  one explicitly chosen folder. Show up to 40 recent files sorted by creation/write
  metadata. Ignore temporary/empty/nested/hidden/reparse entries, defer fresh files
  and omit files with active Windows writers. This is a folder view, not proof of
  browser completion, browser history or coverage of all Save As destinations.
- [x] One bounded background scan at a time, debounced/coalesced watcher events,
  recovery on watcher error and hover/explicit refresh, cancellation on close and
  no permanent rescan timer. Retain unchanged rows, selection and preview cache.
- [x] Checkbox/range selection, native single/group Copy drags, Copy and explicit
  Save to Library. Incoming dock/Library transfers use ordinary FileDrop, not
  synthetic internal clip IDs. Download transfers never consume/delete originals
  or create Library/Trash entries without the explicit save/drop action.
- [x] Save enabled/folder/layout/visibility as behavior preferences; presets keep
  them. Default disabled means no folder watcher before opening/enabling it.
  Keep schema 6: the list is derived from disk and adds no new payload/history model.
- [x] Run native watcher/rename/selection/OLE/close/reopen/menu/collapse checks,
  inspect dark/light expanded and compact captures, then verify installer upgrade.

Preflight passed 100 Core and 200 Windows checks plus installer upgrade, with
actual expanded/compact/light screen captures. The final release adds explicit
content-size and blank-region input/latch checks.

Next slices: 5a backup/export/import; 5b content versions. Multiple watched folders,
filters/fan layouts, browser completion APIs and browser Save As coverage need a
separate design/compatibility slice after feedback. Clipboard monitoring and Send
to Figma retain their own stages. Physical mixed-DPI hardware acceptance stays open.

Implementation sources (reviewed 2026-10-30): Microsoft
[known folder IDs](https://learn.microsoft.com/en-us/windows/win32/shell/knownfolderid),
[SHGetKnownFolderPath](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shgetknownfolderpath),
[FileSystemWatcher events/error/buffer guidance](https://learn.microsoft.com/en-us/dotnet/api/system.io.filesystemwatcher?view=net-10.0).
Code is original MIT implementation using existing ClipDrop components.

## Delivered 0.13 slice: browser images and clip stacks

User feedback on 2026-10-30 prioritizes image intake and clip-level grouping before
backup UI. Combining saved panels remains available; it is distinct from stacking
clips inside one panel.

- [x] Classify WebP and common raster extensions consistently in file import,
  virtual browser files, existing saved references, Downloads, Library and preview.
  Bundle pinned SkiaSharp 4.154.0 for WebP decoding/alpha and scaled previews without
  relying on a separately installed Windows WebP codec. Keep original file bytes;
  first-frame image previews are distinct from animated playback. AVIF/HEIF and
  uncommon formats still depend on available decoders; never claim every format.
- [x] Read actual HTML img/srcset or a direct raster-image URL on the STA, then
  fetch the public image off the dispatcher. Preserve a saved link until success;
  upgrade the same item/key without undoing later user removal. Limit bytes,
  pixels, redirects, queue, workers and time; no cookies/proxy/credentials or
  private/loopback DNS connections. Default on only for explicit drops, with a
  saved behavior switch. Ordinary clipboard saves retain their raw formats.
- [x] Add flat per-panel ClipStack references. A center drop combines cards; an
  edge drop inserts a separate card. Show a count and a distinct plus target cue.
  Click opens members, drag transfers all, menu splits without deleting payloads.
  Preserve scoped windows, order, protection, Trash restore and saved-panel copies.
  Keep a bounded member popup and reuse per-revision tile/index caches.
- [x] Schema 7 migrates 1–6 with immutable original bytes, promotes old local WebP
  references and prevents older builds from erasing stack metadata. Downloads
  preferences, closed windows, clipboard payloads and saved styles remain intact.
- [x] Verify native WebP pixels/alpha, previews, center/edge OLE, stack copy/drag,
  split/restore, pending-image row identity, cancellation/denial and late completion.
  Inspect real dark/light/popover captures and run published startup/installer checks.

Next stage remains 5a backup/export/import with preview and conflict-safe merge,
then 5b content versions. Do not combine these storage journeys with this fix.

Optional Chrome companion after feedback: use an image context-menu command (and
an optional hover action), currentSrc/srcset and explicitly granted image-origin
access to send bounded image bytes plus provenance to ClipDrop. Use a per-user
native messaging host restricted to the installed extension ID and a local IPC
handoff to the running app; no unauthenticated public/local HTTP receiver. Preserve
existing ordinary drag/copy and avoid automatic Pinterest page scraping, browser
cookie harvesting or assumptions that a pin-page URL identifies its image. Actual
Pinterest/Reddit browser-to-Windows execution remains a manual compatibility gate.
0.13 did not ship an extension or native messaging registration. 0.14 adds a
downloads-only companion; image-send actions remain a separate future slice.

Primary implementation evidence reviewed 2026-10-30:
[SkiaSharp package/version/license](https://www.nuget.org/packages/SkiaSharp/4.154.0),
[Chrome image context menu API](https://developer.chrome.com/docs/extensions/reference/api/contextMenus),
[Chrome native messaging](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging).
The pinned NuGet API surface was compiled separately before the Windows build;
application and grouping code are original MIT implementation.

## Delivered 0.14 slice: all Chrome save locations and direct file drag

The user's downloads journey takes priority over 5a backup work for this slice:
Chrome download completed anywhere → hover Downloads → grab a row → native copy
to another app. No preliminary row click, checkbox or group action is required.
Checkbox/range selection remains an optional group path. Dragging an unselected
row transfers only that row even with a different group selected. Capture the
pressed row and immutable file refs before OLE, hold the floating window open,
release capture before starting, preserve originals on accepted/cancelled copies.

Compare the actual available sources:

| Source | Useful property | Decision |
| --- | --- | --- |
| Watch one folder | No browser setup, file events, existing implementation | Keep as explicit alternate mode; cannot know all Save As locations |
| Read/copy Chrome History SQLite | Existing history rows include target_path and completion/state | Reject for live product intake: Chromium takes an exclusive lock; copying the whole browsing database adds inconsistent-snapshot, privacy and schema cost |
| Chrome downloads API + native messaging | Browser completion state, actual absolute filename, event updates, old entries still in browser history | Selected; one-time manual extension setup per Chrome profile |

The original MIT MV3 companion requests only downloads/nativeMessaging/storage/
alarms. No content scripts, website permissions, History/cookie API, source URLs,
accounts, custom HTTP receiver or browser installation automation. incognito is
not allowed. It sends bounded metadata (up to 200 completed entries/profile,
512 KiB frame limit) to a small per-user Windows stdio host restricted to its
stable public-key-derived extension ID. The dock combines up to 16 profiles and
shows the latest 40 locally readable paths ordered by browser completion time.
Completed zero-byte files are valid; missing/blocked/interrupted items are omitted.

The host is packaged alongside the app, writes a separate atomic disposable
catalog under the data directory, serializes writers and rejects stale revisions.
It never touches shelf.json or opens/moves files from a message. No app wake or
tray window is started for an extension event. Catalog events/hover refresh one
bounded background reader, and unchanged rows/previews remain stable. The MV3
worker handles events and reconciles every five minutes through chrome.alarms;
it does not keep a permanent connection/process or poll from the app.

The installer registers HKCU32 native messaging and removes only its own current
registration on uninstall. Portable Connect Chrome registers its verified bundled
manifest and opens the folder/setup guide. Load unpacked is a manual, one-time
step; Chrome Web Store submission is separate. Use popup Pause to clear that
profile after acknowledgement. Removing the extension stops future updates but
the last local catalog stays until explicitly cleared. Existing custom-folder
preferences use the folder mode on upgrade; explicit source choice persists
outside appearance settings. Schema 7 is unchanged: these are additive settings.

Stack inheritance: determine Keep from the target before combining. Every member
of the resulting stack inherits it, including incoming stack members and archived
references retained for recovery. A legacy mixed target with any kept member is
normalized to kept. An unkept target makes its incoming clips unkept. Protection
belongs to shared underlying clips, so it also applies in other saved panels.
Do not change raw payload bytes, grouping identity, internal drop ordering or
accepted-use Trash semantics.

Acceptance includes pure frame/revision/profile and folder-independent ordering
checks, extension selection/privacy/reconnect behavior, real Windows row/cancel/
group drags, WebP in the Downloads view, protected stacking/use and published
WinExe stdin/stdout framing. A disposable pinned Chrome for Testing exercises a
real download outside Downloads → actual extension event → native host ACK →
local catalog, plus popup pause. This does not establish page-specific Pinterest/
Reddit drag behavior, physical mixed-DPI hardware or Photoshop/Figma compatibility.

Research reviewed 2026-10-30 (references, no upstream application code copied):
[official Chrome downloads API](https://developer.chrome.com/docs/extensions/reference/api/downloads),
[native messaging protocol/Windows registration](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging),
[Google's native messaging example](https://github.com/GoogleChrome/chrome-extensions-samples/tree/main/api-samples/nativeMessaging),
[Chromium History exclusive-lock source](https://chromium.googlesource.com/chromium/src/+/5aed270e6d3303ca91a02910b558f614bddba299/components/history/core/browser/history_database.cc),
[browser-history snapshot reader](https://github.com/browser-history/browser-history),
[BrowserDBParser downloads query](https://github.com/ThreeBlueZs/BrowserDBParser),
[MV3 example migration discussion](https://github.com/GoogleChrome/chrome-extensions-samples/issues/644).
The full-database forensic readers are reference alternatives, not dependencies.

Stage 5a1 exports retained opaque clipboard blobs in 0.15. Next is **5a2 restore
preview and conflict-safe import/merge**, then **5b content versions**. Follow-up
Chrome image-send actions can reuse the installed host identity only after a
separately versioned bounded image contract/permissions/IPC journey is implemented.
Store distribution, progress UI, longer-history browsing, moved-file tracking and
other browsers remain separate increments. Do not add them all to this release.

## 0.15 implementation plan: compact Downloads, then backup export

Goal: direct file pickup with more visible rows and predictable dismissal, followed
by a complete first backup increment. Native WPF/.NET 10, no new dependencies.
The user's requested sequence is implemented here in the current working tree;
backup import/merge remains a separate 5a2 step.

### Task 1: compact transient Downloads

- [x] `DownloadsWindow.xaml/.cs`: 34 DIP one-line rows, 24 DIP thumbnails, full
  path/size/time on tooltip, no checkbox column or persistent action bar. Keep
  direct single/group copy-only drags; Ctrl/Shift and contextual Select all choose
  groups. Show source setup in empty/error state and keep actions contextual.
- [x] `DockPresence` transient mode + `FlyoutDismiss`: no click-to-latch state;
  300 ms idle collapse after a 90 ms pointer settle, immediate outside-click/action
  dismiss. Observe outside input only while expanded, pass it through, dispose on
  compact/hide/close and hold during actual movement/press/OLE/menu interactions.
  Main dock presence keeps its existing preferences and timings.
- [x] Native `DownloadsProbe`: prove no selector, at least ten visible short rows
  in the normal window, direct/cancel/group transfers, drag while foreground app
  remains unchanged, outside click, repeated open/close, menu and focus changes.
  Inspect light/dark/empty/long-name captures and keep existing Chrome tests.

### Task 2: stage 5a1 verified export

- [x] `StateStore.CaptureSnapshot` / `ReadSnapshot`: capture the current UI-owned
  metadata once; persistence reuses the same immutable snapshot path.
- [x] `BackupArchive.Create(root, snapshot, destination, progress, token)`: stream
  referenced owned assets, opaque clipboard blobs and current/saved-style PNGs
  into a versioned ZIP; include current metadata, Trash, panel/window state and
  original external file references. Do not copy external originals, orphaned
  caches, exports no longer referenced or the disposable Chrome catalog.
- [x] `BackupArchive.Verify`: validate version/paths/required membership, lengths
  and SHA256 of every entry by bounded streaming. Reopen/verify the finished temp
  archive, then atomically publish to a fresh filename; failure/cancel keeps any existing destination
  and source metadata untouched. Never extract/restore in this increment.
- [x] `BackupSection` in Settings: choose destination, background create/verify,
  honest completion/error, cancel and disposed-window cleanup. Each copy uses a new filename; explain external
  originals remain references. No controls added to the floating dock.
- [x] Core backup checks: raw bytes/Trash/panels/zero settings/style icons,
  deduplication, changed/missing owned asset, corrupt archive/hash, traversal,
  cancellation and preserved destination. Native check: current unsaved metadata
  snapshot, responsive export UI and cancel. Finish with installer/Chrome CI.

Review focus: invisible layered pixels; deactivation during a menu/OLE operation;
missed mouse-up; broken/moved external references; current unsaved metadata and
shared hash assets; failure before atomic publication. All belong to the checks
above. 5a2 adds archive preview, conflict-safe import/merge and recovery boundaries;
5b adds content versions. Fan/grid layouts and more elaborate Shell drag images
stay after feedback on this simpler list.

Implementation finding: destination path strings cannot reliably detect aliases
of live metadata/external files. Export therefore **never overwrites an existing
file**, including an existing archive: default names include seconds and the final
move is atomically no-overwrite. A regression failed under the old replace path,
then passed with this rule; a local Linux directory-symlink reproduction also
preserves shelf.json. Windows CI checks the no-overwrite/cancel path; no physical
Windows junction claim is inferred from the Linux case.

Research for this slice (2026-10-30, source inspected; reference only):

| Reference | Evidence adopted | Boundary |
| --- | --- | --- |
| [Apple Dock folders](https://support.apple.com/guide/mac-help/mchl231f08fb/mac) | compact list/grid/fan choices, click-outside dismissal | retain ClipDrop hover; a fan uses more space, so defer it |
| [Downloads Stack for Windows Tray](https://github.com/Vivoxti/Downloads-Stack-For-Windows-Tray/tree/bfb316ae348347821b943d4108e2396ff989bd74) | MainWindow.xaml/.cs state transitions, compact icon/name rows, outside clicks with same foreground, drag interaction hold; ShellService.cs original-file Shell transfer | MIT; no source/assets copied; keep ClipDrop copy-only contract rather than offer Move |
| [DropStack](https://github.com/Blindside-Studios/DropStack/tree/9199a923ea6fddf58df31e971e742a9a777d63c4) | SimpleMode.xaml.cs light-dismiss and drag-completion close; Ctrl/Shift optional grouping, contextual actions | no repository license detected; inspected as behavior reference only |
| [Stacky](https://github.com/pawelt/stacky/tree/d6b0df180512ecd7884b65fc0bbb66aba803c511) | small Windows icon-list approach and minimal chrome | Apache-2.0; README explicitly says unmaintained; no code imported |

Original implementation uses existing themed surfaces/thumbnails and bounded
refresh. It avoids per-row blur/shadow pipelines, new frameworks, recursive disk
scans, permanent global observers or additional controls on the main dock.

Native preflight confirmed compact rows without checkboxes, at least ten visible
rows, original-file single/group/cancel transfers, contextual copy/save, immediate
outside-click pass-through, repeated capsule open/close, menu holds and disposal.
It also reproduced an asynchronous foreground notification closing a newly hovered
flyout; the observer now checks current foreground and pointer both before queueing
and before dismissal. Mouse outside-click intent still wins over a queued focus
notification. The focused case passed after that fix.

The backup native probe reproduced a direct STA call without an ambient UI
SynchronizationContext. Export entry now schedules its async core through the
view's Dispatcher so snapshot, progress and continuations all belong to the UI;
file compression/hashing remain in Task.Run. Final full Windows/package/Chrome
verification is the release gate. Local Core run passes151 checks (one actual
symlink case is Linux-only; Windows runs150). Node companion tests pass7/7.

## Future: optional Send to Figma integration

Inspected [NasaatR/Send_to_Figma](https://github.com/NasaatR/Send_to_Figma/tree/2c10acf148d44d9493f03c6ab250606a448121a5)
on 2026-10-29 (README, bridge/model.go, bridge/server.go, bridge/collection.go,
extension/native-client.js and plugin/main.js). Its current bridge has a persistent
ordered image queue, native messaging producer, authenticated loopback RPC and a
paired WebSocket Figma receiver. The plugin creates an ordered managed collection;
successful insertion returns an acknowledgement/node ID. Existing bounds are
20 MiB per image, 4096 px per side, 200 pending and 256 MiB queue. This source review
does not establish actual Figma Desktop execution; that repository also records
this manual verification gap.

1. Define a versioned optional producer adapter in ClipDrop. Reuse one installed
   helper and receiver rather than merging both UI/codebases or starting duplicate
   listeners. Negotiate capabilities/version, pair through an explicit local setup,
   protect tokens and preserve existing browser/native clients. Do not hardcode or
   copy another installed app's credentials into ClipDrop or releases.
2. First supported journey: selected local image clips → Send to Figma → chosen
   pinned collection → existing append/grid layout. Reserve IDs/sequence before
   upload, validate image type/size and preserve selection order. Plan explicit
   adaptation for local files/provenance; do not assume the browser-oriented
   reserve/upload contract is already a supported desktop-producer API. Bind a
   producer and destination per batch; never change the browser's global default
   receiver merely to send a ClipDrop selection elsewhere.
3. Show queued, waiting for receiver, confirmed and failed separately. Preserve
   operation IDs across retry; a submit/HTTP success is not insertion success.
   Only a matching receiver ACK may trigger normal recoverable use cleanup for
   unprotected clips. Do not discard payloads or replay ambiguous requests blindly.
4. Keep unsupported text/video/folder content available through ordinary native
   drag/copy. Do not silently fetch link URLs, convert arbitrary files or promise
   editable browser/Photoshop/Figma nodes. Clipboard monitoring remains separate.
5. Before delivery verify installed-helper discovery/version mismatch, receiver
   closed/reopened, wrong destination, lost ACK, retry deduplication, partial batch,
   restart and recovery. Require real browser → ClipDrop → Figma Desktop execution
   in an editable document before claiming end-to-end compatibility.

No network client, helper startup, pairing migration, Send-to-Figma repository edit
or Figma document write is included in the current UX release.

## Later complexity stays separate

- Advanced media: hover scrubbing, timeline filmstrips, HDR/ProRes-specific
  decoding, an optional licensed codec backend and audio waveforms.
- Backup/version work: conflict-safe import/merge, previews before restore,
  preservation of opaque clipboard formats and original external references.
- Clipboard history: explicit enable/pause, sensible limits and exclusion policy;
  no silent monitoring introduced by a design or multi-monitor update.
- macOS, ARM64, signing/updater and cloud sync are separate platform/product work.


## 0.16 stabilization plan: movable docks and linked Downloads

User priority: freely move the single clip dock between screens; independently
choose clip mirroring and Downloads mirroring. Downloads defaults to all attached
displays, clips retain the existing single-dock default. Existing explicit choices
and disconnected display positions must survive restart. One session/catalog,
copy-only OLE and original files remain unchanged.

Root cause found in source: main-dock SaveGeometry clamps to its old assignment
without retargeting; queued SizeChanged placement can also project the old layout
while the pointer is moving. Downloads already retargets on release. Positioning
must be suspended during capture/movement, then committed against the destination.

Approach: retain the native WPF views/coordinator; add a per-screen Downloads view
map over one shared feed, plus bounded per-screen layout records. Do not make a
second app/store/watcher or poll the desktop. One movable mode retargets the same
HWND. Mirrored mode keeps one copy per selected screen and moves each copy within
its own work area; switch to one movable mode for cross-screen relocation. Named
independent panel windows remain separately movable and are not multiplied.

- [x] Reproduce the old single-dock snap-back with real mouse input and two
  non-overlapping logical work areas on the Windows runner. Prove the regression
  fails before the fix; separately test Core defaults and migration.
- [x] Use native screen cursor coordinates for background dragging; suppress and
  coalesce size-driven placement during gestures, commit the destination/offset
  once on release. Preserve physical coordinates/negative origins, clamp only
  after the gesture, and retain the same HWND in single mode. Defer topology
  reconciliation during a live move and flush it afterward.
- [x] Add MirrorDownloads=true and bounded DownloadsLayouts records, retaining
  legacy DownloadsLayout as the single-mode anchor. Preserve explicit false/0,
  missing-screen records, visibility and original metadata. Keep schema 7 because
  these are additive settings; backup export includes them through its snapshot.
- [x] One shared DownloadsFeed, one view per connected screen in mirror mode;
  independent position/visibility and selection, all views disposed on disable,
  global hide/show includes every copy. No repeat reveal on unrelated changes.
- [x] Settings → Screens: separate clip and Downloads mode choices, optional clip
  display selection, readable screen pickers/map, reset both sets of positions.
  Settings → Downloads links the mirror choice to the same persistent setting.
- [x] Native checks: direct A→B→A move, width change mid-drag, named-window move,
  mirror on/off, shared file update/direct transfer, hide/show, disconnect/reconnect,
  repeated refresh/dispose, explicit false and saved layouts after restart.
- [x] Run full Core/Node/native Windows, published host/real Chrome/install checks;
  inspect screen-settings captures and deliver a fresh version. Physical mixed-DPI
  monitors/sleep remain a user-hardware check, not inferred from logical areas.

Next: finish stage 3b hardware feedback before 5a2 backup restore preview and
conflict-safe import. Do not combine backup import with this monitor stabilization.

API references checked for this fix: [WM_DPICHANGED](https://learn.microsoft.com/en-us/windows/win32/hidpi/wm-dpichanged)
(window scaling/position changes on monitor transitions),
[GetCursorPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getcursorpos)
(screen coordinates), and [MonitorFromWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-monitorfromwindow)
(largest intersection and nearest fallback). WPF retains its DPI-message handling;
ClipDrop must not undo it with an old display assignment during a drag.


0.16 verification record: the old snap-back failed on native Windows input in
commit e665695; the same A→B→A test passes after the coordinator fix, including
size/topology changes during capture. A separate red Windows regression proved
that switching mirror→single during a crossing move could orphan a destination
HWND; collision-safe retirement fixes it. Core red→green also pins hidden fallback
intent and bounded temporary records. Downloads destination sizing is exercised
with a shorter logical work area. Native QA additionally checks direct transfers,
shared catalog updates, mirror switches/opt-outs, hidden disconnect/reconnect,
restart persistence, named-window moves and disposal. The OLE test receiver is
explicitly above the mirrored docks, so the target is not obscured by a shelf.

At 64 saved layout records, new unrecorded displays use temporary assignments:
keep current live positions across refresh without erasing retained monitor data.
These extra positions are not persisted to the full record list. Reset positions
covers both the clip and Downloads records; appearance presets leave both modes
alone. Diagnostics add only bounded numeric coordinates/size/DPI and mode flags.

No new dependencies or permanent input observers were added. Mirrored Downloads
shares one catalog watcher and frozen thumbnail cache. Physical mixed-DPI display
and sleep/resume acceptance remains unchecked in the stage 3b table above; CI
logical work areas do not establish it. Stage 5a2 backup restore/merge stays next.


Release gate note: 0.16 native acceptance completed 279 Windows checks and 167
Windows Core checks (168 on Linux, including an actual symlink case), plus 7 Node
checks. The first full gate then exposed an unrelated CDP startup race:
Target.getTargets can expose the extension worker before its APIs are ready. The
real-Chrome test now enables Runtime and waits up to 20 seconds for extension APIs
before initiating the same real download; no assertions or permissions are removed.
The expanded native suite took almost 120 seconds, so its existing bounded test-only
watchdog is 180 seconds. The final release still requires the full Chrome, startup
and installer gate to pass.


## 0.17: button dragging, compact surfaces and precise settings

User priority replaces background-only movement. Save and Downloads/icon/action
buttons keep native Button input/capture until the drag threshold, then the window
takes capture and cancels Click. Actual clip cards and downloaded file rows retain
content/OLE transfer. Keyboard invocation and right-click menus remain unchanged.

Implementation/acceptance:
- WindowDrag accepts an explicit per-window movable-button predicate; Library
  editors/resize grips remain excluded. Commit geometry once at release, preserving
  the 0.16 monitor/rekey/gesture guards.
- SurfaceSizing owns bounded Downloads geometry: default272w, ten34-DIP rows,
  icon44. Limits width220–480, rows4–20, density28–52, icon32–64; shared mirrored
  feed and per-screen fitting remain. Single icon template, no nested visual box.
- DockMaxWidth default640 (240–1200) caps long hover-expanded shelves using existing
  virtualization/overflow. Layout/motion preferences persist separately from style
  presets; old schema7 gains defaults without losing clips or explicit old values.
- NumberField replaces sliders: local invalid drafts, Enter/focus commit, Escape,
  keyboard arrows and plus/minus, bounded write frequency. Selected Settings section
  alone is visible; controls/drafts survive navigation, dynamic theme stays shared.
- Motion duration100–600ms defaults240, Soft/Spring selection, slight rise and scale
  settle, smooth background expansion both ways. No per-frame HWND resize, native
  hit regions/coordinates stay stable, and disabling motion cancels active clocks.
- Core checks cover geometry/defaults/style separation/persistence/nonfinite bounds.
  InteractionProbe covers native button drag/click/jitter, exact field entry and
  invalid drafts, live density/layout reset and motion interruption. Existing monitor,
  clipboard/OLE, Trash, backup and Chrome checks remain release gates. Capture the
  actual narrow light/dark settings and compact/expanded Downloads for visual review.

Scope: this finishes the requested interaction/design increment. Backup restore
preview/conflict-safe import remains next; clipboard history and Send to Figma stay
separate. No source/assets copied and no new dependency.


## 0.18: smooth closing and continuous settings sliders

User priority: remove opacity steps and restore comfortable sliders. This supersedes
0.17's plus/minus field presentation; exact entry remains alongside each rail.

- [x] Hold the opacity clock to its endpoint before committing the base value;
  reverse from the sampled effective value, with revision guards against stale
  completion. Clear the reveal pulse on pointer leave. Captured presses hold the
  surface open and capture release outside resumes the idle transition.
- [x] Fade content before hiding it; coordinate the compact background transition,
  disable hidden/closing hit areas immediately, and cancel a pending hide on reopen.
  Preserve native window geometry and immediate explicit Downloads dismissal.
- [x] Large 36-DIP slider hit area with full-rail capture, continuous double-valued
  thumb tracking, coalesced 40ms integer model previews and final release flush.
  Keep exact entry/validation/keyboard control; bind scrollbar range and viewport.
- [x] Preserve clip caches on settings-only changes and avoid revealing an already
  shown panel repeatedly during live preview.
- [x] Stage 5a2a: Inspect backup in Settings verifies an archive off-thread and shows
  counts, payload size and integrity. No extraction, import, schema change or live
  library mutation. Invalid archives/cancellation leave the library unchanged.
  Preflight ZIP/ZIP64 directory bounds before entry allocation using the same locked
  stream; reject excessive/lying entry counts with a cancellable fixed-buffer scan.
- [x] Add native regression probes for fade sampling/interruption, captured press,
  fade-before-hide/reopen, rail drag/coalescing, scrollbar drag, persistence and
  read-only inspection. Reuse existing transfer/monitor/Chrome/upgrade gates.

Next: 5a2b conflict preview and recoverable restore/merge as its own bounded change,
then content versions. Keep physical mixed-DPI/sleep acceptance open until actual
hardware feedback; clipboard history and Send to Figma remain later stages.


## 0.19: Downloads row actions and persistent layout preview

User priority: show a containing-folder action on hover/focus, honor the default
folder application (including configured File Pilot), separate crowded rows and
make live Downloads settings observable without keeping the floating list hovered.

- [x] Route both row button and context menu through one validated FileNavigation
  service: shell-open the parent folder by default; explicit Windows Explorer
  selection is optional. Never execute a downloaded file to reveal it.
- [x] Share DownloadRowView and row styling/metrics between the real virtualized
  list and a synthetic Settings preview. Reserve the action slot; hover/focus
  reveals it without reflow, row selection, OLE or window movement.
- [x] Add bounded row spacing (default4, 0–12), timestamp visibility, always-show
  folder action and reveal destination. Include spacing in fitted native geometry.
  Preserve schema7 defaults/explicit0/false and keep layout reset independent of
  Chrome/folder sources, monitor modes and file-manager preference.
- [x] Pin a non-expiring 1:1 Downloads sample above the Settings scroll area while
  that section is selected. Show full geometry/row-limit summary, sample rows,
  action feedback and icon; no real file reads, clipboard changes or launches.
- [x] Add probes for button hover/focus/click versus row drag; space/width extremes, real
  thumbnail recycling, persistent preview when scrolling/pointer leaves, keyboard
  navigation, light/dark narrow layouts, save/reopen/reset and full Windows gate.

This is the next usability increment, ahead of stage5a2b restore/import. Restore
conflict preview/recoverable merge remains next; clipboard history and Send to
Figma stay separate. File Pilot's public roadmap lists command-line control as
planned; generic default-folder opening does not promise per-file selection.
References: [File Pilot integration](https://filepilot.tech/download),
[Shell folder association](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shellexecutew).

The exact-commit Windows build/render/transfer/Chrome/startup/upgrade workflow is
the release gate; verify native screenshots before delivering the installer.


## 1.0 Preview: icon-anchored Downloads and understandable releases

User-requested numbering migration: 0.19.0 → 1.0 Preview. Directory.Build.props
keeps the authoritative native1.0.0; derive display1.0, tagv1.0 and versioned asset
names. Personal sequential labels carry1.9 →2.0; they do not claim SemVer API
compatibility or stability. Preserve all historical tags/assets and app/data IDs.

- [x] One release mapping and validation across native files, UI/diagnostics,
  Chrome, installer, workflow/tag and archives; test legacy/current upgrades.
- [x] Store the Downloads capsule center in work-area DIP coordinates separately
  from legacy window offsets. Derive fitted window geometry from that center;
  preserve it across width/rows/density/gap changes, mirror modes and restart.
- [x] Auto placement opens down near the top and up near the bottom; explicit
  Above/Below options remain. Near left/right edges fit the list to available
  space without moving the capsule. Resolve target monitor from the moved icon.
- [x] Feed stays newest-first internally; view orders recent files nearest the
  capsule in either direction. Reveal starts at the recent end; new arrivals
  follow that end unless the user is browsing older rows. Freeze during transfers.
- [x] Shared preview follows placement/order; subtle icon lift/scale and row tint
  respond to hover/focus/recycling, cancel on unload and obey reduced motion.
  No animated native bounds, card reordering or transfer effects for decoration.
- [x] Core geometry/order/version/default/migration tests and native resize/drag/
  upper-lower/restart/mirror/scroll/reduced-motion tests, then existing full gate
  and actual light/dark captures. Physical mixed-DPI remains a hardware gate.

This user priority precedes stage5a2b restore/import; no additional unrelated
feature in the same release. Next: recovery conflict preview and safe merge.


## 1.1 Preview: responsive hover and first restore comparison slice

User priority: stronger hover without pointer lag or trailing old rows.

- [x] Replace slow sine-in/out156ms with independently timed90ms ease-out entry
  and55ms exit, bounded1.16scale/1DIP lift and an accent cue. Keep compositor-only
  properties, lazy hover states, interruption guards and reduced-motion cleanup.
- [x] Recycling keeps the current pointer effect instead of restarting from neutral;
  keyboard focus does not retain a second icon hover while the pointer is in another
  row. Retain the separate keyboard-focus border and folder action behavior.
- [x] Coalesce concurrent thumbnail stat/decode work; retain same-path previews
  during revalidation and guard late/recycled results. No stale TTL for file changes.
- [x] Add native timing samples, rapid row sweep/scroll, return/capture/recycle,
  min-size clipping and thumbnail freshness/concurrency checks. Keep full gate.
- [x] Stage5a2b1: verified read-only archive comparison against a captured live-state
  snapshot: new active clip IDs, identical metadata, changed metadata and IDs already
  in Trash. State/time boundaries visible; no extraction or import/overwrite.

Next5a2b2: detailed conflict choice and recoverable restore transaction; preserve
existing safe export/verification, original files and the unchanged data schema.

## 1.2 Preview: one hover surface and individual backup differences

- [x] Remove inset hover wash and accent stripe. Highlight the entire Downloads
  card immediately, including when switching directly between adjacent rows.
  Selected cards retain their selected fill; keyboard focus remains distinct.
- [x] Keep icon-only motion independent of panel disclosure: 60ms entry/40ms
  exit, interruption/recycling guards, no layout animation or added render loop.
  Eliminate the extra opacity animation and visual layer from each hover.
- [x] Extend stage5a2b2a with a read-only per-clip difference list: new, identical,
  changed metadata or already in Trash; list exact changed metadata fields.
  Default to differences, with optional identical entries in a bounded recycling
  viewport. Clear old results before another check, failure, cancellation or close.
- [x] Add direct pointer-switch/native presentation checks and detailed comparison
  checks; retain full Windows, Chrome, packaging and upgrade gates.

Next5a2b2b: conflict choices and a recoverable restore/merge transaction. Revalidate
the archive and current library before any future write; the displayed comparison
is a snapshot, not a restore authorization or a guarantee about external files.


## 1.3 Preview: continuous hover motion and restore-choice draft

- [x] Replace short, hard ease-out with a critically damped response: soft onset,
  visible early movement, bounded12% scale/1DIP lift, exact endpoint within320ms.
  Retarget using the current native clock position and velocity, not wall time.
- [x] Use one matrix clock for both scale axes and lift; remove old clocks on
  interruption/unload/reduced motion. Whole-card pointer feedback stays immediate.
- [x] Verify analytic bounds/continuity under repeated reversals, native frame
  progression and live-clock interruption. No per-frame production event loop.
- [x] Stage5a2b2b1: session-only per-clip restore-choice preview, conservative
  conflict/Trash defaults, explicit add/replace/restore/keep counters, retained
  choices through filtering and reset on reinspection. No execution button yet.
- [x] Cache comparison row projection for the current inspection; filters reuse
  models and cannot erase or duplicate the draft choices.

Next5a2b2b2: revalidate archive and current snapshot, prepare owned assets with
rebased references, and commit a recoverable restore/merge transaction. Keep
originals, preserve current settings unless explicitly chosen, reject stale drafts,
and test interruption/recovery before exposing Restore execution. Then content versions.


## 1.4 Preview: restore-choice label correction

- [x] Closed choice selectors show the intended label instead of record fields.
  Keep the working1.3 spring response and session-only draft behavior unchanged.
- [x] Test the actual selected text in the rendered closed dropdown as well as
  keyboard selection/counters. Reinspect open and closed native captures.
- [x] Preserve issued1.3 assets; new native1.4.0/tagv1.4 and recent1.3 upgrade gate.

Next remains5a2b2b2, the archive/state revalidation and recoverable restore transaction.


## 1.5 Preview: near-card deletion, slim scrolling, validated restore choices

- [x] Delete last in compact and expanded clip menus, dock popup attached above
  the click point on the card with screen-edge fallback. Preserve group/Trash semantics and dismissal.
- [x] Downloads-only8DIP scrollbar allocation,3DIP face/5DIP hover, full-width
  transparent drag target and28DIP minimum height; share the file-list preview.
- [x] Stage5a2b2b2a: bind inspection to verified manifest content and live snapshot
  identities; recheck all payload checksums and freshly derive legal complete
  actions/counts. Do not trust a path, timestamp or a previous verification alone.
- [x] UI Check restore plan: snapshot on dispatcher, IO/validation off-thread,
  final choice-version/live-state check, cancellation/disposal and honest status.
  This is point-in-time preflight only, with no extraction or restore execution.

Next5a2b2b2b: owned-asset destination validation/rebasing and cancellable staging.
Then5a2b2b2c: recoverable atomic state commit, stale-draft refusal at the actual
write boundary, interruption/rollback tests and Restore execution UI. Keep current
settings/panels unless explicitly included in a later policy. Then content versions.


## 1.6 Preview: compact settings and shared colors

- [x] Inline parameter rows, responsive one/two-column layout and compact tabs;
  keep long instructions in per-section Help & details.
- [x] Shared theme/background/accent group with swatches, exact HEX, native Windows
  picker and automatic readable text. Preserve explicit Dock/Library overrides;
  offer an explicit Use shared colors everywhere action.
- [x] Persistent dock/library appearance preview, including idle/compact states,
  as controls scroll. Retain independent sticky Downloads layout preview.
- [x] Saved styles/reset/restart include shared background, with old settings
  inheriting their existing theme. Reuse frozen swatch brushes when unchanged.
- [x] Stage5a2b2b2b1: derive required owned payload count/bytes from freshly
  verified selected actions, deduplicate clipboard blobs and exclude settings
  icons/external originals. Read-only inventory; no extraction or restoration.

Next5a2b2b2b2: validate destinations, rebase owned references and cancellable
staging. Then5a2b2b2c: recoverable state commit, stale-draft refusal at the write
boundary and interruption/rollback tests before exposing Restore. Then content versions.


## 1.7 Preview: persistent saved/clipboard History and right-click collect

- [x] User priority: deliver stage6 now. History references canonical active/Trash
  clips, including old schema7 records, without copying images or opaque blobs.
  Saved/used history has no automatic expiry; duplicate captures update recency.
- [x] Compact Library History view: timestamp, search, multi-select, direct copy/
  paste/drag, restore to panel, selected removal and scoped clear confirmation.
  Saved Library/Trash/panel references survive history clear. New copies after
  confirmation opens are retained, including a newer recapture of the same ID.
- [x] Opt-in event-driven automatic clipboard capture, default off, pause, bounded
  busy retries, self-write suppression and Windows private-format exclusions.
  Auto-only clips stay out of regular Library/dock until explicitly saved/pinned.
  Existing storage limit pauses capture; no silent oldest-record eviction.
- [x] Right-click Save appends to the last visible tile/stack of the target panel;
  target protection is inherited. Left click remains normal Save; Shift-right-
  click and free-space right click retain options. Left-button dragging unchanged.
- [x] Schema8 migration with immutable pre-upgrade bytes, strict history fields and
  old archive schema validation before migration. Preserve formats/originals.

Next: continue5a2b2b2b2 owned-asset destination validation/rebasing and staging,
then recoverable restore commit. History extensions (per-app exclusion UI, richer
source/type filters) follow actual feedback. Send to Figma remains planned.


## Planned ShareX integration — research, 2026-11-06

Scope: design the automatic screenshot handoff requested by the owner. No app
integration or ShareX configuration is changed by this research-only update.
Candidate next delivery:1.8 Preview; current published installer remains1.7.

**Decision:** use ShareX's built-in After capture → Perform actions contract,
passing the saved image path to a short-lived ClipDrop receiver. Keep both apps
independently updatable. Do not fork ShareX, embed its libraries, scrape its UI,
modify its live JSON configuration or route screenshots through a web uploader.
A watched folder may be a later fallback; the primary flow must support custom
save paths without relying on the default Screenshots directory.

Verified source: released ShareX v22.2.0 and ExternalProgram from v18.0.1;
ClipDrop source e45e29070603100faf40d21042ff7f0be9fe35f4/schema8.
- [Official Actions instructions](https://getsharex.com/actions): save the image
  to a file, enable Perform actions and the action, pass `"$input"`; supports
  a hidden window. This is a one-time setup, not another click per screenshot.
- [ExternalProgram.cs, v22.2.0](https://github.com/ShareX/ShareX/blob/v22.2.0/ShareX.HelpersLib/ExternalProgram.cs):
  Run parses the input/output arguments, starts the process with
  UseShellExecute=false and calls WaitForExit. The receiver must terminate after
  durable handoff; starting the normal persistent UI in that same process would
  block ShareX until ClipDrop exits. Nonzero exit code alone is not surfaced by
  this Run implementation; ClipDrop needs its own bounded error/status reporting.
- [WorkerTask.cs, v22.2.0](https://github.com/ShareX/ShareX/blob/v22.2.0/ShareX/WorkerTask.cs):
  image clipboard copy can precede saving/file actions; active actions run in
  order and may replace Info.FilePath. Place the receiver after wanted image
  processors. DoFileJobs can also run during FileUpload when its advanced flag
  is enabled: scope setup to capture workflows and test an ordinary image upload.
- [TaskSettings.cs](https://github.com/ShareX/ShareX/blob/v22.2.0/ShareX/TaskSettings.cs):
  custom tasks can override inherited Actions/AfterCapture settings. Preserve
  existing hotkeys, editing, upload and action choices; never overwrite silently.

### First slice: prove the receiving boundary

- [ ] Add an explicit receiver mode or small installed helper. A proposed CLI
  such as `--import-sharex <file>` is a DESIGN ONLY and is not accepted by1.7.
  The current1.7 secondary launch only signals Show; it cannot deliver a path.
- [ ] Validate image bytes/type/size and local path; handle Unicode/spaces,
  incomplete/locked/missing/renamed files, read errors and bounded concurrent
  requests. Treat input as data, never execute it or construct shell commands.
- [ ] Make an owned, original-encoding copy so deleting the ShareX original does
  not break History. Keep the source untouched. Use atomic durable handoff,
  idempotent receipt and bounded queue/backpressure; a crash/restart must not
  turn an accepted screenshot into a silent loss or an endless duplicate.
- [ ] Receiver exits promptly after the durable handoff. Wake/start the existing
  desktop app in background through an authenticated current-user channel; only
  the main session writes Library state. Do not steal foreground or open Library.
  Distinguish queued from persisted; expose recoverable errors locally.

### Second slice: History collection and normal clip behavior

- [ ] Store typed capture origin separately from editable Group and SourceUrl.
  Migrate/version state and archives without guessing a source for old clips.
- [ ] Show a compact saved source view: History → Screenshots → ShareX. It is a
  collection/filter over canonical clips, not a second payload copy or a move of
  ShareX's physical folder. Search, multi-select, clear/remove, Copy/Paste/drag,
  To panel and keep-after-use must retain their1.7 semantics.
- [ ] Default integration saves to the active dock AND History, appending on the
  right. Offer History only in settings; changing target must not lose receipts.
- [ ] Suppress repeat handoffs and reconcile clipboard/direct capture carefully.
  Existing SameContent compares paths and native clipboard identity, not decoded
  image equivalence; newly cached images have GUID paths. Test PNG, JPEG/WebP
  re-encoding, metadata differences and rapid captures. Preserve native formats;
  do not merge ambiguous distinct screenshots or broadly drop ShareX OCR/text.

### Third slice: one-time connection UX and release gate

- [ ] Compact Settings integration page: actual installed receiver path, copyable
  arguments, supported ShareX capture-task instructions, pause, destination and
  last successful receipt/error. No permanent new dock toolbar buttons.
- [ ] Setup uses Save image to file + Perform actions, hidden receiver, image-only
  filter, empty output extension and Delete input disabled. Register the action
  for the intended screenshot workflows; preserve custom task overrides/actions.
- [ ] Pause must stop new screenshot imports, including a closed app; do not
  secretly accumulate private screenshots in a pending spool while paused.
- [ ] Native bridge tests plus a real ShareX capture: app open/closed, region/
  window/fullscreen, edited shot, custom path, rapid shots, duplicate event,
  clipboard auto-save on/off, image upload not intended as capture, pause,
  restart/corrupt receipt/full storage and update of each app. Verify History
  dark/light/narrow states, source metadata in backups, installer upgrade and
  unchanged clipboard/Chrome flows. Only then publish a new installer.

Existing1.7 Auto-save clipboard can already retain ShareX's copied images in the
general History, but does not identify a ShareX source or auto-pin them. It is an
interim option, not the proposed direct integration or a shipped ShareX folder.

## 3.7 Preview — integration status

The ShareX direct receipt and screenshot folder intake, History source filter,
selected-clip backup restore with undo, appearance packs and native dock changes
are implemented. Setup: [ShareX](SHAREX.md). Recovery: [restore](BACKUP_RESTORE.md).

Figma Desktop capture and delivery through Send to Figma 1.3.1+ are implemented.
Next, verify both directions in a real editable Figma Desktop document: delayed
PNG capture, ordered delivery, insertion acknowledgements, disconnected receiver
and a destination switch while the batch is being sent.

Decoded-pixel reconciliation of re-encoded screenshots and richer restore scope
remain separate work. Preserve originals, opaque clipboard formats and live
preferences during import/restore.

## 3.8 Preview — UI/UX & companion status

Strict `R=G=B` Graphite (`#111111`) and Paper (`#F5F5F5`) palettes, Windows 11
DWM title bars, themed confirmation/prompt dialogs, segmented 2–4 choice groups,
square multi-select/filter checkboxes, inline HEX editing with safe reset/focus
guards, slider double-click resets with extended numeric bounds, `modified`
settings search, `Ctrl+S` save, full `ClipDrop.Settings` / `ClipDrop.SettingsDefaults`
paste/promote flows, and the upgraded `R=G=B` Chrome MV3 popup with recent
synced files peek, segmented sync cadence, and `ClipDrop.ChromeCompanion` packs
are implemented.

