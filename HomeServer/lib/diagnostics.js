// Checks, without using any quota, whether each CLI is installed and logged in.
// Remaining quota can't be asked for; a "limit reached" answer from a real request is remembered instead.
const { execFile } = require("child_process");

function run(exe, args) {
  return new Promise((resolve) => {
    execFile(exe, args, { windowsHide: true, timeout: 20000 }, (err, stdout, stderr) =>
      resolve({ code: err ? err.code : 0, out: `${stdout}\n${stderr}` }));
  });
}

async function checkLogin(engine, exe) {
  if (!exe) return { ok: false, message: `${engine} CLI was not found on the server PC.` };
  if (engine === "claude") {
    const r = await run(exe, ["auth", "status"]);
    if (/"loggedIn"\s*:\s*true/.test(r.out)) return { ok: true, message: "" };
    if (/"loggedIn"\s*:\s*false/.test(r.out)) return { ok: false, message: "Claude Code is not logged in. On the server PC run claude and type /login." };
    return { ok: false, message: "Claude Code login couldn't be checked." };
  }
  const r = await run(exe, ["login", "status"]);
  if (r.code === 0 && /logged in/i.test(r.out) && !/not logged in/i.test(r.out)) return { ok: true, message: "" };
  return { ok: false, message: "Codex is not logged in. On the server PC run: codex login" };
}

module.exports = { checkLogin };
