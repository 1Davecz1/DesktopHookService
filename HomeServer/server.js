// HomeServer: watches Data\in for request_<ID>.json from RelayClient, runs Claude Code or Codex,
// streams the answer into Data\out\response_<ID>.stream, then writes Data\out\response_<ID>.json.
// Requests, streams, answers and pictures are AES-256-GCM encrypted when a RELAY_KEY is set (lib/crypto.js).
// Also writes Data\heartbeat.json (every 3 s) and Data\usage.json.
const fs = require("fs");
const path = require("path");
const os = require("node:os");
const serverStarted = Math.round(Date.now() - process.uptime() * 1000);
const { buildPrompt, imageNames, windowMessages, SYSTEM_DIRECTIVE } = require("./lib/prompt");
const { findExecutable, runClaude, runCodex } = require("./lib/cli");
const { checkProcesses } = require("./lib/processes");
const { UsageTracker } = require("./lib/usage");
const { writeJsonAtomic, writeTextAtomic, withRetry, readBounded } = require("./lib/files");
const { createCrypto, MAGIC } = require("./lib/crypto");
const { checkLogin } = require("./lib/diagnostics");
const { readSetting, privateSetting } = require("./lib/env");
const { readApiKey, runBasic, BADGE } = require("./lib/basic");
const { MODEL: GEMINI_MODEL, BADGE: GEMINI_BADGE, readGeminiKey, runGemini } = require("./lib/gemini");
const { Sessions, fingerprint } = require("./lib/sessions");
const { localTitle, compressHistory } = require("./lib/local-context");

// ---- setup ---------------------------------------------------------------------------------------

let config;
try {
  config = JSON.parse(fs.readFileSync(path.join(__dirname, "config.json"), "utf8").replace(/^\uFEFF/, ""));
} catch (err) {
  console.error("config.json can't be read:", err.message);
  process.exit(1);
}

// An absolute DATA_DIR can be set per launch or in HomeServer/.env.
const configuredData = process.env.DATA_DIR || process.env.CODEX_RELAY_DATA ||
  readSetting("DATA_DIR") ||
  (path.resolve(__dirname, "..").toLowerCase() === "x:\\relayclient" && config.dataDir === "../Data"
    ? "X:\\Data" : config.dataDir || "../Data");
const DATA = path.resolve(__dirname, configuredData);
const IN = path.join(DATA, "in");
const OUT = path.join(DATA, "out");
const PROCESSING = path.join(DATA, "processing");
const HISTORY = path.join(DATA, "history");
const WORK = path.resolve(__dirname, config.workDir);
function ensureFolders() {
  for (const dir of [DATA, IN, OUT, PROCESSING, HISTORY, WORK]) fs.mkdirSync(dir, { recursive: true });
}
ensureFolders();

if (!privateSetting("RELAY_KEY").trim()) { console.error("Set RELAY_KEY before starting the public HomeServer."); process.exit(1); }
let apiKey = "";
try { apiKey = readApiKey(); }
catch { console.warn("Cannot read OPENAI_API_KEY. Basic ChatGPT will be unavailable."); }

let geminiKey = "";
try { geminiKey = readGeminiKey(); }
catch { console.warn("Cannot read GEMINI_API_KEY. Gemini will be unavailable."); }

const GROQ_MODEL = "openai/gpt-oss-20b";
let groqKey = "";
try { groqKey = privateSetting("GROQ_API_KEY").trim(); }
catch { console.warn("Cannot read GROQ_API_KEY. Groq will be unavailable."); }

const ENGINES = {
  claude: { exe: findExecutable("claude", config.claudePath), run: runClaude, label: "Claude Code" },
  codex: { exe: findExecutable("codex", config.codexPath), run: runCodex, label: "ChatGPT Codex" },
};

// Only one HomeServer may watch a Data folder, or two copies would race for the same requests.
const LOCK = path.join(DATA, "homeserver.lock");
try {
  const other = Number(fs.readFileSync(LOCK, "utf8"));
  // Windows reuses process ids, so the lock only counts while its owner still writes the heartbeat.
  let beat = 0;
  try { beat = JSON.parse(fs.readFileSync(path.join(DATA, "heartbeat.json"), "utf8")).timestamp; } catch { beat = Date.now(); }
  if (other && other !== process.pid && Date.now() - beat < 30000) {
    process.kill(other, 0); // throws if that process is gone
    console.error(`HomeServer is already running (process ${other}). Close it first.`);
    process.exit(1);
  }
} catch { /* no lock, or a stale one from a crash */ }
fs.writeFileSync(LOCK, String(process.pid));

