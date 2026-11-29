using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClipDrop.Core;
using ClipDrop.Windows.Services;

namespace ClipDrop.Windows.Views;

public sealed class BackupSection : StackPanel, IDisposable
{
    private readonly string _root;
    private readonly Func<byte[]> _snapshot;
    private readonly ShelfSession? _session;
    private readonly Button _create = new() { Content = "Create backup" };
    private readonly Button _inspect = new() { Content = "Inspect backup" };
    private readonly Button _checkPlan = new() { Content = "Check restore plan", Visibility = Visibility.Collapsed };
    private readonly Button _restore = new() { Content = "Restore selected clips", Visibility = Visibility.Collapsed };
    private readonly Button _undo = new() { Content = "Undo restoration", Visibility = Visibility.Collapsed, ToolTip = "Available until the library changes. Preserves your current settings and panels." };
    private readonly BackupComparisonView _comparison = new();
    private readonly TextBlock _details = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 6), Visibility = Visibility.Collapsed };
    private readonly Button _cancel = new() { Content = "Cancel", Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 4) };
    private CancellationTokenSource? _stop;
    private bool _disposed;
    private BackupPreview? _inspected;
    private string? _inspectedPath;
    public bool IsExporting => _stop is not null;
    public string StatusText => _status.Text;
    public string ComparisonText => _details.Text;
    public BackupSection(string root, Func<byte[]> snapshot, ShelfSession? session = null)
    {
        _root = root; _snapshot = snapshot; _session = session;
        var actions = new WrapPanel(); actions.Children.Add(_create); actions.Children.Add(_inspect); actions.Children.Add(_checkPlan); actions.Children.Add(_cancel); Children.Add(actions);
        _restore.Click += async (_, _) => await RestoreSelected();
        _undo.Click += (_, _) => UndoRestoration();
        RefreshUndo();
        if (_session is not null) _session.Changed += RefreshUndo;
        _checkPlan.Click += async (_, _) => await CheckPlan();
        _comparison.ChoicesChanged += () => { if (!_disposed && !IsExporting) _status.Text = _session is null ? "Choices changed · check restore plan again" : "Choices changed · press Restore selected clips to apply"; };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(_status); Children.Add(_details); Children.Add(_comparison);
        var restoreActions = new WrapPanel(); restoreActions.Children.Add(_restore); restoreActions.Children.Add(_undo); Children.Add(restoreActions);
        var hint = new TextBlock { Text = "Backups include settings, icons, styles, clips, Trash, panels and clipboard content. Restore selected clips preserves your current settings and panels; new clips appear in Library. Archived Trash is not imported. External files remain references. Use Settings only above to transfer preferences.", FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 4) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); Children.Add(hint);
        _inspect.Click += async (_, _) => {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Inspect ClipDrop backup", Filter = "ClipDrop backup (*.clipdrop.zip)|*.clipdrop.zip|ZIP archive (*.zip)|*.zip", CheckFileExists = true };
            if (picker.ShowDialog(Window.GetWindow(this)) == true) await InspectFrom(picker.FileName);
        };
        _cancel.Click += (_, _) => _stop?.Cancel();
        _create.Click += async (_, _) => {
            var picker = new Microsoft.Win32.SaveFileDialog { Title = "Create new ClipDrop backup", Filter = "ClipDrop backup (*.clipdrop.zip)|*.clipdrop.zip", DefaultExt = ".clipdrop.zip", AddExtension = true,
                OverwritePrompt = false, FileName = "ClipDrop-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".clipdrop.zip" };
            if (picker.ShowDialog(Window.GetWindow(this)) == true) await ExportTo(picker.FileName);
        };
    }
    public Task<BackupSummary?> ExportTo(string destination)
    {
        Dispatcher.VerifyAccess();
        if (_disposed || IsExporting) return Task.FromResult<BackupSummary?>(null);
        var stop = new CancellationTokenSource(); _stop = stop;
        ClearInspection();
        _create.IsEnabled = _inspect.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = false; _details.Visibility = Visibility.Collapsed; _cancel.Visibility = Visibility.Visible; _status.Text = "Preparing backup…";
        // Enter through the dispatcher even for a direct API call from an STA
        // thread without an ambient SynchronizationContext (including probes).
        // Progress and await continuations then belong to this view's dispatcher.
        return Dispatcher.InvokeAsync(() => ExportOnDispatcher(destination, stop)).Task.Unwrap();
    }
    private async Task<BackupSummary?> ExportOnDispatcher(string destination, CancellationTokenSource stop)
    {
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            // Snapshot on the STA, stream and verify only immutable metadata/files
            // off-thread. Do not silently save a different on-disk revision first.
            var bytes = _snapshot();
            IProgress<BackupProgress> progress = new Progress<BackupProgress>(value => {
                if (!_disposed && ReferenceEquals(_stop, stop)) _status.Text = value.Stage == "Verifying" ? "Verifying archive…" : $"Creating backup · {value.Files}/{value.TotalFiles} assets";
            });
            var summary = await Task.Run(() => BackupArchive.Create(_root, bytes, destination, progress.Report, stop.Token), stop.Token);
            if (!_disposed) _status.Text = $"Backup created and verified · {summary.Clips} clips · {summary.Trashed} in Trash";
            return summary;
        }
        catch (OperationCanceledException) { if (!_disposed) _status.Text = "Backup cancelled · existing files kept"; return null; }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = "Backup failed · " + ex.Message;
            return null;
        }
        finally
        {
            if (ReferenceEquals(_stop, stop)) _stop = null;
            if (!_disposed) { _create.IsEnabled = _inspect.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed; }
            stop.Dispose();
        }
    }
    public Task<BackupSummary?> InspectFrom(string path)
    {
        Dispatcher.VerifyAccess();
        if (_disposed || IsExporting) return Task.FromResult<BackupSummary?>(null);
        var stop = new CancellationTokenSource(); _stop = stop;
        ClearInspection();
        _create.IsEnabled = _inspect.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = false; _details.Visibility = Visibility.Collapsed;
        _cancel.Visibility = Visibility.Visible; _status.Text = "Checking backup integrity…";
        return Dispatcher.InvokeAsync(() => InspectOnDispatcher(path, stop)).Task.Unwrap();
    }
    private async Task<BackupSummary?> InspectOnDispatcher(string path, CancellationTokenSource stop)
    {
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            var current = _snapshot();
            var preview = await Task.Run(() => BackupArchive.Preview(path, current, stop.Token), stop.Token);
            var summary = preview.Summary;
            if (!_disposed)
            {
                _status.Text = "Backup verified · library unchanged";
                _details.Text = $"{summary.Clips} clips · {summary.Trashed} in Trash · {summary.Panels} saved panels\n{summary.Assets} managed assets · {summary.Bytes / 1048576d:0.##} MB verified\n{preview.NewClips} new · {preview.IdenticalClips} identical · {preview.ChangedClips} changed metadata · {preview.TrashedClips} already in Trash\nChoose clips below. Conflicts and Trash default to keeping the current version.";
                _details.Visibility = Visibility.Visible;
                _inspected = preview; _inspectedPath = path; _checkPlan.Visibility = _session is null ? Visibility.Visible : Visibility.Collapsed;
                _restore.Visibility = _session is null ? Visibility.Collapsed : Visibility.Visible;
                _comparison.Show(preview);
            }
            return summary;
        }
        catch (OperationCanceledException) { if (!_disposed) _status.Text = "Backup check cancelled · library unchanged"; return null; }
        catch (Exception ex) { if (!_disposed) _status.Text = "Backup check failed · " + ex.Message; return null; }
        finally
        {
            if (ReferenceEquals(_stop, stop)) _stop = null;
            if (!_disposed) { _create.IsEnabled = _inspect.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed; }
            stop.Dispose();
        }
    }
    private void ClearInspection()
    { _inspected = null; _inspectedPath = null; _checkPlan.Visibility = _restore.Visibility = Visibility.Collapsed; _comparison.Clear(); }
    public Task<BackupActionPreview?> CheckPlan()
    {
        Dispatcher.VerifyAccess();
        var inspected = _inspected; var path = _inspectedPath;
        if (_disposed || IsExporting || inspected is null || path is null) return Task.FromResult<BackupActionPreview?>(null);
        var stop = new CancellationTokenSource(); _stop = stop;
        _create.IsEnabled = _inspect.IsEnabled = _checkPlan.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = false;
        _cancel.Visibility = Visibility.Visible; _status.Text = "Rechecking archive and restore choices…";
        return Dispatcher.InvokeAsync(() => CheckPlanOnDispatcher(path, inspected, stop)).Task.Unwrap();
    }
    private async Task<BackupActionPreview?> CheckPlanOnDispatcher(string path, BackupPreview inspected, CancellationTokenSource stop)
    {
        try
        {
            stop.Token.ThrowIfCancellationRequested();
            var current = _snapshot(); var plan = _comparison.CapturePlan(); var version = _comparison.Version;
            var verified = await Task.Run(() => BackupArchive.ValidatePlan(path, current, inspected, plan, stop.Token), stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if (_disposed) return null;
            if (version != _comparison.Version) { _status.Text = "Choices changed during check · check the plan again"; return null; }
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_snapshot())) != inspected.CurrentIdentity)
            { _status.Text = "Library changed during check · inspect the backup again"; return null; }
            _status.Text = $"Plan checked · {verified.Add} add · {verified.Replace} replace · {verified.Restore} restore · {verified.AssetsToStage} assets ({verified.BytesToStage / 1048576d:0.##} MB) to prepare · nothing applied";
            return verified;
        }
        catch (OperationCanceledException) { if (!_disposed) _status.Text = "Plan check cancelled · library unchanged"; return null; }
        catch (Exception ex) { if (!_disposed) _status.Text = "Plan check failed · " + ex.Message; return null; }
        finally
        {
            if (ReferenceEquals(_stop, stop)) _stop = null;
            if (!_disposed) { _create.IsEnabled = _inspect.IsEnabled = _checkPlan.IsEnabled = _restore.IsEnabled = _undo.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed; }
            stop.Dispose();
        }
    }
    public Task<BackupActionCounts?> RestoreSelected()
    {
        Dispatcher.VerifyAccess();
        var inspected = _inspected; var path = _inspectedPath;
        if (_disposed || IsExporting || _session is null || inspected is null || path is null) return Task.FromResult<BackupActionCounts?>(null);
        var plan = _comparison.CapturePlan();
        if (plan.Add + plan.Replace + plan.Restore == 0) { _status.Text = "Choose at least one clip to restore"; return Task.FromResult<BackupActionCounts?>(null); }
        var stop = new CancellationTokenSource(); _stop = stop;
        SetRestoreBusy(true); _status.Text = "Verifying backup and preparing selected clips…";
        return Dispatcher.InvokeAsync(() => RestoreOnDispatcher(path, inspected, plan, stop)).Task.Unwrap();
    }
    private async Task<BackupActionCounts?> RestoreOnDispatcher(string path, BackupPreview inspected, BackupActionPreview plan, CancellationTokenSource stop)
    {
        try
        {
            IProgress<BackupProgress> progress = new Progress<BackupProgress>(value => {
                if (!_disposed && ReferenceEquals(_stop, stop)) _status.Text = $"Preparing clips · {value.Files}/{value.TotalFiles} assets";
            });
            var result = await _session!.RestoreBackup(path, inspected, plan, progress.Report, stop.Token);
            if (!_disposed)
            {
                ClearInspection(); _details.Visibility = Visibility.Collapsed;
                _status.Text = $"Restored and saved · {result.Add} added to Library · {result.Replace} replaced · {result.Restore} recovered from Trash. Settings and panels kept.";
            }
            return result;
        }
        catch (OperationCanceledException) { if (!_disposed) _status.Text = "Restoration cancelled · library unchanged"; return null; }
        catch (Exception ex) { _session?.Diagnostics.Record("Restore selected clips", ex); if (!_disposed) _status.Text = "Restoration stopped · " + ex.Message; return null; }
        finally
        {
            if (ReferenceEquals(_stop, stop)) _stop = null;
            if (!_disposed) SetRestoreBusy(false);
            stop.Dispose();
        }
    }
    public bool UndoRestoration()
    {
        Dispatcher.VerifyAccess();
        if (_disposed || IsExporting || _session is null) return false;
        try { _session.UndoBackupRestore(); ClearInspection(); _details.Visibility = Visibility.Collapsed; _status.Text = "Restoration undone and saved · previous library recovered"; return true; }
        catch (Exception ex) { _session.Diagnostics.Record("Undo restoration", ex); _status.Text = "Undo stopped · " + ex.Message; return false; }
        finally { RefreshUndo(); }
    }
    private void SetRestoreBusy(bool busy)
    {
        _create.IsEnabled = _inspect.IsEnabled = _checkPlan.IsEnabled = _restore.IsEnabled = _comparison.IsEnabled = !busy;
        _undo.IsEnabled = !busy; _cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshUndo();
    }
    private void RefreshUndo() { _undo.Visibility = _session?.CanUndoBackupRestore == true ? Visibility.Visible : Visibility.Collapsed; }
    public void Cancel() => _stop?.Cancel();
    public void Dispose() { if (_disposed) return; _disposed = true; _stop?.Cancel(); if (_session is not null) _session.Changed -= RefreshUndo; ClearInspection(); }
}
