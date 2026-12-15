// Bắn Cá's frames as the gen B fish bundle sends and reads them (docs/cong/go88/HOP-DONG-BAN-CA.md §1.4): one MessagePack map
// {requestId, content} per binary WebSocket message, both ways. fishFrames is SELF-CONTAINED — it reads nothing outside its own body —
// because the page gets it by source (addInitScript), as taixiu-frames.mjs's frameTools. Tested by genb-fish-frames.test.mjs (node --test)
// on bytes built there by hand.
export function fishFrames() {
  const bytesOf = (data) => (data instanceof ArrayBuffer ? new Uint8Array(data) : new Uint8Array(data.buffer, data.byteOffset, data.byteLength));
  // The one MessagePack value at b[at]: [value, the index after it]. Every type the bundle's msgpack-lite writes and the server's writer
  // sends; an ext or a reserved byte throws (a frame of neither).
  const read = (b, at) => {
    const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
    const text = (from, length) => [new TextDecoder().decode(b.subarray(from, from + length)), from + length];
    const many = (from, count, map) => {
      const out = map ? {} : [];
      let i = from;
      for (let n = 0; n < count; n++) {
        if (map) {
          const [key, next] = read(b, i);
          const [value, after] = read(b, next);
          out[key] = value;
          i = after;
        } else {
          const [value, next] = read(b, i);
          out.push(value);
          i = next;
        }
      }
      return [out, i];
    };
    const t = b[at];
    if (t === undefined) throw new Error('a MessagePack value cut short');
    if (t <= 0x7f) return [t, at + 1];
    if (t >= 0xe0) return [t - 0x100, at + 1];
    if ((t & 0xe0) === 0xa0) return text(at + 1, t & 0x1f);
    if ((t & 0xf0) === 0x90) return many(at + 1, t & 0x0f, false);
    if ((t & 0xf0) === 0x80) return many(at + 1, t & 0x0f, true);
    switch (t) {
      case 0xc0: return [null, at + 1];
      case 0xc2: return [false, at + 1];
      case 0xc3: return [true, at + 1];
      case 0xc4: return [b.slice(at + 2, at + 2 + b[at + 1]), at + 2 + b[at + 1]];
      case 0xc5: return [b.slice(at + 3, at + 3 + view.getUint16(at + 1)), at + 3 + view.getUint16(at + 1)];
      case 0xc6: return [b.slice(at + 5, at + 5 + view.getUint32(at + 1)), at + 5 + view.getUint32(at + 1)];
      case 0xca: return [view.getFloat32(at + 1), at + 5];
      case 0xcb: return [view.getFloat64(at + 1), at + 9];
      case 0xcc: return [b[at + 1], at + 2];
      case 0xcd: return [view.getUint16(at + 1), at + 3];
      case 0xce: return [view.getUint32(at + 1), at + 5];
      case 0xcf: return [Number(view.getBigUint64(at + 1)), at + 9];
      case 0xd0: return [view.getInt8(at + 1), at + 2];
      case 0xd1: return [view.getInt16(at + 1), at + 3];
      case 0xd2: return [view.getInt32(at + 1), at + 5];
      case 0xd3: return [Number(view.getBigInt64(at + 1)), at + 9];
      case 0xd9: return text(at + 2, b[at + 1]);
      case 0xda: return text(at + 3, view.getUint16(at + 1));
      case 0xdb: return text(at + 5, view.getUint32(at + 1));
      case 0xdc: return many(at + 3, view.getUint16(at + 1), false);
      case 0xdd: return many(at + 5, view.getUint32(at + 1), false);
      case 0xde: return many(at + 3, view.getUint16(at + 1), true);
      case 0xdf: return many(at + 5, view.getUint32(at + 1), true);
      default: throw new Error(`MessagePack type 0x${t.toString(16)} is not a frame's`);
    }
  };
  return {
    /** The frame a binary message holds: its one value, the whole message read; null for a text message or bytes of another shape. */
    decode(data) {
      if (typeof data === 'string') return null;
      const b = bytesOf(data);
      try {
        const [value, end] = read(b, 0);
        return end === b.length ? value : null;
      } catch {
        return null;
      }
    },
  };
}
