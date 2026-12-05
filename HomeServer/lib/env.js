const fs = require("node:fs");
const path = require("node:path");

function readSetting(name, file = path.join(__dirname, "..", ".env")) {
  if (!file) return undefined;
  let text;
  try { text = fs.readFileSync(file, "utf8").replace(/^\uFEFF/, ""); }
  catch (error) { if (error.code === "ENOENT") return undefined; throw error; }
  for (const line of text.split(/\r?\n/)) {
    const equals = line.indexOf("=");
    if (equals < 0 || line.slice(0, equals).trim() !== name) continue;
    return line.slice(equals + 1).trim().replace(/^(['"])(.*)\1$/, "$2");
  }
  return undefined;
}

function privateSetting(name) {
  const file = process.env.DEVRELAY_SECRETS_FILE || readSetting("DEVRELAY_SECRETS_FILE");
  return process.env[name] ?? readSetting(name) ?? readSetting(name, file) ?? "";
}

module.exports = { readSetting, privateSetting };