#!/usr/bin/env node
// Mậu Binh and Xì Tố on the gen-B clients (Go88, Hitclub): what the CLIENT says of its own cards, against what our server
// says of the same cards.
//
//   node tools/maubinh-diff/go88-labels.mjs --assets H:/out/go88_moi_PROJECT/assets --sunwin C:/SourceCode/Client/_reference_original_js
//       [--checkcard <path>] [--sprite <path>] [--xito <path>] [--controller <path>] [--expect-marks <n>] [--expect-labels <n>]
//       [--expect-fouls <n>] [--expect-hands <n>] [--expect-naturals <n>] [--expect-xito <n>] [--freeze]
//
// The gen-B client scores rows itself, with one shared class (MauBinhCheckCard, scripts/T071): the label over each Mậu Binh
// row and "Binh lủng" while the player arranges (MauBinhController.updateTextBinh), the BÁO BINH button and its words
// (getMarkMauBinh), the effect when rows are compared (soChi), and the label Xì Tố puts on the player's own cards after each
// card dealt (XiToController, the block after `n.isMine()`). A row the client and the server score differently is a label
// that contradicts the result, a hand the client calls sound and the server pays as fouled, a button the server refuses.
//
// The server side: Games.MauBinh scores rows, decides "Binh lủng" and Mậu Binh with ClientRules, a transcription of the
// Sunwin client's rule code that Games.MauBinh.Tests.ClientOracleTests holds to the frozen verdicts of that code
// (TestData/client-oracle.json, client-naturals.txt, made by maubinh-diff.mjs). This machine runs that same Sunwin code
// (client-rules.mjs) and first proves it IS the frozen code: the module hashes and the digest of every row's score must
// equal the frozen ones. Games.XiTo labels hands with Hand.Label, held to the Sunwin corpus
// (Games.XiTo.Tests/TestData/client-labels.txt, every five of the 32 cards) by ClientLabelsTests; hands of two to four
// cards are not in that corpus and are judged by the server's grouping rule, transcribed below (Hand.cs:135-150).
//
// What is the client's own code and what is written here:
//   the client's     MauBinhCheckCard.ts whole (no imports; `export default` dropped), GameCardSprite.decodeCard
//                    (scripts/T604), and the Xì Tố label block of XiToController.ts from `var T = MauBinhCheckCard…` up to
//                    `if (!StringUtil.isNullOrEmpty(E))` — all cut out of the restored sources, run in empty contexts;
//   written here     the GAME / GameID values decodeCard compares with (MessageCardGameHandler.ts, GameDefine.ts); the way
//                    updateTextBinh calls the class (MauBinhController.ts:781-828: t = cards 0-2, e = 3-7, i = 8-12;
//                    getMarkMauBinh first, then the "Binh lủng" test); the server's verdicts as Arrangement.IsFouled and
//                    Naturals take them (`!(sosanhChi2vsChi1(middle, front) >= 0 && sosanhChi3vsChi2(back, middle) >= 0)`).
//
// What is measured:
//   1. every row: the 2,598,960 five-card and 22,100 three-card sets, the client's getMark against the server's score
//      (five-card rows in two orders, three-card rows in all six), and the words getTextOfListCard prints against the
//      server's RowKind;
//   2. "Binh lủng" on every pair of row SHAPES (ranks, and for five different ranks whether one suit) that fit in one deck:
//      the three-card row against the middle and the middle against the "Chi 1" row. Where both sides' scores differ in
//      the same direction both decide by score; every other pair is asked of both codes;
//   3. whole hands: the 33,600 hands of client-naturals.txt (naturals, near misses, random) against their frozen verdicts,
//      and 300,000 shuffled plus 300,000 nearly sorted hands of a seeded stream against the Sunwin code live;
//   4. Xì Tố: every set of two to five of the 32 cards, the client's label against the server's.
//
// Exit 1 when the client's text is not found, a known hand is labelled otherwise, a label depends on the order of the
// cards, the Sunwin code is not the frozen one, or an --expect count is not met. Hitclub has the same files under other
// T### numbers: --xito subgames/xito/scripts/T772/XiToController.ts.
//
// --freeze: after every check passed, writes the Go88 client's own "Binh lủng" verdicts into
// backend/tests/Games.MauBinh.Tests/TestData/go88-fouls.json, which Games.MauBinh.Tests.Go88ClientOracleTests holds the
// Go88 version (ScaledScoopsRules.IsFouled) to — CI has neither the client nor Node:
//   - every pair of row shapes that fits in one deck, the three-card row under the middle and the middle under "Chi 1"
//     (a byte each, 1 = "Binh lủng"), as a SHA-256 and a histogram, and the pairs where Go88 and Sunwin part, by group;
//   - the hands of section 3 (client-naturals.txt, then the seeded streams), a byte each: the Mậu Binh the client sees
//     (0, 10 … 16 → 0 … 7) × 2, plus 1 when it says "Binh lủng" (computed whatever the Mậu Binh, as updateTextBinh would).
// Freeze from Go88: the file names the hashes of the two client files it was made from.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

