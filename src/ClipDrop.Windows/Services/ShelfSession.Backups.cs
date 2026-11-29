using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClipDrop.Core;

namespace ClipDrop.Windows.Services;

public sealed partial class ShelfSession
{
    private bool _restoringBackup;
    private PreparedBackupRestore? _lastBackupRestore;
    private long _undoBackupRevision = -1;
    public bool CanUndoBackupRestore => _lastBackupRestore is not null && !_disposed && !_restoringBackup && _undoBackupRevision == _revision;

    public async Task<BackupActionCounts> RestoreBackup(string path, BackupPreview inspected, BackupActionPreview plan,
        Action<BackupProgress> progress, CancellationToken cancellation)
    {
        _save.Dispatcher.VerifyAccess(); CheckRestoreAvailable();
        _restoringBackup = true;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            // Persist even a pristine empty installation and drain earlier queued
            // saves. Preparing works from exactly the inspected UI snapshot.
            if (!TrySave()) throw new IOException("Current library could not be saved. Retry saving before restoring.");
            var before = BackupSnapshot();
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(before)) != inspected.CurrentIdentity)
                throw new InvalidOperationException("Library changed since inspection. Inspect the backup again.");
            _store.Save(State);
            using var prepared = await Task.Run(() => BackupArchive.PrepareRestore(Root, path, before, inspected, plan, progress, cancellation), cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (_disposed) throw new OperationCanceledException();
            if (_activeDrag is not null || IsPasting) throw new InvalidOperationException("Finish the current transfer and inspect the backup again.");
            if (!prepared.Matches(BackupSnapshot())) throw new InvalidOperationException("Library changed during preparation. Inspect the backup again.");
            var result = prepared.ReadResult();
            _store.CommitRestore(prepared);
            // No await/dispatcher yield between disk commit and adoption. Keep
            // settings, panels and unchanged live item objects used by other views.
            var selected = plan.Clips.Where(c => c.Action != BackupPlannedAction.Keep).Select(c => c.Id).ToHashSet();
            var live = State.Items.ToDictionary(i => i.Id);
            result.Items = result.Items.Select(i => !selected.Contains(i.Id) && live.TryGetValue(i.Id, out var existing) ? existing : i).ToList();
            result.Trash = State.Trash.Where(t => !selected.Contains(t.Item.Id)).ToList();
            _lastBackupRestore = prepared;
            AdoptRestoredClips(result);
            return prepared.Counts;
        }
        finally { _restoringBackup = false; }
    }
    public void UndoBackupRestore()
    {
        _save.Dispatcher.VerifyAccess(); CheckRestoreAvailable();
        var last = _lastBackupRestore ?? throw new InvalidOperationException("No restoration to undo in this session.");
        using var undo = BackupArchive.PrepareUndo(last, BackupSnapshot());
        var result = undo.ReadResult();
        _store.CommitRestore(undo);
        _lastBackupRestore = null; AdoptRestoredClips(result);
    }
    private void CheckRestoreAvailable()
    {
        if (_disposed || _restoringBackup) throw new InvalidOperationException("Another restoration is already running.");
        if (_activeDrag is not null || IsPasting) throw new InvalidOperationException("Finish the current transfer before restoring clips.");
    }
    private void AdoptRestoredClips(ShelfState restored)
    {
        State.Items = restored.Items; State.Trash = restored.Trash;
        PanelSets.ApplyActive(State);
        _save.Stop(); _revision++; _persistedRevision = _revision; _dirty = false; _pinRevision = -1;
        _undoBackupRevision = _revision;
        StorageStatus = "Saved";
        try { Changed?.Invoke(); Notify("Library restored · saved"); }
        catch (Exception ex) { Diagnostics.Record("Refresh restored library", ex); }
    }
}
