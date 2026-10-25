// A MessagePack codec just large enough for the stubs (taixiu-world.mjs, taixiu-client.mjs; tienlen-world.mjs, which
// talks to the REAL client): maps, arrays, strings, booleans, null and integers, each in its shortest form — what the
// server writes (backend/src/Platform.Protocol/WireCodec.cs). It reads those and what else the real client's encoder
// (@msgpack/msgpack, MessagePackUtils.ts) may write for a number: a float. Bytes are plain arrays of numbers: the stub
// hands frames between this process and the page's own realm, where a typed array of one is not a typed array of the other.
// SELF-CONTAINED: the page gets it by source, like taixiu-frames.mjs.
export function msgpackCodec() {
  const utf8 = (text) => {
    const bytes = [];
    for (const symbol of text) {
      const code = symbol.codePointAt(0);
      if (code < 0x80) bytes.push(code);
      else if (code < 0x800) bytes.push(0xc0 | (code >> 6), 0x80 | (code & 0x3f));
      else if (code < 0x10000) bytes.push(0xe0 | (code >> 12), 0x80 | ((code >> 6) & 0x3f), 0x80 | (code & 0x3f));
      else bytes.push(0xf0 | (code >> 18), 0x80 | ((code >> 12) & 0x3f), 0x80 | ((code >> 6) & 0x3f), 0x80 | (code & 0x3f));
    }
    return bytes;
  };
  const text = (bytes, from, length) => {
    let out = '';
    for (let i = from; i < from + length;) {
      const b = bytes[i];
      let code;
      if (b < 0x80) { code = b; i += 1; }
      else if (b < 0xe0) { code = ((b & 0x1f) << 6) | (bytes[i + 1] & 0x3f); i += 2; }
      else if (b < 0xf0) { code = ((b & 0x0f) << 12) | ((bytes[i + 1] & 0x3f) << 6) | (bytes[i + 2] & 0x3f); i += 3; }
      else { code = ((b & 0x07) << 18) | ((bytes[i + 1] & 0x3f) << 12) | ((bytes[i + 2] & 0x3f) << 6) | (bytes[i + 3] & 0x3f); i += 4; }
      out += String.fromCodePoint(code);
    }
    return out;
  };
  const big = (value, width) => {
    const bytes = [];
    let rest = value;
    for (let i = 0; i < width; i++) {
      bytes.unshift(rest % 256);
      rest = Math.floor(rest / 256);
    }
    return bytes;
  };
  const encode = (value) => {
    if (value === null || value === undefined) return [0xc0];
    if (value === true) return [0xc3];
    if (value === false) return [0xc2];
    if (typeof value === 'number') {
      if (!Number.isSafeInteger(value)) throw new Error(`the stub's codec writes integers only: ${value}`);
      if (value < 0) {
        // Two's complement, big-endian, in the smallest of int 8 / 16 / 32 / 64 (a negative fixint down to -32).
        if (value >= -32) return [0x100 + value];
        if (value >= -0x80) return [0xd0, 0x100 + value];
        if (value >= -0x8000) return [0xd1, ...big(0x10000 + value, 2)];
        if (value >= -0x80000000) return [0xd2, ...big(0x100000000 + value, 4)];
        const low = ((value % 0x100000000) + 0x100000000) % 0x100000000;
        const high = Math.floor(value / 0x100000000) + 0x100000000;
        return [0xd3, ...big(high, 4), ...big(low, 4)];
      }
      if (value < 0x80) return [value];
      if (value < 0x100) return [0xcc, value];
      if (value < 0x10000) return [0xcd, ...big(value, 2)];
      if (value < 0x100000000) return [0xce, ...big(value, 4)];
      return [0xcf, ...big(value, 8)];
    }
    if (typeof value === 'string') {
      const bytes = utf8(value);
      if (bytes.length < 32) return [0xa0 | bytes.length, ...bytes];
      if (bytes.length < 0x100) return [0xd9, bytes.length, ...bytes];
      return [0xda, ...big(bytes.length, 2), ...bytes];
    }
    if (Array.isArray(value)) {
      const head = value.length < 16 ? [0x90 | value.length] : [0xdc, ...big(value.length, 2)];
      return head.concat(...value.map(encode));
    }
    const keys = Object.keys(value);
    const head = keys.length < 16 ? [0x80 | keys.length] : [0xde, ...big(keys.length, 2)];
    return head.concat(...keys.map((key) => [...encode(key), ...encode(value[key])]));
  };
  const decode = (bytes) => {
    let at = 0;
    const unsigned = (width) => {
      let value = 0;
      for (let i = 0; i < width; i++) value = value * 256 + bytes[at++];
      return value;
    };
    const signed = (width) => {
      const value = unsigned(width);
      const half = 2 ** (8 * width - 1);
      return value >= half ? value - 2 * half : value;
    };
    const read = () => {
      const t = bytes[at++];
      if (t < 0x80) return t;
      if (t === 0xc0) return null;
      if (t === 0xc2) return false;
      if (t === 0xc3) return true;
      if (t === 0xcc) return unsigned(1);
      if (t === 0xcd) return unsigned(2);
      if (t === 0xce) return unsigned(4);
      if (t === 0xcf) return unsigned(8);
      if (t >= 0xe0) return t - 0x100;
      if (t === 0xd0) return signed(1);
      if (t === 0xd1) return signed(2);
      if (t === 0xd2) return signed(4);
      if (t === 0xd3) {
        const high = signed(4);
        return high * 0x100000000 + unsigned(4);
      }
      if (t === 0xca || t === 0xcb) {
        const width = t === 0xca ? 4 : 8;
        const view = new DataView(new ArrayBuffer(width));
        for (let i = 0; i < width; i++) view.setUint8(i, bytes[at++]);
        return width === 4 ? view.getFloat32(0) : view.getFloat64(0);
      }
      if ((t & 0xe0) === 0xa0 || t === 0xd9 || t === 0xda || t === 0xdb) {
        const length = t === 0xd9 ? unsigned(1) : t === 0xda ? unsigned(2) : t === 0xdb ? unsigned(4) : t & 0x1f;
        const value = text(bytes, at, length);
        at += length;
        return value;
      }
      if ((t & 0xf0) === 0x90 || t === 0xdc) {
        const length = t === 0xdc ? unsigned(2) : t & 0x0f;
        const list = [];
        for (let i = 0; i < length; i++) list.push(read());
        return list;
      }
      if ((t & 0xf0) === 0x80 || t === 0xde) {
        const length = t === 0xde ? unsigned(2) : t & 0x0f;
        const map = {};
        for (let i = 0; i < length; i++) {
          const key = read();
          map[key] = read();
        }
        return map;
      }
      throw new Error(`the stub's codec does not read type 0x${t.toString(16)}`);
    };
    return read();
  };
  return { encode, decode };
}
