using System.Windows.Media;
using DesktopHookService.Services;

namespace DesktopHookService.UI.Controls;

// Visual Studio Dark theme colours for each token type. Frozen brushes, shared by every previewer.
public static class VsDarkPalette
{
    public static readonly Brush Background = Make("#1E1E1E");
    public static readonly Brush HeaderBackground = Make("#252526");
    public static readonly Brush Border = Make("#3C3C3C");
    public static readonly Brush LineNumber = Make("#5A5A5A");
    public static readonly Brush LineNumberActive = Make("#2B91AF");
    public static readonly Brush Selection = Make("#264F78");
    public static readonly Brush Hover = Make("#2A2D2E");
    public static readonly Brush Plain = Make("#D4D4D4");

    private static readonly Brush[] ByType = BuildTable();

    public static Brush For(TokenType type) => ByType[(int)type];

    private static Brush[] BuildTable()
    {
        var table = new Brush[Enum.GetValues<TokenType>().Length];
        Array.Fill(table, Plain);
        table[(int)TokenType.Keyword] = Make("#569CD6");
        table[(int)TokenType.Control] = Make("#D8A0DF");
        table[(int)TokenType.Type] = Make("#4EC9B0");
        table[(int)TokenType.Variable] = Make("#9CDCFE");
        table[(int)TokenType.Function] = Make("#DCDCAA");
        table[(int)TokenType.String] = Make("#CE9178");
        table[(int)TokenType.Number] = Make("#B5CEA8");
        table[(int)TokenType.Comment] = Make("#57A64A");
        table[(int)TokenType.Preprocessor] = Make("#9B9B9B");
        table[(int)TokenType.Delimiter] = Make("#808080");
        table[(int)TokenType.TagName] = Make("#569CD6");
        table[(int)TokenType.AttrName] = Make("#9CDCFE");
        table[(int)TokenType.SqlFunction] = Make("#FF8000");
        table[(int)TokenType.Entity] = Make("#D7BA7D");
        return table;
    }

    private static Brush Make(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
