using System.Reflection;
using DesktopHookService;
using DesktopHookService.Services;

string fixture = Path.Combine(Path.GetTempPath(), "DhsClientCheck-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
Environment.SetEnvironmentVariable("RELAY_LOCAL_DIR", fixture);
Environment.SetEnvironmentVariable("DATA_DIR", Path.Combine(fixture, "queue"));

string policy = Path.Combine(fixture, "allowlist-test.json");
MethodInfo check = typeof(ChatStore).Assembly.GetType("DesktopHookService.Services.AccessManager", throwOnError: true)!
    .GetMethod("IsAllowed", BindingFlags.Static | BindingFlags.NonPublic)!;
bool Allowed(string user) => (bool)check.Invoke(null, new object[] { policy, user })!;
Assert(!Allowed(@"TEST\owner"), "missing policy");
File.WriteAllText(policy, "[" + System.Text.Json.JsonSerializer.Serialize(@"TEST\owner") + "]");
Assert(Allowed(@"test\OWNER"), "allowed account");
Assert(!Allowed(@"OTHER\owner"), "same name from another machine");
Assert(!Allowed(@"TEST\other"), "unlisted account");
File.WriteAllText(policy, "invalid JSON");
Assert(!Allowed(@"TEST\owner"), "malformed policy");

Assert(ChatStore.Folder.StartsWith(fixture, StringComparison.OrdinalIgnoreCase), "local chat location");
var chat = new ChatSession { Title = "disposable example title" };
chat.Messages.Add(new ChatMessage { Content = "disposable example body" });
ChatStore.Save(chat);
string stored = File.ReadAllText(ChatStore.FileFor(chat));
Assert(!stored.Contains(chat.Title) && !stored.Contains(chat.Messages[0].Content), "whole-record encryption");
var loaded = ChatStore.LoadAll().Single();
Assert(loaded.Title == chat.Title && loaded.Messages[0].Content == chat.Messages[0].Content, "DPAPI and chat round trip");
ChatStore.Delete(chat);
Console.WriteLine("Passed all allowlist and saved-chat checks.");

static void Assert(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("Failed: " + name);
}
