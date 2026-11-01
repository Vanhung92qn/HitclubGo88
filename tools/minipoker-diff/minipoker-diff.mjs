#!/usr/bin/env node
// The Mini Poker differential machine: the hand name the CLIENT gives five cards against the server's (backend/src/Games.Slots,
// MiniPoker/HandRank.cs). The client reads the five cards itself (MiniPokerGameView.ts:204,212 -> MauBinh_CardLib.getPokerMiniResult)
// and shows that name beside the amount the server pays. Off by one rule, a player is paid for "Thùng" under the word "Sảnh",
// no error anywhere. So the two are compared on EVERY five: the 2,598,960 sets of five cards of a deck.
//
//   node tools/minipoker-diff/minipoker-diff.mjs generate --client C:/SourceCode/Client [--out <file>]
//       asks the client's SHIPPED code (run headless, nothing of it copied here) and writes the corpus — by default
//       backend/tests/Games.Slots.Tests/TestData/minipoker-client-labels.txt: the SHA-256 of the labels in one string (a letter
//       a five, ascending codes) and their tally, which Games.Slots.Tests.ClientLabelsTests holds the C# rules against.
//
//   node tools/minipoker-diff/minipoker-diff.mjs check --client C:/SourceCode/Client [--corpus <file>] [--base <bundle>]
//       asks the client again and compares with the corpus: same client rules ⇒ same hash.
//
// A sample of fives is also read in shuffled orders: the client's reading sorts its copy, and the reels may stop on the five
// cards in any order, so the name must not depend on it.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const FORMAT = '# minipoker-diff corpus v1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.Slots.Tests/TestData/minipoker-client-labels.txt');
const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
// Define.ts:348-361 — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51).
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };
const CC = { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } };
const FIVES = 2_598_960;
const ORDERS_SAMPLED = 200_000;
// One letter per value of MAU_BINH_RESULT (MauBinh_CardLib.ts:22-32).
const LETTERS = ['R', 'Q', 'C', 'F', 'S', 'X', 'T', 'P', 'H'];

const sha256 = (text) => crypto.createHash('sha256').update(text).digest('hex');

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) throw new Error(`The bundle has no module ${name}.`);
  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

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

function verdicts(options) {
  const { exported, sha256: libSha } = load(options.base, 'MauBinh_CardLib.ts', new Map([['cc', CC], ['./Define.ts', { GameID: GAME_ID }]]));
  const lib = exported.default ?? exported.MauBinh_CardLib;
  const { GameCard } = exported;
  if (!GameCard || !lib?.getPokerMiniResult) throw new Error('The bundle exports no GameCard or no getPokerMiniResult.');
  const cardsOf = (codes) => codes.map((code) => {
    const card = new GameCard();
    card.decodeCard(code, GAME_ID.BINH);
    return card;
  });
  const letterOf = (codes) => LETTERS[lib.getPokerMiniResult(cardsOf(codes))] ?? '?';

  const letters = [];
  const tally = new Map();
  for (let a = 0; a < 52; a++) for (let b = a + 1; b < 52; b++) for (let c = b + 1; c < 52; c++) for (let d = c + 1; d < 52; d++) for (let e = d + 1; e < 52; e++) {
    const letter = letterOf([a, b, c, d, e]);
    letters.push(letter);
    tally.set(letter, (tally.get(letter) ?? 0) + 1);
  }
  if (letters.length !== FIVES) throw new Error(`${letters.length} fives, not ${FIVES}.`);

  // A seeded generator: the same sample each run.
  let seed = 20261101;
  const next = (bound) => {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    return seed % bound;
  };
  for (let i = 0; i < ORDERS_SAMPLED; i++) {
    const deck = Array.from({ length: 52 }, (_, k) => k);
    for (let k = 0; k < 5; k++) {
      const pick = k + next(52 - k);
      [deck[k], deck[pick]] = [deck[pick], deck[k]];
    }
    const five = deck.slice(0, 5);
    const sorted = [...five].sort((x, y) => x - y);
    if (letterOf(five) !== letterOf(sorted)) throw new Error(`The client names ${five} and ${sorted} differently.`);
  }

  return {
    header: [
      FORMAT,
      `# base ${path.basename(options.base)} MauBinh_CardLib.ts sha256 ${libSha}`,
      `# ${ORDERS_SAMPLED} sampled fives read in a shuffled order: the same name`,
      '# a five: its letter by getPokerMiniResult — H mậu thầu, P đôi, T thú, X xám, S sảnh, F thùng, C cù lũ, Q tứ quý, R thùng phá sảnh',
      '# the letters of every five, ascending codes (a < b < c < d < e, the last code turning fastest), in one string:',
    ],
    body: [`fives ${letters.length}`, `sha256 ${sha256(letters.join(''))}`, `tally ${[...tally].sort().map(([l, n]) => `${l}:${n}`).join(' ')}`],
  };
}

function parse(args) {
  const [command, ...rest] = args;
  const options = { command };
  for (let i = 0; i < rest.length; i++) {
    const key = rest[i].replace(/^--/, '');
    if (!['client', 'out', 'corpus', 'base'].includes(key) || rest[i + 1] === undefined) throw new Error(`Unknown or empty option ${rest[i]}.`);
    options[key] = rest[++i];
  }
  if (!['generate', 'check'].includes(command)) throw new Error('Usage: minipoker-diff.mjs generate|check --client <client repository> [--out|--corpus <file>] [--base <bundle>]');
  if (options.client) options.base ??= path.join(options.client, '_reference_original_js', 'base.js');
  if (!options.base) throw new Error('Give the client with --client <repository>, or the bundle with --base.');
  return options;
}

function main() {
  const options = parse(process.argv.slice(2));
  const { header, body } = verdicts(options);
  if (options.command === 'generate') {
    const out = path.resolve(options.out ?? DEFAULT_CORPUS);
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, `${[...header, ...body].join('\n')}\n`);
    console.log(`minipoker-diff: ${body.join('; ')} written to ${out}`);
    return 0;
  }
  const corpus = path.resolve(options.corpus ?? DEFAULT_CORPUS);
  const kept = fs.readFileSync(corpus, 'utf8').split('\n').filter((line) => line !== '' && !line.startsWith('#'));
  if (kept.join('\n') !== body.join('\n')) {
    console.log(`minipoker-diff: the client (${path.basename(options.base)}) and ${corpus} DIFFER:\n  client ${body.join(' | ')}\n  corpus ${kept.join(' | ')}`);
    return 1;
  }
  console.log(`minipoker-diff: same as ${corpus}: ${body.join('; ')}`);
  return 0;
}

process.exit(main());
