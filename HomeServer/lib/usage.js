// Keeps today's token and request counts per engine and writes them to Data/usage.json.
const fs = require("fs");
const { writeJsonAtomic } = require("./files");

function today() {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

function blankEngine() {
  return {
    usage_today: "0 tokens / 0 requests",
    status: "OK",
    requests: 0,
    errors: 0,
    input_tokens: 0,
    output_tokens: 0,
    cost_usd: 0,
    last_used: null,
    last_error: null,
    cli_found: false,
    cli_path: null,
  };
}

class UsageTracker {
  constructor(file) {
    this.file = file;
    this.data = { date: today(), claude: blankEngine(), codex: blankEngine(), basic: blankEngine(), gemini: blankEngine(), groq: blankEngine(), updated: Date.now() };
    try {
      const saved = JSON.parse(fs.readFileSync(file, "utf8"));
      if (saved && saved.date === today()) {
        this.data = { ...this.data, ...saved, claude: { ...blankEngine(), ...saved.claude }, codex: { ...blankEngine(), ...saved.codex }, basic: { ...blankEngine(), ...saved.basic }, gemini: { ...blankEngine(), ...saved.gemini }, groq: { ...blankEngine(), ...saved.groq } };
      }
    } catch { /* no file yet */ }
  }

  // Starts fresh counters at midnight but keeps CLI info and the last status.
  rollDay() {
    if (this.data.date === today()) return;
    for (const engine of ["claude", "codex", "basic", "gemini", "groq"]) {
      const old = this.data[engine];
      this.data[engine] = { ...blankEngine(), cli_found: old.cli_found, cli_path: old.cli_path, status: old.cli_found ? "OK" : old.status };
    }
    this.data.date = today();
  }

  setCli(engine, exePath) {
    const e = this.data[engine];
    e.cli_found = Boolean(exePath);
    e.cli_path = exePath;
    if (!exePath) e.status = "CLI not found";
    else if (e.status === "CLI not found") e.status = "OK";
  }

  record(engine, result) {
    this.rollDay();
    const e = this.data[engine];
    e.requests += 1;
    e.last_used = Date.now();
    if (result.usage) {
      e.input_tokens += result.usage.input_tokens || 0;
      e.output_tokens += result.usage.output_tokens || 0;
      e.cost_usd = Math.round((e.cost_usd + (result.usage.cost_usd || 0)) * 10000) / 10000;
    }
    if (result.ok) {
      e.status = "OK";
    } else {
      e.errors += 1;
      e.status = result.status || "Error";
      e.last_error = result.error;
    }
    const tokens = e.input_tokens + e.output_tokens;
    e.usage_today = `${tokens.toLocaleString("en-US")} tokens / ${e.requests} requests`;
    this.save();
  }

  save() {
    this.rollDay();
    this.data.updated = Date.now();
    // Counters are a convenience: failing to write them must never stop the relay.
    try { writeJsonAtomic(this.file, this.data); }
    catch (err) { console.log("Could not write usage.json:", err.message); }
  }
}

module.exports = { UsageTracker };
