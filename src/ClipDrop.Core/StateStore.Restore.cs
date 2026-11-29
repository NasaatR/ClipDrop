using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ClipDrop.Core;

public sealed partial class StateStore
{
    // Caller owns the UI revision until this synchronous commit returns. This
    // queue boundary drains prior autosaves and compares actual disk bytes under
    // the same writer gate; no stale autosave can run after the restore.
    public void CommitRestore(PreparedBackupRestore prepared)
    {
        if (!string.Equals(Root, prepared.Root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Restore belongs to a different data folder.");
        Task commit;
        lock (_queue)
            commit = _writeTail = _writeTail.ContinueWith(_ => {
                lock (_gate)
                {
                    if (!_loaded) throw new InvalidOperationException("Load the shelf before restoring it.");
                    prepared.CheckAssets();
                    RestorePaths.EnsureDirectory(Root, prepared.RecoveryDirectory);
                    RestorePaths.Check(_path);
                    if (!File.ReadAllBytes(_path).AsSpan().SequenceEqual(prepared.Before))
                        throw new InvalidOperationException("Saved library changed. Inspect the backup again.");
                    // The exact before snapshot is immutable and separate from
                    // the ordinary rotating .bak. Fail closed if it was changed.
                    foreach (var pair in new[] { ("before.json", prepared.Before), ("after.json", prepared.After) })
                    {
                        var path = Path.Combine(prepared.RecoveryDirectory, pair.Item1); RestorePaths.Check(path);
                        if (!File.ReadAllBytes(path).SequenceEqual(pair.Item2)) throw new InvalidDataException("Restore recovery metadata changed.");
                    }
                    SaveBytes(prepared.After); // flushed temp + atomic File.Replace
                }
            }, System.Threading.CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        commit.GetAwaiter().GetResult();
    }
}
