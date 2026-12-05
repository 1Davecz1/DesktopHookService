using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Windows.Media.Ocr;

namespace DesktopHookService.Services;

// Screen capture (any part of the virtual screen) and text recognition with the OCR built into Windows.
public static class ScreenText
{
    public static BitmapSource Capture(Int32Rect area)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr memory = CreateCompatibleDC(screen);
        IntPtr bitmap = CreateCompatibleBitmap(screen, area.Width, area.Height);
        try
        {
            IntPtr old = SelectObject(memory, bitmap);
            bool copied = BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, 0x00CC0020 /* SRCCOPY */);
            SelectObject(memory, old);
            if (!copied) throw new InvalidOperationException("Windows refused the screen capture.");
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public static async Task<string> ReadAsync(BitmapSource image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("No Windows OCR language is installed (Settings > Time & language > Language).");

        // The OCR engine has a size limit, so very large selections are scaled down.
        int longest = Math.Max(image.PixelWidth, image.PixelHeight);
        if (longest > OcrEngine.MaxImageDimension)
        {
            double scale = (double)OcrEngine.MaxImageDimension / longest;
            image = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(scale, scale));
        }

        // Small snips are read much better when enlarged first.
        if (image.PixelHeight < 200 && image.PixelWidth * 2 <= OcrEngine.MaxImageDimension)
            image = new TransformedBitmap(image, new System.Windows.Media.ScaleTransform(2, 2));

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var memory = new MemoryStream();
        encoder.Save(memory);
        memory.Position = 0;

        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(memory.AsRandomAccessStream());
        using var software = await decoder.GetSoftwareBitmapAsync();
        var result = await engine.RecognizeAsync(software);
        return string.Join(Environment.NewLine, result.Lines.Select(line => line.Text));
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int op);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
}