const usage = new UsageTracker(path.join(DATA, "usage.json"));
for (const [name, engine] of Object.entries(ENGINES)) usage.setCli(name, engine.exe);
usage.save();

let secure;
try { secure = createCrypto(); }
catch (err) { console.error("Encryption key problem:", err.message); process.exit(1); }

// Ids already answered, kept on this PC only, so an old request file can't be dropped in again.
const SEEN_FILE = path.join(__dirname, "state", "seen.json");
let seen = [];
try { seen = JSON.parse(fs.readFileSync(SEEN_FILE, "utf8")); } catch { /* first run */ }
function remember(id) {
  seen.push(id);
  seen = seen.slice(-2000);
  try {
    fs.mkdirSync(path.dirname(SEEN_FILE), { recursive: true });
    writeTextAtomic(SEEN_FILE, JSON.stringify(seen));
  } catch (err) { log("Could not save the answered-id list:", err.message); }
}

const sessions = new Sessions(HISTORY, secure);

// Model tags the client can pick -> engine and the name that engine's CLI or API expects. Editable in config.json.
const MODELS = {
  [GEMINI_MODEL]: { engine: "gemini" },
  [GROQ_MODEL]: { engine: "groq", api: GROQ_MODEL },
  "gpt-4o-mini": { engine: "basic", api: "gpt-4o-mini" },
  "gpt-4o": { engine: "basic", api: "gpt-4o" },
  "claude-3-5-haiku": { engine: "claude", cli: "haiku" },
  "claude-3-5-sonnet": { engine: "claude", cli: "sonnet" },
  "opus-5.5": { engine: "claude", cli: "claude-opus-5-5" },
  "sonnet-5.5": { engine: "claude", cli: "claude-sonnet-5-5" },
  "fable-5.2": { engine: "claude", cli: "claude-fable-5-2" }, // needs usage credits
  "haiku-5.5": { engine: "claude", cli: "claude-haiku-5-5" },
  // Codex: the tag is the model name the CLI expects
  ...Object.fromEntries(["gpt-6.2-sol", "gpt-6.2-astra", "gpt-6.1-terra", "gpt-6.1-sol", "gpt-6-astra", "gpt-6-sol", "gpt-6-luna",
    "gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna"].map((m) => [m, { engine: "codex", cli: m }])),
  ...(config.models || {}),
};

const EFFORTS = ["low", "medium", "high"];
// Output limits the client offers. The CLIs have no switch that shortens an answer, so the model is asked in words.
const LENGTHS = {
  300: "At most 300 output tokens.",
  2000: "At most 2000 output tokens."
};
const ID_PATTERN = /^[A-Za-z0-9_-]{1,64}$/;
const TEMPORARY_TTL_MS = 15 * 60 * 1000;
const IMAGE_PATTERN = /^image_[A-Za-z0-9_-]{1,80}\.(?:png|webp)$/;

function log(...args) {
  console.log(new Date().toLocaleTimeString(), ...args);
}

// ---- job queue: one job at a time per engine ------------------------------------------------------

const queues = { claude: [], codex: [], basic: [], gemini: [], groq: [] };
const busy = { claude: 0, codex: 0, basic: 0, gemini: 0, groq: 0 };
const known = new Set(); // request ids already picked up
const activeSessions = new Set();

// The answer file: encrypted when a key is set, plain JSON otherwise.
function writeResponse(id, response) {
  const text = JSON.stringify(response, null, 2);
  writeTextAtomic(path.join(OUT, `response_${id}.json`), secure.enabled ? secure.seal(text, `res:${id}`) : text);
}

// The client removes this empty file when it stops waiting for a temporary reply.
function temporaryClientWaiting(id) {
  try {
    return Date.now() - fs.statSync(path.join(IN, `waiting_${id}`)).mtimeMs < TEMPORARY_TTL_MS;
  } catch { return false; }
}

const activeRequests = new Map();
const canceled = {ok:false, canceled:true, text:"", status:"Canceled"};
function respond(job, result, startedAt) {
  const response = {
    id: job.id,
    conversation_id: job.conversation_id,
    model: result.model || job.model,
    status: result.canceled ? "canceled" : result.ok ? "done" : "error",
    text: result.text,
    requestId: job.id,
    sessionId: job.sessionId || "",
    reply: result.text,
    images: result.images,
    modelUsed: result.modelUsed || job.tag || job.model,
    error: result.ok ? null : result.error,
    engine_status: result.status,
    // exact counts as reported by the CLI or API (input includes cached tokens)
    usage: result.usage && {
      ...result.usage,
      inputTokens: result.usage.input_tokens || 0,
      outputTokens: result.usage.output_tokens || 0,
      totalTokens: result.usage.total_tokens ?? ((result.usage.input_tokens || 0) + (result.usage.output_tokens || 0)),
    },
    duration_ms: Date.now() - startedAt,
    finished_at: Date.now(),
  };
  try {
    if (!job.temporary || temporaryClientWaiting(job.id)) {
      writeResponse(job.id, response);
      remember(job.id);
      if (job.temporary && !temporaryClientWaiting(job.id))
        withRetry(() => fs.rmSync(path.join(OUT, `response_${job.id}.json`), { force: true }));
    }
    withRetry(() => fs.rmSync(job.processingFile, { force: true }));
  } catch (err) {
    log(`Could not write the answer for ${job.id}:`, err.message);
  } finally {
    known.delete(job.id);
  }
}

