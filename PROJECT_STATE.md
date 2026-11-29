# ClipDrop 3.7 Preview

ClipDrop is a local Windows dock for storing and transferring files, images,
text and clipboard formats. This release builds on public 1.7 (main baseline
152ed1d16c102f7ce5a164c56baccce90dbc99e7) and retains the per-user application
identity, saved panels, library and appearance overrides. Current data schema: 15.

- ShareX: folder intake or direct Action, with source filtering in History.
- Backups: inspect, restore selected clips and undo the last restoration.
- Appearance: glass icons, editable presets and appearance packs. Save offers
  Floppy disk or Bookmark; Keep after use has a red accent.
- Figma: capture fresh selection PNGs from Figma Desktop; send up to 20 images
  through the installed Send to Figma 1.3.1+ helper. Its receiver owns insertion
  and sends acknowledgements. Local clips and clipboard contents stay available.
- Distribution: NSIS retains the installation directory and app identity when
  upgrading from Inno. The Windows workflow builds and checks the exact commit.

Verification commands are in AGENTS.md and README.md. Core 514 and Chrome 9
checks passed locally, along with Release builds, portable packaging and the
published BrowserHost pipe test. See GitHub Actions for native UI/installer
checks and release status. A Windows build or simulated acknowledgement does not
verify the Figma Desktop canvas.

Next: exercise both Figma directions on a real editable document, including a
slow PNG capture and a destination change during delivery. See docs/ROADMAP.md.
