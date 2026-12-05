// Writes JSON through a temporary file, so the client never reads a half-written file.
const fs = require("fs");

// Retries briefly: on Windows (and network drives) a rename fails while someone has the file open.
function writeTextAtomic(file, text) {
  const tmp = file + ".tmp";
  for (let attempt = 1; ; attempt++) {
    try {
      fs.writeFileSync(tmp, text);
      fs.renameSync(tmp, file);
      return;
    } catch (err) {
      if (attempt >= 5) throw err;
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 100 * attempt); // short pause
    }
  }
}

function writeJsonAtomic(file, data) {
  writeTextAtomic(file, JSON.stringify(data, null, 2));
}

// Runs a file operation again (3 retries, 50 ms apart) when the file is briefly locked.
function withRetry(action) {
  for (let attempt = 0; ; attempt++) {
    try {
      return action();
    } catch (err) {
      if (attempt >= 3 || !["EBUSY", "EPERM", "EACCES"].includes(err.code)) throw err;
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 50);
    }
  }
}

function readBounded(file, limit) {
    const entry = fs.lstatSync(file);
    if (!entry.isFile()) throw new Error("Expected a regular file.");
    const handle = fs.openSync(file, "r");
    try {
        const stat = fs.fstatSync(handle);
        if (!stat.isFile() || stat.size > limit)
            throw Object.assign(new Error("File exceeds its size limit or is not a regular file."), { code: "RELAY_FILE_LIMIT" });
        const data = Buffer.allocUnsafe(stat.size + 1);
        let length = 0;
        while (length < data.length) {
            const count = fs.readSync(handle, data, length, data.length - length, null);
            if (count === 0) return data.subarray(0, length);
            length += count;
        }
        throw Object.assign(new Error("File changed during the read."), { code: "RELAY_FILE_CHANGED" });
    } finally {
        fs.closeSync(handle);
    }
}

module.exports = { writeJsonAtomic, writeTextAtomic, withRetry, readBounded };