import { loadClientRules } from './client-rules.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const MAUBINH_DATA = path.resolve(HERE, '../../backend/tests/Games.MauBinh.Tests/TestData');
const XITO_CORPUS = path.resolve(HERE, '../../backend/tests/Games.XiTo.Tests/TestData/client-labels.txt');
// MessageCardGameHandler.ts (T642) `enum GAME`: the values decodeCard compares with. GameDefine.ts (T063): XITO = 7.
const GAME = { TIENLEN: 1, BINH: 4, LIENG: 5, POKER: 6, BLACK_JACK: 10, BACAY: 15, CATTE: 18 };
const GAME_ID = { BINH: 4, XITO: 7 };

function option(name, fallback) {
  const at = process.argv.indexOf(name);
  return at < 0 ? fallback : process.argv[at + 1];
}

function fail(message) {
  console.error(`FAIL: ${message}`);
  process.exit(1);
}

const assets = option('--assets');
const sunwin = option('--sunwin');
if (!assets || !sunwin) {
  console.error('usage: go88-labels.mjs --assets <gen-B client assets dir> --sunwin <dir with the Sunwin binh.js and base.js> [options]');
  process.exit(2);
}
// Relative paths are under --assets.
const checkCardPath = path.resolve(assets, option('--checkcard', 'scripts/T071/MauBinhCheckCard.ts'));
const spritePath = path.resolve(assets, option('--sprite', 'scripts/T604/GameCardSprite.ts'));
const xitoPath = path.resolve(assets, option('--xito', 'subgames/xito/scripts/T771/XiToController.ts'));
const controllerPath = path.resolve(assets, option('--controller', 'subgames/maubinh/scripts/T598/MauBinhController.ts'));

const sha256 = (data) => crypto.createHash('sha256').update(data).digest('hex');

// A byte per answer into one SHA-256, buffered, and a count of each answer: Games.MauBinh.Tests rebuilds the same bytes.
function digest() {
  const hash = crypto.createHash('sha256');
  const chunk = Buffer.alloc(1 << 20);
  const histogram = {};
  let used = 0;
  let count = 0;
  return {
    add(answer) {
      chunk[used++] = answer;
      count++;
      histogram[answer] = (histogram[answer] ?? 0) + 1;
      if (used === chunk.length) {
        hash.update(chunk);
        used = 0;
      }
    },
    frozen() {
      hash.update(chunk.subarray(0, used));
      return { count, histogram, sha256: hash.digest('hex') };
    },
  };
}
const lineOf = (text, at) => text.slice(0, at).split('\n').length;

// The `{…}` that opens after `from`, braces matched (the bodies cut here hold no string with a brace).
function bodyAt(text, from) {
  const open = text.indexOf('{', from);
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    if (text[i] === '{') depth++;
    else if (text[i] === '}' && --depth === 0) return text.slice(open, i + 1);
  }
  return fail(`no end to the body at ${from}`);
}

// ── the gen-B client ─────────────────────────────────────────────────────────────────────────────────────────────────
const checkCardText = fs.readFileSync(checkCardPath, 'utf8');
const HEAD = 'export default class MauBinhCheckCard {';
if (!checkCardText.startsWith(HEAD) || /^import /m.test(checkCardText)) fail(`${checkCardPath} is not the import-free MauBinhCheckCard class`);
const CheckCard = vm.runInNewContext(`(function () { ${checkCardText.slice('export default '.length)}\nreturn MauBinhCheckCard; })()`, {}, { filename: 'MauBinhCheckCard.ts' });
const checker = new CheckCard();

