# ClipDrop 4.6 Preview

Current base and delivery scope are in [ASTRA_CHANGES.md](ASTRA_CHANGES.md). See [VERIFICATION.md](VERIFICATION.md) for executable checks and remaining Windows validation. Keep the 4.6.0 native version, the installed identity and settings when reproducing this package. The browser remains optional. No public release or repository write was made. Development areas covered include Windows delivery, version identity, settings persistence, keyboard access, motion and error reporting.

## Historical 4.5 handoff


This source revision follows the delivered 4.4 Preview. It keeps data schema 15,
the per-user install identity, the Chrome extension key and the native host contract.
No release has been published as part of this source delivery.

- Library caches group names, panel membership and tab ordering for one shelf revision. Session and dock changes invalidate that cache. Search extends the previous matches only in the same scope.
- WPF uses control state for press feedback and switch motion. The compact header constrains long result counts. The focused Windows runner `--round2-only` uses routed events, isolated test state and offscreen rendering.
- Chrome and desktop builds share eight allowlisted files. Run `python -B scripts/package-chrome.py` for the separate ZIP and checksum. Both Windows PowerShell 5.1 and PowerShell 7 exercise the published host in Windows CI.
- The SVG supplies the neutral Windows icon. The retired emoji helper and Glass generator have no production callers. The overlay cleanup checks their original contents.

See [Round 2](ASTRA_CHANGES_R2.md) for reproduction, checks and Windows acceptance still required. [Round 1](ASTRA_CHANGES.md) and [release history](docs/HISTORY.md) preserve previous work.
