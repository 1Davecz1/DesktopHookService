// Runs Claude Code CLI or ChatGPT Codex CLI for one request and returns { ok, text, usage, status, error }.
const { spawn, execFile, execFileSync } = require("child_process");
const fs = require("fs");
const path = require("path");
const os = require("os");
const { attachReplyImages } = require("./reply-images");

// ---- finding the executables ------------------------------------------------------------------

function whereExe(name) {
  try {
    const out = execFileSync("where", [name], { encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] });
    const hit = out.split(/\r?\n/).map((s) => s.trim()).find((s) => s.toLowerCase().endsWith(".exe"));
    return hit || null;
  } catch {
    return null;
  }
}

function newestCodexExe() {
  // The Codex desktop app keeps its CLI in %LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe
  const root = path.join(process.env.LOCALAPPDATA || "", "OpenAI", "Codex", "bin");
  if (!fs.existsSync(root)) return null;
  const hits = fs.readdirSync(root)
    .map((d) => path.join(root, d, "codex.exe"))
    .filter((p) => fs.existsSync(p))
    .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs);
  return hits[0] || null;
}

// Config path wins; then PATH; then the usual install folders.
function findExecutable(engine, configured) {
  if (configured && fs.existsSync(configured)) return configured;
  if (engine === "claude") {
    return whereExe("claude") || [path.join(os.homedir(), ".local", "bin", "claude.exe")].find((p) => fs.existsSync(p)) || null;
  }
  return whereExe("codex") || newestCodexExe();
}

// ---- running a process -------------------------------------------------------------------------

// onLine (optional) receives each complete output line as soon as it arrives.
function run(exe, args, input, cwd, timeoutMs, onLine, signal) {
  return new Promise((resolve) => {
    let stdout = "";
    let stderr = "";
    let timedOut = false;
    const child = spawn(exe, args, { cwd, windowsHide: true });
    const timer = setTimeout(() => {
      timedOut = true;
      // end the whole process tree: helpers started by the CLI would otherwise keep the job open
      execFile("taskkill", ["/pid", String(child.pid), "/t", "/f"], { windowsHide: true }, () => child.kill());
    }, timeoutMs);
    let escalation;
    const cancel = () => {
      try { child.kill("SIGINT"); } catch {}
      escalation = setTimeout(() => {
        if (process.platform === "win32") execFile("taskkill", ["/pid", String(child.pid), "/t", "/f"], { windowsHide: true }, () => child.kill("SIGTERM"));
        else child.kill("SIGTERM");
      }, 1500);
    };
    const clean = () => { clearTimeout(timer); clearTimeout(escalation); signal?.removeEventListener("abort", cancel); };
    signal?.addEventListener("abort", cancel, { once: true });
    if (signal?.aborted) cancel();
    child.stdout.setEncoding("utf8"); // decode UTF-8 safely even when a character is split across chunks
    child.stderr.setEncoding("utf8");
    let partial = "";
    child.stdout.on("data", (d) => {
      stdout += d;
      if (!onLine) return;
      const lines = (partial + d).split("\n");
      partial = lines.pop(); // the last piece isn't a whole line yet
      for (const line of lines) {
        try { onLine(line.trim()); } catch (err) { stderr += `\nstream: ${err.message}`; }
      }
    });
    child.stderr.on("data", (d) => { stderr += d; });
    child.on("error", (err) => { clean(); resolve({ code: -1, stdout, stderr: String(err), timedOut }); });
    child.on("close", (code) => { clean(); resolve({ code, stdout, stderr, timedOut }); });
    child.stdin.on("error", (err) => { stderr += err.message; }); // CLI may exit before reading stdin
    child.stdin.end(input, "utf8"); // prompt goes in through stdin: no command-line length or quoting limits
  });
}

// Turns an error text into the short status shown in the Usage panel.
function statusFromError(text) {
  const t = (text || "").toLowerCase();
  if (t.includes("not logged in") || t.includes("/login") || t.includes("please log in")) return "Not logged in";
  if (/\b(?:insufficient_quota|rate_limit_exceeded|quota|rate[\s-]+limit|usage[\s-]+limit|token[\s-]+limit)\b/.test(t)) return "Limit reached";
  if (t.includes("timed out")) return "Timed out";
  return "Error";
}