const sprite = fs.readFileSync(spritePath, 'utf8');
const decodeAt = sprite.indexOf('  decodeCard(t, e = -1) {');
if (decodeAt < 0) fail(`${spritePath} has no decodeCard(t, e = -1)`);
const decodeBody = bodyAt(sprite, decodeAt);
const decodeContext = vm.createContext({ GAME, GameID: GAME_ID });
const decodeCard = vm.runInContext(`(function (t, e) { if (e === undefined) e = -1; ${decodeBody.slice(1, -1)} })`, decodeContext);
function clientCard(code, gameID) {
  const card = { N: 0, S: 0, serverCode: 0, gameID };
  decodeCard.call(card, code, gameID);
  return card;
}
const BINH_CARDS = Array.from({ length: 52 }, (_, code) => clientCard(code, GAME.BINH));
const XITO_CARDS = Array.from({ length: 52 }, (_, code) => clientCard(code, GAME_ID.XITO));

// The "Binh lủng" test that goVerdict below transcribes must still be the client's, word for word.
const controllerText = fs.readFileSync(controllerPath, 'utf8');
const FOUL_TEST = 'if (c > l || c > h || c === l && MauBinhCheckCard.getInstance().soSanhMauThau(t, e) || l > h || h === l && MauBinhCheckCard.getInstance().soSanhMauThau(e, i)) {';
const foulTestAt = controllerText.indexOf(FOUL_TEST);
if (foulTestAt < 0 || controllerText.indexOf(FOUL_TEST, foulTestAt + 1) >= 0) fail(`${controllerPath} does not hold the "Binh lủng" test once`);

const xitoText = fs.readFileSync(xitoPath, 'utf8');
const xitoStart = xitoText.indexOf('var T = MauBinhCheckCard.getInstance().getMark(S),');
const xitoEnd = xitoStart < 0 ? -1 : xitoText.indexOf('if (!StringUtil.isNullOrEmpty(E)) {', xitoStart);
if (xitoEnd < 0) fail(`${xitoPath} has no label block`);
const xitoLabelOf = vm.runInNewContext(
  `(function (S) { ${xitoText.slice(xitoStart, xitoEnd)} return E; })`,
  { MauBinhCheckCard: { getInstance: () => checker } },
  { filename: 'XiToController.ts#labels' },
);

console.log(`client: ${path.basename(checkCardPath)} sha256 ${sha256(checkCardText).slice(0, 16)}…, decodeCard ${path.basename(spritePath)}:${lineOf(sprite, decodeAt)}, `
  + `Xì Tố labels ${path.basename(xitoPath)}:${lineOf(xitoText, xitoStart)}-${lineOf(xitoText, xitoEnd)}, `
  + `"Binh lủng" ${path.basename(controllerPath)}:${lineOf(controllerText, foulTestAt)}`);

const goMark = (codes) => checker.getMark(codes.map((c) => BINH_CARDS[c]));
// getTextOfListCard's words → RowKind (Row.cs:24-35): the same nine, the same order.
const WORDS = ['Mậu Thầu', 'Đôi', 'Thú', 'Xám', 'Sảnh', 'Thùng', 'Cù lũ', 'Tứ Quý', 'TPSảnh'];
const goKind = (mark) => {
  const kind = WORDS.indexOf(checker.getTextOfListCard(mark));
  return kind < 0 ? fail(`getTextOfListCard(${mark}) says ${checker.getTextOfListCard(mark)}`) : kind;
};
// updateTextBinh (MauBinhController.ts:806-819): getMarkMauBinh(n, t, e, i) first; when 0, "Binh lủng" when this holds.
function goVerdict(back, middle, front) {
  const [t, e, i] = [front, middle, back].map((row) => row.map((c) => BINH_CARDS[c]));
  const natural = checker.getMarkMauBinh([...front, ...middle, ...back], t.slice(), e.slice(), i.slice());
  const c = checker.getMark(t);
  const l = checker.getMark(e);
  const h = checker.getMark(i);
  const fouled = c > l || c > h || (c === l && checker.soSanhMauThau(t.slice(), e.slice())) || l > h || (h === l && checker.soSanhMauThau(e.slice(), i.slice()));
  return { natural, fouled };
}
const goFrontFoulsMiddle = (front, middle) => {
  const c = goMark(front);
  const l = goMark(middle);
  return c > l || (c === l && checker.soSanhMauThau(front.map((x) => BINH_CARDS[x]), middle.map((x) => BINH_CARDS[x])));
};
const goMiddleFoulsBack = (middle, back) => {
  const l = goMark(middle);
  const h = goMark(back);
  return l > h || (h === l && checker.soSanhMauThau(middle.map((x) => BINH_CARDS[x]), back.map((x) => BINH_CARDS[x])));
};

