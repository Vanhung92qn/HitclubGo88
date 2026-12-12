#!/usr/bin/env node
// Liêng on the gen-B clients (Go88, Hitclub): the label the CLIENT gives its own three cards, against the Sunwin corpus
// that our server matches (backend/tests/Games.Lieng.Tests/TestData/client-labels.txt, held by ClientLabelsTests).
//
//   node tools/lieng-diff/go88-labels.mjs --assets H:/out/go88_moi_PROJECT/assets [--corpus <file>] [--expect <n>]
//
// The gen-B client labels its hand when it turns it up (LiengController.flipAllCard) and draws the server's `rh` on the
// result (LiengScoreUI.setScore: 0-9 points, 10 "Anh", 11 "Lieng", 12 "Sap"). A hand the two label differently is a
// hand the player sees relabelled before their eyes. Every set of three cards (22,100) is asked in all six orders.
//
// What is the client's own code and what is written here:
//   the client's     GameCardSprite.decodeCard (scripts/T604/GameCardSprite.ts), and the scoring block of
//                    LiengController.flipAllCard from `var n = [];` up to `this.endFlipCard(t);`
//                    (subgames/lieng/scripts/T585/LiengController.ts) — both cut out of the restored sources and run in an
//                    empty context;
//   written here     the GAME / GameID values the decode compares with (GameDefine.ts, MessageCardGameHandler.ts) and the
//                    card objects the block reads (N, S, setTextureWithCode).
//
// Exit 1 when the client's text is not found, when a hand's label depends on the order of its cards, or when --expect is
// given and the number of sets that differ is not that number. Hitclub has the same files under other T### numbers;
// pass --sprite and --controller for its paths.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.Lieng.Tests/TestData/client-labels.txt');
const SETS = 22_100;
// GameDefine.ts (T063): GameID.LIENG = 5. MessageCardGameHandler.ts (T642), enum GAME: the values decodeCard compares with.
const GAME = { TIENLEN: 1, BINH: 4, LIENG: 5, POKER: 6, BLACK_JACK: 10, BACAY: 15, CATTE: 18 };
const GAME_ID = { LIENG: 5 };

function option(name, fallback) {
  const at = process.argv.indexOf(name);
  return at < 0 ? fallback : process.argv[at + 1];
}

const assets = option('--assets');
if (!assets) {
  console.error('usage: go88-labels.mjs --assets <client assets dir> [--sprite <path>] [--controller <path>] [--corpus <file>] [--expect <n>]');
  process.exit(2);
}
const spritePath = option('--sprite', path.join(assets, 'scripts/T604/GameCardSprite.ts'));
const controllerPath = option('--controller', path.join(assets, 'subgames/lieng/scripts/T585/LiengController.ts'));
const corpusPath = option('--corpus', DEFAULT_CORPUS);
const expect = option('--expect');

function fail(message) {
  console.error(`FAIL: ${message}`);
  process.exit(1);
}

// The `{…}` that opens after `from`, braces matched (the bodies hold no string with a brace).
function bodyAt(text, from) {
  const open = text.indexOf('{', from);
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    if (text[i] === '{') depth++;
    else if (text[i] === '}' && --depth === 0) return text.slice(open, i + 1);
  }
  return fail(`no end to the body at ${from}`);
}

const lineOf = (text, at) => text.slice(0, at).split('\n').length;
const sprite = fs.readFileSync(spritePath, 'utf8');
const controller = fs.readFileSync(controllerPath, 'utf8');

const decodeAt = sprite.indexOf('  decodeCard(t, e = -1) {');
if (decodeAt < 0) fail(`${spritePath} has no decodeCard(t, e = -1)`);
const decodeBody = bodyAt(sprite, decodeAt);

const flipAt = controller.indexOf('  flipAllCard(t) {');
const blockStart = flipAt < 0 ? -1 : controller.indexOf('var n = [];', flipAt);
const blockEnd = blockStart < 0 ? -1 : controller.indexOf('this.endFlipCard(t);', blockStart);
if (blockEnd < 0) fail(`${controllerPath} has no scoring block in flipAllCard`);
const block = controller.slice(blockStart, blockEnd);
console.log(`client: decodeCard ${path.basename(spritePath)}:${lineOf(sprite, decodeAt)}, scoring block ${path.basename(controllerPath)}:${lineOf(controller, blockStart)}-${lineOf(controller, blockEnd)}`);

