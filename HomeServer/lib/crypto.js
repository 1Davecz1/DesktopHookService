// AES-256-GCM encryption of everything that carries prompts or answers over the shared folder.
// The key lives only in HomeServer\.env (RELAY_KEY=<base64 of 32 random bytes>) and on the client PC.
//
// Text files:   RLY1.<base64 nonce>.<base64 ciphertext>.<base64 tag>
// Binary files: "RLY1" + nonce(12) + tag(16) + ciphertext
// Every message is bound to a context such as "req:<id>", so a file can't be renamed or replayed as another.
const crypto = require("crypto");
const { privateSetting } = require("./env");


const MAGIC = "RLY1";

function readKeySetting() { return privateSetting("RELAY_KEY").trim(); }

// null = no key configured (files are then plain JSON). A malformed key stops the server.
function createCrypto(setting = readKeySetting()) {
  if (!setting) return { enabled: false, keyId: null };
  const key = Buffer.from(setting, "base64");
  if (key.length !== 32) throw new Error("RELAY_KEY must be 32 bytes in base64 (44 characters).");

  function encrypt(plain, context) {
    const nonce = crypto.randomBytes(12);
    const cipher = crypto.createCipheriv("aes-256-gcm", key, nonce);
    cipher.setAAD(Buffer.from(context, "utf8"));
    const data = Buffer.concat([cipher.update(plain), cipher.final()]);
    return { nonce, data, tag: cipher.getAuthTag() };
  }

  function decrypt(nonce, data, tag, context) {
    if (nonce.length !== 12 || tag.length !== 16) throw new Error("Not an encrypted relay message.");
    const decipher = crypto.createDecipheriv("aes-256-gcm", key, nonce);
    decipher.setAAD(Buffer.from(context, "utf8"));
    decipher.setAuthTag(tag);
    return Buffer.concat([decipher.update(data), decipher.final()]); // throws if tampered or wrong key
  }

  return {
    enabled: true,
    keyId: crypto.createHash("sha256").update(key).digest("hex").slice(0, 8),
    seal(text, context) {
      const { nonce, data, tag } = encrypt(Buffer.from(text, "utf8"), context);
      return [MAGIC, nonce.toString("base64"), data.toString("base64"), tag.toString("base64")].join(".");
    },
    open(envelope, context) {
      const parts = String(envelope).trim().split(".");
      if (parts.length !== 4 || parts[0] !== MAGIC) throw new Error("Not an encrypted relay message.");
      const [nonce, data, tag] = parts.slice(1).map((p) => Buffer.from(p, "base64"));
      return decrypt(nonce, data, tag, context).toString("utf8");
    },
    sealBytes(plain, context) {
      const { nonce, data, tag } = encrypt(plain, context);
      return Buffer.concat([Buffer.from(MAGIC), nonce, tag, data]);
    },
    openBytes(buffer, context) {
      if (buffer.length < 32 || buffer.subarray(0, 4).toString() !== MAGIC) throw new Error("Not an encrypted relay file.");
      return decrypt(buffer.subarray(4, 16), buffer.subarray(32), buffer.subarray(16, 32), context);
    },
  };
}

module.exports = { createCrypto, MAGIC };
