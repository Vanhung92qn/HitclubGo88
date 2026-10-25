// Tests of taixiu-frames.mjs: `node --test e2e/taixiu-frames.test.mjs`. The MessagePack frames are built here by a small
// encoder of this file's own — maps, arrays, strings, booleans and non-negative integers in their shortest form, as the
// server writes them (backend/src/Platform.Protocol/WireCodec.cs) — so that the tools are checked against bytes they did
// not produce. A mutation of the self-test that rewrites nothing proves nothing: each rewrite is checked by decoding.
import assert from 'node:assert/strict';
import test from 'node:test';
import { frameTools } from './taixiu-frames.mjs';

const tools = frameTools();

function encode(value) {
  if (value === true) return [0xc3];
  if (value === false) return [0xc2];
  if (typeof value === 'number') {
    if (value < 0x80) return [value];
    if (value < 0x100) return [0xcc, value];
    if (value < 0x10000) return [0xcd, value >> 8, value & 0xff];
    if (value < 0x100000000) return [0xce, ...[24, 16, 8, 0].map((s) => (value / 2 ** s) & 0xff)];
    return [0xcf, ...[56, 48, 40, 32, 24, 16, 8, 0].map((s) => Math.floor(value / 2 ** s) % 256)];
  }
  if (typeof value === 'string') {
    const text = [...Buffer.from(value, 'utf8')];
    return text.length < 32 ? [0xa0 | text.length, ...text] : [0xd9, text.length, ...text];
  }
  if (Array.isArray(value)) return [0x90 | value.length, ...value.flatMap(encode)];
  const entries = Object.entries(value);
  return [0x80 | entries.length, ...entries.flatMap(([k, v]) => [...encode(k), ...encode(v)])];
}

// Decodes what encode writes: enough to read a rewritten frame back.
function decode(bytes) {
  let at = 0;
  const read = () => {
    const t = bytes[at++];
    if (t < 0x80) return t;
    if (t === 0xc2) return false;
    if (t === 0xc3) return true;
    const unsigned = { 0xcc: 1, 0xcd: 2, 0xce: 4, 0xcf: 8 }[t];
    if (unsigned) {
      let value = 0;
      for (let i = 0; i < unsigned; i++) value = value * 256 + bytes[at++];
      return value;
    }
    if ((t & 0xe0) === 0xa0 || t === 0xd9) {
      const length = t === 0xd9 ? bytes[at++] : t & 0x1f;
      const text = Buffer.from(bytes.slice(at, at + length)).toString('utf8');
      at += length;
      return text;
    }
    if ((t & 0xf0) === 0x90) return Array.from({ length: t & 0x0f }, read);
    if ((t & 0xf0) === 0x80) return Object.fromEntries(Array.from({ length: t & 0x0f }, () => [read(), read()]));
    throw new Error(`unknown type 0x${t.toString(16)} at ${at - 1}`);
  };
  return read();
}

const binary = (frame) => new Uint8Array(encode(frame)).buffer;
const json = (frame) => JSON.stringify(frame);
const read = (data) => (typeof data === 'string' ? JSON.parse(data) : decode(new Uint8Array(data)));

const SNAPSHOT = [5, { cmd: 1005, sid: 1201, gS: 3, rmT: 9000, tFB: 50000, tFP: 15000,
  htr: [{ sid: 1200, d1: 1, d2: 2, d3: 6 }, { sid: 1201, d1: 3, d2: 4, d3: 5 }],
  gi: [{ aid: 1, B: { tB: 1940000, tU: 16 }, S: { tB: 2500000, tU: 18 } }], cH: [{ fu: 'player01', mgs: 'gS' }] }];
const MONEY = [5, { cmd: 1004, G: 0, GX: 99000, gR: 0, gB: 50000, gBB: 50000 }];
const DICE = [5, { cmd: 1003, d1: 2, d2: 5, d3: 6 }];
const DETAIL = [5, { cmd: 1007, ended: true, sid: 1201, d1: 2, d2: 5, d3: 6, st: 1791000000000,
  bs: [{ rf: 0, b: 20000, dn: 'e2ex000000001', eid: 2, crt: 1791000001000 }, { rf: 10000, b: 30000, dn: 'e2ex000000002', eid: 1, crt: 1791000002000 }] }];
const NOT_ENDED = [5, { cmd: 1007, ended: false }];
const HISTORY = [5, { cmd: 1009, aid: 1, items: [{ sid: 1201, eid: 1, d1: 2, d2: 5, d3: 6, b: 61000, rf: 0, po: 120780, crt: 1791000001000 }] }];
const BET = [6, 'MiniGame', 'taixiuPlugin', { cmd: 1000, b: 60000, aid: 1, sid: 1201, eid: 1 }];