// ── the server: the Sunwin client code it transcribes, proved to be the frozen one ──────────────────────────────────
const oracle = JSON.parse(fs.readFileSync(path.join(MAUBINH_DATA, 'client-oracle.json'), 'utf8'));
const server = loadClientRules(path.join(sunwin, 'binh.js'), path.join(sunwin, 'base.js'));
for (const [name, hash] of Object.entries(oracle.modules)) {
  if (server.modules[name] !== hash) fail(`the Sunwin ${name} is not the frozen one (${server.modules[name]} ≠ ${hash})`);
}
// RowMark.KindOf (Row.cs:69-80): strictly above each band's base.
const BANDS = [68, 136, 204, 272, 340, 408, 476, 544];
const serverKind = (mark) => BANDS.filter((band) => mark > band).length;

// ── known hands: the machine must see them, or it looked at nothing ─────────────────────────────────────────────────
const SUITS = ['♠', '♣', '♦', '♥'];
const FACES = { 2: '2', 3: '3', 4: '4', 5: '5', 6: '6', 7: '7', 8: '8', 9: '9', 10: '10', 11: 'J', 12: 'Q', 13: 'K', 14: 'A' };
const rankOf = (code) => ((code >> 2) === 0 ? 14 : (code >> 2) + 1);
const codeOf = (rank, suit) => ((rank === 14 ? 0 : rank - 1) << 2) | suit;
const cardName = (code) => FACES[rankOf(code)] + SUITS[code & 3];
const handName = (codes) => codes.map(cardName).join(' ');
for (const [codes, mark] of [
  [[codeOf(14, 0), codeOf(13, 0), codeOf(12, 0), codeOf(11, 0), codeOf(10, 0)], 558],
  [[codeOf(14, 0), codeOf(14, 1), codeOf(14, 2), codeOf(14, 3), codeOf(13, 0)], 490],
  [[codeOf(9, 0), codeOf(9, 1), codeOf(4, 2), codeOf(4, 3), codeOf(13, 0)], 145],
  [[codeOf(14, 0), codeOf(14, 1), codeOf(14, 2)], 218],
  [[codeOf(2, 0), codeOf(7, 1), codeOf(13, 2)], 0],
]) {
  if (goMark(codes) !== mark) fail(`${handName(codes)}: the client scores ${goMark(codes)}, expected ${mark}`);
}

// ── 1. every row ─────────────────────────────────────────────────────────────────────────────────────────────────────
function* combinations(n, k) {
  const c = Array.from({ length: k }, (_, i) => i);
  for (;;) {
    yield c;
    let i = k - 1;
    while (i >= 0 && c[i] === n - k + i) i--;
    if (i < 0) return;
    c[i]++;
    for (let j = i + 1; j < k; j++) c[j] = c[j - 1] + 1;
  }
}

const PERMUTATIONS_3 = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
const PERMUTATIONS_5 = [[0, 1, 2, 3, 4], [4, 3, 2, 1, 0]];

function everyRow(size) {
  const hash = crypto.createHash('sha256');
  const two = Buffer.alloc(2);
  const orders = size === 5 ? PERMUTATIONS_5 : PERMUTATIONS_3;
  let rows = 0;
  let orderSplits = 0;
  const marks = new Map(); // "go88 sunwin" → count, where they differ
  const kinds = new Map(); // "go88 kind → server kind" → count, where they differ
  const examples = new Map();
  const goHistogram = {};
  for (const set of combinations(52, size)) {
    rows++;
    const codes = [...set];
    const sw = server.mark(codes);
    two.writeInt16LE(sw);
    hash.update(two);
    const go = goMark(codes);
    for (let o = 1; o < orders.length; o++) {
      if (goMark(orders[o].map((k) => codes[k])) !== go) orderSplits++;
    }
    goHistogram[WORDS[goKind(go)]] = (goHistogram[WORDS[goKind(go)]] ?? 0) + 1;
    if (go !== sw) {
      const key = `${go} ${sw}`;
      marks.set(key, (marks.get(key) ?? 0) + 1);
      if (!examples.has(key)) examples.set(key, handName(codes));
      const kindKey = `${WORDS[goKind(go)]} → ${WORDS[serverKind(sw)]}`;
      if (goKind(go) !== serverKind(sw)) kinds.set(kindKey, (kinds.get(kindKey) ?? 0) + 1);
    }
  }
  const frozen = oracle[size === 5 ? 'fiveCardMarks' : 'threeCardMarks'];
  const digest = hash.digest('hex');
  if (rows !== frozen.count || digest !== frozen.sha256) fail(`the Sunwin scores of the ${size}-card rows are not the frozen ones`);
  return { rows, orderSplits, marks, kinds, examples, goHistogram };
}

