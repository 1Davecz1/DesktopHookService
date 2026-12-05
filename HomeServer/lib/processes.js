// "Running" means HomeServer itself is executing that CLI right now. Looking for claude.exe / codex.exe
// in the task list was wrong: the desktop apps use the same names and showed as running while idle.
function checkProcesses(jobs) {
  return {
    claude_active: jobs.claude > 0,
    codex_active: jobs.codex > 0,
    claude_jobs: jobs.claude,
    codex_jobs: jobs.codex,
    is_processing: jobs.claude > 0 || jobs.codex > 0,
    check_ok: true,
  };
}

module.exports = { checkProcesses };
