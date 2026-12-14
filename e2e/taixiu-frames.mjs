// Reading and rewriting the minigame socket's frames without decoding them — [5,{cmd,…}] received, [6,zone,plugin,{cmd,…}]
// sent — in both codecs: JSON text, and MessagePack bytes. Used by the harness's recorder (the cmd of every frame) and,
// inside the page, by what stands between the socket and the client's handler (taixiu-flow.mjs installPageNetwork): the
// self-test's mutations and the second scenario's network conditions.
// frameTools is SELF-CONTAINED — it reads nothing outside its own body — because the page gets it by source
// (addInitScript). Tested by taixiu-frames.test.mjs (node --test), on bytes built there by hand.
// A key is found as written: "key": in JSON, its fixstr in MessagePack — the first one of the frame. The server writes a
// frame's own keys before any nested value (backend/src/Platform.Protocol/TaiXiu/Classic/TaiXiuClassicFrames.cs), and the keys rewritten
// here are of its first level or of its first row.

export function frameTools() {
  const bytesOf = (data) => (data instanceof ArrayBuffer ? new Uint8Array(data) : new Uint8Array(data.buffer, data.byteOffset, data.byteLength));
  // MessagePack: where the value of the first fixstr key `key` begins; -1 without one.
  const valueAt = (b, key) => {
    outer: for (let i = 0; i + key.length + 1 < b.length; i++) {
      if (b[i] !== (0xa0 | key.length)) continue;
      for (let j = 0; j < key.length; j++) {
        if (b[i + 1 + j] !== key.charCodeAt(j)) continue outer;
      }
      return i + 1 + key.length;
    }
    return -1;
  };
  // The bytes after the type byte of a non-negative integer: 0 for a positive fixint (the type byte is the value), -1
  // for anything else. The server writes every integer in its shortest unsigned form (WireCodec, MessagePackWriter).
  const widthOf = (type) => (type < 0x80 ? 0 : type === 0xcc ? 1 : type === 0xcd ? 2 : type === 0xce ? 4 : type === 0xcf ? 8 : -1);
  const readInt = (b, i) => {
    const width = widthOf(b[i]);
    if (width < 0 || i + width >= b.length) return null;
    if (width === 0) return b[i];
    let value = 0;
    for (let j = 1; j <= width; j++) value = value * 256 + b[i + j];
    return value;
  };

  return {
    /** The cmd of a zone frame, or null. */
    cmdOf(data) {
      if (typeof data === 'string') {
        const m = /"cmd":([0-9]+)/.exec(data);
        return m ? Number(m[1]) : null;
      }
      const b = bytesOf(data);
      const i = valueAt(b, 'cmd');
      return i < 0 || i >= b.length ? null : readInt(b, i);
    },

    /** The non-negative integer under the frame's first `key`, or null. */
    intOf(data, key) {
      if (typeof data === 'string') {
        const m = new RegExp(`"${key}":([0-9]+)`).exec(data);
        return m ? Number(m[1]) : null;
      }
      const b = bytesOf(data);
      const i = valueAt(b, key);
      return i < 0 || i >= b.length ? null : readInt(b, i);
    },

    /**
     * The frame with the integer under its first `key` replaced by change(old): a new string, or a new ArrayBuffer of
     * the same length — the integer keeps its width, so nothing around it moves. The frame itself, untouched, when it
     * has no such integer or the new value does not fit the width: the caller can tell by identity.
     */
    setInt(data, key, change) {
      if (typeof data === 'string') {
        const pattern = new RegExp(`("${key}":)([0-9]+)`);
        const m = pattern.exec(data);
        if (!m) return data;
        const value = change(Number(m[2]));
        return Number.isSafeInteger(value) && value >= 0 && value !== Number(m[2]) ? data.replace(pattern, `$1${value}`) : data;
      }
      const source = bytesOf(data);
      const i = valueAt(source, key);
      if (i < 0 || i >= source.length) return data;
      const old = readInt(source, i);
      if (old === null) return data;
      const width = widthOf(source[i]);
      const value = change(old);
      const fits = Number.isSafeInteger(value) && value >= 0 && (width === 0 ? value < 0x80 : width === 8 || value < 256 ** width);
      if (!fits || value === old) return data;
      const copy = new Uint8Array(source.length);
      copy.set(source);
      if (width === 0) {
        copy[i] = value;
      } else {
        let rest = value;
        for (let j = width; j >= 1; j--) {
          copy[i + j] = rest % 256;
          rest = Math.floor(rest / 256);
        }
      }
      return copy.buffer;
    },

    /** Whether the frame's first `key` holds false. */
    isFalse(data, key) {
      if (typeof data === 'string') return data.includes(`"${key}":false`);
      const b = bytesOf(data);
      const i = valueAt(b, key);
      return i >= 0 && i < b.length && b[i] === 0xc2;
    },
  };
}