const rowReports = [5, 3].map((size) => ({ size, ...everyRow(size) }));
let markDifferences = 0;
let labelDifferences = 0;
for (const r of rowReports) {
  const differing = [...r.marks.values()].reduce((a, b) => a + b, 0);
  const relabelled = [...r.kinds.values()].reduce((a, b) => a + b, 0);
  markDifferences += differing;
  labelDifferences += relabelled;
  console.log(`\n${r.size}-card rows ${r.rows} (Sunwin scores = frozen digest); scores that change with the order: ${r.orderSplits}`);
  console.log(`  client words: ${JSON.stringify(r.goHistogram)}`);
  console.log(`  rows scored otherwise: ${differing}; of them labelled otherwise: ${relabelled}`);
  for (const [key, count] of [...r.marks.entries()].sort((a, b) => b[1] - a[1])) {
    const [go, sw] = key.split(' ').map(Number);
    console.log(`    ${count} × client ${go} (${WORDS[goKind(go)]}), server ${sw} (${WORDS[serverKind(sw)]}), e.g. ${r.examples.get(key)}`);
  }
  for (const [key, count] of r.kinds) console.log(`    words: ${count} × ${key}`);
  if (r.orderSplits !== 0) fail(`${r.orderSplits} ${r.size}-card rows get a score that depends on the order of their cards`);
}

// ── 2. "Binh lủng" on every pair of row shapes ──────────────────────────────────────────────────────────────────────
// A shape: ranks (2…14, at most four of one), and for five different ranks whether one suit. Its cards: suits 0, 1, …
// within a rank; five different ranks one suit = all ♠, otherwise the last card ♣.
function shapes(size) {
  const out = [];
  const ranks = [];
  const walk = (from) => {
    if (ranks.length === size) {
      const counts = new Map();
      for (const r of ranks) counts.set(r, (counts.get(r) ?? 0) + 1);
      if ([...counts.values()].some((n) => n > 4)) return;
      const distinct = counts.size === size;
      const variants = size === 5 && distinct ? [false, true] : [false];
      for (const flush of variants) {
        const seen = new Map();
        const codes = ranks.map((r, i) => {
          const k = seen.get(r) ?? 0;
          seen.set(r, k + 1);
          return codeOf(r, distinct ? (flush ? 0 : i === size - 1 ? 1 : 0) : k);
        });
        const rankCounts = new Int8Array(15);
        for (const r of ranks) rankCounts[r]++;
        out.push({
          ranks: [...ranks], counts, rankCounts, distinct: [...counts.keys()], flush, codes,
          cards: codes.map((c) => BINH_CARDS[c]), go: goMark(codes), sw: server.mark(codes),
        });
      }
      return;
    }
    for (let r = from; r <= 14; r++) {
      ranks.push(r);
      walk(r);
      ranks.pop();
    }
  };
  walk(2);
  return out;
}

const fits = (a, b) => {
  for (const [r, n] of a.counts) if (n + (b.counts.get(r) ?? 0) > 4) return false;
  return true;
};
const shapeName = (s) => s.ranks.map((r) => FACES[r]).join('') + (s.flush ? ' (một chất)' : '');

const fives = shapes(5);
const threes = shapes(3);
if (fives.length !== 7462 || threes.length !== 455) fail(`shapes: ${fives.length} of five, ${threes.length} of three`);

