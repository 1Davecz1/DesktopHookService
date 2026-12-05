const assert = require("node:assert/strict");
const { spawn, spawnSync } = require("node:child_process");
const { randomBytes } = require("node:crypto");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");
const { setTimeout: delay } = require("node:timers/promises");
const { readBounded } = require("../HomeServer/lib/files");
const { createCrypto } = require("../HomeServer/lib/crypto");

test("bounded reads reject oversized files", () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "DhsBounded-"));
    const file = path.join(root, "fixture.txt");
    fs.writeFileSync(file, "abcd");
    assert.equal(readBounded(file, 4).toString(), "abcd");
    assert.throws(() => readBounded(file, 3), { code: "RELAY_FILE_LIMIT" });
});

test("HomeServer requires encryption and can return an encrypted fixture reply", async () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), "DhsRelayCheck-"));
    const source = path.join(__dirname, "..", "HomeServer");
    const queue = path.join(root, "queue");
    fs.copyFileSync(path.join(source, "server.js"), path.join(root, "server.js"));
    fs.cpSync(path.join(source, "lib"), path.join(root, "lib"), { recursive: true });
    fs.writeFileSync(path.join(root, "config.json"), JSON.stringify(
        { dataDir: queue, workDir: "work", pollMs: 100, timeoutMs: 5000 }));
    const env = {
        SystemRoot: process.env.SystemRoot,
        TEMP: root, TMP: root, LOCALAPPDATA: root,
        OPENAI_API_KEY: "disposable-fixture",
    };
    const denied = spawnSync(process.execPath, ["server.js"], { cwd: root, env, timeout: 5000, encoding: "utf8" });
    assert.equal(denied.status, 1);
    assert.match(denied.stderr, /Set RELAY_KEY before starting/);

    fs.writeFileSync(path.join(root, "fixture.cjs"), `
      global.fetch = async (target, options) => {
        if (target !== 'https://api.openai.com/v1/chat/completions') throw Error('Unexpected request');
        const data = {choices: [{message: {content:'fixture ok'}}]};
        if (JSON.parse(options.body).stream) {
          return new Response('data: ' + JSON.stringify({choices:[{delta:{content:'fixture ok'}}]}) + '\\n\\ndata: [DONE]\\n\\n');
        }
        return Response.json(data);
      };`);
    env.RELAY_KEY = randomBytes(32).toString("base64");
    const crypto = createCrypto(env.RELAY_KEY);
    const server = spawn(process.execPath, ["--require", "./fixture.cjs", "server.js"], {
        cwd: root, env, windowsHide: true, stdio: "ignore",
    });
    async function waitFor(file) {
        for (let i = 0; i < 80; i++) {
            if (server.exitCode !== null) throw new Error("Fixture server exited early");
            if (fs.existsSync(file)) return fs.readFileSync(file, "utf8");
            await delay(100);
        }
        throw new Error("Fixture file did not arrive: " + path.basename(file));
    }
    try {
        await waitFor(path.join(queue, "heartbeat.json"));
        const request = id => JSON.stringify({
            id, model: "basic", created: Date.now(),
            messages: [{ role: "user", content: "disposable fixture prompt" }],
        });
        fs.writeFileSync(path.join(queue, "in", "request_plain.json"), request("plain"));
        assert.match(await waitFor(path.join(queue, "out", "response_plain.json")), /only accepts encrypted requests/);
        fs.writeFileSync(path.join(queue, "in", "request_smoke.json"), crypto.seal(request("smoke"), "req:smoke"));
        const sealed = await waitFor(path.join(queue, "out", "response_smoke.json"));
        assert.equal(JSON.parse(crypto.open(sealed, "res:smoke")).text, "fixture ok");
    } finally { server.kill(); }
});
