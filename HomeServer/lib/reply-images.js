const fs = require("node:fs");
const path = require("node:path");
const os = require("node:os");

const IMAGE_LINK = /!\[([^\]\r\n]*)\]\(attachment:\/\/([A-Za-z0-9_-]{1,120}\.(?:png|jpg|jpeg|webp))\)/gi;
const IMAGE_FILE = /^[A-Za-z0-9_-]{1,120}\.(?:png|jpg|jpeg|webp)$/i;
const MAX_FILE = 5 * 1024 * 1024;
const MAX_TOTAL = 12 * 1024 * 1024;

function imageType(bytes) {
  if (bytes.subarray(0, 8).equals(Buffer.from("89504e470d0a1a0a", "hex"))) return "png";
  if (bytes.length >= 3 && bytes[0] === 255 && bytes[1] === 216 && bytes[2] === 255) return "jpg";
  if (bytes.toString("ascii", 0, 4) === "RIFF" && bytes.toString("ascii", 8, 12) === "WEBP") return "webp";
  return null;
}

function attachReplyImages(text, threadId, generatedRoot = path.join(process.env.CODEX_HOME || path.join(os.homedir(), ".codex"), "generated_images")) {
  const images = [];
  const byName = new Map();
  let bytesSent = 0;
  const thread = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(threadId || "")
    ? path.join(generatedRoot, threadId) : null;

  function add(name, alt) {
    if (byName.has(name)) return byName.get(name);
    if (!thread || images.length >= 4) return false;
    try {
      if (fs.lstatSync(thread).isSymbolicLink()) return false;
      const file = path.join(thread, name);
      const stat = fs.lstatSync(file);
      if (!stat.isFile() || stat.size > MAX_FILE || bytesSent + stat.size > MAX_TOTAL) return false;
      const data = fs.readFileSync(file);
      const type = imageType(data);
      if (!type || data.length > MAX_FILE || bytesSent + data.length > MAX_TOTAL) return false;
      images.push({ type, alt: alt.slice(0, 120), data: data.toString("base64") });
      bytesSent += data.length;
      byName.set(name, true);
      return true;
    } catch { return false; }
  }

  let missing = 0;
  const content = text.replace(IMAGE_LINK, (_, alt, name) => {
    if (add(name, alt)) return "";
    missing++;
    return "";
  }).trim();
  // Some CLI versions only emit a plain-text answer after saving the artifact.
  if (thread && !images.length) {
    try {
      for (const name of fs.readdirSync(thread).filter(name => IMAGE_FILE.test(name)).slice(0, 12))
        add(name, "Generated image");
    } catch { /* no artifacts from this run */ }
    if (images.length === 1 && missing === 1) missing = 0;
  }
  const warning = missing ? "HomeServer could not retrieve one or more generated images from this Codex run." : "";
  return { text: [content, warning].filter(Boolean).join("\n\n"), images };
}

module.exports = { attachReplyImages };