function foulPairs(label, lows, highs, goFouls, serverFouls) {
  let asked = 0;
  const differences = new Map();
  const groups = {}; // for --freeze: "go88 <kind>/<kind>" (Go88 says "Binh lủng", Sunwin not) or "sunwin …", RowKind digits
  const examples = new Map();
  for (const low of lows) {
    for (const high of highs) {
      const sameSign = Math.sign(low.go - high.go) === Math.sign(low.sw - high.sw);
      if (sameSign && low.go !== high.go && low.sw !== high.sw) continue;
      if (!fits(low, high)) continue;
      asked++;
      const go = goFouls(low.codes, high.codes);
      const sw = serverFouls(low.codes, high.codes);
      if (go === sw) continue;
      const group = `${go ? 'go88' : 'sunwin'} ${serverKind(low.sw)}/${serverKind(high.sw)}`;
      groups[group] = (groups[group] ?? 0) + 1;
      const key = `${go ? 'client lủng, server không' : 'server lủng, client không'}: ${WORDS[serverKind(low.sw)]} / ${WORDS[serverKind(high.sw)]}`;
      differences.set(key, (differences.get(key) ?? 0) + 1);
      if (!examples.has(key)) examples.set(key, `${shapeName(low)} / ${shapeName(high)}`);
    }
  }
  const total = [...differences.values()].reduce((a, b) => a + b, 0);
  console.log(`  ${label}: shape pairs asked of both codes ${asked}; differ ${total}`);
  for (const [key, count] of [...differences.entries()].sort((a, b) => b[1] - a[1])) console.log(`    ${count} × ${key}, e.g. ${examples.get(key)}`);
  return { total, asked, groups };
}

console.log(`\n"Binh lủng", ${threes.length} three-card and ${fives.length} five-card shapes, pairs that fit in one deck:`);
const frontMiddlePairs = foulPairs('Chi 3 / Chi 2', threes, fives, goFrontFoulsMiddle, (front, middle) => !(server.compareFiveWithThree(middle, front) >= 0));
const middleBackPairs = foulPairs('Chi 2 / Chi 1', fives, fives, goMiddleFoulsBack, (middle, back) => !(server.compareFive(back, middle) >= 0));
const foulDifferences = frontMiddlePairs.total + middleBackPairs.total;

// ── 3. whole hands ───────────────────────────────────────────────────────────────────────────────────────────────────
// cs in wire order: [0..4] "Chi 1" (back), [5..9] middle, [10..12] "Chi 3" (front) — Row.cs:5-20.
const split = (cs) => [cs.slice(0, 5), cs.slice(5, 10), cs.slice(10, 13)];
const naturalsLines = fs.readFileSync(path.join(MAUBINH_DATA, 'client-naturals.txt'), 'utf8').split('\n').filter((l) => l && !l.startsWith('#'));
if (naturalsLines.length !== 33_600) fail(`client-naturals.txt holds ${naturalsLines.length} hands`);

// The Mậu Binh the client sees, as one digit: 0, or 10 three straights … 16 five pairs and a triple (getMarkMauBinh).
const NATURAL_INDEX = new Map([[0, 0], [10, 1], [11, 2], [12, 3], [13, 4], [14, 5], [15, 6], [16, 7]]);

function handTally(label) {
  const t = { label, hands: 0, naturals: new Map(), fouls: new Map(), examples: new Map(), go88: digest() };
  t.add = (cs, serverNatural, serverFouled, kind) => {
    t.hands++;
    const [back, middle, front] = split(cs);
    const go = goVerdict(back, middle, front);
    if (!NATURAL_INDEX.has(go.natural)) fail(`the client sees Mậu Binh ${go.natural} in cs ${cs.join(',')}`);
    t.go88.add(NATURAL_INDEX.get(go.natural) * 2 + (go.fouled ? 1 : 0));
    if (go.natural !== serverNatural) {
      const key = `${kind ? `${kind}: ` : ''}client ${go.natural}, server ${serverNatural}`;
      t.naturals.set(key, (t.naturals.get(key) ?? 0) + 1);
      if (!t.examples.has(key)) t.examples.set(key, cs.join(','));
    }
    // A Mậu Binh on both sides: neither shows "Binh lủng".
    if (go.natural === 0 && serverNatural === 0 && go.fouled !== serverFouled) {
      const key = go.fouled ? 'client lủng, server không' : 'server lủng, client không';
      t.fouls.set(key, (t.fouls.get(key) ?? 0) + 1);
      if (!t.examples.has(key)) t.examples.set(key, cs.join(','));
    }
  };
  t.report = () => {
    const naturals = [...t.naturals.values()].reduce((a, b) => a + b, 0);
    const fouls = [...t.fouls.values()].reduce((a, b) => a + b, 0);
    console.log(`  ${t.label}: hands ${t.hands}; Mậu Binh judged otherwise ${naturals}; "Binh lủng" otherwise ${fouls}`);
    for (const [key, count] of [...t.naturals, ...t.fouls]) console.log(`    ${count} × ${key}, e.g. cs ${t.examples.get(key)}`);
    return { naturals, fouls };
  };
  return t;
}

