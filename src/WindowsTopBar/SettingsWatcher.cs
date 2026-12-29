using System.Diagnostics;
using System.IO;

namespace WindowsTopBar;

internal sealed class SettingsWatcher : IDisposable
{
    private readonly string _path;
    private readonly SynchronizationContext _context;
    private readonly Action<AppearanceSettings> _apply;
    private readonly FileSystemWatcher? _watcher;
    private int _revision;
    private volatile bool _disposed;

    public SettingsWatcher(string path, SynchronizationContext context, Action<AppearanceSettings> apply)
    {
        _path = path;
        _context = context;
        _apply = apply;
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            _watcher.Created += OnChanged;
            _watcher.Changed += OnChanged;
            _watcher.Renamed += OnChanged;
            _watcher.Deleted += OnChanged;
            _watcher.Error += OnError;
            _watcher.EnableRaisingEvents = true;
            // Close the gap between the initial read and subscription.
            ScheduleReload();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _watcher?.Dispose();
            Trace.TraceWarning("Settings monitoring unavailable: {0}", error.Message);
        }
    }

    private void OnChanged(object sender, FileSystemEventArgs e) => ScheduleReload();

    private void OnError(object sender, ErrorEventArgs e)
    {
        Trace.TraceWarning("Settings monitor error: {0}", e.GetException().Message);
        ScheduleReload();
    }

    private void ScheduleReload() => _ = ReloadAsync(Interlocked.Increment(ref _revision));

    private bool IsCurrent(int revision) => !_disposed && revision == Volatile.Read(ref _revision);

    private async Task ReloadAsync(int revision)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Task.Delay(300).ConfigureAwait(false);
            if (!IsCurrent(revision)) return;
            var settings = AppearanceSettings.TryReload(_path);
            if (settings is null) continue;
            if (!IsCurrent(revision)) return;
            _context.Post(_ =>
            {
                if (IsCurrent(revision)) _apply(settings);
            }, null);
            return;
        }
    }

    // A menu save supersedes any read waiting for the UI thread.
    public void InvalidatePendingRead() => Interlocked.Increment(ref _revision);

    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
    }
}