for (const [codec, wire] of [['json', json], ['msgpack', binary]]) {
  test(`${codec}: the cmd of a frame, received or sent; none in a frame without one`, () => {
    assert.equal(tools.cmdOf(wire(SNAPSHOT)), 1005);
    assert.equal(tools.cmdOf(wire(MONEY)), 1004);
    assert.equal(tools.cmdOf(wire(BET)), 1000);
    assert.equal(tools.cmdOf(wire([5, { cmd: 1, mgs: 'Đã hết thời gian đặt cược.' }])), 1);
    assert.equal(tools.cmdOf(wire([1, true])), null);
    assert.equal(tools.cmdOf(wire([7, 'Simms', 12, 0])), null);
  });

  test(`${codec}: an integer is rewritten in place and nothing else moves`, () => {
    const dearer = tools.setInt(wire(MONEY), 'GX', (n) => n + 1);
    assert.deepEqual(read(dearer), [5, { ...MONEY[1], GX: 99001 }]);
    const matched = tools.setInt(wire(MONEY), 'gBB', (n) => n + 1);
    assert.deepEqual(read(matched), [5, { ...MONEY[1], gBB: 50001 }]);
    // The loser's 1004: GX 0, one byte in MessagePack.
    assert.deepEqual(read(tools.setInt(wire([5, { cmd: 1004, G: 0, GX: 0, gR: 0, gB: 50000, gBB: 50000 }]), 'GX', (n) => n + 1))[1].GX, 1);
    let dice = wire(DICE);
    for (const key of ['d1', 'd2', 'd3']) dice = tools.setInt(dice, key, (d) => 7 - d);
    assert.deepEqual(read(dice), [5, { cmd: 1003, d1: 5, d2: 2, d3: 1 }]);
  });

  test(`${codec}: the snapshot's phase is the frame's own gS, not a chat line that reads "gS"`, () => {
    const waiting = tools.setInt(wire(SNAPSHOT), 'gS', () => 1);
    assert.deepEqual(read(waiting), [5, { ...SNAPSHOT[1], gS: 1 }]);
    assert.equal(tools.intOf(wire(SNAPSHOT), 'gS'), 3);
    assert.equal(tools.intOf(waiting, 'gS'), 1);
  });

  test(`${codec}: the first row's refund and payout are reached, the rows after it left alone`, () => {
    const detail = read(tools.setInt(wire(DETAIL), 'rf', (n) => n + 1));
    assert.deepEqual(detail[1].bs.map((row) => row.rf), [1, 10000]);
    assert.equal(detail[1].st, 1791000000000);
    const history = read(tools.setInt(wire(HISTORY), 'po', (n) => n + 1));
    assert.equal(history[1].items[0].po, 120781);
    assert.equal(history[1].items[0].crt, 1791000001000);
  });

  test(`${codec}: a frame without the key, or a value that does not fit, comes back itself`, () => {
    const money = wire(MONEY);
    assert.equal(tools.setInt(money, 'po', (n) => n + 1), money);
    assert.equal(tools.setInt(money, 'GX', (n) => n), money);
    assert.equal(tools.setInt(money, 'GX', () => -1), money);
    assert.equal(tools.intOf(money, 'po'), null);
  });

  test(`${codec}: a session detail that says "not ended" is told from one that ended`, () => {
    assert.equal(tools.isFalse(wire(NOT_ENDED), 'ended'), true);
    assert.equal(tools.isFalse(wire(DETAIL), 'ended'), false);
    assert.equal(tools.isFalse(wire(MONEY), 'ended'), false);
  });
}

test('msgpack: a rewrite keeps the frame\'s length, and a value past the integer\'s width is refused', () => {
  const dice = binary(DICE);
  assert.equal(tools.setInt(dice, 'd1', () => 200), dice);            // a fixint holds 0..127
  const money = binary(MONEY);
  assert.equal(tools.setInt(money, 'gBB', () => 70000), money);       // 50,000 is a uint16
  assert.equal(tools.setInt(money, 'GX', (n) => n + 1).byteLength, money.byteLength);
  // A typed array over a larger buffer, as a socket library may hand one over.
  const padded = new Uint8Array([0, 0, ...encode(MONEY), 0]);
  const view = new Uint8Array(padded.buffer, 2, padded.length - 3);
  assert.deepEqual(decode(new Uint8Array(tools.setInt(view, 'GX', (n) => n + 1)))[1].GX, 99001);
  assert.equal(tools.cmdOf(view), 1004);
  assert.equal(tools.cmdOf(Buffer.from(encode(SNAPSHOT))), 1005);
});

test('frameTools reads nothing outside its own body: its source alone rebuilds it (the page gets it by source)', () => {
  const rebuilt = new Function(`return (${frameTools.toString()})();`)();
  assert.equal(rebuilt.cmdOf(binary(SNAPSHOT)), 1005);
  assert.equal(rebuilt.intOf(json(MONEY), 'GX'), 99000);
});
