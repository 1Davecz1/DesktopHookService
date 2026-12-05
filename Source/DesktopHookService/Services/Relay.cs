using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace DesktopHookService.Services;

// Talks to HomeServer through files: writes Data\in\request_<ID>.json, reads the answer as it grows in
// Data\out\response_<ID>.stream and takes the finished one from Data\out\response_<ID>.json.
// With a key (see RelayCrypto) all three, and pictures, are encrypted.
public static class Relay
{
    private static readonly JsonSerializerOptions Json = new();
    private static readonly ConcurrentDictionary<string, byte[]> InMemoryImages = new();
    private static readonly ConcurrentDictionary<string, (string FileName, byte[] Bytes)> DraftOriginals = new();
    private static string OriginalImageDir => Path.Combine(LocalImageDir, "originals");

    public static string NewId() => $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N")[..6]}";

    private static string LocalImageDir => Path.Combine(AppPaths.LocalDir, "images");

    // onText receives each new piece of the answer while it is being written (on the caller's thread).
    public static async Task<RelayResponse> SendAsync(RelayRequest request, TimeSpan timeout, CancellationToken token,
        Action<string>? onText = null, Action? onQueued = null)
    {
#if PUBLIC_RELEASE
        if (!RelayCrypto.Enabled)
            return Failed(request, "Configure the relay encryption key before sending a prompt.", "Encryption");
#endif
        string requestFile = Path.Combine(AppPaths.InDir, $"request_{request.Id}.json");
        Heartbeat? heartbeat = await Task.Run(() => new StatusReader().ReadHeartbeat(), token);
        string? problem = RelayCrypto.Mismatch(heartbeat);
        if (problem != null) return Failed(request, problem, "Encryption");
        if (request.Temporary && (heartbeat is not { Status: "online", TemporaryChats: true } ||
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - heartbeat.Timestamp > 30_000))
            return Failed(request, "Temporary chats need an online HomeServer that supports this setting.", "Temporary chat unavailable");

        try
        {
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                Write(request, requestFile);
            }, token);
            onQueued?.Invoke();
            return await WaitForResponseAsync(request, requestFile, timeout, token, onText);
        }
        finally
        {
            if (request.Temporary) WithdrawTemporaryRequest(request.Id);
        }
    }

    public static Task RequestCancellationAsync(string id) => Task.Run(() =>
    {
        if (id.Length is < 1 or > 64 || id.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '_' && ch != '-'))
            throw new ArgumentException("Invalid request ID.", nameof(id));
        string marker = Path.Combine(AppPaths.InDir, $"cancel_{id}.json");
        string json = JsonSerializer.Serialize(new { requestId = id, timestamp = DateTimeOffset.UtcNow });
        if (RelayCrypto.Enabled) json = RelayCrypto.Seal(json, "cancel:" + id);
        FileRetry.Run(() =>
        {
            File.WriteAllText(marker + ".tmp", json);
            File.Move(marker + ".tmp", marker, overwrite: true);
        });
    });

    public static void WithdrawTemporaryRequest(string id)
    {
        TryDelete(Path.Combine(AppPaths.InDir, $"waiting_{id}"));
        TryDelete(Path.Combine(AppPaths.InDir, $"request_{id}.json"));
        TryDelete(Path.Combine(AppPaths.InDir, $"request_{id}.json.tmp"));
        TryDelete(Path.Combine(AppPaths.OutDir, $"response_{id}.json"));
    }

    private static async Task<RelayResponse> WaitForResponseAsync(RelayRequest request, string requestFile,
        TimeSpan timeout, CancellationToken token, Action<string>? onText)
    {
        string responseFile = Path.Combine(AppPaths.OutDir, $"response_{request.Id}.json");
        var stream = new StreamTail(Path.Combine(AppPaths.OutDir, $"response_{request.Id}.stream"), request.Id);
        DateTime giveUp = DateTime.Now + timeout;
        DateTime? unreadableSince = null;
        while (DateTime.Now < giveUp)
        {
            await Task.Delay(200, token);
            if (onText != null && !request.Temporary)
            {
                string added = await Task.Run(stream.ReadNew, token);
                if (added.Length > 0) onText(added);
            }

            if (!await Task.Run(() => File.Exists(responseFile), token)) continue;
            var (response, reason) = await Task.Run(() => ReadResponse(responseFile, request.Id), token);
            if (response == null)
            {
                unreadableSince ??= DateTime.Now;
                if (DateTime.Now - unreadableSince < TimeSpan.FromSeconds(reason == null ? 20 : 5)) continue;
                return Failed(request, (reason ?? "The answer file is damaged:") + " " + responseFile);
            }
            TryDelete(responseFile);
            TryDelete(stream.FilePath);
            return Complete(response, request);
        }

        // Nobody picked it up: take it back, so it isn't answered later with no one waiting.
        bool withdrawn = File.Exists(requestFile) && TryDelete(requestFile);
        return Failed(request, $"No answer after {timeout.TotalMinutes:0} minutes. Is HomeServer running? "
            + (withdrawn ? "The request was withdrawn; send it again." : "HomeServer had already taken the request."));
    }

    private static void Write(RelayRequest request, string requestFile)
    {
        Directory.CreateDirectory(AppPaths.InDir);
        if (!request.Temporary && RelayCrypto.Enabled) SendPictures(request);
        long embedded = 0;
        IEnumerable<string> imageNames = request.Temporary
            ? request.Messages.TakeLast(6).SelectMany(message => message.Images).Concat(request.Images).Distinct().TakeLast(4)
            : request.Images.Distinct();
        foreach (string name in imageNames)
        {
            if (!IsRelayImage(name)) continue;
            byte[]? data;
            if (request.Temporary)
                InMemoryImages.TryGetValue(name, out data);
            else
            {
                string file = ImagePath(name);
                long available = 12 * 1024 * 1024 - embedded;
                if (!File.Exists(file) || new FileInfo(file).Length > Math.Min(4 * 1024 * 1024, available)) continue;
                data = FileRetry.Run(() => File.ReadAllBytes(file));
            }
            if (data == null || data.Length > 4 * 1024 * 1024 || embedded + data.Length > 12 * 1024 * 1024)
            {
                if (request.Temporary)
                    throw new IOException("A temporary image exceeds the relay size limit or is unavailable.");
                continue;
            }
            request.ImageData[name] = Convert.ToBase64String(data);
            embedded += data.Length;
        }
        request.Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string json = JsonSerializer.Serialize(request, Json);
        if (RelayCrypto.Enabled) json = RelayCrypto.Seal(json, "req:" + request.Id);
        string tempFile = requestFile + ".tmp";
        if (request.Temporary)
            FileRetry.Run(() => File.WriteAllText(Path.Combine(AppPaths.InDir, $"waiting_{request.Id}"), ""));
        FileRetry.Run(() =>
        {
            File.WriteAllText(tempFile, json);
            File.Move(tempFile, requestFile, overwrite: true); // HomeServer only sees the finished file
        });
    }

    // Encrypted copies of the pictures the request refers to: Data\in\<name>.enc
    private static void SendPictures(RelayRequest request)
    {
        foreach (string name in request.Images.Concat(request.Messages.SelectMany(m => m.Images)).Distinct())
        {
            if (!IsRelayImage(name)) continue;
            string source = ImagePath(name), target = Path.Combine(AppPaths.InDir, name + ".enc");
            if (!File.Exists(source)) continue;
            byte[] data = RelayCrypto.SealBytes(FileRetry.Run(() => File.ReadAllBytes(source)), "img:" + name);
            FileRetry.Run(() =>
            {
                File.WriteAllBytes(target + ".tmp", data);
                File.Move(target + ".tmp", target, overwrite: true);
            });
        }
    }

    // (null, null) = not readable yet. (null, reason) = readable but not acceptable.
    private static (RelayResponse?, string?) ReadResponse(string file, string id)
    {
        try
        {
            string text = FileRetry.Run(() => File.ReadAllText(file)).Trim();
            if (RelayCrypto.Enabled)
            {
                if (!text.StartsWith(RelayCrypto.Magic + "."))
                    return (null, "The answer was not encrypted and was rejected:");
                try { text = RelayCrypto.Open(text, "res:" + id); }
                catch (CryptographicException) { return (null, "The answer could not be decrypted and was rejected:"); }
            }
            var response = JsonSerializer.Deserialize<RelayResponse>(text);
            if (response != null && response.Id != id)
                return (null, "The answer belongs to another request and was rejected:");
            return (response, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, null); // still being written or copied by the drive sync
        }
    }

    // Reads the lines HomeServer has added to the .stream file since the last look.
    private sealed class StreamTail(string file, string id)
    {
        private long _position;
        private int _next;
        private bool _broken; // a bad line: stop showing it live, the final answer still arrives

        public string FilePath => file;

        public string ReadNew()
        {
            var added = new StringBuilder();
            if (_broken) return "";
            try
            {
                if (!File.Exists(file)) return "";
                using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (input.Length <= _position) return "";
                input.Position = _position;
                var buffer = new byte[Math.Min(input.Length - _position, 4_000_000)];
                int read = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
                if (read == 0) return "";
                int complete = Array.LastIndexOf(buffer, (byte)'\n', read - 1, read) + 1; // whole lines only
                if (complete == 0) return "";
                foreach (string line in Encoding.UTF8.GetString(buffer, 0, complete).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string json = RelayCrypto.Enabled ? RelayCrypto.Open(line, $"stm:{id}:{_next}") : line;
                    using var piece = JsonDocument.Parse(json);
                    if (piece.RootElement.GetProperty("seq").GetInt32() != _next) throw new JsonException("out of order");
                    added.Append(piece.RootElement.GetProperty("text").GetString());
                    _next++;
                }
                _position += complete;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // busy right now: read again from the same place
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                _broken = true;
            }
            return added.ToString();
        }
    }

    private static bool TryDelete(string file)
    {
        try { FileRetry.Run(() => File.Delete(file)); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static RelayResponse Failed(RelayRequest request, string error, string? status = null) =>
        new() { Id = request.Id, Model = request.Provider, Status = "error", Error = error, EngineStatus = status };

    // Missing or null fields in the answer are filled in, so the window never meets a null.
    private static RelayResponse Complete(RelayResponse response, RelayRequest request)
    {
        response.Id ??= request.Id;
        response.Model ??= request.Provider;
        response.Status ??= "error";
        response.Text ??= "";
        if (response.Status == "done" && response.Images is { Count: > 0 })
            StoreReplyImages(response, request);
        if (response.Status == "done" && response.Text.Trim().Length == 0 && response.SavedImages.Count == 0)
            return Failed(request, "The AI returned an empty answer.");
        if (response.Status != "done") response.Error ??= "HomeServer reported an error without details.";
        return response;
    }

    private static void StoreReplyImages(RelayResponse response, RelayRequest request)
    {
        int bytesSaved = 0;
        int skipped = Math.Max(0, response.Images!.Count - 4);
        foreach (var image in response.Images.Take(4))
        {
            try
            {
                if (image?.Type is not ("png" or "jpg" or "webp") ||
                    string.IsNullOrEmpty(image.Data) || image.Data.Length > 6990510)
                { skipped++; continue; }
                byte[] data = Convert.FromBase64String(image.Data);
                bool correctType = image.Type switch
                {
                    "png" => data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
                    "jpg" => data.AsSpan().StartsWith(new byte[] { 255, 216, 255 }),
                    _ => data.Length >= 12 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                        data.AsSpan(8, 4).SequenceEqual("WEBP"u8)
                };
                if (!correctType || data.Length > 5 * 1024 * 1024 || bytesSaved + data.Length > 12 * 1024 * 1024)
                { skipped++; continue; }

                string name = $"reply_{request.Id}_{response.SavedImages.Count + 1}.{image.Type}";
                if (request.Temporary) InMemoryImages[name] = data;
                else
                {
                    Directory.CreateDirectory(LocalImageDir);
                    File.WriteAllBytes(Path.Combine(LocalImageDir, name), data);
                }
                response.SavedImages.Add(name);
                bytesSaved += data.Length;
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            { skipped++; }
        }
        if (skipped > 0)
            response.Text = (response.Text + "\n\nSome generated images could not be saved on this PC.").Trim();
    }

    public static string SaveImage(BitmapSource image)
    {
        string name = $"image_{NewId()}.png";
        int longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (longest > 1280)
        {
            double scale = 1280d / longest;
            DraftOriginals[name] = (name, EncodePng(image));
            image = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
        }
        InMemoryImages[name] = EncodePng(image);
        return name;
    }

    private static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static BitmapSource DecodeOriginalImage(string name)
    {
        using var stream = new MemoryStream(ReadOriginalImage(name).Bytes, writable: false);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
    }

    public static string ImportImageFile(string path)
    {
        if (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("RIFF"u8) ||
                !data.AsSpan(8, 4).SequenceEqual("WEBP"u8))
                throw new InvalidDataException("The file does not contain a WebP image.");
            string name = $"image_{NewId()}.webp";
            InMemoryImages[name] = data;
            DraftOriginals[name] = (Path.GetFileName(path), data);
            return name;
        }
        byte[] source = File.ReadAllBytes(path);
        using var stream = new MemoryStream(source, writable: false);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        string imported = SaveImage(decoder.Frames[0]);
        DraftOriginals[imported] = (Path.GetFileName(path), source);
        return imported;
    }

    public static void PersistDraftImages(IEnumerable<string> names)
    {
        string folder = RelayCrypto.Enabled ? LocalImageDir : AppPaths.InDir;
        foreach (string name in names)
        {
            if (!InMemoryImages.TryGetValue(name, out byte[]? data)) continue;
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, name);
            string temporary = target + ".tmp";
            try
            {
                FileRetry.Run(() =>
                {
                    File.WriteAllBytes(temporary, data);
                    File.Move(temporary, target, overwrite: true);
                });
            }
            finally { TryDelete(temporary); }
            if (DraftOriginals.TryGetValue(name, out var original))
            {
                Directory.CreateDirectory(OriginalImageDir);
                string originalPath = Path.Combine(OriginalImageDir, name + "__" + original.FileName);
                string staging = Path.Combine(OriginalImageDir, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllBytes(staging, original.Bytes);
                    File.Move(staging, originalPath, overwrite: true);
                }
                finally { TryDelete(staging); }
            }
        }
        DiscardDraftImages(names);
    }

    public static void DiscardDraftImages(IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            InMemoryImages.TryRemove(name, out _);
            DraftOriginals.TryRemove(name, out _);
        }
    }

    public static BitmapImage LoadImage(string name, int decodeWidth = 0, int decodeHeight = 0)
    {
        using Stream source = InMemoryImages.TryGetValue(name, out byte[]? data)
            ? new MemoryStream(data, writable: false)
            : File.OpenRead(ImagePath(name));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = source;
        bitmap.DecodePixelWidth = decodeWidth;
        bitmap.DecodePixelHeight = decodeHeight;
        bitmap.EndInit();
        return bitmap;
    }

    internal static (string FileName, byte[] Bytes) ReadOriginalImage(string name)
    {
        if (!IsViewableImage(name)) throw new IOException("Invalid image reference.");
        if (DraftOriginals.TryGetValue(name, out var draft)) return draft;
        if (Directory.Exists(OriginalImageDir))
        {
            string? path = Directory.EnumerateFiles(OriginalImageDir, name + "__*").FirstOrDefault();
            if (path != null) return (Path.GetFileName(path)[(name.Length + 2)..], File.ReadAllBytes(path));
        }
        return (name, InMemoryImages.TryGetValue(name, out var data) ? data : File.ReadAllBytes(ImagePath(name)));
    }

    internal static bool IsViewableImage(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"\A(?:image|reply)_[A-Za-z0-9_-]{1,100}\.(?:png|webp|jpg)\z");

    private static bool IsRelayImage(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"\Aimage_[A-Za-z0-9_-]{1,80}\.(png|webp)\z");

    private static string ImagePath(string fileName)
    {
        string local = Path.Combine(LocalImageDir, fileName);
        return File.Exists(local) ? local : Path.Combine(AppPaths.InDir, fileName);
    }
}
