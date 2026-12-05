using System.IO;
using System.Security.Principal;
using System.Text.Json;

namespace DesktopHookService.Services;

internal static class AccessManager
{
    private const int MaxAllowlistBytes = 64 * 1024;

    public static bool IsCurrentUserAllowed()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return IsAllowed(Path.Combine(AppContext.BaseDirectory, "allowed_users.json"), identity.Name);
    }

    internal static bool IsAllowed(string policyPath, string userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return false;

        try
        {
            using var stream = FileRetry.Run(() => File.OpenRead(policyPath));
            if (stream.Length is 0 or > MaxAllowlistBytes) return false;
            using var reader = new StreamReader(stream);
            string?[]? allowed = JsonSerializer.Deserialize<string?[]>(reader.ReadToEnd());
            return allowed != null && allowed.All(IsQualifiedName) &&
                allowed.Contains(userName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool IsQualifiedName(string? name)
    {
        if (name is null || name.Length > 256 || name != name.Trim() || name.Any(char.IsControl)) return false;
        int separator = name.IndexOf('\\');
        return separator > 0 && separator < name.Length - 1 && separator == name.LastIndexOf('\\');
    }
}
