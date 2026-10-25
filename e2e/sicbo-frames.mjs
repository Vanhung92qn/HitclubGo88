// The Sicbo socket as the harness hears it (sicbo-flow.mjs): cc30 — socket.io 2 over engine.io 3 — every frame of both
// directions, text and binary, decoded to the messages the game exchanges. Contract: docs/HOP-DONG-SICBO.md §3. Written
// against the server's own encoder (backend/src/Platform.Protocol/Cc30: Cc30Envelope, SocketIo, Cc30Key):
//   server -> client  42["socket-info",{…,"sId":…}] on "/" hands out the key; every game message is a BINARY_EVENT,
//                     451-/p-<channel>,["2"|"1",{"_placeholder":true,"num":0}] then a binary frame 0x04 + bytes — "2" the
//                     message's UTF-8 JSON XOR the key, "1" every byte + 1 — the JSON {id, da:{ev, ch, svt, sid, eid, da}, v}
//   client -> server  451-<ack id>["q52",{"p":1,"n":0}] then 0x04 + the JSON {id, da:{ev, da, v}} XOR the key
//   server -> client  42["update-token",{"token":…}] on "/": the socket's renewed access token, a plain event
//                     (SicboSession.RenewTokenAsync; the client reads it at game-network.ts:1338-1345)
// The key: the sId's characters 9 to 12, each code % 128, in four bytes (zeros past a short sId; "abcd" without one).
// Tested by sicbo-frames.test.mjs (node --test), on frames built there the way the server and the client build them.

/** The four bytes of a connection's XOR key, from the sId of its socket-info. */
export function keyOf(sessionId) {
  const source = typeof sessionId === 'string' && sessionId !== '' ? sessionId.substring(9, 13) : 'abcd';
  const key = new Uint8Array(4);
  for (let i = 0; i < source.length; i++) key[i] = source.charCodeAt(i) % 128;
  return key;
}

const xor = (bytes, key) => bytes.map((b, i) => b ^ key[i % key.length]);
const minusOne = (bytes) => bytes.map((b) => (b + 255) % 256);
const utf8 = new TextDecoder('utf-8', { fatal: true });
const asBytes = (payload) => (payload instanceof Uint8Array ? payload : new Uint8Array(payload));

/**
 * A socket.io packet's text (after engine.io's "4"): its type, attachments, namespace, ack id and JSON, or null when it is
 * not one. The grammar of both encoders: <type>[<attachments>-][<namespace>,][<id>][<json>].
 */
export function parsePacket(text) {
  const m = /^([0-6])(?:([0-9]+)-)?(?:(\/[^,]*),)?([0-9]+)?([\s\S]*)$/.exec(text);
  if (!m) return null;
  let data = null;
  if (m[5] !== '') {
    try {
      data = JSON.parse(m[5]);
    } catch {
      return null;
    }
  }
  return { type: Number(m[1]), attachments: m[2] === undefined ? 0 : Number(m[2]), namespace: m[3] ?? '/', id: m[4] === undefined ? null : Number(m[4]), data };
}

// A placeholder as either encoder writes it: the server {"_placeholder":true,"num":n}, the client {"p":1,"n":n}.
const placeholderIndex = (node) => {
  if (node && typeof node === 'object' && !Array.isArray(node)) {
    if (node._placeholder === true && Number.isInteger(node.num)) return node.num;
    if (node.p === 1 && Number.isInteger(node.n) && Object.keys(node).length === 2) return node.n;
  }
  return -1;
};

/**
 * One connection's decoder. push(direction, payload) takes each frame in the order the page saw it — direction 'in'
 * (received) or 'out' (sent), payload a string (text frame) or bytes (binary frame) — and returns what it completed:
 *   { kind: 'message', direction, ev, data, ch, svt, namespace, id }    a game message, either way (q52 / "2" / "1")
 *   { kind: 'socket-info', sessionId }                                   the key is known from here on
 *   { kind: 'event', direction, ev: 'update-token', data: {token}, namespace }   a renewed token, in plain text
 *   { kind: 'connect' | 'disconnect', direction, namespace }
 *   { kind: 'ack', direction, namespace, id }
 *   { kind: 'error', direction, reason, frame }                          a frame no rule above reads: never dropped silently
 * Engine.io's own open, ping and pong are not returned.
 */