console.log('\nwhole hands:');
const corpusTally = handTally('client-naturals.txt (frozen verdicts)');
for (const line of naturalsLines) {
  const [kind, cs, natural, middleOverFront, backOverMiddle] = line.split('|');
  corpusTally.add(cs.split(',').map(Number), Number(natural), !(Number(middleOverFront) >= 0 && Number(backOverMiddle) >= 0), kind);
}
const corpusResult = corpusTally.report();

// mulberry32 — a stream of its own (maubinh-diff.mjs keeps its generator inside a script that runs on import).
function generator(seed) {
  let a = seed | 0;
  const next = () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return (t ^ (t >>> 14)) >>> 0;
  };
  const deck = () => {
    const d = Array.from({ length: 52 }, (_, i) => i);
    for (let last = 51; last > 0; last--) {
      const j = next() % (last + 1);
      [d[last], d[j]] = [d[j], d[last]];
    }
    return d;
  };
  return { next, deck };
}
const STREAM_SEED = 20261213;
const rnd = generator(STREAM_SEED);
const shuffledTally = handTally('300,000 shuffled hands');
const nearlyTally = handTally('300,000 nearly sorted hands (strongest first, then 0-3 swaps)');
for (const [tally, layout] of [
  [shuffledTally, () => rnd.deck().slice(0, 13)],
  [nearlyTally, () => {
    const cs = rnd.deck().slice(0, 13).sort((a, b) => rankOf(b) - rankOf(a) || b - a);
    for (let swaps = rnd.next() % 4; swaps > 0; swaps--) {
      const i = rnd.next() % 13;
      const j = rnd.next() % 13;
      [cs[i], cs[j]] = [cs[j], cs[i]];
    }
    return cs;
  }],
]) {
  for (let n = 0; n < 300_000; n++) {
    const cs = layout();
    const v = server.hand(cs);
    tally.add(cs, v.natural, !(v.middleOverFront >= 0 && v.backOverMiddle >= 0));
  }
}
const streamResults = [shuffledTally.report(), nearlyTally.report()];
const handFouls = corpusResult.fouls + streamResults.reduce((a, r) => a + r.fouls, 0);
const handNaturals = corpusResult.naturals + streamResults.reduce((a, r) => a + r.naturals, 0);

// ── 4. Xì Tố ─────────────────────────────────────────────────────────────────────────────────────────────────────────
// The client's sprite names → HandKind (Games.XiTo, the corpus digits 0-8).
const XITO_WORDS = ['mauthau_lose', 'doi_lose', 'thu_lose', 'samco_lose', 'sanh_lose', 'thung_lose', 'culu_lose', 'tuquy_lose', 'thungphasanh_lose'];
const XITO_DECK = [0, 1, 2, 3, ...Array.from({ length: 28 }, (_, i) => 24 + i)];
const xitoLabel = (codes) => {
  const word = xitoLabelOf(codes.map((c) => XITO_CARDS[c]));
  const kind = XITO_WORDS.indexOf(word);
  return kind < 0 ? `?${word}` : kind;
};
if (xitoLabel([0, 1, 2, 3, 24]) !== 7) fail(`A♠ A♣ A♦ A♥ 7♠: the client says ${xitoLabel([0, 1, 2, 3, 24])}`);

const corpusText = fs.readFileSync(XITO_CORPUS, 'utf8').split('\n');
if (corpusText[0] !== '# xito-diff corpus v1') fail('the Xì Tố corpus has another format');
const xitoCorpus = corpusText.filter((l) => l && !l.startsWith('#')).join('');
if (xitoCorpus.length !== 201_376) fail(`the Xì Tố corpus holds ${xitoCorpus.length} hands`);
// Hands of two to four cards: Ranking.Judge (Hand.cs:135-150) without runs — the groups of one face, the biggest first.
const serverPartialKind = (codes) => {
  const counts = new Map();
  for (const c of codes) counts.set(rankOf(c), (counts.get(rankOf(c)) ?? 0) + 1);
  const sizes = [...counts.values()].sort((a, b) => b - a);
  return sizes[0] === 4 ? 7 : sizes[0] === 3 ? (sizes[1] === 2 ? 6 : 3) : sizes[0] === 2 ? (sizes[1] === 2 ? 2 : 1) : 0;
};

