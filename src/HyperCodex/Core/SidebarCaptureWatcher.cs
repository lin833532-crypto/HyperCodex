using System;
using System.IO;
using System.Threading;

namespace HyperCodex.Core;

public sealed class SidebarCaptureWatcher : IDisposable
{
    readonly Manager manager;
    readonly Action<string> report;
    readonly object gate = new();
    FileSystemWatcher watcher;
    Timer timer;
    bool disposed;
    long firstEvent;

    public SidebarCaptureWatcher(Manager manager, Action<string> report = null)
    {
        this.manager = manager;
        this.report = report;
    }

    public void Start()
    {
        lock (gate)
        {
            if (disposed || watcher != null) return;
            var list = manager.Whitelist;
            if (!list.Enabled)
            {
                report?.Invoke(list.Error ?? SidebarLayoutSync.DisabledNote);
                return;
            }
            try
            {
                watcher = new FileSystemWatcher(manager.CodexHome) {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
                };
                foreach (var file in new[]{".codex-global-state.sqlite","state_5.sqlite"})
                {
                    watcher.Filters.Add(file);
                    watcher.Filters.Add(file+"-wal");
                }
                watcher.Filters.Add("auth.json");
                timer = new Timer(_ => Capture(), null, Timeout.Infinite, Timeout.Infinite);
                watcher.Changed += Changed;
                watcher.Created += Changed;
                watcher.Renamed += Changed;
                watcher.Error += (_,_) => Schedule();
                watcher.EnableRaisingEvents = true;
                timer.Change(0, Timeout.Infinite);
            }
            catch (Exception ex) { Dispose(); report?.Invoke("分组监听失败：" + ex.Message); }
        }
    }

    void Changed(object sender, FileSystemEventArgs e) => Schedule();

    // Coalesce WAL bursts, but don't starve when Codex is continuously writing.
    void Schedule()
    {
        lock (gate)
        {
            if (disposed) return;
            var now = Environment.TickCount64;
            if (firstEvent == 0) firstEvent = now;
            timer.Change((int)Math.Clamp(firstEvent+5000-now,0,600), Timeout.Infinite);
        }
    }

    void Capture()
    {
        lock (gate)
        {
            if (disposed) return;
            firstEvent = 0;
            manager.CaptureCurrentWhitelisted(report);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            watcher?.Dispose();
            timer?.Dispose();
        }
    }
}
