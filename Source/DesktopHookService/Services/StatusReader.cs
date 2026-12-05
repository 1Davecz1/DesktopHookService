using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace DesktopHookService.Services;

public enum WatcherState { Online, DriveOnly, Offline }

// Reads Data\heartbeat.json and Data\usage.json written by HomeServer.
public class StatusReader
{
    private long _lastTimestamp;
    private long _lastChange;
    private string? _serverHost;
    private int? _serverPid;
    internal static readonly TimeSpan Lease = TimeSpan.FromSeconds(10);

    public Heartbeat? LastHeartbeat { get; private set; }

    // Online    = the drive is reachable and HomeServer updated the heartbeat in the last 10 s.
    // DriveOnly = the drive is reachable but the heartbeat is old or missing (HomeServer not running).
    // Offline   = the Data folder can't be reached at all.
    public WatcherState Check()
    {
        if (!Directory.Exists(AppPaths.DataDir)) return Reset(WatcherState.Offline);

        LastHeartbeat = ReadJson<Heartbeat>(AppPaths.HeartbeatFile);
        if (LastHeartbeat == null || LastHeartbeat.Status != "online" || LastHeartbeat.Timestamp <= 0)
            return Reset(WatcherState.DriveOnly);

        if (string.Equals(LastHeartbeat.ServerHost, Environment.MachineName, StringComparison.OrdinalIgnoreCase) &&
            LastHeartbeat.ServerPid is int pid && !IsLocalWatcherAlive(pid, LastHeartbeat.ServerStarted))
            return Reset(WatcherState.DriveOnly);

        // A single on-disk "online" value could have been left by a dead server.
        // Observe it advance before going green. Measure that lease with a monotonic clock.
        if (_lastTimestamp == 0 || LastHeartbeat.Timestamp < _lastTimestamp ||
            LastHeartbeat.ServerHost != _serverHost || LastHeartbeat.ServerPid != _serverPid)
        {
            _serverHost = LastHeartbeat.ServerHost;
            _serverPid = LastHeartbeat.ServerPid;
            _lastTimestamp = LastHeartbeat.Timestamp;
            _lastChange = 0;
            return WatcherState.DriveOnly;
        }
        if (LastHeartbeat.Timestamp > _lastTimestamp)
        {
            _lastTimestamp = LastHeartbeat.Timestamp;
            _lastChange = Stopwatch.GetTimestamp();
        }
        return _lastChange != 0 && Stopwatch.GetElapsedTime(_lastChange) < Lease ? WatcherState.Online : WatcherState.DriveOnly;
    }

    private WatcherState Reset(WatcherState state)
    {
        LastHeartbeat = null;
        _lastTimestamp = _lastChange = 0;
        return state;
    }

    private static bool IsLocalWatcherAlive(int pid, long? started)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited || !process.ProcessName.Equals("node", StringComparison.OrdinalIgnoreCase)) return false;
            return started == null || Math.Abs((double)new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds() - started.Value) < 5000;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; } // Fall back to heartbeat changes.
    }

    // The heartbeat as it is on disk (a stopped HomeServer leaves status "offline").
    public Heartbeat? ReadHeartbeat() => ReadJson<Heartbeat>(AppPaths.HeartbeatFile);

    public UsageFile? ReadUsage() => ReadJson<UsageFile>(AppPaths.UsageFile);

    private static T? ReadJson<T>(string file) where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (Exception)
        {
            return null; // file is being replaced right now; the next check will read it
        }
    }
}
