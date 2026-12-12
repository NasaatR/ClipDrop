# ClipDrop 4.6 Preview verification

The checks below refer to the supplied W35 tree and this release only. The build host ran Linux x64 with .NET SDK 10.0.405. All test profiles and downloads were isolated fixtures. Timeouts observed during resource contention were rerun with the original deadlines after the packaging workload finished.

## Results

| Surface | Evidence |
| --- | --- |
| Core | 642 checks passed. Includes 256 clipboard sequence updates, a 64-image collision and recovery scenario, file safety, Merge and Replace, portable settings and Unicode transport. |
| Windows desktop | The Release build of the WPF app and Windows test project completed with zero warnings and zero errors. The test binary was compiled only. |
| Browser host | The Release build completed with zero warnings and zero errors. All 9 isolated process tests passed, including validation, concurrent revisions, Unicode replay, BOM rejection and an incomplete frame with an open pipe. |
| PowerShell | PowerShell 7.5.11 and 7.6.9 passed the native protocol script on Linux, including a busy host, retry with 100 items, stale acknowledgement and pause. On older Unix runtimes, the test holds the named mutex through a .NET 10 child in the Core test project. Windows uses a native named mutex from the shell in both editions. |
| Companion | 40 Node tests passed with simulated Chrome APIs. The separate Node transport integration passed with the real .NET host. The fixture discards an acknowledgement, verifies all 200 paths in the saved catalog and checks that pause clears the catalog. |
| Popup | Chromium 143 rendered 20 states from the packaged companion with a simulated Chrome API. Both themes, widths 320 and 360, and connected, filtered, review, preferences and paused states passed. The pixel check detected zero chromatic pixels outside semantic elements. This result applies to the popup. |
| Packaging | 18 Python tests passed. The self-contained win-x64 publish and NSIS installer build completed. The release includes the installer manifest, companion and SHA-256 files. An independent check validated the installer CRC and found the SHA-256 digest of every one of the 511 published files in the decompressed NSIS data. |

The Chrome archive was checked against both its source and the files accompanying the desktop publish. Its manifest matches the supplied manifest except for the version fields. The final archive check compares the included files with their sources, verifies ZIP CRCs, checks the installer digest and every published payload hash, and checks for missing original source paths. Prior 4.5 generated artifacts are superseded. Source licenses, notices and the Windows workflow are retained.

## Reproduce

Run from the repository root in a clean working copy. Keep the delivered `artifacts/release` separately before rebuilding, as the packaging scripts protect existing release files. To run the Linux checks, enable Windows targeting for cross-builds, install the .NET 10 SDK and provide Node, Python, PowerShell 7 and Chromium. The popup test uses Playwright and Pillow. Use a disposable output directory.

```sh
dotnet run --project tests/ClipDrop.Core.Tests -c Release
dotnet build tests/ClipDrop.Windows.Tests -c Release -p:EnableWindowsTargeting=true
dotnet build src/ClipDrop.BrowserHost -c Release -p:EnableWindowsTargeting=true
node --test tests/browser/downloads.test.mjs
node --test tests/browser/host-transport.test.mjs
python3 -B -m unittest discover -s tests -p test_browser_host.py -v
python3 -B -m unittest discover -s tests -p test_packaging.py -v
pwsh -NoLogo -NoProfile -File scripts/test-browser-host.ps1
python3 -B tests/browser/popup_ui.py --source browser/chrome --browser "$CHROMIUM" --output artifacts/popup
```

## Windows validation still required

The Linux build did not run Windows PowerShell 5.1, the Windows desktop suite, installer or uninstaller, the active Windows clipboard, or the end-to-end Chrome registration and download test. The additional Linux Chrome integration attempt stopped at browser startup because the environment denied the browser's singleton socket. The real host pipe test and the popup test cover separate boundaries.

Use a disposable Windows session for the remaining checks, including the upgrade from the previous release. Run the existing workflow commands in order in a clean copy. The workflow includes an additional startup and graceful shutdown probe. The host test uses a BOM for the PowerShell source encoding only. Its stream checks require BOM-free UTF-8 bytes.

```powershell
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- --round2-only artifacts/qa
dotnet run --project tests/ClipDrop.Windows.Tests -c Release -- artifacts/qa
pwsh -NoProfile -File scripts/package.ps1
powershell.exe -NoProfile -File scripts/test-browser-host.ps1
pwsh -NoProfile -File scripts/test-browser-host.ps1
pwsh -NoProfile -File scripts/test-chrome.ps1
pwsh -NoProfile -File scripts/test-install.ps1
```

For manual acceptance, check physical shortcuts on both layouts and keyboard-only row actions. Verify the original colors of a multi-color capture in both themes. Enable site sharing and an image rule, download two different files with the same name and confirm distinct copies, untouched originals and no additional copies after Sync now. Disable sharing and verify new downloads no longer provide a site. See `ASTRA_CHANGES.md` for the retention window and opt-in behavior.

