# ClipDrop · Astra Round 1

Source patch for **4.3 Preview** (native 4.3.0, shelf schema 15). Made by Nasaat. The original MIT license, repository attribution, product identity, installer AppId, Chrome extension key, permissions and native host name remain in effect. This patch does not publish or replace a release.

## Apply the patch

Start with the exact contents of the supplied ClipDrop.zip. Preserve local changes first. From the directory containing the two archives, use a fresh destination and overlay the patch at the level containing Directory.Build.props.

```powershell
Expand-Archive .\ClipDrop.zip -DestinationPath .\ClipDrop-R1
Expand-Archive .\ClipDrop_astra_r1.zip -DestinationPath .\ClipDrop-R1 -Force
Set-Location .\ClipDrop-R1
```

The input ZIP has SHA-256 `3fc94f67f4c49c0cce7d8ba92c5e9cd70cf28889623b9ad2edd80640bd159593`. The patch contains changed and new source-tree files only. No deletion step, generated build trees, executables, user data or package caches are needed. To roll back the source, return to a clean extraction of that input ZIP. Keep any real library data separate from source and QA work.

## Changes to daily use

- In Settings, press **Ctrl+Shift+C** to copy portable settings or **Ctrl+Shift+V** to review clipboard settings. **Backups → Import settings…** reads a file. The scrollable review shows the reported changes and the scope. The portable action preserves workstation paths and display positions. Full settings JSON includes them. Library backup ZIPs remain a separate workflow.
- Edits made while validating a snapshot cancel the pending import. Style merging and default promotion complete on a candidate before updating the live settings. A failed validation leaves the previous undo available. A later edit invalidates undo to protect newer work. If the disk write fails, the UI keeps edits open and reports the failure.
- The Chrome popup has its own **Copy settings** and **Import settings** commands. Import shows a profile-only diff. **Paste settings** remains a quick apply action. The profile format excludes download paths, URLs and profile identity. An invalid clipboard does not echo unrelated content. The manual editor works when clipboard access is blocked.
- RU/EN shortcuts use WPF virtual keys and browser physical key codes. Text editors keep their editing shortcuts. On a download row Ctrl+Shift+C copies its path. Shift+Enter reveals the eligible file in its folder. Download events remain active with the timer set to Off. Turning off Share requests an empty desktop catalog for that profile. An offline host must acknowledge a later sync to clear the old desktop copy.

## Audit and implementation

| Area | Finding and change |
| --- | --- |
| WPF appearance | The supplied archive lacked the application ICO and Glass PNG resources. The included SVG now supplies the neutral multi-size ICO. Embedded line geometries cover 28 roles plus alternate Save and Downloads icons. Frozen previews preserve alpha. Grayscale projection applies to custom accents, backgrounds, picker previews, shell icons and imported art. Saved RGB values and actual media content are preserved. No colored left selection rail is used. Invalid fields have a heavier outline and automation status. |
| Motion and display | Press feedback works with the keyboard. In-flight animations settle when Windows motion or app animation is disabled. Disclosure and recycled row clocks are reset. Layout rounding, work-area fitting and coalesced DPI changes cover the main views. Docks and Downloads reconcile physical placement after scale changes. Very short work areas temporarily hide the Settings preview. |
| Clipboard and OLE | Automatic capture checks privacy markers under the clipboard lock, including markers beyond the format enumeration cap. It uses deferred retries and abandons stale or paused work. Restore verifies unique formats and prepares zero-initialized memory before emptying the clipboard. Foreground and sequence checks cancel stale paste requests. Only dispatched pastes or accepted external copies can archive unprotected items. Original files stay in place. |
| Transfers and memory | Foreign OLE objects stay on the STA. Virtual files stream into exclusively created paths through a 64 KiB buffer, with declared-length checks, Unicode basename isolation, allocator-padding removal and rollback of partial outputs. Seekable image streams use a single exact-sized byte array and restore position. Non-seekable reads use bounded pooled scratch space. Thumbnail decoding considers portrait height and the 64-megapixel guard. Concurrent rows share in-flight metadata, thumbnail and shell icon work. |
| Persistence | Strict UTF-8 reads accept one file BOM and detect duplicate JSON keys. Future shelf schemas are checked before binding incompatible fields. A failed reload revokes write permission. Reload waits for earlier saves. New edits get another autosave attempt after an older write fails. Content-addressed blobs, icons and Figma previews verify existing files on reuse. Redirected managed entries and oversized settings files are rejected. |
| Native messaging | The one-message host checks the exact origin, length, UTF-8 JSON, field set, profile GUID, safe integer revision, dates and drive-qualified filenames. It caps incoming frames at 512 KiB and bounds the input wait to 15 seconds. Bad messages receive a path-free error. A named mutex serializes profile admission, revision comparison and atomic replacement. Legacy catalogs are filtered at scan time. |
| MV3 | Privacy and completion checks run before sorting and deduplication. The winning entry supplies its own download ID. The worker serializes schedule changes and coalesces sync requests. It rechecks sharing and limits before and after sending. A pause clears the preview even during a failed host call. The popup preserves selection and focus on refresh, uses grapheme-aware shortening, guards stale async work, supports reduced motion and includes light and dark styles compatible with its declared Chrome floor. |
| Installer and packaging | Setup and uninstall share a lock. Setup requests graceful shutdown through the existing named event, checks legacy uninstall errors, rejects overlaps with the data directory and declares per-monitor DPI support. Registration cleanup checks host ownership. Packaging limits cleanup to owned staging paths, hashes in chunks, and rejects unsafe Windows names, redirected inputs and case collisions. The generated NSIS removal list uses literal files and deepest-first empty directories. |