// Appends pieces of the answer to response_<ID>.stream while the CLI is still writing it.
// One line per piece: {"seq": n, "text": "..."}, encrypted with its position when a key is set.
function openStream(id) {
  const file = path.join(OUT, `response_${id}.stream`);
  fs.rmSync(file, { force: true });
  let published = "";
  let pendingText = "";
  let seq = 0;
  let timer = null;
  function flush() {
    clearTimeout(timer);
    timer = null;
    if (!pendingText) return;
    const line = JSON.stringify({ seq, text: pendingText });
    try {
      const snapshot = published + (secure.enabled ? secure.seal(line, `stm:${id}:${seq}`) : line) + "\n";
      writeTextAtomic(file, snapshot);
      published = snapshot;
      seq += 1;
      pendingText = "";
    } catch { /* locked right now: the next flush sends it */ }
  }
  return {
    write(text) {
      pendingText += text;
      if (!timer) timer = setTimeout(flush, 120); // group tiny pieces: fewer writes on a shared drive
    },
    close: flush,
    cancel() { clearTimeout(timer); pendingText = ""; fs.rmSync(file + ".tmp", {force:true}); },
  };
}

// Pictures arrive encrypted as <name>.enc; they are decrypted on this PC only, for the CLI to read.
function pictures(job, messages) {
  const names = imageNames({ ...job, messages }, 4).filter((n) => IMAGE_PATTERN.test(n));
  if (!secure.enabled && !job.imageData) {
    return { dir: IN, files: names.map((n) => path.join(IN, n)).filter((p) => fs.existsSync(p)), clean() {} };
  }
  const dir = path.join(WORK, "tmp", job.id);
  const files = [];
  for (const name of names) {
    try {
      const inline = job.imageData && job.imageData[name];
      let data;
      if (typeof inline === "string" && inline.length <= 5592408 && /^[A-Za-z0-9+/]+={0,2}$/.test(inline)) {
        const bytes = Buffer.from(inline, "base64");
        const isImage = name.endsWith(".webp")
          ? bytes.toString("ascii", 0, 4) === "RIFF" && bytes.toString("ascii", 8, 12) === "WEBP"
          : bytes.subarray(0, 8).equals(Buffer.from("89504e470d0a1a0a", "hex"));
        if (isImage) data = bytes;
      }
      if (!data && job.temporary) continue;
      if (!data) data = secure.enabled
        ? secure.openBytes(withRetry(() => readBounded(path.join(IN, name + ".enc"), 8 * 1024 * 1024)), `img:${name}`)
        : withRetry(() => readBounded(path.join(IN, name), 8 * 1024 * 1024));
      fs.mkdirSync(dir, { recursive: true });
      fs.writeFileSync(path.join(dir, name), data);
      files.push(path.join(dir, name));
    } catch (err) { log(`Picture ${name} was skipped:`, err.message); }
  }
  return { dir, files, clean() { fs.rmSync(dir, { recursive: true, force: true }); } };
}

// Resume only a provider thread whose last reply matches the client's current branch.
function resumable(job, engineName) {
  // Codex exec resume reports cumulative usage and reloads the full thread.
  // The relay already provides bounded history; start a fresh turn to keep counts per request.
  if (engineName === "codex" || job.temporary || !job.sessionId || job.isContinuation === false) return null;
  const history = sessions.load(job.sessionId);
  const previous = history.cli[engineName];
  const prior = job.messages.at(-2);
  if (!previous || !/^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(previous.id) || prior?.role !== "assistant") return null;
  if (job.isContinuation === true)
    return job.previousReplyId && history.last_response_id === job.previousReplyId &&
      previous.responseId === job.previousReplyId ? previous.id : null;
  if (history.last_response_id && previous.responseId !== history.last_response_id) return null;
  return previous.tail === fingerprint(prior.content) ? previous.id : null;
}