console.log('\nXì Tố, sets of the 32 cards:');
let xitoDifferences = 0;
let xitoOrderSplits = 0;
for (const size of [2, 3, 4, 5]) {
  let sets = 0;
  const differences = new Map();
  const examples = new Map();
  const tally = {};
  for (const set of combinations(32, size)) {
    const codes = set.map((i) => XITO_DECK[i]);
    const label = xitoLabel(codes);
    if (xitoLabel([...codes].reverse()) !== label) xitoOrderSplits++;
    const want = size === 5 ? Number(xitoCorpus[sets]) : serverPartialKind(codes);
    sets++;
    tally[label] = (tally[label] ?? 0) + 1;
    if (label !== want) {
      const key = `client ${label}, server ${want}`;
      differences.set(key, (differences.get(key) ?? 0) + 1);
      if (!examples.has(key)) examples.set(key, handName(codes));
    }
  }
  const total = [...differences.values()].reduce((a, b) => a + b, 0);
  xitoDifferences += total;
  console.log(`  ${size} cards: sets ${sets}, client labels ${JSON.stringify(tally)}; differ ${total}${size === 5 ? ' (against the corpus)' : ' (against Hand.cs grouping)'}`);
  for (const [key, count] of differences) console.log(`    ${count} × ${key}, e.g. ${examples.get(key)}`);
}
if (xitoOrderSplits !== 0) fail(`${xitoOrderSplits} Xì Tố sets get a label that depends on the order of their cards`);

// ── verdict ──────────────────────────────────────────────────────────────────────────────────────────────────────────
console.log(`\ntotals: rows scored otherwise ${markDifferences}, labelled otherwise ${labelDifferences}; "Binh lủng" shape pairs ${foulDifferences}; `
  + `whole hands "Binh lủng" ${handFouls}, Mậu Binh ${handNaturals}; Xì Tố sets ${xitoDifferences}`);
for (const [flag, value] of [
  ['--expect-marks', markDifferences], ['--expect-labels', labelDifferences], ['--expect-fouls', foulDifferences],
  ['--expect-hands', handFouls], ['--expect-naturals', handNaturals], ['--expect-xito', xitoDifferences],
]) {
  const want = option(flag);
  if (want !== undefined && Number(want) !== value) fail(`${flag} ${want}, measured ${value}`);
}

// ── --freeze: the Go88 verdicts for the C# tests ─────────────────────────────────────────────────────────────────────
if (process.argv.includes('--freeze')) {
  // Every pair of shapes that fits in one deck, the lower row first: updateTextBinh's own test, the client's getMark (the
  // shape's `go`) and soSanhMauThau on copies (it sorts its arguments).
  const everyPair = (lows, highs) => {
    const d = digest();
    for (const low of lows) {
      for (const high of highs) {
        let fit = true;
        for (const r of low.distinct) {
          if (low.rankCounts[r] + high.rankCounts[r] > 4) {
            fit = false;
            break;
          }
        }
        if (!fit) continue;
        const fouled = low.go > high.go || (low.go === high.go && checker.soSanhMauThau(low.cards.slice(), high.cards.slice()));
        d.add(fouled ? 1 : 0);
      }
    }
    return d.frozen();
  };
  const frozen = {
    format: 'go88-labels fouls v1',
    modules: { 'MauBinhCheckCard.ts': sha256(checkCardText), 'MauBinhController.ts': sha256(controllerText) },
    shapes: { three: threes.length, five: fives.length },
    frontMiddle: { ...everyPair(threes, fives), asked: frontMiddlePairs.asked, differences: frontMiddlePairs.groups },
    middleBack: { ...everyPair(fives, fives), asked: middleBackPairs.asked, differences: middleBackPairs.groups },
    seed: STREAM_SEED,
    naturalsFile: corpusTally.go88.frozen(),
    shuffledHands: shuffledTally.go88.frozen(),
    nearlySortedHands: nearlyTally.go88.frozen(),
  };
  const out = path.join(MAUBINH_DATA, 'go88-fouls.json');
  fs.writeFileSync(out, `${JSON.stringify(frozen, null, 2)}\n`);
  console.log(`froze ${out}: pairs ${frozen.frontMiddle.count} + ${frozen.middleBack.count}, hands `
    + `${frozen.naturalsFile.count} + ${frozen.shuffledHands.count} + ${frozen.nearlySortedHands.count}`);
}
console.log('OK');
