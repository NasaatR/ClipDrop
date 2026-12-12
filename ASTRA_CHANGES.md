# ClipDrop 4.6 Preview

Full Windows x64 source and companion. Built from the supplied 4.5 Preview tree in `W35_ClipDrop_v46_Ultra.zip` (SHA-256 `dc35325aeb31c7c3131ad1eec133f73f69db45bef9f11ee3f82a67eb6b1ab017`). No overlay or cleanup script is needed. The 4.4 and 4.5 reports remain available as historical notes. No public release was issued.

## First use

1. Close the running app and launch `artifacts/release/ClipDrop_v4.6_windows-x64_setup.exe`. The app and native host include the .NET runtime. For an update, keep the same Windows account and existing installation folder.
2. In ClipDrop, open **Settings → Downloads → Connect Chrome**. Extract the companion archive to a permanent folder and load the inner `chrome` directory from `chrome://extensions` in Developer mode. To update an existing copy, replace the files in the loaded directory, keep the same profile and choose **Reload**. Run **Sync now** and check the connection status.
3. To route newly completed image downloads, enable **Preferences & snapshots → Share site names for routing** in the companion and configure **Settings → Naming & Routing** on this PC. Choose a trusted destination. Test with one image first. The original remains in place. Site sharing is optional. Do not expect past downloads to be copied when you enable rules.

## What changed

### Capture and Chrome transport

The native host still accepts one request per process from the original extension ID. Each frame has a four-byte little-endian byte count followed by strict UTF-8 JSON. No signature or text stream wrapper is used. Oversized, truncated, malformed or BOM-prefixed input is rejected before changing the catalog. Responses distinguish a durable replacement, a matching replay, a conflicting or older revision, and a transient failure. The acknowledgement carries the saved revision. The PowerShell script itself can carry a source BOM for Windows PowerShell 5.1. The bytes written to the native stream never include one.

The companion retains its existing permissions, local-only storage and Incognito exclusion. The site field is opt-in. It contains only a normalized hostname from the referring page or download origin. Full URLs, query strings, credentials and page titles stay out of the native payload. Browser history is never opened directly. Review the local profile's site-sharing switch separately from portable preferences.

Clipboard history remains off by default. Windows clipboard notifications are read on the STA dispatcher without the former trailing 180 ms wait. A busy read retries with bounded delays. A newer sequence takes priority over an obsolete retry. A missed observed sequence reports a count without logging clipboard contents. No software can reconstruct clipboard contents that were overwritten before Windows exposed them. Private clipboard markers, pause, Figma capture and ClipDrop's own writes still take precedence.

### Naming, routing and safety

Create up to 32 rules for image downloads. Match an exact domain or include its subdomains. A more specific matching domain wins. The template accepts `{name}`, `{domain}`, `{date}`, `{time}` and `{format}`. Date and time use UTC. The original extension is appended automatically. For example, `{domain}_{date}_{name}` turns `Poster.webp` from `studio.example` on 2026-12-12 into `studio.example_2026-12-12_Poster.webp`. Existing names get a suffix. A local journal tracks retries. The destination must be an existing local directory. Image eligibility follows the file extension. ClipDrop does not inspect download contents for safety or open routed files.

**Export & Import** previews snapshots before applying them. **Merge** applies incoming preferences, keeps the current workstation folders and display positions, and combines presets, icons and site rules with local entries taking precedence on conflicts. **Replace** applies the supplied collection and full workstation settings. Portable snapshots keep local folders, monitor positions and routing rules in both modes. Full snapshots may include private folder and domain names. Review a full export before sharing it. Changing rules through an import pauses copying until you enable it locally again. Library clips and Trash are outside these settings operations.

### Recovery boundaries

The browser catalog is a recent list. Each profile is limited by the configured item count (maximum 200) and a 400 KiB sender budget. The native reader rejects frames above 512 KiB. The floating view shows at most 40 entries, the popup up to 25. An alarm retries after 30 seconds, backing off up to 15 minutes even when periodic sync is off. A pending sync is recoverable from the profile's latest downloads. Keep items in Chrome until sync succeeds. The busy-host retry path checks for newer settings, erasure and pause before replay. A paused or offline profile may still have the previous desktop list until acknowledged. Reconnect and use **Sync now** to confirm the clear. A bounded list cannot guarantee recovery of erased downloads, deleted source files or items already outside the configured window.

### Productivity

The Library uses Windows virtual keys in both RU and EN. **Ctrl+,** opens Settings. **Ctrl+Shift+P** previews one selected clip. **Alt+Right** enters row actions, arrow keys move between them, Enter or Space activates the focused command and Escape returns to the row. Global **Ctrl+Alt+Space** toggles the dock and **Ctrl+Alt+L** opens the Library. Settings lists the shortcuts and reports registration conflicts.

Grayscale light and dark surfaces keep the existing appearance overrides. Format, destination and status indicators carry semantic color and text. Captured artwork keeps its own colors. Using an external copy-drop or dispatching a paste still follows the existing Keep and Trash rules.

## Verification and limits

See `VERIFICATION.md` in the source root for tests run on this build. A cross-build can validate Windows resources, XAML and binaries. Interactive Windows behavior, installation, upgrades, protected clipboard formats and third-party application gestures require a Windows session. The included Windows workflow retains its full WPF run, both PowerShell editions, native Chrome transfer and installation checks.
