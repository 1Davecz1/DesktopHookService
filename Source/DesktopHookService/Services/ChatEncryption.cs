using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DesktopHookService.Services;

internal sealed class ChatEncryption : IDisposable
{
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;
    private readonly AesGcm aes;

    private ChatEncryption(byte[] key) => aes = new AesGcm(key, TagSize);

    public static ChatEncryption Open(bool createKey)
    {
        string path = Path.Combine(AppPaths.LocalDir, "saved-chat-key.dpapi");
        byte[] key;
        try
        {
            if (createKey && !File.Exists(path)) CreateKey(path);
            key = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new CryptographicException("The local saved-chat encryption key could not be opened.", error);
        }

        try
        {
            if (key.Length != KeySize) throw new CryptographicException("The saved-chat encryption key is invalid.");
            return new ChatEncryption(key);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static void CreateKey(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] key = RandomNumberGenerator.GetBytes(KeySize);
        try
        {
            byte[] protectedKey = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
            using (var file = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(protectedKey);
                file.Flush(flushToDisk: true);
            }
            try { File.Move(candidate, path, overwrite: false); }
            catch (IOException) when (File.Exists(path)) { /* Another instance created the key first. */ }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            File.Delete(candidate);
        }
    }

    // Each field carries its own random nonce and authentication tag before the ciphertext.
    public string Encrypt(string text, string context)
    {
        byte[] plaintext = Encoding.UTF8.GetBytes(text);
        byte[] payload = new byte[NonceSize + TagSize + plaintext.Length];
        try
        {
            Span<byte> nonce = payload.AsSpan(0, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            aes.Encrypt(nonce, plaintext, payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(context));
            return Convert.ToBase64String(payload);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public string Decrypt(string text, string context)
    {
        byte[] payload;
        try { payload = Convert.FromBase64String(text); }
        catch (FormatException error) { throw new CryptographicException("Invalid encrypted chat field.", error); }
        if (payload.Length < NonceSize + TagSize) throw new CryptographicException("Invalid encrypted chat field.");

        byte[] plaintext = new byte[payload.Length - NonceSize - TagSize];
        try
        {
            aes.Decrypt(payload.AsSpan(0, NonceSize), payload.AsSpan(NonceSize + TagSize), payload.AsSpan(NonceSize, TagSize), plaintext, Encoding.UTF8.GetBytes(context));
            return Encoding.UTF8.GetString(plaintext);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public void Dispose() => aes.Dispose();
}
