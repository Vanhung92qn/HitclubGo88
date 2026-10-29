#!/usr/bin/env node
// The Poker differential machine: the label the CLIENT gives a hand against the server's (backend/src/Games.Poker,
// HandValue.Category). The client labels its own hand each time the board turns — the best mark of every five of its two
// cards and the board, named by thresholds ("MẬU THẦU" … "THÙNG PHÁ SẢNH", AlonePokerFullScreenGameView.ts:2427-2447) — and
// the result's label of the same hand comes from the server's `rh` (rankToText, :2116-2120). One rule a branch off and a
// player sees "THÙNG" turn into "SẢNH" on the result, no error anywhere. So the two are compared on EVERY five: the
// 2,598,960 sets of five cards of a deck.
//
//   node tools/poker-diff/poker-diff.mjs generate --client C:/SourceCode/Client [--out <file>]
//       asks the client's SHIPPED code (run headless, nothing of it copied here) for the label of every five and writes the
//       corpus — by default backend/tests/Games.Poker.Tests/TestData/client-labels.txt: the SHA-256 of the 2,598,960 labels
//       in one string (a letter a five, ascending codes) and their tally, which Games.Poker.Tests.ClientLabelsTests holds
//       the C# rules against (CI has neither the client repository nor Node). The string itself is not kept: 2.6 MB of
//       letters, and its hash says as much.
//
//   node tools/poker-diff/poker-diff.mjs check --client C:/SourceCode/Client [--corpus <file>] [--poker <bundle>]
//       asks the client again and compares with the corpus: same client rules ⇒ same hash. Run it against every client
//       build before trusting the frozen corpus again — the reference bundle and the build the players are served
//       (--poker <Client>/build/web-mobile/assets/poker/index.<md5>.js).
//
// Options: --base <base bundle> (default <client>/_reference_original_js/base.js), --poker <poker bundle> (default
// <client>/_reference_original_js/poker.js).
//
// What is the client's own code and what is transcribed here:
//   the client's     GameCard.decodeCard (MauBinh_CardLib.ts:46-52, the `base` bundle) — how a code becomes N (A = 14, the
//                    two stays 2 for Poker); AloneCardLib.getMark and everything it calls (AloneCardLib.ts:325-329, the
//                    `poker` bundle) — the whole module evaluated with its two imports stubbed;
//   transcribed      the THRESHOLDS newTurnRound names a mark by and the "best mark of every five" around them (:2440-2444)
//                    — and the bundle must hold that very code, character for character but its local names, or the
//                    machine stops. Six and seven cards: the marks of the kinds lie in ranges that do not overlap (a pair
//                    68 + N … a straight flush 544 + N), so the best mark is the best kind's; a sample of sevens is labelled
//                    both ways to say so.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const FORMAT = '# poker-diff corpus v1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.Poker.Tests/TestData/client-labels.txt');
const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
// Define.ts:348-361 — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51); AloneConfig.ts:19-28 the
// GameId AloneCardLib imports. Both modules import the engine and the views, so they are stubbed, never loaded.
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };
const ALONE_GAME_ID = { Tienlen: 1, Sam: 2, Bacay: 3, Binh: 4, Lieng: 5, Poker: 6, Xito: 7, Phom: 8, BlackJack: 13 };
const CC = { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } };
// :2440-2444, the client's local names left free — the thresholds and the best-mark loop this machine transcribes in `label`.
const THRESHOLDS = new RegExp(String.raw`([\w$]+)<([\w$]+)\|\|\(0===\1&&\(([\w$]+)="MẬU THẦU"\),\1>68&&\(\3="ĐÔI"\),\1>136&&\(\3="THÚ"\),`
  + String.raw`\1>204&&\(\3="XÁM CÔ"\),5===([\w$]+)&&\1>272&&\(\3="SẢNH"\),5===\4&&\1>340&&\(\3="THÙNG"\),\1>408&&\(\3="CÙ LŨ"\),`
  + String.raw`\1>476&&\(\3="TỨ QUÝ"\),5===\4&&\1>544&&\(\3="THÙNG PHÁ SẢNH"\),\2=\1\)`);
