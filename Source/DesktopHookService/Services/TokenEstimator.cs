using System.Globalization;

namespace DesktopHookService.Services;

// A rough size of a conversation. About 4 characters make one token; an image counts as about 1,000.
public static class TokenEstimator
{
    public const int ContextLimit = 128_000;
    private const int CharsPerToken = 4, TokensPerImage = 1000;

    public static int Estimate(ChatSession chat)
    {
        int chars = 0, images = 0;
        foreach (var m in chat.Messages.Where(m => !m.IsError)) // error replies aren't sent back
        {
            chars += m.Content.Length + m.Files.Sum(f => f.Name.Length + f.Content.Length);
            images += m.Images.Count;
        }
        return (int)Math.Ceiling(chars / (double)CharsPerToken) + images * TokensPerImage;
    }

    public static string Short(int tokens) =>
        tokens < 1000 ? tokens.ToString() : (tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k";
}