function rememberTurn(job, engineName, result) {
  if (job.temporary || !job.sessionId || !result.ok) return;
  try {
    const history = sessions.load(job.sessionId);
    history.turns = windowMessages([...job.messages, { role: "assistant", content: result.text, model: result.model || engineName, usage: result.usage }]);
    history.last_response_id = job.id;
    if (result.sessionId && engineName !== "codex") history.cli[engineName] = { id: result.sessionId, responseId: job.id, tail: fingerprint(result.text) };
    sessions.save(history);
  } catch (err) { log(`Could not save the history of ${job.sessionId}:`, err.message); }
}

function nativeSessionMissing(result) {
  return !result.ok && /session|thread|rollout|conversation/i.test(result.error || "") &&
    /not found|could not find|no (session|thread|rollout|conversation)|does not exist|cannot resume/i.test(result.error || "");
}

async function work(model) {
  if (busy[model] > 0 || queues[model].length === 0) return;
  const index = queues[model].findIndex(job => !activeSessions.has(job.sessionId));
  if (index === -1) return;
  const [job] = queues[model].splice(index, 1);
  if (job.sessionId) activeSessions.add(job.sessionId);
  busy[model] += 1; // always released at the end, or this engine would stop answering
  const controller = new AbortController();
  activeRequests.set(job.id, {controller, job});
  heartbeat();
  const engine = ENGINES[model];
  const label = engine?.label || ({ gemini: "Gemini", groq: "Groq", basic: "ChatGPT (Basic)" }[model]);
  const startedAt = Date.now();
  log(`-> ${label} request ${job.id} (${job.messages.length} messages, model ${job.cliModel || job.apiModel || "default"}, effort ${job.effort || "default"})`);

  let result;
  let images;
  let stream;
  try {
    if (engine && !engine.exe) throw new Error(`${engine.label} CLI was not found on this PC. Set its path in HomeServer\\config.json.`);
    if (job.temporary && !temporaryClientWaiting(job.id)) {
      respond(job, { ok: false, status: "Canceled", text: "" }, startedAt);
      activeRequests.delete(job.id);
      if (job.sessionId) activeSessions.delete(job.sessionId);
      busy[model] -= 1;
      setImmediate(() => work(model));
      return;
    }
    let replayImages;
    const getPictures = (messages) => {
      const replay = messages === job.messages;
      if (!images || replayImages !== replay) {
        if (images) images.clean();
        images = pictures(job, messages);
        replayImages = replay;
      }
      return images;
    };
    const apiPrompt = () => buildPrompt(job.messages, [], config, job.app_context);
    const askBasic = () => runBasic(apiKey, apiPrompt(), getPictures(job.messages).files, config.timeoutMs, job.apiModel, job.maxTokens, "basic", undefined, controller.signal);
    const askGemini = (onText) => runGemini(geminiKey, apiPrompt(), getPictures(job.messages).files,
      { maxTokens: job.maxTokens, timeoutMs: config.timeoutMs, onText, signal: controller.signal });
    if (engine) {
      const prepared = compressHistory(job.messages, config.contextWindowTokens?.[job.tag] || 128000);
      if (!job.temporary) stream = openStream(job.id);
      let streamed = false;
      const ask = (resumeId) => {
        const messages = resumeId ? job.messages.slice(-1) : prepared.messages;
        const pictures = getPictures(messages);
        const prompt = buildPrompt(messages, pictures.files, config, job.app_context, prepared.memory);
        return engine.run(engine.exe, prompt + (job.maxTokens ? "\n" + LENGTHS[job.maxTokens] : ""), pictures.files, {
          inDir: pictures.dir, workDir: WORK, timeoutMs: config.timeoutMs, signal: controller.signal,
          onText: stream ? text => { streamed = true; stream.write(text); } : undefined,
          model: job.cliModel, effort: job.effort, resumeId, temporary: job.temporary, systemPrompt: SYSTEM_DIRECTIVE,
        });
      };
      const resumeId = prepared.memory ? null : resumable(job, model);
      if (resumeId) log(`   continuing ${label} session for chat ${job.sessionId}`);
      result = await ask(resumeId);
      if (controller.signal.aborted) throw controller.signal.reason;
      if (resumeId && !streamed && nativeSessionMissing(result)) {
        log(`   native session unavailable for ${job.sessionId}; replaying recent messages`);
        result = await ask(null);
      }
      if (!result.ok && result.status === "Limit reached" && job.allow_fallback) {
        problems[model] = `${label}: ${job.temporary ? result.status : result.error}`;
        usage.record(model, result);
        const useGemini = job.fallback_provider === "gemini";
        const fallback = useGemini ? await askGemini() : await askBasic();
        usage.record(useGemini ? "gemini" : "basic", fallback);
        const fallbackLabel = useGemini ? "Gemini" : "ChatGPT (Basic)";
        result = fallback.ok
          ? { ...fallback, text: (useGemini ? GEMINI_BADGE : BADGE) + "\n\n" + fallback.text }
          : { ...result, error: `${result.error}\n${fallbackLabel} fallback unavailable: ${fallback.error}` };
      } else {
        problems[model] = result.ok ? null : ["Not logged in", "Limit reached"].includes(result.status) ? `${label}: ${job.temporary ? result.status : result.error}` : problems[model];
        usage.record(model, result);
      }
    } else if (model === "gemini") {
      if (!job.temporary) stream = openStream(job.id);
      result = await askGemini(stream ? text => stream.write(text) : undefined);
      usage.record("gemini", result);
    } else if (model === "groq") {
      if (!job.temporary) stream = openStream(job.id);
      const latestImages = job.messages.at(-1)?.images || [];
      result = await runBasic(groqKey, apiPrompt(),
        [...job.images, ...(Array.isArray(latestImages) ? latestImages : [])], config.timeoutMs, GROQ_MODEL, job.maxTokens, "groq",
        stream ? text => stream.write(text) : undefined, controller.signal);
      usage.record("groq", result);
    } else {
      result = await askBasic();
      usage.record("basic", result);
    }
    if (controller.signal.aborted) throw controller.signal.reason;
    rememberTurn(job, model, result);
  } catch (err) {
    result = controller.signal.aborted ? canceled : { ok: false, text: "", usage: null, status: "Error", error: String(err.message || err) };
  }

  try {
    if (stream) { if (result.canceled) stream.cancel(); else stream.close(); }
    if (images) images.clean();
  } catch (err) { log("Cleanup after the job failed:", err.message); }
  activeRequests.delete(job.id);
  respond(job, result, startedAt);
  if (result.ok && job.autoTitle && !job.temporary && ID_PATTERN.test(job.conversation_id)) {
    const chat = job.conversation_id;
    setImmediate(() => {
      try {
        const title = localTitle(job.messages.at(-1)?.content || "", result.text);
        const text = JSON.stringify({ chatId: chat, requestId: job.id, title });
        writeTextAtomic(path.join(OUT, "title_" + chat + ".json"),
          secure.enabled ? secure.seal(text, "title:" + chat) : text);
      } catch (error) { log("Could not save chat title:", error.message); }
    });
  }
  log(`<- ${label} request ${job.id}: ${result.ok ? "done" : "error: " + (job.temporary ? result.status : result.error)} (${Date.now() - startedAt} ms)`);
  busy[model] -= 1;
  if (job.sessionId) activeSessions.delete(job.sessionId);
  heartbeat();
  for (const engineName of Object.keys(queues)) work(engineName);
}

