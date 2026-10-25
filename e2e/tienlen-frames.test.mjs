// node --test e2e/tienlen-frames.test.mjs
// The harness's reading of a Tiến Lên table's frames, in both codecs, against the SERVER's own golden frames: the tests
// of the backend pin each frame character for character in JSON and byte for byte in MessagePack
// (backend/tests/Platform.GameHost.Tests/{TienLenFramesTests,TableFramesTests}.cs — the bytes there are written out
// from the MessagePack specification, never produced by an encoder). They are read HERE where they are written: a frame
// the server changes is a frame this test reads anew, and a reader that no longer takes it says so.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { CMD, FrameError, decode, describe, encode, readDeal, readError, readJoin, readLeave, readMoney, readMove, readReady, readResult, readRoomFound,
  readSnapshot, readUserInfo, roomCommand } from './tienlen-frames.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const TESTS = path.join(here, '..', 'backend', 'tests', 'Platform.GameHost.Tests');

// FrameAssert.Golden("""<json>""", "<hex>" + "<hex>" …, <frame>): the text and the bytes of one frame.
const GOLDEN = /FrameAssert\.Golden\(\s*"""(.*?)""",\s*((?:"[0-9A-F-]*"\s*(?:\/\/[^\n]*)?\s*\+?\s*)+),/gs;
function goldenFrames(file) {
  const source = fs.readFileSync(path.join(TESTS, file), 'utf8');
  const frames = [...source.matchAll(GOLDEN)].map((found) => ({
    text: found[1],
    // The pieces of the bytes, without the comment beside each (a comment quotes the JSON the piece stands for).
    bytes: [...found[2].replace(/\/\/.*$/gm, '').matchAll(/"([0-9A-F-]*)"/g)].map((piece) => piece[1]).join('').split('-').map((byte) => parseInt(byte, 16)),
  }));
  // Every golden frame of the file, or the pattern above no longer reads the file.
  assert.equal(frames.length, (source.match(/FrameAssert\.Golden\(/g) ?? []).length, `${file}: golden frames read`);
  return frames;
}
const golden = [...goldenFrames('TienLenFramesTests.cs'), ...goldenFrames('TableFramesTests.cs')];
const bodies = (cmd) => golden.map((frame) => JSON.parse(frame.text)).filter((frame) => frame[0] === 5 && frame[1].cmd === cmd).map((frame) => frame[1]);
const refuses = (read, body, said) => assert.throws(() => read(body), (error) => error instanceof FrameError && said.test(error.message), JSON.stringify(body).slice(0, 120));

test('every golden frame of the server reads the same from its bytes and from its text', () => {
  assert.ok(golden.length >= 29, `${golden.length} golden frames`);
  for (const frame of golden) {
    const fromText = decode(frame.text);
    assert.deepEqual(decode(frame.bytes), fromText, frame.text);
    assert.deepEqual(decode(Buffer.from(frame.bytes)), fromText, frame.text);
    assert.deepEqual(decode(new Uint8Array(frame.bytes).buffer), fromText, frame.text);
    // And the harness's own writer makes the server's bytes of the same frame: one way to write an integer, a string, a map.
    assert.deepEqual(encode(fromText, 'msgpack'), frame.bytes, frame.text);
  }
  for (const cmd of [CMD.DEAL, CMD.MOVE, CMD.RESULT, CMD.SNAPSHOT, CMD.READY, CMD.ERROR, CMD.USER_INFO, CMD.FIND_ROOM]) assert.ok(bodies(cmd).length > 0, `a golden ${cmd}`);
});

test('what is no frame reads as null', () => {
  for (const payload of ['', 'not json', '{"cmd":5}', '5', [0xc1], [0x92, 0x05]]) assert.equal(decode(payload), null, JSON.stringify(payload));
});

test('what a player sends at a table, in both codecs', () => {
  const frame = roomCommand(48211, { cmd: CMD.PLAY, cs: [20, 21] });
  assert.equal(encode(frame, 'json'), '[5,"Simms",48211,{"cmd":253,"cs":[20,21]}]');
  // 94 | 05 | A5 "Simms" | CD BC 53 (48211) | 82 | A3 "cmd" CC FD (253) | A2 "cs" 92 14 15 — written out by hand.
  assert.deepEqual(encode(frame, 'msgpack'), [0x94, 0x05, 0xa5, 0x53, 0x69, 0x6d, 0x6d, 0x73, 0xcd, 0xbc, 0x53, 0x82, 0xa3, 0x63, 0x6d, 0x64, 0xcc, 0xfd, 0xa2, 0x63, 0x73, 0x92, 0x14, 0x15]);
  assert.deepEqual(decode(encode(frame, 'msgpack')), frame);
  assert.deepEqual(describe(frame, 'sent'), { type: 5, cmd: 253, body: { cmd: 253, cs: [20, 21] } });
  assert.deepEqual(describe([5, { cmd: 251, fP: {}, tP: {} }], 'received').cmd, 251);
  assert.deepEqual(describe([3, true, 0, 48211, ''], 'received'), { type: 3, cmd: null, body: null });
  assert.throws(() => encode(frame, 'xml'));
});

test('250: the hand of thirteen, who plays first, who was dealt in', () => {
  const [deal] = bodies(CMD.DEAL);
  assert.deepEqual(readDeal(deal), { cards: [8, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 3, 4], first: '1002', dealt: ['1001', '1002'] });
  refuses(readDeal, { ...deal, cs: deal.cs.slice(0, 12) }, /cs has 12 cards, not 13/);
  refuses(readDeal, { ...deal, cs: [...deal.cs.slice(0, 12), 8] }, /a card twice/);
  refuses(readDeal, { ...deal, cs: [...deal.cs.slice(0, 12), 52] }, /52, which is no card/);
  refuses(readDeal, { ...deal, tP: { uid: '1003' } }, /1003 was not dealt in/);
  refuses(readDeal, { ...deal, lpi: ['1002'] }, /lpi/);
  refuses(readDeal, { ...deal, lpi: [1001, 1002] }, /not a uid/);
});

test('251: a play names its cards, a pass has none, and only a play carries a chop amount', () => {
  const [play, pass, chop] = bodies(CMD.MOVE);
  assert.deepEqual(readMove(play), { uid: '1001', pass: false, cards: [20, 21], chop: null, next: '1002' });
  assert.deepEqual(readMove(pass), { uid: '1002', pass: true, next: '1001' });
  assert.deepEqual(readMove(chop), { uid: '1003', pass: false, cards: [16, 17, 18, 19], chop: 6000, next: '1001' });
  // A pass told as "a play of no cards": the client counts passes by pS 2 alone (HOP-DONG-TIEN-LEN §6.3).
  refuses(readMove, { cmd: 251, fP: { uid: '1002', pS: 1, dCs: [] }, tP: { uid: '1001' } }, /a play \(pS 1\) of no cards/);
  refuses(readMove, { cmd: 251, fP: { uid: '1002', pS: 2, dCs: [] }, tP: { uid: '1001' } }, /a pass \(pS 2\) carries dCs/);
  refuses(readMove, { cmd: 251, fP: { uid: '1002', pS: 2, mX: 3000 }, tP: { uid: '1001' } }, /a pass \(pS 2\) carries mX/);
  refuses(readMove, { cmd: 251, fP: { uid: '1002', pS: 3 }, tP: { uid: '1001' } }, /neither 1 \(a play\) nor 2 \(a pass\)/);
  refuses(readMove, { ...chop, fP: { ...chop.fP, mX: 0 } }, /fP.mX is not a whole number of 1 or more/);
  refuses(readMove, { ...chop, fP: { ...chop.fP, rfu: 1 } }, /fP.rfu is never sent/);
  refuses(readMove, { cmd: 251, fP: { uid: '1002', pS: 1, dCs: [20] } }, /tP is not an object/);
});

test('252: a round played out has the seat that went out as fP; a hand that won at the deal has thirteen cards a row', () => {
  const results = bodies(CMD.RESULT);
  const played = readResult(results[0]);
  assert.deepEqual(played, { instantWin: false, winner: { uid: '1002', lastPlay: [43], money: 306860, net: 6860 },
    rows: [{ uid: '1001', money: 493000, net: -7000, cards: [8, 12, 17, 22, 27, 32, 37] }] });
  const won = readResult(results.find((body) => body.fP === undefined));
  assert.equal(won.instantWin, true);
  assert.deepEqual(won.rows.map((row) => [row.uid, row.net, row.cards.length, row.kind]), [['1001', -26000, 13, null], ['1002', 25480, 13, 2]]);
  // A net of either sign in any row (a winner chopped, a loser that chopped).
  for (const body of results) readResult(body);
  assert.ok(results.some((body) => body.fP && body.fP.mX < 0));
  // The result of a round played out that LOST its fP is neither: the client would deal the row's cards again.
  const { fP, ...lost } = results[0];
  assert.ok(fP);
  refuses(readResult, lost, /no fP, and one row/);
  const four = results.find((body) => body.fP && body.ps.length >= 2);
  refuses(readResult, { cmd: 252, ps: four.ps }, /no fP, and the row of \d+ has \d+ cards: neither a round played out \(its fP is missing\)/);
  refuses(readResult, { ...results[0], ps: [...results[0].ps, { uid: '1002', m: 1, mX: 1, cs: [9] }] }, /has a row in ps as well/);
  refuses(readResult, { ...results[0], sm: 1 }, /sm is never sent/);
  const instant = results.find((body) => body.fP === undefined);
  refuses(readResult, { ...instant, ps: instant.ps.map(({ whR, ...row }) => row) }, /0 rows carry whR/);
  refuses(readResult, { ...instant, ps: instant.ps.map((row) => ({ ...row, whR: 2 })) }, /2 rows carry whR/);
});

test('202: a table waiting, a seat that watches, and a round to resume — with ONE hand, in the row of its receiver', () => {
  const snapshots = bodies(CMD.SNAPSHOT);
  const waiting = readSnapshot(snapshots.find((body) => body.gS === 1));
  assert.deepEqual([waiting.stake, waiting.playing, waiting.seats, waiting.resultMs, waiting.resume, waiting.onTable], [1000, false, 2, 5000, false, null]);
  assert.deepEqual(waiting.players.map((p) => [p.uid, p.sit, p.owner, p.ready, p.status, p.cardsLeft, p.cards]),
    [['1001', 0, true, false, null, null, null], ['1002', 1, false, true, null, null, null]]);
  const watching = readSnapshot(snapshots.find((body) => body.gS === 3 && body.re === undefined));
  assert.deepEqual([watching.playing, watching.resume], [true, false]);
  const resumed = snapshots.find((body) => body.re === 1);
  const round = readSnapshot(resumed);
  assert.deepEqual([round.playing, round.resume, round.turnMsLeft, round.onTable], [true, true, 14500, [20, 21]]);
  assert.deepEqual(round.players.map((p) => [p.uid, p.status, p.cardsLeft, p.cards]), [['1001', 2, 11, null], ['1002', 3, 4, [9, 30, 43, 5]], ['1003', 1, 9, null], ['1004', 0, 0, null]]);
  refuses(readSnapshot, { ...resumed, ps: resumed.ps.map((row) => ({ ...row, cs: [9] })) }, /carries ONE hand, not 4/);
  refuses(readSnapshot, { ...resumed, gS: 1 }, /re: 1 on a table where no round is on/);
  const waitingBody = snapshots.find((body) => body.gS === 1);
  refuses(readSnapshot, { ...waitingBody, ps: waitingBody.ps.map((row) => ({ ...row, pS: 0, rmC: 0 })) }, /carries pS, rmC or cs and the snapshot resumes nothing/);
  refuses(readSnapshot, { ...waitingBody, gS: 2 }, /gS is 2/);
  refuses(readSnapshot, { ...waitingBody, ps: waitingBody.ps.map((row) => ({ ...row, C: false })) }, /0 rows own the table/);
  refuses(readSnapshot, { ...waitingBody, tfeg: undefined }, /tfeg/);
});

test('cmd 5, cmd 1, cmd 100, cmd 310, cmd 313 and the answers of a room', () => {
  assert.equal(readReady(bodies(CMD.READY)[0]), '1002');
  refuses(readReady, { cmd: 5 }, /uid is not a uid/);
  assert.equal(readError(bodies(CMD.ERROR)[0]), 'x');
  refuses(readError, { cmd: 1 }, /mgs is not a string/);
  const info = readUserInfo(bodies(CMD.USER_INFO)[0]);
  assert.deepEqual(info, { gold: 400000, safe: 25, id: 1002, uid: '1002', name: 'player02', lastRoom: { rid: 48211, sid: 2, gid: 1 } });
  const { lr, ...lobby } = bodies(CMD.USER_INFO)[0];
  assert.ok(lr);
  assert.equal(readUserInfo(lobby).lastRoom, null);
  refuses(readUserInfo, { ...lobby, lg: lr }, /lg is never sent/);
  assert.deepEqual(readMoney({ cmd: 310, As: { gold: 9_900_000, safe: 0 } }), { gold: 9_900_000, safe: 0 });
  refuses(readMoney, { cmd: 310 }, /As is not an object/);
  assert.deepEqual(readRoomFound(bodies(CMD.FIND_ROOM)[0]), { message: null, room: { rid: 2000001002, sid: 2, gid: 1, stake: 1000, seats: 4 } });
  assert.deepEqual(readRoomFound({ cmd: 313, mgs: 'Mức cược này chưa mở.' }), { room: null, message: 'Mức cược này chưa mở.' });
  refuses(readRoomFound, { cmd: 313 }, /neither ri nor words/);
  refuses(readRoomFound, { cmd: 313, ri: { rid: 1, sid: 1, gid: '1', b: 1000, Mu: 2 } }, /ri.gid is not a number/);
  assert.deepEqual(readJoin([3, true, 0, 48211, '']), { ok: true, rid: 48211, text: '' });
  assert.throws(() => readJoin([3, true, 0, 48211]), FrameError);
  assert.deepEqual(readLeave([4, true, 0, 0, 0, '']), { ok: true, reason: 0, text: '' });
  assert.throws(() => readLeave([4, true, 0, 0, 0]), FrameError);
  // A reader takes its own command and no other.
  refuses(readDeal, bodies(CMD.MOVE)[0], /not a 250/);
});