const FIVES = 2_598_960;
const SEVENS_SAMPLED = 100_000;
// One letter a label, in the order of the client's kinds (rh): H mậu thầu, P đôi, T thú, X xám, S sảnh, F thùng, C cù lũ,
// Q tứ quý, R thùng phá sảnh. A mark the thresholds name nothing (above 0, at most 68) would be "?".
const LETTERS = { 'MẬU THẦU': 'H', 'ĐÔI': 'P', 'THÚ': 'T', 'XÁM CÔ': 'X', 'SẢNH': 'S', 'THÙNG': 'F', 'CÙ LŨ': 'C', 'TỨ QUÝ': 'Q', 'THÙNG PHÁ SẢNH': 'R' };

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) throw new Error(`The bundle has no module ${name}.`);
  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

const sha256 = (text) => crypto.createHash('sha256').update(text).digest('hex');

// A System.register module of a bundle, its imports stubbed.
function load(bundlePath, name, stubs) {
  const text = moduleText(fs.readFileSync(bundlePath, 'utf8'), name);
  let exported = null;
  const context = vm.createContext({
    System: {
      register(id, dependencies, factory) {
        const values = {};
        const declaration = factory((key, value) => {
          if (typeof key === 'object') Object.assign(values, key);
          else values[key] = value;
          return value;
        });
        dependencies.forEach((dependency, index) => {
          const module = stubs.get(dependency);
          if (!module) throw new Error(`${id} imports ${dependency}, which is not stubbed.`);
          declaration.setters[index](module);
        });
        declaration.execute();
        exported = values;
      },
    },
  });
  vm.runInContext(text, context, { filename: name });
  return { exported, sha256: sha256(text) };
}

// newTurnRound's naming of a mark (:2444), transcribed: the thresholds in their order, each overriding the one before.
function name(mark, size) {
  let label = '';
  if (mark === 0) label = 'MẬU THẦU';
  if (mark > 68) label = 'ĐÔI';
  if (mark > 136) label = 'THÚ';
  if (mark > 204) label = 'XÁM CÔ';
  if (size === 5 && mark > 272) label = 'SẢNH';
  if (size === 5 && mark > 340) label = 'THÙNG';
  if (mark > 408) label = 'CÙ LŨ';
  if (mark > 476) label = 'TỨ QUÝ';
  if (size === 5 && mark > 544) label = 'THÙNG PHÁ SẢNH';
  return LETTERS[label] ?? '?';
}