// ---- picking up requests ------------------------------------------------------------------------

// A request that can never be processed is renamed, so it isn't re-read every second for ever.
function setAside(source, why) {
  try {
    fs.renameSync(source, source + ".bad");
    log(`Set aside ${path.basename(source)}: ${why}`);
  } catch { /* try again on the next poll */ }
}

function setAsideIfOld(source, why = "not readable JSON", ageMs = 60000) {
  try {
    if (Date.now() - fs.statSync(source).mtimeMs > ageMs) setAside(source, why);
  } catch { /* already gone */ }
}

// Reads a request file. Returns null (and deals with the file) when it must not be run.
function readRequest(source, id) {
  let text;
  try {
    text = withRetry(() => readBounded(source, 32 * 1024 * 1024)).toString("utf8").replace(/^\uFEFF/, "").trim();
  } catch (error) {
    if (error.code === "RELAY_FILE_LIMIT") setAside(source, "request exceeds 32 MiB");
    return null; // locked: try again on the next poll
  }

  const encrypted = text.startsWith(MAGIC + ".");
  let request;
  try {
    if (secure.enabled && encrypted) request = JSON.parse(secure.open(text, `req:${id}`));
    else if (encrypted) { refuse(source, id, "This request is encrypted, but HomeServer has no key (HomeServer\\.env)."); return null; }
    else {
      request = JSON.parse(text);
      if (secure.enabled) { refuse(source, id, "HomeServer only accepts encrypted requests. Give the client the same key."); return null; }
    }
  } catch (err) {
    // never run; a few seconds' grace in case the drive sync has only copied part of it
    if (encrypted && secure.enabled) setAsideIfOld(source, "can't be decrypted (wrong key or changed file)", 10000);
    else setAsideIfOld(source); // probably still being written: try again on the next poll
    return null;
  }

  if (!request || String(request.id) !== id) { setAside(source, "id doesn't match the file name"); return null; }
  // replay protection for encrypted requests
  if (secure.enabled) {
    if (seen.includes(id)) { setAside(source, "this request was already answered"); return null; }
    if (typeof request.created !== "number" || Math.abs(Date.now() - request.created) > 24 * 3600 * 1000) {
      setAside(source, "too old (or the two PCs' clocks differ by more than a day)");
      return null;
    }
  }
  return request;
}

