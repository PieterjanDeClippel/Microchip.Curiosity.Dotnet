using System.Collections.Concurrent;
using Windows.Devices.Enumeration;

namespace Curiosity.Hid;

/// <summary>
/// Watches for Curiosity boards arriving and departing. Raises <see cref="Connected"/>
/// with a freshly opened board, and <see cref="Disconnected"/> when it is unplugged
/// (the corresponding <see cref="CuriosityBoard"/> is dead at that point — dispose it
/// and wait for the next Connected). Opens are exclusive system-wide, so a present but
/// busy board (held by another process) is retried every 2 s until it can be opened.
/// Events fire on thread-pool threads.
/// </summary>
public sealed class CuriosityBoardWatcher : IDisposable
{
    readonly DeviceWatcher _watcher;
    readonly ConcurrentDictionary<string, byte> _present = new();
    string? _currentId;

    public event Action<CuriosityBoard>? Connected;
    public event Action? Disconnected;

    public CuriosityBoardWatcher()
    {
        _watcher = DeviceInformation.CreateWatcher(CuriosityBoard.DeviceSelector);
        _watcher.Added += async (w, info) =>
        {
            _present[info.Id] = 0;
            while (_currentId is null && _present.ContainsKey(info.Id))
            {
                CuriosityBoard? board = await CuriosityBoard.OpenAsync();
                if (board is not null)
                {
                    _currentId = info.Id;
                    Connected?.Invoke(board);
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        };
        _watcher.Removed += (w, update) =>
        {
            _present.TryRemove(update.Id, out _);
            if (update.Id == _currentId)
            {
                _currentId = null;
                Disconnected?.Invoke();
            }
        };
    }

    public void Start() => _watcher.Start();

    public void Dispose()
    {
        _present.Clear();   // stops any retry loop
        if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            _watcher.Stop();
    }
}