function verdicts(options) {
  const { exported: base, sha256: baseSha } = load(options.base, 'MauBinh_CardLib.ts', new Map([['cc', CC], ['./Define.ts', { GameID: GAME_ID }]]));
  const { exported: poker, sha256: libSha } = load(options.poker, 'AloneCardLib.ts', new Map([['cc', CC], ['./AloneConfig.ts', { GameId: ALONE_GAME_ID }]]));
  const viewText = moduleText(fs.readFileSync(options.poker, 'utf8'), 'AlonePokerFullScreenGameView.ts');
  const thresholds = THRESHOLDS.exec(viewText);
  if (!thresholds) throw new Error('The bundle no longer names a mark by the thresholds this machine transcribes (AlonePokerFullScreenGameView.ts:2444): read the client again.');
  const { GameCard } = base;
  const { AloneCardLib } = poker;
  if (!GameCard || !AloneCardLib?.getMark) throw new Error('The bundles export no GameCard or no AloneCardLib.getMark.');
  const cardsOf = (codes) => codes.map((code) => {
    const card = new GameCard();
    card.decodeCard(code, GAME_ID.POKER);
    return card;
  });

  const letters = [];
  const tally = new Map();
  for (let a = 0; a < 52; a++) for (let b = a + 1; b < 52; b++) for (let c = b + 1; c < 52; c++) for (let d = c + 1; d < 52; d++) for (let e = d + 1; e < 52; e++) {
    const letter = name(AloneCardLib.getMark(cardsOf([a, b, c, d, e])), 5);
    letters.push(letter);
    tally.set(letter, (tally.get(letter) ?? 0) + 1);
  }
  if (letters.length !== FIVES) throw new Error(`${letters.length} fives, not ${FIVES}.`);
  const fiveLetter = new Map();
  let at = 0;
  for (let a = 0; a < 52; a++) for (let b = a + 1; b < 52; b++) for (let c = b + 1; c < 52; c++) for (let d = c + 1; d < 52; d++) for (let e = d + 1; e < 52; e++) fiveLetter.set(`${a},${b},${c},${d},${e}`, letters[at++]);

  // Sevens: the client's best mark over the 21 fives names the best five's kind. A seeded generator: the same sample each run.
  let seed = 20261028;
  const next = (bound) => {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    return seed % bound;
  };
  const ORDER = 'HPTXSFCQR';
  for (let i = 0; i < SEVENS_SAMPLED; i++) {
    const deck = Array.from({ length: 52 }, (_, k) => k);
    for (let k = 0; k < 7; k++) {
      const pick = k + next(52 - k);
      [deck[k], deck[pick]] = [deck[pick], deck[k]];
    }
    const seven = deck.slice(0, 7);
    let best = -1;
    let bestMark = -1;
    let label = '';
    for (let p = 0; p < 7; p++) for (let q = p + 1; q < 7; q++) for (let r = q + 1; r < 7; r++) for (let s = r + 1; s < 7; s++) for (let t = s + 1; t < 7; t++) {
      const five = [seven[p], seven[q], seven[r], seven[s], seven[t]];
      const mark = AloneCardLib.getMark(cardsOf(five));
      if (mark >= bestMark) {
        bestMark = mark;
        label = name(mark, 5);
      }
      best = Math.max(best, ORDER.indexOf(fiveLetter.get([...five].sort((x, y) => x - y).join(','))));
    }
    if (ORDER.indexOf(label) !== best) throw new Error(`The client names the seven ${seven} "${label}", its best five "${ORDER[best]}".`);
  }

  const text = letters.join('');
  return {
    header: [
      FORMAT,
      `# base ${path.basename(options.base)} MauBinh_CardLib.ts sha256 ${baseSha}`,
      `# poker ${path.basename(options.poker)} AloneCardLib.ts sha256 ${libSha}; thresholds at AlonePokerFullScreenGameView.ts:2444 found`,
      `# ${SEVENS_SAMPLED} sampled sevens: the client names each by its best five`,
      '# a five: its letter by the client\'s label — H mậu thầu, P đôi, T thú, X xám, S sảnh, F thùng, C cù lũ, Q tứ quý, R thùng phá sảnh',
      '# the letters of every five, ascending codes (a < b < c < d < e, the last code turning fastest), in one string:',
    ],
    body: [`fives ${letters.length}`, `sha256 ${sha256(text)}`, `tally ${[...tally].sort().map(([l, n]) => `${l}:${n}`).join(' ')}`],
  };
}

function parse(args) {
  const [command, ...rest] = args;
  const options = { command };
  for (let i = 0; i < rest.length; i++) {
    const key = rest[i].replace(/^--/, '');
    if (!['client', 'out', 'corpus', 'base', 'poker'].includes(key) || rest[i + 1] === undefined) throw new Error(`Unknown or empty option ${rest[i]}.`);
    options[key] = rest[++i];
  }
  if (!['generate', 'check'].includes(command)) throw new Error('Usage: poker-diff.mjs generate|check --client <client repository> [--out|--corpus <file>] [--base <bundle>] [--poker <bundle>]');
  if (options.client) {
    options.base ??= path.join(options.client, '_reference_original_js', 'base.js');
    options.poker ??= path.join(options.client, '_reference_original_js', 'poker.js');
  }
  if (!options.base || !options.poker) throw new Error('Give the client with --client <repository>, or both bundles with --base and --poker.');
  return options;
}

function main() {
  const options = parse(process.argv.slice(2));
  const { header, body } = verdicts(options);
  if (options.command === 'generate') {
    const out = path.resolve(options.out ?? DEFAULT_CORPUS);
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, `${[...header, ...body].join('\n')}\n`);
    console.log(`poker-diff: ${body.join('; ')} written to ${out}`);
    return 0;
  }
  const corpus = path.resolve(options.corpus ?? DEFAULT_CORPUS);
  const kept = fs.readFileSync(corpus, 'utf8').split('\n').filter((line) => line !== '' && !line.startsWith('#'));
  if (kept.join('\n') !== body.join('\n')) {
    console.log(`poker-diff: the client (${path.basename(options.poker)}) and ${corpus} DIFFER:\n  client ${body.join(' | ')}\n  corpus ${kept.join(' | ')}`);
    return 1;
  }
  console.log(`poker-diff: the client (${path.basename(options.poker)}) labels all ${FIVES} fives as the corpus does (${body[2]})`);
  return 0;
}

try {
  process.exitCode = main();
} catch (error) {
  console.error(`poker-diff: ${error.message}`);
  process.exitCode = 2;
}