function failure(error, stderr = "") {
  const status = statusFromError(error + "\n" + stderr);
  return { ok: false, text: "", usage: null, status, error };
}

// ---- Claude Code -------------------------------------------------------------------------------
// claude -p --output-format json  -> one JSON object: { result, is_error, usage, total_cost_usd, ... }

async function runClaude(exe, prompt, images, ctx) {
  // Stream only when no tool is enabled (no pictures), so intermediate tool activity cannot appear in chat.
  const live = Boolean(ctx.onText) && images.length === 0;
  const args = ["-p", "--output-format", live ? "stream-json" : "json"];
  if (live) args.push("--verbose", "--include-partial-messages");
  if (ctx.systemPrompt) args.push("--append-system-prompt", ctx.systemPrompt);
  if (ctx.temporary) args.push("--no-session-persistence");
  // A chat relay needs no MCP servers, skills or coding tools, and loading them costs tens of thousands of input tokens
  // per message. Only the Read tool is added, and only to look at attached pictures.
  args.push("--strict-mcp-config", "--disable-slash-commands", "--tools", images.length > 0 ? "Read" : "");
  if (images.length > 0) args.push("--add-dir", ctx.inDir, "--allowedTools", "Read");
  if (ctx.model) args.push("--model", ctx.model); // alias (haiku, sonnet) or full model name
  if (ctx.effort) args.push("--effort", ctx.effort);
  if (ctx.resumeId) args.push("--resume", ctx.resumeId); // continue a session that already holds the earlier turns
  const r = await run(exe, args, prompt, ctx.workDir, ctx.timeoutMs, live ? claudeStream(ctx.onText) : undefined, ctx.signal);
  if (r.timedOut) return failure("Claude Code timed out.");
  const result = parseClaude(r);
  if (result.ok && !result.sessionId && ctx.resumeId) result.sessionId = ctx.resumeId;
  return result;
}

// Turns Claude's event lines into pieces of answer text.
function claudeStream(onText) {
  let wrote = false;
  return (line) => {
    if (!line.startsWith("{")) return;
    let msg;
    try { msg = JSON.parse(line); } catch { return; }
    if (!msg || msg.type !== "stream_event" || !msg.event) return;
    const ev = msg.event;
    if (ev.type === "content_block_start" && ev.content_block && ev.content_block.type === "text" && wrote) onText("\n\n");
    if (ev.type === "content_block_delta" && ev.delta && ev.delta.type === "text_delta" && ev.delta.text) {
      wrote = true;
      onText(ev.delta.text);
    }
  };
}

// Codex reports whole messages (and, in some versions, growing ones): send only what is new.
function codexStream(onText) {
  const sent = new Map(); // item id -> characters already sent
  let wrote = false;
  return (line) => {
    if (!line.startsWith("{")) return;
    let ev;
    try { ev = JSON.parse(line); } catch { return; }
    const item = ev && ev.item;
    if (!item || item.type !== "agent_message" || typeof item.text !== "string") return;
    const id = item.id || "";
    const done = sent.get(id) || 0;
    if (item.text.length <= done) return;
    if (done === 0 && wrote) onText("\n\n");
    onText(item.text.slice(done));
    sent.set(id, item.text.length);
    wrote = true;
  };
}

// The JSON result may be preceded by warning lines, so the last line that parses is used.
function parseClaude(r) {
  let json = null;
  const lines = r.stdout.split(/\r?\n/).filter((l) => l.trim().startsWith("{"));
  for (const text of [r.stdout.trim(), ...lines.reverse()]) {
    try {
      const value = JSON.parse(text);
      if (value && typeof value === "object" && ("result" in value || "is_error" in value)) { json = value; break; }
    } catch { /* try the next candidate */ }
  }
  if (!json) return failure((r.stderr || `claude exited with code ${r.code}`).trim().slice(0, 800), r.stderr);

  const u = json.usage || {};
  const usage = json.usage && {
    input_tokens: (u.input_tokens || 0) + (u.cache_creation_input_tokens || 0) + (u.cache_read_input_tokens || 0),
    output_tokens: u.output_tokens || 0,
    cost_usd: json.total_cost_usd || 0,
  };
  if (r.code !== 0 || json.is_error || !json.result) return { ...failure(String(json.result || "Claude Code returned an error."), r.stderr), usage };
  const text = String(json.result)
    .replace(/^[ \t]*<(tool_use|tool_result)\b[^>]*>[\s\S]*?(?:<\/\1\s*>|(?![\s\S]))/gim, "")
    .trim();
  if (!text) return { ...failure("Claude Code returned tool activity without a reply. Try sending the message again."), usage };
  const models = Object.keys(json.modelUsage || {});
  return { ok: true, text, usage, status: "OK", error: null,
    modelUsed: models.length === 1 ? models[0] : undefined,
    sessionId: typeof json.session_id === "string" ? json.session_id : null };
}

