using System.IO;

namespace DesktopHookService.Services;

// A file on a shared drive can be locked for a moment (sync, antivirus, the other PC reading it).
// Such an operation is tried again up to 3 times, 50 ms apart.
public static class FileRetry
{
    public static T Run<T>(Func<T> action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return action(); }
            catch (Exception ex) when (attempt < 3 && ex is IOException or UnauthorizedAccessException
                                       && ex is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(50);
            }
        }
    }

    public static void Run(Action action) => Run(() => { action(); return true; });
}
