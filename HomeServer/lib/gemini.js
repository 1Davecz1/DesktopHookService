const fs = require("node:fs/promises");
const { privateSetting } = require("./env");
const { SYSTEM_DIRECTIVE } = require("./prompt");

const MODEL = "gemini-3.1-flash-lite";
const BADGE = "> ⚠️ **Quota Limit Reached:** Automatically fell back to Gemini.";
const ENDPOINT = "https://generativelanguage.googleapis.com/v1beta/models/";
const MAX_IMAGES = 12 * 1024 * 1024;

function readGeminiKey() { return privateSetting("GEMINI_API_KEY").trim(); }
function failure(error, status = "Error") { return { ok: false, text: "", status, error, usage: null }; }

async function runGemini(key, prompt, images, options = {}) {
  if (!key) return failure("Add GEMINI_API_KEY to the private HomeServer credentials file and restart HomeServer.");
  let text = "";
  let usage = null;
  let modelUsed = MODEL;
  let blocked = false;
  const parts = [{ text: prompt }];
  try {
    let size = 0;
    for (const file of images) {
      size += (await fs.stat(file)).size;
      if (size > MAX_IMAGES) return failure("Gemini image attachments exceed 12 MB. Remove an image and try again.");
      const data = await fs.readFile(file);
      const mimeType = file.endsWith(".webp") ? "image/webp" : "image/png";
      parts.push({ inlineData: { mimeType, data: data.toString("base64") } });
    }
    const response = await fetch(ENDPOINT + MODEL + ":streamGenerateContent?alt=sse", {
      method: "POST",
      headers: { "x-goog-api-key": key, "Content-Type": "application/json" },
      body: JSON.stringify({
        systemInstruction: { parts: [{ text: SYSTEM_DIRECTIVE }] },
        contents: [{ role: "user", parts }],
        generationConfig: { maxOutputTokens: options.maxTokens || 2000 }
      }),
      signal: options.signal ? AbortSignal.any([options.signal, AbortSignal.timeout(Math.min(options.timeoutMs || 90000, 90000))]) : AbortSignal.timeout(Math.min(options.timeoutMs || 90000, 90000))
    });
    if (response.status === 429) return failure("Gemini project quota or rate limit reached. Try again later.", "Limit reached");
    if (response.status === 401 || response.status === 403) return failure("Check the Gemini key and project access in Google AI Studio.");
    if (response.status === 404) return failure("The configured Gemini model is unavailable to this project.");
    if (!response.ok || !response.body) return failure("Gemini API request failed (HTTP " + response.status + ").");

    function readEvent(line) {
      if (!line.startsWith("data:")) return;
      const event = JSON.parse(line.slice(5));
      const candidate = event.candidates?.[0];
      blocked ||= Boolean(event.promptFeedback?.blockReason) || candidate?.finishReason === "SAFETY";
      if (typeof event.modelVersion === "string") modelUsed = event.modelVersion;
      if (event.usageMetadata) {
        const u = event.usageMetadata;
        usage = {
          input_tokens: u.promptTokenCount || 0,
          output_tokens: u.candidatesTokenCount || 0,
          total_tokens: u.totalTokenCount
        };
      }
      if (blocked) return;
      const chunk = (candidate?.content?.parts || []).filter(p => !p.thought && typeof p.text === "string").map(p => p.text).join("");
      text += chunk;
      if (chunk) options.onText?.(chunk);
    }

    const decoder = new TextDecoder();
    let pending = "";
    for await (const bytes of response.body) {
      const lines = (pending + decoder.decode(bytes, { stream: true })).split(/\r?\n/);
      pending = lines.pop();
      for (const line of lines) readEvent(line);
    }
    readEvent(pending + decoder.decode());
    if (blocked) return failure("Gemini blocked this request or answer.");
    if (!text.trim()) return failure("Gemini did not return a text answer.");
    return { ok: true, model: "gemini", modelUsed, text: text.trim(), error: null, status: "OK", usage };
  } catch (error) {
    if (error.name === "TimeoutError" || error.name === "AbortError") return failure("Gemini request timed out.", "Timed out");
    return failure("Could not complete the Gemini request. Check server connectivity and attachments.");
  }
}

module.exports = { MODEL, BADGE, readGeminiKey, runGemini };
