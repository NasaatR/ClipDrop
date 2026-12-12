# ClipDrop 4.5 Preview · Round 2

This is a source overlay for `ClipDrop_r2_input.zip`, the delivered 4.4 Preview tree. The base ZIP has SHA-256 `116d4854117746cb3bcb2dd499d2a22f6b15defd446a6b2a4be3b6a1bd155536`. The project requires a new number for changed delivered bytes. The next step is 4.5 Preview, with `4.5.0` in `Directory.Build.props` and the MV3 manifest. There is no new tag or public release.

## Apply the source patch

Start with both ZIPs in the same folder and a fresh destination. The patch contains changed and new files at project-relative paths. Use it with the original source archive.

```powershell
Expand-Archive -LiteralPath .\ClipDrop_r2_input.zip -DestinationPath .\ClipDrop-R2
Expand-Archive -LiteralPath .\ClipDrop_astra_r2.zip -DestinationPath .\ClipDrop-R2 -Force
Set-Location .\ClipDrop-R2
python -B scripts/cleanup-r2.py
```

ZIP extraction cannot remove retired files. The final command verifies both source paths and original SHA-256 values before deleting either file. It accepts CRLF checkouts and skips missing files. If either file was edited locally or redirected, review the conflict. Running the command again on a clean tree is safe. It never enumerates user clips, data folders or custom assets.

## Update Chrome independently

Choose one build command, `python -B scripts/package-chrome.py` or `.\scripts\package.ps1 -ChromeOnly`. The first uses only Python 3 and its standard library. The PowerShell entry point calls the same builder before any .NET or NSIS lookup. Full `.\scripts\package.ps1` builds setup and the companion together.

The outputs are `artifacts/release/ClipDrop_v4.5_chrome-companion.zip` and `ClipDrop_v4.5_chrome-companion.zip.sha256`. For another build use `python -B scripts/package-chrome.py --output artifacts/check-2`. Existing ZIPs and checksums are protected. The ZIP contains the connection guide and seven files under `chrome/`, including the license. The builder checks the native and display versions, fixed public key identity, MV3 entry points, permissions and Incognito policy. It verifies ZIP contents and uses fixed file ordering, permissions and timestamps.

1. For a first connection, run **Settings → Downloads → Connect Chrome** in the desktop app. Extract the companion ZIP to a permanent folder. At `chrome://extensions`, enable **Developer mode** and select the inner `chrome` folder with **Load unpacked**.
2. For an update, extract the ZIP separately and copy the contents of its `chrome` folder into the folder already loaded by Chrome. The bundled location is `browser\chrome` under ClipDrop. Keep `manifest.json` directly there. Retain the installed extension and profile.
3. Choose **Reload** in each connected profile and **Sync now** in the popup. Look for **Connected**. If the desktop app moved, run **Connect Chrome** again.

The standalone ZIP still relies on the desktop host. Schema 15, the installer AppId, `com.nasaat.clipdrop.downloads`, the extension ID `iedbmkchlbjjabmopniipnffmdjdpmmn`, permissions and message format are unchanged. The Windows Chrome integration check verifies the sidecar and loads the extracted release ZIP.

## What changed

### Reference audit and resources

- Checked C#, XAML, project items, tests, documentation, build tools and packaging. `src/ClipDrop.Windows/Services/EmojiGlyphs.cs` had only its declaration and SDK implicit inclusion. The active renderer uses `AppIcon`, `Icons.xaml` and `IconAssets`. Packaging tests check all 28 roles and both alternate geometries.
- `tools/glass_icons.py` wrote retired Glass artwork. There were no Glass PNGs in the supplied archive and no runtime loader for that path. The guarded cleanup removes only the unused generator and emoji helper. Custom PNG loading, authored icon exports, credits and license notices stay in place. The installer still uses the legacy Inno definition for its AppId check.
- The supplied tree referenced two missing binary resources. Rebuilt `Assets/ClipDrop.ico` from the supplied neutral SVG. `tools/brand_icon.py` verifies every encoded size and needs CairoSVG and Pillow only for regeneration. Restored the synthetic `Fixtures/sample.mp4` from the documented FFmpeg recipe for Windows tests. It stays out of the application package.

### Library and WPF

- A per-window index keeps group choices, panel membership and tab ordering for one shelf revision. Extending a search narrows the previous result. Backspacing, changing tabs, groups or history sources widens the candidate set as needed. Session, panel and restore changes invalidate cached objects, including replacements with the same ID.
- Search checks title, text, group and stored file path without opening files. Input waits 65 ms, clearing is immediate, and Down or quick paste flushes the latest term. Counts fit the narrow header. A hidden selection cannot keep its actions enabled.
- Press feedback follows the actual button state. Both switch styles translate the knob within the track. Short tab fades leave typing alone. Disabling motion settles interruptions and respects the owner's base opacity. Outlines use neutral brushes across all themes without colored left borders.