const context = vm.createContext({ GAME, GameID: GAME_ID });
const makeCard = vm.runInContext(`(function () {
  return {
    N: 0, S: 0, serverCode: 0, gameID: -1,
    decodeCard: function (t, e) { if (e === undefined) e = -1; ${decodeBody.slice(1, -1)} },
    setTextureWithCode: function (t, e) { this.decodeCard(t, e); }
  };
})`, context);
const score = vm.runInContext(`(function (codes, makeCard) {
  var e, i, a, o;
  var self = { totalScore: 0, listCardNumbers: codes, listCardScripts: codes.map(function () { return makeCard(); }) };
  (function (t) { ${block} }).call(self, true);
  return self.totalScore;
})`, context);

// The corpus's letters: S "SÁP", L "LIÊNG", B "BỘ ĐỘI" (the gen-B "Anh"), 0-9 points.
const label = (s) => (s === 12 ? 'S' : s === 11 ? 'L' : s === 10 ? 'B' : Number.isInteger(s) && s >= 0 && s <= 9 ? String(s) : `?${s}`);
const FACES = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K'];
const SUITS = ['♠', '♣', '♦', '♥'];
const cardName = (code) => FACES[Math.floor(code / 4)] + SUITS[code % 4];
const ORDERS = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];

const corpus = new Map();
for (const line of fs.readFileSync(corpusPath, 'utf8').split('\n')) {
  if (!line.trim() || line.startsWith('#')) continue;
  const [a, b, c, l] = line.trim().split(' ');
  corpus.set(`${a} ${b} ${c}`, l);
}
if (corpus.size !== SETS) fail(`the corpus holds ${corpus.size} sets, not ${SETS}`);

// Hands known before the run: the machine must see them, or it looked at nothing.
const known = [[[0, 4, 8], 'L', 'A♠ 2♠ 3♠'], [[40, 41, 48], 'B', 'J♠ J♣ K♠'], [[0, 1, 2], 'S', 'A♠ A♣ A♦'], [[36, 37, 4], '2', '10♠ 10♣ 2♠']];
for (const [codes, want, name] of known) {
  const got = label(score(codes, makeCard));
  if (got !== want) fail(`${name}: the client says ${got}, expected ${want}`);
}

let sets = 0;
let orderSplits = 0;
const tally = {};
const differences = [];
for (let a = 0; a < 52; a++) {
  for (let b = a + 1; b < 52; b++) {
    for (let c = b + 1; c < 52; c++) {
      sets++;
      const set = [a, b, c];
      const labels = new Set(ORDERS.map((order) => label(score(order.map((k) => set[k]), makeCard))));
      if (labels.size !== 1) orderSplits++;
      const client = [...labels].join('/');
      tally[client] = (tally[client] ?? 0) + 1;
      const server = corpus.get(`${a} ${b} ${c}`);
      if (client !== server) differences.push({ set, client, server });
    }
  }
}

console.log(`sets ${sets}, hands ${sets * ORDERS.length}; labels that change with the order: ${orderSplits}`);
console.log(`client labels: ${JSON.stringify(tally)}`);
const byFaces = {};
for (const d of differences) {
  const faces = d.set.map((code) => FACES[Math.floor(code / 4)]).join('-');
  const key = `${faces}: client ${d.client}, server ${d.server}`;
  byFaces[key] = (byFaces[key] ?? 0) + 1;
}
console.log(`sets that differ: ${differences.length}`);
for (const [key, count] of Object.entries(byFaces)) console.log(`  ${count} × ${key}`);
for (const d of differences.slice(0, 4)) console.log(`  e.g. ${d.set.map(cardName).join(' ')} (codes ${d.set.join(' ')}): client ${d.client}, server ${d.server}`);

if (orderSplits !== 0) fail(`${orderSplits} sets get a label that depends on the order of their cards`);
if (expect !== undefined && differences.length !== Number(expect)) fail(`${differences.length} sets differ, expected ${expect}`);
console.log('OK');
