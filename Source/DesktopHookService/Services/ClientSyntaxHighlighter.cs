using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace DesktopHookService.Services;

public enum TokenType : byte
{
    Plain, Keyword, Control, Type, Variable, Function, String, Number, Comment,
    Preprocessor, Delimiter, TagName, AttrName, SqlFunction, Entity,
}

public readonly record struct SyntaxToken(int Start, int Length, TokenType Type)
{
    public int End => Start + Length;
}

// Local, dependency-free lexer. Everything runs on the client; nothing here touches X:\Data.
// Output is a sorted, non-overlapping token list. Gaps between tokens are plain text.
public static class ClientSyntaxHighlighter
{
    // Past this the rest of the text is left uncoloured so a huge paste can never stall the UI.
    public const int MaxHighlightChars = 300_000;

    public static List<SyntaxToken> Tokenize(string code, string languageOrPath)
    {
        var tokens = new List<SyntaxToken>();
        if (string.IsNullOrEmpty(code)) return tokens;
        string key = CodeLanguage.Key(languageOrPath);
        if (key == "text") return tokens;

        string slice = code;
        if (code.Length > MaxHighlightChars)
        {
            int cut = code.LastIndexOf('\n', MaxHighlightChars);
            slice = code[..(cut > 0 ? cut : MaxHighlightChars)];
        }

        try
        {
            if (key == "xml") ScanMarkup(slice, 0, tokens);
            else Scan(slice, 0, GetLang(key), tokens);
        }
        catch (RegexMatchTimeoutException) { /* keep what was coloured so far */ }
        return tokens;
    }

    // ---------------------------------------------------------------------------------------------
    // Language definitions

    private enum KeyMode { None, Js, Css, Json }
    private enum Interp { None, Py, Cs, Js, Lua, Ps }

    private sealed class Lang
    {
        public Regex Rx = null!;
        public HashSet<string> Kw = new(), Ctl = new(), Builtin = new(), Types = new(),
            Funcs = new(), TypeIntro = new(), VarIntro = new(), PsOps = new();
        public bool IC, Generics, AnnotationColon, Namespaces, UnknownPlain, Chain, LuaType;
        public KeyMode Keys;
        public Interp Interp;
        public TokenType FuncKind = TokenType.Function;
        public string Attr = "";   // "cs" | "java" | "py"
    }

    private sealed class State
    {
        public bool Typeish;
        public int LastEnd = -1;
        public HashSet<string> DeclVars = null!, DeclTypes = null!;
    }

    private static readonly ConcurrentDictionary<string, Lang> Cache = new();
    private static Lang GetLang(string key) => Cache.GetOrAdd(key == "ts" ? "js" : key, Build);