The supplied archive also lacked the video referenced by the Windows test project. The new one-second silent synthetic MP4 follows the existing Fixtures/README.md recipe. It is test data only. No new runtime dependency was introduced.

## Verification

Validation used a clean source extraction with the patch applied. The original portable baseline was 531 Core checks and 15 Node tests.

| Check | Result |
| --- | --- |
| .NET 10.0.405 Core runner | 563 checks passed, including generated RGB palettes and path cases, UTF-8, concurrent asset writers, reload ordering, native framing and profile limits |
| Node browser suite | 27 tests passed, including worker events, RU shortcuts, import review, duplicate IDs, pause races, storage failures and a 300-call burst |
| Python standard library | 8 packaging and neutral-style checks passed. 5 Linux subprocess tests passed against actual managed host pipes, including malformed messages, a stalled sender and competing host processes |
| Windows-targeted Release build | WPF app, Windows probe project and BrowserHost cross-compiled with zero warnings and zero errors |
| Packaging | Windows x64 self-contained publish, NSIS 3.11 compilation with warnings as errors, and portable ZIP integrity check completed locally |
| Popup integration | Headless Chromium rendered the actual HTML, CSS, popup and worker modules. A local harness supplied Chrome APIs and passed messages to the compiled .NET host. Three files became two after a reviewed import, then zero on pause. Light and dark 360 × 590 captures each had zero non-gray pixels in the tested states. |

### Allocation sample

Two Release runs per revision measured the same in-memory 4,779,331-byte shelf with 1,000 text items. Each item consisted of a short Cyrillic label, an emoji, a newline and 4,096 ASCII characters. A temporary .NET harness ran `StateStore.ReadSnapshot` three times to warm up, then measured eleven calls per process with `GC.GetAllocatedBytesForCurrentThread` and `Stopwatch.GetTimestamp`. Each call verified the item count and text. Process order was original, patched, patched, original.

| Per call | Supplied 4.3 | Astra R1 |
| --- | ---: | ---: |
| Median managed bytes allocated on the calling thread, both runs | 18,512,936 | 8,957,624 |
| Median elapsed time per run | 48.77 and 48.34 ms | 41.27 and 31.68 ms |

The sample allocated **51.6% fewer managed bytes** per read. This measures deserialization in a shared Linux environment. Timing is sensitive to competing work. The sample excludes disk access, UI rendering, process startup and peak working set.

### Repeatable checks

From the repository root with .NET 10, Python 3 and Node.js 22 or later, run the following. Build the Release host before Python discovery to enable the Linux process tests.

```text
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet build src/ClipDrop.BrowserHost -c Release -m:1
dotnet build tests/ClipDrop.Windows.Tests -c Release -m:1
node --test tests/browser/downloads.test.mjs
python -B -m unittest discover -s tests -p "test_*.py" -v
python -B scripts/release-version.py
```

Packaging requires the Windows runtime packs and NSIS 3 for the installer. Use fresh build output locations. The scripts intentionally refuse to replace issued artifacts.

```text
python -B scripts/package-installer.py
python -B scripts/package-portable.py
```

### Remaining Windows checks

The validation host ran Linux. The full Chrome process could not create its local singleton socket. The headless integration used simulated extension APIs and actual binary host pipes. Windows CI retains the installed extension and WinExe checks, including the updated popup review and pause flow. Run these on a disposable Windows x64 test account with an interactive desktop before shipping. The install and clipboard probes modify that account’s local application data and clipboard.

```powershell
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
./scripts/test-browser-host.ps1
./scripts/test-chrome.ps1
./scripts/test-install.ps1
```

Verify real OLE applications, mixed 100%/150%/200% displays, Windows motion changes, Explorer, RU/EN layouts, and upgrade/uninstall on that desktop. The lexical download policy cannot establish that a mapped drive is physically local or prevent every filesystem race. Accessibility overrides may use system colors. No measured Windows speedup, formal accessibility certification or native installation result is claimed. Follow the repository version policy before publishing new release binaries.
