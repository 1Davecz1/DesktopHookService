using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DesktopHookService.Services;

// AES-256-GCM, the same format as HomeServer\lib\crypto.js.
//   Text files:   RLY1.<base64 nonce>.<base64 ciphertext>.<base64 tag>
//   Binary files: "RLY1" + nonce(12) + tag(16) + ciphertext
// Every message is bound to a context such as "req:<id>", so one file can't pose as another.
//
// The key is read from (first found): the RELAY_KEY environment variable,
// %LOCALAPPDATA%\DesktopHookService\appsettings.json, appsettings.json next to the .exe.   {"RelayKey": "<base64>"}
public static class RelayCrypto
{
    public const string Magic = "RLY1";
    private static readonly byte[]? Key;

    public static bool Enabled => Key != null;
    public static string? KeyId { get; }
    public static string? KeyError { get; }   // a key is configured but unusable: nothing may be sent

    static RelayCrypto()
    {
        try
        {
            string? setting = ReadSetting();
            if (string.IsNullOrWhiteSpace(setting)) return;
            byte[] key = Convert.FromBase64String(setting.Trim());
            if (key.Length != 32) throw new FormatException("it must be 32 bytes");
            Key = key;
            KeyId = Convert.ToHexString(SHA256.HashData(key)).ToLowerInvariant()[..8];
        }
        catch (Exception ex) when (ex is FormatException or JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            KeyError = "The encryption key in appsettings.json can't be used: " + ex.Message;
        }
    }

    private static string? ReadSetting()
    {
        if (Environment.GetEnvironmentVariable("RELAY_KEY") is { } fromEnvironment) return fromEnvironment;
        foreach (string folder in new[] { AppPaths.LocalDir, AppContext.BaseDirectory })
        {
            string file = Path.Combine(folder, "appsettings.json");
            if (!File.Exists(file)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("RelayKey", out var value) && value.GetString() is { Length: > 0 } key) return key;
        }
        string settingsFile = Path.Combine(AppContext.BaseDirectory, "settings.json");
        if (File.Exists(settingsFile))
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(settingsFile));
            if (settings.RootElement.TryGetProperty("RelayKeyFile", out var location) &&
                location.GetString() is { Length: > 0 } keyFile && File.Exists(keyFile))
            {
                using var credentials = JsonDocument.Parse(File.ReadAllText(keyFile));
                if (credentials.RootElement.TryGetProperty("RelayKey", out var stored)) return stored.GetString();
            }
        }
        return null;
    }

    // Why this client and HomeServer can't understand each other, or null if they can.
    public static string? Mismatch(Heartbeat? heartbeat)
    {
        if (KeyError != null) return KeyError;
        if (heartbeat?.Status != "online") return null;
        bool server = heartbeat.Encrypted == true;
        if (Enabled && !server) return "This app encrypts, but HomeServer has no key (or is an old version). Put the same key in HomeServer\\.env and restart it.";
        if (!Enabled && server) return "HomeServer requires encryption. Put its key in %LOCALAPPDATA%\\DesktopHookService\\appsettings.json.";
        if (Enabled && heartbeat.KeyId != KeyId) return "The encryption keys differ between this app and HomeServer.";
        return null;
    }

    public static string Seal(string text, string context)
    {
        var (nonce, data, tag) = Encrypt(Encoding.UTF8.GetBytes(text), context);
        return string.Join('.', Magic, Convert.ToBase64String(nonce), Convert.ToBase64String(data), Convert.ToBase64String(tag));
    }

    // Throws CryptographicException for anything that isn't an untouched message made with this key.
    public static string Open(string envelope, string context)
    {
        string[] parts = envelope.Trim().Split('.');
        if (parts.Length != 4 || parts[0] != Magic) throw new CryptographicException("Not an encrypted relay message.");
        try
        {
            return Encoding.UTF8.GetString(Decrypt(Convert.FromBase64String(parts[1]), Convert.FromBase64String(parts[2]),
                Convert.FromBase64String(parts[3]), context));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new CryptographicException("The encrypted message is damaged.", ex);
        }
    }

    public static byte[] SealBytes(byte[] plain, string context)
    {
        var (nonce, data, tag) = Encrypt(plain, context);
        return [.. Encoding.ASCII.GetBytes(Magic), .. nonce, .. tag, .. data];
    }

    private static (byte[] Nonce, byte[] Data, byte[] Tag) Encrypt(byte[] plain, string context)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12), data = new byte[plain.Length], tag = new byte[16];
        using var aes = new AesGcm(Key ?? throw new CryptographicException("No encryption key."), tag.Length);
        aes.Encrypt(nonce, plain, data, tag, Encoding.UTF8.GetBytes(context));
        return (nonce, data, tag);
    }

    private static byte[] Decrypt(byte[] nonce, byte[] data, byte[] tag, string context)
    {
        if (nonce.Length != 12 || tag.Length != 16) throw new CryptographicException("Not an encrypted relay message.");
        byte[] plain = new byte[data.Length];
        using var aes = new AesGcm(Key ?? throw new CryptographicException("No encryption key."), tag.Length);
        aes.Decrypt(nonce, data, tag, plain, Encoding.UTF8.GetBytes(context));
        return plain;
    }
}