// Tells a client that is set up differently why it gets no answer.
function refuse(source, id, why) {
  try {
    writeTextAtomic(path.join(OUT, `response_${id}.json`),
      JSON.stringify({ id, status: "error", text: "", error: why, engine_status: "Encryption" }));
  } catch (err) { log("Could not write the refusal:", err.message); }
  setAside(source, why);
}

function pickUp(file) {
  const source = path.join(IN, file);
  const id = file.slice("request_".length, -".json".length);
  if (!ID_PATTERN.test(id)) { setAside(source, "bad id"); return; }
  if (known.has(id)) return;
  const temporary = id.startsWith("temp_");
  if (temporary && !temporaryClientWaiting(id)) {
    if (Date.now() - fs.statSync(source).mtimeMs > config.pollMs * 2)
      withRetry(() => fs.rmSync(source, { force: true }));
    return;
  }
  const request = readRequest(source, id);
  if (!request || temporary !== (request.temporary === true)) return;
  known.add(id);

  const processingFile = path.join(PROCESSING, file);
  try {
    withRetry(() => fs.renameSync(source, processingFile));
    if (temporary) withRetry(() => fs.rmSync(processingFile, { force: true }));
  } catch {
    known.delete(id); // locked by the drive sync, or already taken: try again on the next poll
    return;
  }

  // Current clients send "provider" (engine), "model" (tag) and "effort". Older ones send the engine in "model".
  const isEngine = (name) => typeof name === "string" && Object.hasOwn(queues, name);
  let model = isEngine(request.provider) ? request.provider : isEngine(request.model) ? request.model : null;
  const tag = typeof request.model_id === "string" ? request.model_id : typeof request.model === "string" && !isEngine(request.model) ? request.model : "";
  const choice = Object.hasOwn(MODELS, tag) ? MODELS[tag] : null;
  if (choice && !model) model = choice.engine;
  const useChoice = choice && choice.engine === model;
  const sessionId = request.session_id || request.sessionId;
  const job = {
    id,
    model: model || String(request.model),
    temporary,
    sessionId: !temporary && typeof sessionId === "string" && ID_PATTERN.test(sessionId) ? sessionId : "",
    isContinuation: request.is_continuation,
    previousReplyId: typeof request.previous_reply_id === "string" && ID_PATTERN.test(request.previous_reply_id) ? request.previous_reply_id : "",
    effort: EFFORTS.includes(request.effort) ? request.effort : undefined,
    maxTokens: Object.hasOwn(LENGTHS, request.maxTokens) ? Number(request.maxTokens) : undefined,
    tag: useChoice ? tag : "",
    cliModel: useChoice ? choice.cli : undefined,
    apiModel: useChoice ? choice.api : undefined,
    allow_fallback: request.allow_fallback === true,
    fallback_provider: request.fallback_provider === "gemini" ? "gemini" : "basic",
    conversation_id: String(request.conversation_id || ""),
    app_context: typeof request.app_context === "string" ? request.app_context.slice(0, 8000) : "",
    messages: Array.isArray(request.messages) ? request.messages.filter(m => m && typeof m.content === "string" && ["user", "assistant"].includes(m.role)) : [],
    images: Array.isArray(request.images) ? request.images : [],
    imageData: request.image_data && Object.keys(request.image_data).length > 0 ? request.image_data : null,
    queuedAt: Date.now(),
    autoTitle: request.auto_title === true,
    processingFile,
  };
  if (!model) {
    respond(job, { ok: false, text: "", usage: null, status: "Error", error: `Unknown model "${request.model}". Use "claude", "codex", "basic", "gemini", or "groq", or a model from config.json.` }, Date.now());
    return;
  }
  // never answer with a different model than the one asked for
  if (tag && !useChoice) {
    respond(job, { ok: false, text: "", usage: null, status: "Error", error: `Model "${tag.slice(0, 60)}" is not set up for ${model}. Add it under "models" in HomeServer\\config.json.` }, Date.now());
    return;
  }
  if (job.sessionId && job.isContinuation === undefined && job.messages.length === 1 && job.messages[0]?.role === "user")
    job.messages = windowMessages([...sessions.load(job.sessionId).turns, ...job.messages]);
  if (queues[model].length >= 16) { respond(job, { ok: false, text: "", usage: null, status: "Error", error: "Server queue is full. Try again later." }, Date.now()); return; }
  queues[model].push(job);
  work(model);
}