export function createCc30Decoder() {
  let key = null;
  const pending = { in: null, out: null };

  const message = (direction, packet, name, bytes) => {
    if (direction === 'in' && (name === '2' || name === '1')) {
      if (name === '2' && !key) return { kind: 'error', direction, reason: 'an XOR message before socket-info' };
      const json = JSON.parse(utf8.decode(name === '2' ? xor(bytes, key) : minusOne(bytes)));
      const da = json.da || {};
      return { kind: 'message', direction, ev: da.ev, data: da.da, ch: da.ch, svt: da.svt, namespace: packet.namespace, id: json.id };
    }
    if (direction === 'out' && name === 'q52') {
      if (!key) return { kind: 'error', direction, reason: 'a request before socket-info' };
      const json = JSON.parse(utf8.decode(xor(bytes, key)));
      const da = json.da || {};
      return { kind: 'message', direction, ev: da.ev, data: da.da, ch: null, svt: null, namespace: packet.namespace, id: json.id, ackId: packet.id };
    }
    return { kind: 'error', direction, reason: `a binary event named ${JSON.stringify(name)}` };
  };

  const fromPacket = (direction, packet, attachments) => {
    switch (packet.type) {
      case 0: return { kind: 'connect', direction, namespace: packet.namespace };
      case 1: return { kind: 'disconnect', direction, namespace: packet.namespace };
      case 3: case 6: return { kind: 'ack', direction, namespace: packet.namespace, id: packet.id };
      case 2: {
        const [name, argument] = Array.isArray(packet.data) ? packet.data : [];
        if (direction === 'in' && name === 'socket-info' && argument && typeof argument.sId === 'string') {
          key = keyOf(argument.sId);
          return { kind: 'socket-info', sessionId: argument.sId };
        }
        if (direction === 'in' && name === 'update-token' && argument && typeof argument.token === 'string' && argument.token !== '') {
          return { kind: 'event', direction, ev: name, data: argument, namespace: packet.namespace };
        }
        return { kind: 'error', direction, reason: `a text event named ${JSON.stringify(name)}` };
      }
      case 5: {
        const [name, argument] = Array.isArray(packet.data) ? packet.data : [];
        const index = placeholderIndex(argument);
        if (index < 0 || index >= attachments.length) return { kind: 'error', direction, reason: 'a binary event without its attachment' };
        return message(direction, packet, name, attachments[index]);
      }
      default: return { kind: 'error', direction, reason: `socket.io packet type ${packet.type}` };
    }
  };

  return {
    get key() { return key; },
    push(direction, payload) {
      if (direction !== 'in' && direction !== 'out') throw new Error(`direction must be in or out, not ${direction}`);
      try {
        if (typeof payload !== 'string') {
          const bytes = asBytes(payload);
          const waiting = pending[direction];
          if (!waiting || bytes[0] !== 4) return [{ kind: 'error', direction, reason: waiting ? 'a binary frame that is not a message' : 'a binary frame nobody waits for', frame: bytes.length }];
          waiting.attachments.push(bytes.subarray(1));
          if (waiting.attachments.length < waiting.packet.attachments) return [];
          pending[direction] = null;
          return [fromPacket(direction, waiting.packet, waiting.attachments)];
        }
        // Engine.io's own packets — open, close, ping, pong, upgrade, noop — carry no game message.
        if (payload !== '' && '012356'.includes(payload[0])) return [];
        if (payload[0] !== '4') return [{ kind: 'error', direction, reason: 'an engine.io packet of an unknown type', frame: payload.slice(0, 80) }];
        const packet = parsePacket(payload.slice(1));
        if (!packet) return [{ kind: 'error', direction, reason: 'a socket.io packet that does not parse', frame: payload.slice(0, 80) }];
        if (packet.attachments > 0) {
          pending[direction] = { packet, attachments: [] };
          return [];
        }
        return [fromPacket(direction, packet, [])];
      } catch (error) {
        return [{ kind: 'error', direction, reason: String(error && error.message || error) }];
      }
    },
  };
}