### Popup and native host

- The recent list reports the newest 25 separately from the synced total. `Ctrl+F` or `/` filters names and folders. Arrow keys, Home and End move between rows. Enter copies a path and Shift+Enter shows the folder. Focus follows the same path and action across refreshes.
- Status distinguishes the last sync, an in-flight request, a paused profile and a failed connection. Repeated clicks share the pending manual sync. Pausing hides stale rows and clears search. Invalid settings stay in review with Apply disabled. File names are text nodes. Neutral styling includes focus, controls and file icons, with platform forced colors respected.
- The binary host probe uses UTF-8 with a script BOM for Windows PowerShell, an explicit origin argument, three-argument stream writes, concurrent output draining and bounded waits. Each run uses its own profile and fixture. It checks Unicode paths, bad origins, malformed JSON and UTF-8, strict fields, replay and pause without modifying the original fixture.

## Verification

| Check | Result and scope |
| --- | --- |
| .NET 10 Release | 588 Core checks passed on Linux, including 25 new Library checks. The archived Core suite reported 563 on this host. |
| Windows projects | WPF app and Windows test runner cross-compiled with zero warnings and errors. The isolated `--round2-only` runner uses routed events, control state and offscreen captures. |
| Chrome | 31 Node tests passed. 20 Chromium captures at 320 and 360 px across dark and light themes contained zero non-gray pixels. The popup test uses the real packaged HTML, CSS and JavaScript with simulated Chrome APIs and clipboard. |
| Resources | All seven icon sizes from 16 to 256 px have equal RGB channels. The media fixture is one second of H.264, 320 × 180, 12 frames. |
| Host and packaging | 18 packaging checks and five Linux host subprocess tests passed. PowerShell 7.5.12 exercised the real managed host. PSScriptAnalyzer reported zero syntax, command or type compatibility findings for Windows 5.1 and 7.0 profiles on the host probe and packaging entry point. |
| Release packaging | The standalone builder produced identical bytes through Python and PowerShell. All eight browser files match the portable ZIP and the NSIS installer manifest. Archive integrity and SHA-256 checks passed. |

### Search measurement

A local Release microbenchmark compared the previous per-query pin set, sort, filter and materialization with a warm index. It used 5,000 text clips, 40 groups, every tenth clip pinned, each text containing 240 filler characters and `заметка` plus its number. Nine successive terms extended from `з` to `заметка 4999`, backed up to `заметка 49` and cleared. Ordered results were compared before timing. After eight warm-ups, 31 alternating runs gave the following medians.

| Nine queries | Elapsed | Managed bytes allocated on the calling thread |
| --- | ---: | ---: |
| Previous query work | 36.628 ms | 1,793,352 |
| Reused index | 20.308 ms | 431,888 |

This measures sorting and matching only. It excludes index construction, debounce, WPF layout, rendering and real clipboard traffic. The timing is machine-specific.

### Reproduce the checks

```powershell
dotnet run --project tests/ClipDrop.Core.Tests -c Release
node --test tests/browser/downloads.test.mjs
dotnet build src/ClipDrop.BrowserHost -c Release
python -B -m unittest discover -s tests -p "test_*.py" -v
dotnet build tests/ClipDrop.Windows.Tests -c Release
```

For the optional browser probe install Playwright, Chromium and Pillow in a development environment. Run `python -B tests/browser/popup_ui.py --source path/to/unpacked/chrome`. Pass `--browser` with an existing Chromium executable if needed. Captures go under `artifacts/qa`.

### Windows checks still required

The Linux build environment cannot execute WPF, Windows PowerShell 5.1, the Windows installer or registered Chrome-to-Windows native messaging. The Windows workflow includes both shells and the focused UI checks. The previous Windows results apply to the base release. No live gesture or installation result is inferred from cross-compilation.

```powershell
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --round2-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --ui-audit-only artifacts/qa
.\scripts\package.ps1
powershell.exe -NoProfile -File .\scripts\test-browser-host.ps1
pwsh -NoProfile -File .\scripts\test-browser-host.ps1
```

Use a clean release output directory for the combined build. Run the existing full Windows suite and native Chrome, startup, upgrade and uninstaller gates on an isolated Windows runner before issuing release assets. The focused Round 2 tests avoid `SendInput`, system clipboard writes and desktop screenshots.

Made by Nasaat · MIT
