namespace DesktopHookService.Services;

internal static class WatcherHealthService
{
    internal static string? Describe(Heartbeat? heartbeat)
    {
        if (heartbeat?.ActivePid is not int pid) return null;
        return $"PID {pid} · {heartbeat.CpuUsage ?? 0:N1}% CPU · {heartbeat.MemoryMb ?? 0:N0} MB\nQueue wait {heartbeat.QueueLatencyMs ?? 0:N0} ms";
    }
}