function acceptCancel(file) {
  const match = /^cancel_(.+)\.json$/.exec(file);
  if (!match || !ID_PATTERN.test(match[1])) return;
  const id = match[1];
  const marker = path.join(IN, file);
  let text;
  try { text = readBounded(marker, 8192).toString("utf8"); }
  catch { return; }
  let request;
  try { request = JSON.parse(secure.enabled ? secure.open(text, "cancel:" + id) : text); }
  catch { fs.rmSync(marker, {force:true}); return; }
  if (request?.requestId === id) {
    const active = activeRequests.get(id);
    if (active) active.controller.abort(new Error("Canceled by client"));
    else {
      const queued = Object.values(queues).find(queue => queue.some(job => job.id === id));
      if (queued) {
        const [job] = queued.splice(queued.findIndex(job => job.id === id), 1);
        respond(job, canceled, Date.now());
      } else {
        const waiting = path.join(IN, "request_" + id + ".json");
        if (fs.existsSync(waiting)) {
          fs.rmSync(waiting);
          writeResponse(id, {id, status:"canceled", text:"", engine_status:"Canceled"});
          remember(id);
        }
      }
    }
  }
  fs.rmSync(marker, {force:true});
}
function poll() {
  let files;
  try {
    files = fs.readdirSync(IN);
  } catch (err) {
    log("Cannot read", IN, err.message);
    return;
  }
  for (const f of files) {
    if (!f.startsWith("cancel_")) continue;
    try { acceptCancel(f); } catch (err) { log("Cancellation will retry:", err.message); }
  }
  for (const f of files) {
    if (!/^request_.+\.json$/.test(f)) continue;
    try { pickUp(f); }
    catch (err) { log(`Problem with ${f}:`, err.message); }
  }
}

// Requests that were running when the server stopped go back into the queue.
for (const f of fs.readdirSync(PROCESSING)) {
  if (!/^request_.+\.json$/.test(f)) continue;
  try {
    // already answered just before the stop: don't ask the AI a second time
    if (f.startsWith("request_temp_") || fs.existsSync(path.join(OUT, f.replace(/^request_/, "response_")))) fs.rmSync(path.join(PROCESSING, f), { force: true });
    else fs.renameSync(path.join(PROCESSING, f), path.join(IN, f));
  }
  catch (err) { log("Could not requeue", f, err.message); }
}

// Answers nobody collected and leftover temp files are removed after a day.
for (const [folder, pattern] of [[OUT, /^response_.+\.(json|stream)(\.tmp)?$/], [IN, /\.(tmp|bad|enc)$/]]) {
  try {
    for (const f of fs.readdirSync(folder)) {
      const file = path.join(folder, f);
      if (pattern.test(f) && Date.now() - fs.statSync(file).mtimeMs > 24 * 60 * 60 * 1000) fs.rmSync(file, { force: true });
    }
  } catch (err) { log("Cleanup skipped:", err.message); }
}

// Expire uncollected temporary files even if the client exited unexpectedly.
function cleanTemporaryQueue() {
  for (const [folder, pattern] of [
    [IN, /^(?:waiting_temp_[A-Za-z0-9_-]+|request_temp_[A-Za-z0-9_-]+\.json(?:\.tmp|\.bad)?)$/],
    [OUT, /^response_temp_[A-Za-z0-9_-]+\.json(?:\.tmp)?$/],
  ]) {
    try {
      for (const name of fs.readdirSync(folder)) {
        if (!pattern.test(name)) continue;
        const file = path.join(folder, name);
        try {
          if (Date.now() - fs.statSync(file).mtimeMs >= TEMPORARY_TTL_MS)
            withRetry(() => fs.rmSync(file, { force: true }));
        } catch (err) { if (err.code !== "ENOENT") throw err; }
      }
    } catch (err) { log("Temporary queue cleanup skipped:", err.message); }
  }
}

// A crash can interrupt pictures().clean(). Only the watcher drives this work directory.
function cleanTemporaryPictures() {
  const root = path.join(WORK, "tmp");
  if (!fs.existsSync(root)) return;
  try {
    for (const entry of fs.readdirSync(root, { withFileTypes: true })) {
      if (!entry.isDirectory() || !entry.name.startsWith("temp_") || !ID_PATTERN.test(entry.name) || known.has(entry.name)) continue;
      withRetry(() => fs.rmSync(path.join(root, entry.name), { recursive: true, force: true }));
    }
  } catch (err) { log("Temporary image cleanup skipped:", err.message); }
}

// ---- login diagnostics ---------------------------------------------------------------------------

