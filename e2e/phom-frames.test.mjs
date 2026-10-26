// node --test e2e/phom-frames.test.mjs — the readers against frames written the way docs/HOP-DONG-PHOM.md spells them, and
// against each wrong field the contract names. At the plug-in step these become the server's golden frames.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { decode, encode } from './tienlen-frames.mjs';
import { CMD, FrameError, readDeal, readDraw, readEat, readError, readLay, readPhomSnapshot, readResult, readSend, readTurn,
  refuseReadyCountdown } from './phom-frames.mjs';

const refused = (read, body, text) => assert.throws(() => read(body), (e) => e instanceof FrameError && e.message.includes(text));

test('850: nine or ten cards of one\'s own, the first seat, the seats dealt in, and the flag of a dealt win — no money', () => {
  const deal = { cmd: CMD.DEAL, cs: [0, 4, 8, 27, 29, 34, 41, 47, 50, 17], tP: { uid: '1001' }, lpi: ['1001', '1002'], cfl: false };
  assert.deepEqual(readDeal(deal), { hand: deal.cs, first: '1001', dealt: ['1001', '1002'], mayDeclare: false });
  refused(readDeal, { ...deal, cs: deal.cs.slice(0, 8) }, 'cs has 8 cards');
  refused(readDeal, { ...deal, tP: { uid: '1003' } }, 'not the first seat');
  refused(readDeal, { ...deal, cfl: 1 }, 'cfl is not a boolean');
  refused(readDeal, { ...deal, ps: [] }, 'no money with the deal');
});