    private const string None = "(?!)";
    private const string Num = @"(?<![\w.])(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|\d[\d_]*(?:\.\d+)?(?:[eE][+-]?\d+)?)[A-Za-z%]*";
    private const string CComment = @"//[^\n]*|/\*[\s\S]*?(?:\*/|$)";
    private const string DQ = @"""(?:\\.|[^""\\\n])*""?";
    private const string SQ = @"'(?:\\.|[^'\\\n])*'?";
    private const string Triple = @"""""""[\s\S]*?(?:""""""|$)";

    private static HashSet<string> Set(string words, bool ic) =>
        new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), ic ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static Lang Make(bool ic, string comment, string str, string pre, string attr, string extra, string word,
        string kw, string ctl, string builtin, string types, string funcs, string intro, string varIntro)
    {
        string pattern = "(?<c>" + comment + ")|(?<s>" + str + ")|(?<p>" + pre + ")|(?<a>" + attr + ")|"
            + (extra.Length > 0 ? extra + "|" : "") + "(?<n>" + Num + ")|(?<w>" + word + ")";
        var opts = RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled | (ic ? RegexOptions.IgnoreCase : 0);
        return new Lang
        {
            IC = ic,
            Rx = new Regex(pattern, opts, TimeSpan.FromSeconds(3)),
            Kw = Set(kw, ic), Ctl = Set(ctl, ic), Builtin = Set(builtin, ic), Types = Set(types, ic),
            Funcs = Set(funcs, ic), TypeIntro = Set(intro, ic), VarIntro = Set(varIntro, ic),
        };
    }

    private const string Ident = @"[A-Za-z_]\w*";
    private const string JsIdent = @"[A-Za-z_$][\w$]*";

    private static Lang Build(string key)
    {
        switch (key)
        {
            case "cs":
            {
                var l = Make(false, CComment,
                    Triple + @"|\$?@\$?""(?:""""|[^""])*""?|\$""(?:\\.|[^""\\\n])*""?|" + DQ + "|" + SQ,
                    @"^[ \t]*#[ \t]*\w+[^\n]*", @"(?<=^[ \t]*)\[(?=[A-Za-z_])[^\]\n]*\]", "", Ident,
                    "abstract as base break case catch checked class const continue decimal default delegate do else enum event explicit extern false finally fixed for foreach goto if implicit in interface internal is lock namespace new null operator out override params private protected public readonly ref return sealed sizeof stackalloc static struct switch this throw true try typeof unchecked unsafe using virtual volatile while " +
                    "async await record init get set partial nameof when with global required file scoped yield from where select group by into orderby ascending descending let join on equals add remove",
                    "break case catch continue default do else finally for foreach goto if return switch throw try while yield await lock",
                    "bool byte char decimal double float int long object sbyte short string uint ulong ushort void dynamic var nint nuint",
                    "", "", "class struct interface enum new record namespace", "var");
                l.Generics = true; l.Attr = "cs"; l.Interp = Interp.Cs;
                return l;
            }
            case "cpp":
            {
                var l = Make(false, CComment,
                    @"R""\([\s\S]*?\)""|[LuU]?" + DQ + "|" + SQ + @"|(?<=^[ \t]*#[ \t]*include[ \t]*)<[^>\n]+>",
                    @"^[ \t]*#[ \t]*\w+", None, "", Ident,
                    "alignas alignof and asm bool catch char class const constexpr consteval decltype delete double enum explicit export extern false float friend inline int long mutable namespace new noexcept not nullptr operator or override final private protected public register reinterpret_cast static_cast dynamic_cast const_cast short signed sizeof static static_assert struct template this thread_local true typedef typeid typename union unsigned using virtual void volatile wchar_t auto concept requires",
                    "break case continue default do else for goto if return switch throw try while catch",
                    "int char short long float double bool void signed unsigned auto wchar_t",
                    "size_t ssize_t ptrdiff_t intptr_t uintptr_t int8_t int16_t int32_t int64_t uint8_t uint16_t uint32_t uint64_t FILE string wstring string_view vector map unordered_map set unordered_set list deque array pair tuple optional variant function shared_ptr unique_ptr weak_ptr nullptr_t HANDLE DWORD BOOL LPCSTR LPCWSTR",
                    "", "class struct enum union typename new namespace", "");
                l.Generics = true; l.Namespaces = true;
                return l;
            }
            case "java":
            {
                var l = Make(false, CComment, Triple + "|" + DQ + "|" + SQ, None, @"@[A-Za-z_][\w.]*", "", Ident,
                    "abstract assert break case catch class const continue default do else enum extends false final finally for goto if implements import instanceof interface native new null package private protected public return static strictfp super switch synchronized this throw throws transient true try volatile while var record sealed permits yield",
                    "break case continue default do else finally for if return switch throw try catch yield",
                    "boolean byte char double float int long short void var",
                    "String Object Integer Long Double Boolean List Map Set", "", "class interface enum extends implements new record throws", "");
                l.Generics = true; l.Attr = "java";
                return l;
            }
            case "vb":
            {
                var l = Make(true, @"'[^\n]*|\bREM\b[^\n]*", @"""(?:""""|[^""\n])*""?", @"^[ \t]*#[ \t]*\w+[^\n]*", None,
                    @"(?<cont>(?<=\s)_(?=[ \t]*\r?$))", Ident,
                    "addhandler addressof alias and andalso as byref byval call case catch class const continue declare default delegate dim directcast do each else elseif end enum erase error event exit false finally for friend function get gettype global gosub goto handles if implements imports in inherits interface is isnot let lib like loop me mod module mustinherit mustoverride mybase myclass namespace narrowing new next not nothing notinheritable notoverridable of on operator option optional or orelse overloads overridable overrides paramarray partial private property protected public raiseevent readonly redim removehandler resume return select set shadows shared static step stop structure sub synclock then throw to true try trycast typeof using variant wend when while widening with withevents writeonly xor async await",
                    "if then else elseif select case for each next while wend do loop return try catch finally throw exit continue goto",
                    "integer string boolean double single long short byte char date decimal object uinteger ulong ushort sbyte",
                    "", "", "as new inherits implements class structure interface enum module", "dim byval byref const");
                return l;
            }
            case "py":
            {
                var l = Make(false, @"#[^\n]*",
                    @"(?i:[rbuf]{1,2})?(?:'''[\s\S]*?(?:'''|$)|""""""[\s\S]*?(?:""""""|$)|""(?:\\.|[^""\\\n])*""?|'(?:\\.|[^'\\\n])*'?)",
                    None, @"(?<=^[ \t]*)@[A-Za-z_][\w.]*", "", Ident,
                    "and as assert async await class def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield self cls None True False match case",
                    "if elif else for while try except finally with return yield raise break continue pass import from await",
                    "", "int str float bool list dict set tuple bytes bytearray object type complex frozenset range", "", "class", "");
                l.Attr = "py"; l.Interp = Interp.Py;
                return l;
            }
            case "js":
            {
                var l = Make(false, CComment, DQ + "|" + SQ + @"|`(?:\\[\s\S]|[^`\\])*`?", None, None, "", JsIdent,
                    "async await class const debugger delete export extends false function get in instanceof let new null of static super this true typeof undefined var void with interface type implements enum public private protected readonly abstract declare namespace NaN Infinity",
                    "break case catch continue default do else finally for if import from return switch throw try while yield",
                    "", "String Number Boolean Object Array Map Set WeakMap Promise Date Error RegExp Symbol JSON Math BigInt Function Uint8Array Float32Array any unknown never string number boolean", "",
                    "class extends new interface implements enum type", "var let const");
                l.Keys = KeyMode.Js; l.Interp = Interp.Js;
                return l;
            }
            case "sql":
            {
                var l = Make(true, @"--[^\n]*|/\*[\s\S]*?(?:\*/|$)", @"[Nn]?'(?:''|[^'])*'?", None, None, @"(?<sqlvar>@@?\w+)", Ident,
                    "add all alter and any as asc authorization backup between by cascade check clustered column commit constraint create cross database default delete desc distinct drop exec execute exists foreign from full function grant group having identity in index inner insert intersect into is join key left like merge not null nonclustered on option or order outer over partition primary procedure references revoke right rollback rows select set table top transaction trigger truncate union unique update use values view where with " +
                    "varchar nvarchar char nchar text ntext int bigint smallint tinyint bit decimal numeric float real money datetime datetime2 date time timestamp uniqueidentifier varbinary binary image xml json boolean serial integer double",
                    "begin end if else while return case when then break continue goto try catch declare print throw",
                    "", "", "count sum avg min max coalesce isnull nullif getdate getutcdate sysdatetime len length substring substr upper lower ltrim rtrim trim replace charindex concat concat_ws cast convert round floor ceiling abs dateadd datediff datepart year month day now row_number rank dense_rank ntile lag lead newid string_agg iif format left right stuff",
                    "from join into table update view", "with");
                l.UnknownPlain = true; l.Chain = true; l.FuncKind = TokenType.Function;
                return l;
            }
            case "ps1":
            {
                var l = Make(true, @"<#[\s\S]*?(?:#>|$)|#[^\n]*",
                    @"@""[\s\S]*?""@|@'[\s\S]*?'@|""(?:`.|""""|[^""`])*""?|'(?:''|[^'])*'?", None, None,
                    @"(?<var>\$(?:\{[^}\n]*\}|(?:\w+:)?\w+|\?|\^|\$))|(?<tl>\[[A-Za-z][\w.]*(?:\[\])?\])|(?<cmdlet>(?-i:\b[A-Z][A-Za-z]+-[A-Z]\w*))|(?<param>(?<![\w$)\]""'-])-[A-Za-z]\w*:?)",
                    Ident,
                    "begin class data dynamicparam end enum filter function in param process using workflow hidden static",
                    "break catch continue do else elseif exit finally for foreach if return switch throw trap try until while",
                    "", "", "", "", "");
                l.PsOps = Set("eq ne gt ge lt le like notlike match notmatch contains notcontains in notin replace is isnot and or xor not band bor bxor shl shr join split f as", true);
                l.UnknownPlain = true; l.Interp = Interp.Ps;
                return l;
            }
            case "bat":
            {
                var l = Make(true, @"(?<=^[ \t@]*)(?:rem(?=\s|$)[^\n]*|::[^\n]*)", @"""[^""\n]*""?", None, None,
                    @"(?<label>(?<=^[ \t]*):[A-Za-z_][^\s&|<>]*)|(?<env>%[^%\s]+%|%%?~?\w+|![A-Za-z_][^!\s]*!)",
                    Ident,
                    "set echo setlocal endlocal enabledelayedexpansion enableextensions shift pause cls cd chdir md mkdir rd rmdir del erase copy xcopy robocopy move ren rename type start title chcp pushd popd mode color path prompt ver vol date time find findstr more sort tasklist taskkill net sc reg ping ipconfig dir where attrib forfiles timeout choice errorlevel exist defined equ neq lss leq gtr geq nul con",
                    "if else for in do goto call exit not off on",
                    "", "", "", "", "set");
                l.UnknownPlain = true;
                return l;
            }
            case "lua":
            {
                var l = Make(false, @"--\[(?<eqc>=*)\[[\s\S]*?(?:\]\k<eqc>\]|$)|--[^\n]*",
                    @"\[(?<eqs>=*)\[[\s\S]*?(?:\]\k<eqs>\]|$)|" + DQ + "|" + SQ + @"|`(?:\\.|[^`\\])*`?", None, None, "", Ident,
                    "and false function in local nil not or true self typeof then end do export",
                    "break continue else elseif for goto if repeat return until while",
                    "", "number string boolean any unknown never thread table buffer vector", "", "type", "local");
                l.AnnotationColon = true; l.Interp = Interp.Lua; l.LuaType = true;
                return l;
            }
            case "css":
            {
                var l = Make(false, @"/\*[\s\S]*?(?:\*/|$)", DQ + "|" + SQ, None, None,
                    @"(?<hex>#[0-9a-fA-F]{3,8}\b)|(?<atkw>@[\w-]+)|(?<sel>[.#][A-Za-z_][\w-]*)", @"-?[A-Za-z_][\w-]*",
                    "important", "", "", "", "", "", "");
                l.Keys = KeyMode.Css; l.UnknownPlain = true;
                return l;
            }
            case "json":
            {
                var l = Make(false, None, DQ, None, None, "", Ident, "true false null", "", "", "", "", "", "");
                l.Keys = KeyMode.Json; l.UnknownPlain = true;
                return l;
            }
            default: // an unknown language: C-ish strings/comments and a broad keyword list
            {
                var l = Make(false, CComment + @"|#[^\n]*", DQ + "|" + SQ + @"|`[^`]*`?", None, None, "", Ident,
                    "abstract async await bool break case catch char class const continue decimal default do double else enum export extends false final finally float for foreach from fn func function get if impl import in int interface internal is let long match mod namespace new nil null object out override package private protected pub public readonly record ref return sealed self set short static string struct super switch this throw trait true try type typeof undefined use using var virtual void while yield",
                    "", "", "", "", "class struct interface enum trait impl new", "");
                return l;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Scanner

    private static readonly Regex ArrowAfter = new(
        @"\G\s*[:=]\s*(?:async\s+)?(?:function\b|\([^()\n]*\)\s*(?::[^=\n]+)?=>|[A-Za-z_$][\w$]*\s*=>)", RegexOptions.Compiled);
    private static readonly Regex AttrName = new(@"^\[\s*(?:\w+\s*:\s*)?([A-Za-z_][\w.]*)", RegexOptions.Compiled);
    private static readonly Regex PsInterp = new(@"\$(?:\{[^}\n]*\}|(?:\w+:)?\w+)", RegexOptions.Compiled);

    private static void Add(List<SyntaxToken> o, int start, int length, TokenType type)
    {
        if (length > 0 && type != TokenType.Plain) o.Add(new SyntaxToken(start, length, type));
    }

    private static void Scan(string code, int off, Lang L, List<SyntaxToken> o)
    {
        var st = new State
        {
            DeclVars = new HashSet<string>(L.IC ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal),
            DeclTypes = new HashSet<string>(L.IC ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal),
        };

        foreach (Match m in L.Rx.Matches(code))
        {
            int i = m.Index, len = m.Length;
            var g = m.Groups;
            if (g["c"].Success) { Add(o, off + i, len, TokenType.Comment); st.Typeish = false; continue; }
            if (g["s"].Success) { AddString(code, off, m, L, o); st.Typeish = false; continue; }
            if (g["p"].Success) { Add(o, off + i, len, TokenType.Preprocessor); st.Typeish = false; continue; }
            if (g["a"].Success) { AddAttribute(code, off, m, L, o); st.Typeish = false; continue; }
            if (g["n"].Success) { Add(o, off + i, len, TokenType.Number); st.Typeish = false; continue; }
            if (!g["w"].Success)
            {
                TokenType t = g["var"].Success || g["sqlvar"].Success || g["env"].Success ? TokenType.Variable
                    : g["tl"].Success ? TokenType.Type
                    : g["cmdlet"].Success || g["label"].Success ? TokenType.Function
                    : g["param"].Success ? (L.PsOps.Contains(m.Value.TrimStart('-').TrimEnd(':')) ? TokenType.Keyword : TokenType.Variable)
                    : g["hex"].Success ? TokenType.Number
                    : g["atkw"].Success ? TokenType.Keyword
                    : g["sel"].Success ? TokenType.Type
                    : g["cont"].Success ? TokenType.Delimiter
                    : TokenType.Plain;
                Add(o, off + i, len, t);
                st.Typeish = false;
                continue;
            }

            var kind = Classify(L, code, m, st);
            Add(o, off + i, len, kind);
            st.LastEnd = i + len;
        }
    }

    private static char NextNonSpace(string s, int i, out int pos)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
        pos = i;
        return i < s.Length ? s[i] : '\0';
    }

    private static char PrevNonSpace(string s, int i, out int pos)
    {
        i--;
        while (i >= 0 && (s[i] == ' ' || s[i] == '\t')) i--;
        pos = i;
        return i >= 0 ? s[i] : '\n';
    }

    private static string PrevWord(string s, int i)
    {
        int p = i - 1;
        while (p >= 0 && (s[p] == ' ' || s[p] == '\t')) p--;
        int end = p;
        while (p >= 0 && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p--;
        return end > p ? s.Substring(p + 1, end - p) : "";
    }

    private static bool IsDeclGap(string s, int from, int to)
    {
        if (from < 0 || from > to) return false;
        for (int k = from; k < to; k++)
            if (" \t*&?[]>".IndexOf(s[k]) < 0) return false;
        return true;
    }

    private static TokenType R(State st, TokenType t, bool typeish = false)
    {
        st.Typeish = typeish;
        return t;
    }

    // The "local AST": decides variable vs function vs type from the words around the identifier.
    private static TokenType Classify(Lang L, string code, Match m, State st)
    {
        string w = m.Value;
        int i = m.Index, e = i + m.Length;
        char next = NextNonSpace(code, e, out int np);
        char next2 = np + 1 < code.Length ? code[np + 1] : '\0';
        char prev = PrevNonSpace(code, i, out int pp);
        bool dotMember = prev == '.' && !(pp > 0 && code[pp - 1] == '.');
        bool arrow = prev == '>' && pp > 0 && code[pp - 1] == '-' && L.Namespaces;
        bool scope = prev == ':' && pp > 0 && code[pp - 1] == ':';
        bool member = dotMember || arrow || scope;
        string prevWord = PrevWord(code, i);

        if (!member)
        {
            // Luau: `type Foo = ...` / `export type` -- but `type(x)` is a call.
            if (L.LuaType && (w == "type") && (char.IsLetter(next) || next == '_')) return R(st, TokenType.Keyword);
            if (L.Ctl.Contains(w)) return R(st, TokenType.Control);
            if (L.Kw.Contains(w)) return R(st, TokenType.Keyword);
            if (L.Builtin.Contains(w)) return R(st, TokenType.Keyword, typeish: true);
            if (L.Types.Contains(w) && next != '(') { st.DeclTypes.Add(w); return R(st, TokenType.Type, true); }
        }

        // JS: `name = (x) => ...`, `name: function`
        if (L.Keys == KeyMode.Js && (next == '=' || next == ':') && ArrowAfter.IsMatch(code, e))
            return R(st, TokenType.Function);

        // class Foo / new Foo / from Table
        if (!member && prevWord.Length > 0 && L.TypeIntro.Contains(prevWord) && (char.IsLetter(w[0]) || w[0] == '_'))
        {
            st.DeclTypes.Add(w);
            return R(st, TokenType.Type, true);
        }

        // local x / Dim x / const x
        if (!member && prevWord.Length > 0 && L.VarIntro.Contains(prevWord) && next != '(')
        {
            st.DeclVars.Add(w);
            return R(st, TokenType.Variable);
        }

        // SQL: dbo.Users
        if (L.Chain && prev == '.' && st.Typeish && st.LastEnd == pp && char.IsLetter(w[0]))
        {
            st.DeclTypes.Add(w);
            return R(st, TokenType.Type, true);
        }

        // Words preceding '(' are functions.
        if (next == '(')
            return R(st, L.Funcs.Contains(w) ? L.FuncKind : TokenType.Function);
        if (L.Funcs.Contains(w) && !member) return R(st, L.FuncKind);

        // object / CSS property keys
        if (next == ':' && next2 != ':')
        {
            if (L.Keys == KeyMode.Js && (prev == '{' || prev == ',' || prev == '\n')) return R(st, TokenType.Variable);
            if (L.Keys == KeyMode.Css && (prev == '{' || prev == ';' || prev == '\n')) return R(st, TokenType.Variable);
        }
        if (L.Keys != KeyMode.None && L.UnknownPlain && L.Keys != KeyMode.Js) return R(st, TokenType.Plain);

        if (st.DeclTypes.Contains(w)) return R(st, TokenType.Type, true);
        if (st.DeclVars.Contains(w) && !member) return R(st, TokenType.Variable);

        // `int x`, `string name`, `Foo* p`: whatever follows a type is a variable.
        if (st.Typeish && !member && IsDeclGap(code, st.LastEnd, i))
        {
            st.DeclVars.Add(w);
            return R(st, TokenType.Variable);
        }

        // Luau: `local count: number`, `(a: Foo)`, `): Bar`
        if (L.AnnotationColon && prev == ':' && !scope && next != '(')
        {
            st.DeclTypes.Add(w);
            return R(st, TokenType.Type, true);
        }
        if (L.AnnotationColon && prevWord == "function" && next == ':' && next2 != ':')
            return R(st, TokenType.Type, true);

        bool upper = char.IsUpper(w[0]);

        // std::vector, Foo::Bar -- qualifier before '::'
        if (L.Namespaces && next == ':' && next2 == ':') return R(st, TokenType.Type, true);

        // class A : Base
        if (prev == ':' && !scope && !L.AnnotationColon && prevWord.Length == 0)
        {
            string before = PrevWord(code, pp);
            if (before.Length > 0 && st.DeclTypes.Contains(before)) { st.DeclTypes.Add(w); return R(st, TokenType.Type, true); }
        }

        if (L.Generics && w.Length == 1 && upper && (prev == '<' || next == '>')) return R(st, TokenType.Type, true);

        if (upper)
        {
            if (w.Length > 1 && IsAllCaps(w)) return R(st, TokenType.Plain);
            if (next == '.') return R(st, TokenType.Type, true);
            if (L.Generics && e < code.Length && code[e] == '<') return R(st, TokenType.Type, true);
            if (prev == '<' && L.Generics) return R(st, TokenType.Type, true);
            if (!L.Ctl.Contains(prevWord) && (char.IsLetter(next) || next == '_') && !member)
            {
                int q = np;
                while (q < code.Length && (char.IsLetterOrDigit(code[q]) || code[q] == '_')) q++;
                string nextWord = code.Substring(np, q - np);
                if (!L.Kw.Contains(nextWord) && !L.Ctl.Contains(nextWord))
                {
                    st.DeclTypes.Add(w);
                    return R(st, TokenType.Type, true);
                }
            }
            return R(st, TokenType.Plain);
        }

        return R(st, L.UnknownPlain ? TokenType.Plain : TokenType.Variable);
    }

    private static bool IsAllCaps(string w)
    {
        foreach (char ch in w)
            if (!(char.IsUpper(ch) || char.IsDigit(ch) || ch == '_')) return false;
        return true;
    }

    private static void AddAttribute(string code, int off, Match m, Lang L, List<SyntaxToken> o)
    {
        int i = m.Index;
        switch (L.Attr)
        {
            case "cs":
            {
                var nm = AttrName.Match(m.Value);
                if (!nm.Success) return;
                var grp = nm.Groups[1];
                Add(o, off + i + grp.Index, grp.Length, TokenType.Type);
                int restStart = grp.Index + grp.Length;
                int restLen = m.Length - 1 - restStart; // minus the closing ]
                if (restLen > 0) Scan(m.Value.Substring(restStart, restLen), off + i + restStart, L, o);
                break;
            }
            case "py":
                Add(o, off + i, m.Length, TokenType.Function);
                break;
            default:
                Add(o, off + i, m.Length, TokenType.Type);
                break;
        }
    }

    private static void AddString(string code, int off, Match m, Lang L, List<SyntaxToken> o)
    {
        int i = m.Index, len = m.Length;
        string v = m.Value;

        // "key": value  ->  property colour
        if (L.Keys == KeyMode.Json || L.Keys == KeyMode.Js)
        {
            char nx = NextNonSpace(code, i + len, out int np2);
            char pv = PrevNonSpace(code, i, out _);
            char nx2 = np2 + 1 < code.Length ? code[np2 + 1] : '\0';
            if (nx == ':' && nx2 != ':' && (L.Keys == KeyMode.Json || pv == '{' || pv == ',' || pv == '\n'))
            {
                Add(o, off + i, len, TokenType.Variable);
                return;
            }
        }

        bool interpolated = L.Interp switch
        {
            Interp.Py => HasFPrefix(v),
            Interp.Cs => v.StartsWith('$') || v.StartsWith("@$"),
            Interp.Js => v[0] == '`' && v.Contains("${"),
            Interp.Lua => v[0] == '`' && v.Contains('{'),
            Interp.Ps => v[0] == '"' || v.StartsWith("@\""),
            _ => false,
        };
        if (!interpolated) { Add(o, off + i, len, TokenType.String); return; }

        if (L.Interp == Interp.Ps)
        {
            int seg = 0;
            foreach (Match vm in PsInterp.Matches(v))
            {
                Add(o, off + i + seg, vm.Index - seg, TokenType.String);
                Add(o, off + i + vm.Index, vm.Length, TokenType.Variable);
                seg = vm.Index + vm.Length;
            }
            Add(o, off + i + seg, len - seg, TokenType.String);
            return;
        }

        bool dollar = L.Interp == Interp.Js;
        int segStart = 0, p = 0;
        while (p < len)
        {
            char ch = v[p];
            if (ch == '\\') { p += 2; continue; }
            if (ch == '{' && (!dollar || (p > 0 && v[p - 1] == '$')))
            {
                if (!dollar && p + 1 < len && v[p + 1] == '{') { p += 2; continue; }
                int depth = 1, q = p + 1;
                while (q < len && depth > 0)
                {
                    if (v[q] == '{') depth++;
                    else if (v[q] == '}') depth--;
                    q++;
                }
                if (depth != 0) break;
                Add(o, off + i + segStart, p - segStart, TokenType.String);
                string inner = v.Substring(p + 1, q - 2 - p);
                if (inner.Length > 0) Scan(inner, off + i + p + 1, L, o);
                segStart = q;
                p = q;
                continue;
            }
            p++;
        }
        Add(o, off + i + segStart, len - segStart, TokenType.String);
    }

    private static bool HasFPrefix(string v)
    {
        for (int k = 0; k < v.Length && k < 3; k++)
        {
            if (v[k] == '"' || v[k] == '\'') return false;
            if (v[k] == 'f' || v[k] == 'F') return true;
        }
        return false;
    }

    // ---------------------------------------------------------------------------------------------
    // HTML / XML

    private static void ScanMarkup(string code, int off, List<SyntaxToken> o)
    {
        int n = code.Length, i = 0;
        while (i < n)
        {
            if (string.CompareOrdinal(code, i, "<!--", 0, 4) == 0)
            {
                int end = code.IndexOf("-->", i + 4, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
                Add(o, off + i, end - i, TokenType.Comment);
                i = end;
            }
            else if (string.CompareOrdinal(code, i, "<![CDATA[", 0, 9) == 0)
            {
                int end = code.IndexOf("]]>", i, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
                Add(o, off + i, end - i, TokenType.Delimiter);
                i = end;
            }
            else if (code[i] == '<' && i + 1 < n && (code[i + 1] == '!' || code[i + 1] == '?'))
            {
                int end = code.IndexOf('>', i);
                end = end < 0 ? n : end + 1;
                Add(o, off + i, end - i, TokenType.Preprocessor);
                i = end;
            }
            else if (code[i] == '<' && i + 1 < n && (char.IsLetter(code[i + 1]) || code[i + 1] == '/'))
            {
                i = ScanTag(code, off, i, o);
            }
            else if (code[i] == '&')
            {
                int j = i + 1;
                if (j < n && code[j] == '#') j++;
                while (j < n && (char.IsLetterOrDigit(code[j]))) j++;
                if (j < n && code[j] == ';' && j > i + 1) { Add(o, off + i, j + 1 - i, TokenType.Entity); i = j + 1; }
                else i++;
            }
            else
            {
                int j = code.IndexOfAny(['<', '&'], i + 1);
                i = j < 0 ? n : j;
            }
        }
    }

    private static int ScanTag(string code, int off, int i, List<SyntaxToken> o)
    {
        int n = code.Length;
        bool closing = code[i + 1] == '/';
        int p = i + (closing ? 2 : 1);
        Add(o, off + i, p - i, TokenType.Delimiter);

        int nameStart = p;
        while (p < n && (char.IsLetterOrDigit(code[p]) || code[p] is ':' or '.' or '-' or '_')) p++;
        string name = code[nameStart..p].ToLowerInvariant();
        Add(o, off + nameStart, p - nameStart, TokenType.TagName);

        bool selfClose = false;
        while (p < n)
        {
            while (p < n && char.IsWhiteSpace(code[p])) p++;
            if (p >= n) break;
            if (code[p] == '>') { Add(o, off + p, 1, TokenType.Delimiter); p++; break; }
            if (code[p] == '/' && p + 1 < n && code[p + 1] == '>') { Add(o, off + p, 2, TokenType.Delimiter); p += 2; selfClose = true; break; }
            if (code[p] == '<') break; // broken tag: let the caller resume

            int a = p;
            while (p < n && !char.IsWhiteSpace(code[p]) && code[p] is not ('=' or '>' or '/' or '<' or '"' or '\'')) p++;
            if (p == a) { p++; continue; }
            Add(o, off + a, p - a, TokenType.AttrName);

            int q = p;
            while (q < n && char.IsWhiteSpace(code[q])) q++;
            if (q < n && code[q] == '=')
            {
                Add(o, off + q, 1, TokenType.Delimiter);
                q++;
                while (q < n && char.IsWhiteSpace(code[q])) q++;
                int vs = q;
                if (q < n && (code[q] == '"' || code[q] == '\''))
                {
                    char quote = code[q];
                    int close = code.IndexOf(quote, q + 1);
                    q = close < 0 ? n : close + 1;
                }
                else
                {
                    while (q < n && !char.IsWhiteSpace(code[q]) && code[q] != '>') q++;
                }
                Add(o, off + vs, q - vs, TokenType.String);
                p = q;
            }
        }

        // inline <script> / <style>
        if (!closing && !selfClose && (name == "script" || name == "style"))
        {
            int end = code.IndexOf("</" + name, p, StringComparison.OrdinalIgnoreCase);
            if (end < 0) end = n;
            if (end > p) Scan(code.Substring(p, end - p), off + p, GetLang(name == "script" ? "js" : "css"), o);
            p = end;
        }
        return p;
    }
}