const diagnostics = { claude: { ok: true, message: "" }, codex: { ok: true, message: "" } };
const problems = { claude: null, codex: null }; // from real requests: login or quota

async function diagnose() {
  for (const [name, engine] of Object.entries(ENGINES)) {
    try {
      const result = await checkLogin(name, engine.exe);
      if (result.ok !== diagnostics[name].ok || result.message !== diagnostics[name].message) {
        log(`${engine.label}: ${result.ok ? "logged in" : result.message}`);
      }
      diagnostics[name] = result;
      if (result.ok && problems[name] && /log ?in/i.test(problems[name])) problems[name] = null;
    } catch (err) { log("Login check failed:", err.message); }
  }
  heartbeat();
}

function currentDiagnostics() {
  const out = {};
  for (const name of ["claude", "codex"]) {
    const d = diagnostics[name];
    out[name] = !d.ok ? d : problems[name] ? { ok: false, message: problems[name] } : d;
  }
  return out;
}

// ---- heartbeat -----------------------------------------------------------------------------------

let healthCpu = process.cpuUsage(), healthAt = process.hrtime.bigint(), cpuUsage = 0;
function heartbeat() {
  try {
    ensureFolders();
    const processes = checkProcesses(busy);
    const now = process.hrtime.bigint();
    const elapsed = Number(now - healthAt) / 1000;
    if (elapsed >= 1000000) {
      const cpu = process.cpuUsage(healthCpu);
      cpuUsage = Math.round((cpu.user + cpu.system) / elapsed * 1000) / 10;
      healthCpu = process.cpuUsage(); healthAt = now;
    }
    writeJsonAtomic(path.join(DATA, "heartbeat.json"), {
      status: "online",
      timestamp: Date.now(),
      server_host: os.hostname(),
      server_pid: process.pid,
      activePid: process.pid, cpuUsage, memoryMb: Math.round(process.memoryUsage.rss() / 1048576),
      queueLatencyMs: Object.values(queues).flat().reduce((age, job) => Math.max(age, Date.now() - job.queuedAt), 0),
      activeRequestId: activeRequests.values().next().value?.job.id ?? null,
      server_started: serverStarted,
      is_processing: processes.is_processing,
      processes,
      queue: { claude: queues.claude.length, codex: queues.codex.length, basic: queues.basic.length, gemini: queues.gemini.length, groq: queues.groq.length },
      engines: { claude: Boolean(ENGINES.claude.exe), codex: Boolean(ENGINES.codex.exe), basic: Boolean(apiKey), gemini: Boolean(geminiKey), groq: Boolean(groqKey) },
      encrypted: secure.enabled,
      temporary_chats: true,
      key_id: secure.keyId,
      diagnostics: currentDiagnostics(),
    });
    usage.save(); // also rolls the counters over at midnight
  } catch (err) {
    log("Heartbeat failed:", err.message);
  }
}

function shutdown() {
  try {
    writeJsonAtomic(path.join(DATA, "heartbeat.json"), { status: "offline", timestamp: Date.now(), processes: { claude_active: false, codex_active: false } });
    fs.rmSync(LOCK, { force: true });
  } catch { /* data folder gone */ }
  process.exit(0);
}
process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);
process.on("SIGHUP", shutdown);
process.on("SIGBREAK", shutdown);

log("HomeServer started. Data folder:", DATA);
for (const [name, e] of Object.entries(ENGINES)) log(`  ${e.label}: ${e.exe || "NOT FOUND"}`);
log(`  ChatGPT (Basic): ${apiKey ? "API key configured" : "OPENAI_API_KEY not configured"}`);
log(`  Gemini: ${geminiKey ? "API key configured" : "GEMINI_API_KEY not configured"}`);
log(`  Groq: ${groqKey ? "API key configured" : "GROQ_API_KEY not configured"}`);
log(secure.enabled ? `  Encryption: AES-256-GCM (key ${secure.keyId})` : "  WARNING: no RELAY_KEY in .env, files are NOT encrypted.");

// From here on, log an unexpected error instead of losing the watcher (each job's try/finally frees its engine).
// Not earlier: a failure while starting must stop with an error, so start.bat shows it.
process.on("uncaughtException", (err) => console.log("Unexpected error:", err.stack || err));
process.on("unhandledRejection", (err) => console.log("Unexpected rejection:", (err && err.stack) || err));
heartbeat();
diagnose();
setInterval(diagnose, 5 * 60 * 1000);
setInterval(heartbeat, 3000);
setInterval(poll, config.pollMs);
setInterval(cleanTemporaryQueue, 60_000);
setInterval(cleanTemporaryPictures, 60_000);
cleanTemporaryQueue();
cleanTemporaryPictures();
poll();
