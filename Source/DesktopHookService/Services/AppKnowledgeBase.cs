using System.Text.RegularExpressions;

namespace DesktopHookService.Services;

internal static class AppKnowledgeBase
{
    public static bool IsHelpQuestion(string prompt)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        bool aboutApp = Regex.IsMatch(prompt,
            @"\b(?:DesktopHookService|HomeServer|Boss Key|Panic Flush|Screen Snip OCR|Auto[- ]Capture Clipboard|Privacy Mode|Enable Screen Capture Blackout|Temporary Chats|Watcher Online|Drive Only)\b|\bInject to X:", options);
        bool asksForHelp = Regex.IsMatch(prompt,
            @"\b(?:how (?:do|can|does|to|should)|what (?:is|does|can|are|happened)|where (?:is|do|can)|why (?:does|is|isn't|won't)|help|explain|show me|configure|set up|start|stop|enable|disable|rebind|fix|crashes?)\b",
            options);
        return IsOverviewQuestion(prompt) || (aboutApp && asksForHelp);
    }

    public static bool IsOverviewQuestion(string prompt) =>
        Regex.IsMatch(prompt.Trim(),
            @"^(?:what(?: is|'?s) (?:this (?:app|application|program)|DesktopHookService)(?: (?:used )?for| used to do)?|what (?:does|can) (?:this (?:app|application|program)|DesktopHookService) do|what can (?:i|you) do (?:with|in) this (?:app|application|program)|(?:tell me about|explain) (?:this (?:app|application|program)|DesktopHookService))[?.!]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public const string Overview = "DesktopHookService is a Windows chat app for sending prompts, code, and attachments to AI providers through HomeServer. Pick a provider in the toolbar, then type a message or attach a file. HomeServer processes the request and sends the reply back through the shared queue. You can also return to saved chats and copy code from replies.";

    public static string Describe(string[] keys) => $"""
        DesktopHookService (WPF) sends requests through X:\Data\in/out to HomeServer (Node); use shared queue. Toolbar selects Claude Code/Codex/Gemini/Groq, model/effort/length; Enter sends, Shift+Enter adds line; quota fallback: Basic/Gemini.
        Settings: Chats=temporary; Appearance=Privacy Mode (blocks screen capture)/title/Boss Key; Clipboard & Attachments=auto-capture/fallback; Hotkeys: Boss {Label(keys[0])}, OCR {Label(keys[1])}, Panic {Label(keys[2])}, send clipboard {Label(keys[3])}; blank disables. Workspace has tray; History searches saved replies.
        Files browses the project. Inject to X: previews overwrites. Panic clears drafts and optional local history/pending files; claimed work continues. Explain only requested controls, and never claim to operate them.
        """;

    private static string Label(string value) => string.IsNullOrWhiteSpace(value) ? "Disabled" : value;
}
