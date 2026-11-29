# Selected-clip restoration — 2.2 Preview

Settings → Backups → Inspect backup verifies the archive before showing choices.
New IDs default to Add; changed/current-Trash IDs default to Keep. Identical clips
cannot acquire a replacement choice. Restore selected clips rechecks everything.
Settings-only import/export remains independent and unchanged.

## Contract

- Import selected active archive clips only, up to the existing5000 active limit.
  Current settings/panels/stacks/active panel/window objects are retained. Archived
  Trash, settings, panel definitions and intake journals are not imported.
- New clips enter Library unpinned; explicit current-Trash recovery regains its
  existing current panel membership. Replacement retains current membership.
- External originals remain references. Owned payloads receive generated paths
  beneath assets/restored/<transaction>. Clipboard blobs retain exact hashes and
  bytes beneath assets/clipboard. Existing damaged blobs fail without overwrite.
- One bounded streaming archive verification feeds choice validation and staging;
  selected streams from the reopened ZIP are rehashed against the verified manifest.
  Cancel, receipt collision, unsafe destination and capacity failure do not commit.
- Deny-write/deny-delete FileShare.Read leases hold every prepared payload through
  commit on Windows. They are released on success, failure, cancellation or close.
  This native sharing behavior is covered by a compiled probe, not a Linux pass.
- Archive IO and payload staging are off the dispatcher. The final metadata-only
  save drains prior writer tasks, checks exact disk bytes under the writer gate,
  uses flushed temporary metadata + File.Replace, and adopts memory without an await.
  Live UI changes during staging cause refusal. Existing autosave acknowledgements
  cannot mark an older revision current after adoption.

## Interruption and recovery

| Boundary | Durable library | Retained evidence |
| --- | --- | --- |
| Verification or payload preparation fails | Previous shelf | Own partial staging and any before snapshot |
| Preparation completes, before commit | Previous shelf | recovery/restores/<transaction>/before.json and after.json, prepared assets |
| Atomic metadata replacement fails | Previous shelf | Exact before/after files and original error |
| Replacement succeeds, then process exits | Restored shelf | Exact before/after files, normal shelf.json.bak and all old/new assets |

There is no second live store and no automatic pruning or blind replay. Loading
still follows the existing canonical shelf/.bak recovery policy. Exact pre-restore
metadata is kept separately from the rotating .bak and remains available for scoped
support/recovery. Do not blindly overwrite a newer shelf with those snapshots.

Undo restoration is session-scoped and accepts only the exact unchanged result of
the last restoration. It creates another durable before/after record and uses the
same guarded atomic writer. A new edit/intake/settings change disables Undo, and
an unmarked/disk-only change is still rejected at the final byte comparisons.

The Windows restore probe is tests/ClipDrop.Windows.Tests with an output folder plus --restore-only.
