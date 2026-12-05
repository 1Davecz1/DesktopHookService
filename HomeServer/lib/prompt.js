const SYSTEM_DIRECTIVE = "System Directive: Output minimal, direct code and concise answers only. Exclude greetings, conversational pleasantries, preamble filler, and closing summaries.";
const ENGINE_NAMES = { claude: "Claude Code", codex: "ChatGPT Codex", basic: "ChatGPT (Basic)", gemini: "Gemini", groq: "Groq" };
const MAX_MESSAGES = 6;

function windowMessages(messages) {
  return messages.filter(m => m && typeof m.content === "string" && ["user", "assistant"].includes(m.role)).slice(-MAX_MESSAGES);
}

// The text of one message, followed by the contents of any files attached to it.
function body(message) {
  const files = Array.isArray(message.file_attachments) ? message.file_attachments : [];
  const blocks = files
    .filter((f) => f && typeof f.name === "string")
    .map((f) => {
      const name = f.name.replace(/["\r\n]/g, "_");
      if (f.metadata_only) {
        const size = Number.isSafeInteger(f.size_bytes) && f.size_bytes >= 0 ? f.size_bytes + " bytes" : "size unknown";
        const source = typeof f.path === "string" ? `, path "${f.path.replace(/["\r\n]/g, "_")}"` : "";
        return `[Attachment reference: "${name}", ${size}${source}. Contents were not uploaded.]`;
      }
      const text = typeof f.content === "string" ? f.content : "";
      let fenceSize = 3;
      for (const hit of text.matchAll(/`+/g)) fenceSize = Math.max(fenceSize, hit[0].length + 1);
      const fence = "`".repeat(fenceSize);
      const extension = name.split(".").pop().toLowerCase();
      const language = /^(sql|cs|json|md|py|js|ts|html|css|xml|csv|yaml|yml)$/.test(extension) ? extension : "text";
      return `--- Attached File: ${name} ---\n${fence}${language}\n${text}\n${fence}\n--------------------------------------------------`;
    });
  return [message.content, ...blocks].join("\n\n");
}

// Format a short replay for APIs or a CLI that cannot resume its native thread.
function buildPrompt(messages, imagePaths, config, appContext = "", memory = "") {
  const turns = windowMessages(messages);
  const latest = turns.at(-1);
  if (latest?.role !== "user") throw new Error("The last message must be from the user.");

  const limit = Math.max(0, Math.min(MAX_MESSAGES - 1, config.maxHistoryMessages ?? MAX_MESSAGES));
  const prior = limit ? turns.slice(0, -1).slice(-limit) : [];
  const history = prior.map(m => `${m.role === "user" ? "User" : "Assistant"}: ${body(m)}`);
  let length = history.reduce((size, turn) => size + turn.length, 0);
  while (history.length && length > (config.maxHistoryChars ?? Infinity)) length -= history.shift().length;
  const parts = [];
  if (memory) parts.push("[COMPRESSED CONTEXT MEMORY]\n" + memory);
  if (appContext) parts.push(`App reference for this question:\n${appContext}`);
  parts.push(...history, history.length ? `User: ${body(latest)}` : body(latest));
  if (imagePaths.length) parts.push("Images:\n" + imagePaths.join("\n"));
  return parts.join("\n");
}

// The newest `limit` picture names used anywhere in the conversation (newest message last).
function imageNames(job, limit) {
  const recent = windowMessages(job.messages || []);
  const all = [...recent.flatMap((m) => (m && Array.isArray(m.images) ? m.images : [])), ...(job.images || [])];
  return [...new Set(all.filter((n) => typeof n === "string"))].slice(-limit);
}

module.exports = { buildPrompt, imageNames, windowMessages, SYSTEM_DIRECTIVE, ENGINE_NAMES };