test('every golden frame of the server reads the same from its bytes and from its text, and each reader takes it', () => {
  // backend/tests/Platform.GameHost.Tests/PhomFramesTests.cs pins each frame character for character in JSON and byte for
  // byte in MessagePack, the bytes written from the specification. Read HERE where they are written.
  const source = fs.readFileSync(path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'backend', 'tests', 'Platform.GameHost.Tests', 'PhomFramesTests.cs'), 'utf8');
  const golden = [...source.matchAll(/FrameAssert\.Golden\(\s*"""(.*?)""",\s*((?:"[0-9A-F-]*",?\s*(?:\/\/[^\n]*)?\s*\+?\s*)+)/gs)].map((found) => ({
    text: found[1],
    bytes: [...found[2].replace(/\/\/.*$/gm, '').matchAll(/"([0-9A-F-]*)"/g)].map((piece) => piece[1]).join('').split('-').map((byte) => parseInt(byte, 16)),
  }));
  assert.equal(golden.length, (source.match(/FrameAssert\.Golden\(/g) ?? []).length, 'every golden frame read');
  assert.ok(golden.length >= 13, `${golden.length} golden frames`);

  const readers = { [CMD.DEAL]: readDeal, [CMD.TURN]: readTurn, [CMD.DRAW]: readDraw, [CMD.EAT]: readEat, [CMD.LAY]: readLay, [CMD.SEND]: readSend,
    [CMD.RESULT]: readResult, [CMD.ERROR]: readError, [CMD.SNAPSHOT]: readPhomSnapshot };
  const seen = new Set();
  for (const frame of golden) {
    const fromText = decode(frame.text);
    assert.deepEqual(decode(frame.bytes), fromText, frame.text);
    assert.deepEqual(encode(fromText, 'msgpack'), frame.bytes, frame.text);
    const read = readers[fromText[1].cmd];
    assert.ok(read, `no reader for ${fromText[1].cmd}`);
    assert.doesNotThrow(() => read(fromText[1]), frame.text);
    seen.add(fromText[1].cmd);
  }

  assert.deepEqual([...seen].sort((a, b) => a - b), [CMD.ERROR, CMD.SNAPSHOT, CMD.DEAL, CMD.TURN, CMD.DRAW, CMD.EAT, CMD.LAY, CMD.RESULT, CMD.SEND]);
});

test('851: the discard is ONE number — a list would be read as A♠ — and the eat button only when said', () => {
  assert.deepEqual(readTurn({ cmd: 851, fP: { uid: '1001', dCs: 50 }, tP: { uid: '1002' }, ssc: true }), { discarder: '1001', card: 50, next: '1002', mayEat: true });
  assert.equal(readTurn({ cmd: 851, fP: { uid: '1001', dCs: 50 }, tP: { uid: '1002' } }).mayEat, null);
  refused(readTurn, { cmd: 851, fP: { uid: '1001', dCs: [50] }, tP: { uid: '1002' } }, 'not ONE card');
});

test('852: the card to the drawer alone, and "móm"', () => {
  assert.deepEqual(readDraw({ cmd: 852, uid: '1002', cs: 39, mom: false }), { uid: '1002', card: 39, noMeld: false });
  assert.deepEqual(readDraw({ cmd: 852, uid: '1002', mom: true }), { uid: '1002', card: null, noMeld: true });
});

test('853: who ate whose card, for how much, the final card — and never a moved card', () => {
  const eat = { cmd: 853, fP: { uid: '1002', puid: '1001', mX: 4_000 }, cs: 44, ic: true };
  assert.deepEqual(readEat(eat), { eater: '1002', victim: '1001', amount: 4_000, card: 44, final: true });
  refused(readEat, { ...eat, cmc: 12 }, 'no card is moved');
  refused(readEat, { ...eat, fP: { uid: '1002', puid: '1002', mX: 1_000 } }, 'its own discard');
});

test('854 and 856: melds with their numbers, sends one card each', () => {
  assert.deepEqual(readLay({ cmd: 854, uid: '1002', mes: [{ meid: 1, cs: [36, 40, 44] }, { meid: 2, cs: [48, 49, 50] }] }).melds.map((m) => m.id), [1, 2]);
  refused(readLay, { cmd: 854, uid: '1002', mes: [{ cs: [36, 40, 44] }] }, 'without its meid');
  assert.deepEqual(readSend({ cmd: 856, uid: '1001', aMs: [{ meid: 1, cs: 19 }] }).sends, [{ meld: 1, card: 19 }]);
  refused(readSend, { cmd: 856, uid: '1001', aMs: [{ meid: 1, cs: [19] }] }, 'not ONE card');
});

test('855: a declaration or the last discard, then every seat\'s net, place, money, points and cards', () => {
  const seats = [{ uid: '1001', mX: -6_000, fT: 2, m: 494_000, pt: 47, cs: [27, 26, 29, 34, 41, 17] }, { uid: '1002', mX: 5_980, fT: 11, m: 305_980, pt: 13, cs: [22, 7, 18] }];
  const played = readResult({ cmd: 855, fP: { uid: '1001', pS: 4, cs: 47 }, ps: seats });
  assert.deepEqual(played.last, { uid: '1001', kind: 'discard', card: 47 });
  assert.deepEqual(played.seats.map((s) => [s.net, s.place]), [[-6_000, 2], [5_980, 11]]);
  assert.equal(readResult({ cmd: 855, fP: { uid: '1001', pS: 6, lCs: [] }, ps: seats }).last.kind, 'win');
  refused(readResult, { cmd: 855, fP: { uid: '1001', pS: 3, cs: 47 }, ps: seats }, 'fP.pS is 3');
  refused(readResult, { cmd: 855, fP: { uid: '1001', pS: 4, cs: 47 }, ps: [{ ...seats[0], fT: 13 }, seats[1]] }, 'fT is 13');
});

test('cmd 1: the client\'s words for 400 to 406, the server\'s for the rest — and 204 never', () => {
  assert.deepEqual(readError({ cmd: 1, c: 406 }), { code: 406, words: 'Phải hạ trước khi đánh bài!' });
  assert.equal(readError({ cmd: 1, c: 1, mgs: 'Chưa tới lượt bạn.' }).words, 'Chưa tới lượt bạn.');
  refused(readError, { cmd: 1, c: 1 }, 'no words');
  refused(refuseReadyCountdown, { cmd: 204 }, 'never sends 204');
  assert.equal(refuseReadyCountdown({ cmd: 5, uid: '1001' }), undefined);
});

test('202: a resume snapshot\'s turn, stock, melds, and every seat\'s discards and eaten cards', () => {
  const snapshot = { cmd: 202, gS: 3, re: 1, cP: '1002', ns: 3, mes: [{ uid: '1002', meid: 1, cs: [48, 49, 50] }],
    ps: [{ uid: '1001', pi: true, dCs: [38, 14], sCs: [], rmC: 9 }, { uid: '1002', pi: true, dCs: [13, 22, 43], sCs: [44], cs: [44, 36, 40] }] };
  const read = readPhomSnapshot(snapshot);
  assert.equal(read.turn, '1002');
  assert.deepEqual(read.rows[1002], { playing: true, discards: [13, 22, 43], eaten: [44], cardsLeft: null });
  assert.equal(readPhomSnapshot({ ...snapshot, re: undefined, gS: 1 }), null);
  refused(readPhomSnapshot, { ...snapshot, ps: [{ ...snapshot.ps[0], dCs: [1, 2, 3, 5, 6] }, snapshot.ps[1]] }, 'dCs has 5 cards');
});
