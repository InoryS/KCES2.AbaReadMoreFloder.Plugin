using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;

namespace KCES2.AbaReadMoreFloder.Plugin.HotReload;

/// <summary>
/// 监视若干目录树中的 .ct / .aba 变化，并把短时间内的连续事件合并成一次重建信号。
/// Watches the given trees for .ct / .aba changes and merges a burst of events into a single rebuild signal.
/// </summary>
internal sealed class ArchiveWatcher : IDisposable
{
    private readonly ManualLogSource logger;
    private readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new object();
    private long lastChangeTicks;
    private bool dirty;

    internal ArchiveWatcher(ManualLogSource logger)
    {
        this.logger = logger;
    }

    /// <summary>
    /// 让监视的目录集合与 roots 一致：新增缺失的监视器，移除多余的。已存在的目录不会重复创建。
    /// Aligns the watched set with roots: adds missing watchers, drops stale ones, and never duplicates an existing directory.
    /// </summary>
    internal void Sync(IEnumerable<string> roots)
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
                wanted.Add(root);
        }

        foreach (var stale in new List<string>(watchers.Keys))
        {
            if (wanted.Contains(stale))
                continue;

            watchers[stale].Dispose();
            watchers.Remove(stale);
        }

        foreach (var root in wanted)
        {
            if (watchers.ContainsKey(root))
                continue;

            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024
                };
                watcher.Created += OnChanged;
                watcher.Changed += OnChanged;
                watcher.Deleted += OnChanged;
                watcher.Renamed += OnRenamed;
                watcher.Error += OnError;
                watcher.EnableRaisingEvents = true;
                watchers.Add(root, watcher);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                // 监视失败只影响热重载，补丁本身继续工作。
                // A failed watcher only disables hot reload and leaves the patches working.
                logger.LogWarning($"Could not watch '{root}' for hot reload: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 在停止变化达到 debounceSeconds 后取走一次重建信号。期间有新事件则重新计时。
    /// Takes one rebuild signal once changes have been quiet for debounceSeconds, restarting the timer on every new event.
    /// </summary>
    internal bool ConsumeDirty(double debounceSeconds)
    {
        lock (gate)
        {
            if (!dirty)
                return false;

            var quietSeconds = (DateTime.UtcNow.Ticks - System.Threading.Interlocked.Read(ref lastChangeTicks)) / (double)TimeSpan.TicksPerSecond;
            if (quietSeconds < debounceSeconds)
                return false;

            dirty = false;
            return true;
        }
    }

    /// <summary>
    /// 只关心 .ct 与 .aba，其余文件的变化不触发重建。
    /// Only .ct and .aba matter; changes to other files do not trigger a rebuild.
    /// </summary>
    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsRelevant(e.FullPath))
            return;

        MarkDirty();
    }

    /// <summary>
    /// 重命名同时意味着旧文件消失与新文件出现，无法从事件里廉价判断后缀，一律重建。
    /// A rename means one file disappeared and another appeared; the extension is cheap to ignore, so always rebuild.
    /// </summary>
    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        MarkDirty();
    }

    /// <summary>
    /// 缓冲区溢出会丢事件，因此标记为脏让下一轮做一次完整扫描。
    /// A buffer overflow drops events, so mark dirty and let the next round run a full scan.
    /// </summary>
    private void OnError(object sender, ErrorEventArgs e)
    {
        lock (gate)
        {
            dirty = true;
            System.Threading.Interlocked.Exchange(ref lastChangeTicks, DateTime.UtcNow.Ticks);
        }

        logger.LogWarning($"Hot reload watcher overflow, a full rescan will run: {e.GetException()?.Message}");
    }

    /// <summary>
    /// 记录一次变化并重置静默计时。
    /// Records one change and restarts the quiet timer.
    /// </summary>
    private void MarkDirty()
    {
        lock (gate)
        {
            dirty = true;
            System.Threading.Interlocked.Exchange(ref lastChangeTicks, DateTime.UtcNow.Ticks);
        }
    }

    /// <summary>
    /// 判断路径是否为热重载关心的资源文件。
    /// Whether the path is an asset file hot reload cares about.
    /// </summary>
    private static bool IsRelevant(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".ct", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".aba", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 释放全部监视器。
    /// Disposes every watcher.
    /// </summary>
    public void Dispose()
    {
        foreach (var watcher in watchers.Values)
        {
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
            {
                logger.LogDebug($"Could not dispose a hot reload watcher: {ex.Message}");
            }
        }

        watchers.Clear();
    }
}