// ---- ChatGPT Codex -----------------------------------------------------------------------------
// codex exec --json -  -> JSON Lines: item.completed (agent_message), turn.completed (usage), error, turn.failed

async function runCodex(exe, prompt, images, ctx) {
  const args = ["exec", "--sandbox", "read-only", "--color", "never", "-C", ctx.workDir];
  if (ctx.resumeId) args.push("resume");
  args.push("--json", "--skip-git-repo-check",
    "--disable", "apps", "--disable", "plugins", "--disable", "multi_agent",
    "-c", "mcp_servers={}", "-c", 'web_search="disabled"',
    "-c", `model_instructions_file=${JSON.stringify(path.join(__dirname, "codex-relay-instructions.txt").replaceAll("\\", "/"))}`);
  if (ctx.systemPrompt) args.push("-c", `developer_instructions=${JSON.stringify(ctx.systemPrompt)}`);
  if (ctx.temporary) args.push("--ephemeral", "--disable", "image_generation");
  if (ctx.model) args.push("-m", ctx.model);
  if (ctx.effort) args.push("-c", `model_reasoning_effort="${ctx.effort}"`);
  for (const img of images) args.push("-i", img);
  if (ctx.resumeId) args.push(ctx.resumeId);
  args.push("-"); // read the prompt from stdin
  const r = await run(exe, args, prompt, ctx.workDir, ctx.timeoutMs, ctx.onText && codexStream(ctx.onText), ctx.signal);
  if (r.timedOut) return failure("Codex timed out.");
  return parseCodex(r, ctx.resumeId);
}

function parseCodex(r, resumeId = null) {
  const texts = [];
  let threadId = resumeId;
  let usage = null;
  let notice = null; // "error" events: often only a reconnect that succeeds afterwards
  let failed = null;
  let completed = false;
  for (const line of r.stdout.split(/\r?\n/)) {
    if (!line.startsWith("{")) continue;
    let ev;
    try { ev = JSON.parse(line); } catch { continue; }
    if (!ev) continue;
    if (ev.type === "thread.started") threadId = ev.thread_id;
    if (ev.type === "item.completed" && ev.item && ev.item.type === "agent_message" && ev.item.text) texts.push(ev.item.text);
    if (ev.type === "turn.completed") {
      completed = true;
      if (ev.usage) {
        const input = ev.usage.input_tokens || 0;
        const cached = ev.usage.cached_input_tokens;
        usage = { input_tokens: input, output_tokens: ev.usage.output_tokens || 0, cost_usd: 0 };
        if (Number.isSafeInteger(cached) && cached >= 0 && cached <= input) usage.cached_input_tokens = cached;
      }
    }
    if (ev.type === "error" && ev.message) notice = ev.message;
    if (ev.type === "turn.failed") failed = (ev.error && ev.error.message) || notice || "Codex reported a failed turn.";
  }
  if (r.code === 0 && !failed && (completed || !notice)) {
    const reply = attachReplyImages(texts.join("\n\n"), threadId);
    if (reply.text || reply.images.length) return { ok: true, ...reply, usage, status: "OK", error: null, sessionId: threadId };
  }
  const why = failed || notice || r.stderr.split(/\r?\n/).filter((l) => l.trim() && !l.includes("Reading additional input")).slice(-3).join("\n")
    || `codex exited with code ${r.code}`;
  return { ...failure(why.slice(0, 800), r.stderr), usage };
}

module.exports = { findExecutable, runClaude, runCodex, parseClaude, parseCodex, claudeStream, codexStream, statusFromError };
