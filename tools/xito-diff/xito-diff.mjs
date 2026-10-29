#!/usr/bin/env node
// The Xì Tố differential machine: the label the CLIENT gives five cards against the server's (backend/src/Games.XiTo,
// Hand.Label). The client labels its own hand after every card it is dealt — "MẬU THẦU" … "THÙNG PHÁ SẢNH"
// (AloneXitoFullScreenGameView.ts:507-516, from getMark: AlonePokerHand.ts:32-33 → AloneCardLib.ts:325-329) — and the
// result's label of the same hand comes from the server's `rh` (rankToText, AloneXitoFullScreenGameView.ts:162-166). One
// rule a branch off and a player sees "SẢNH" on its last card turn into "Mậu thầu" on the result, no error anywhere. So
// the two are compared on EVERY hand: the 201,376 sets of five of the 32 cards (7 … A), each in all 120 orders.
//
//   node tools/xito-diff/xito-diff.mjs generate --client C:/SourceCode/Client [--out <file>]
//       asks the client's SHIPPED code (run headless, nothing of it copied here) for the label of every hand and writes the
//       corpus — by default backend/tests/Games.XiTo.Tests/TestData/client-labels.txt, which
//       Games.XiTo.Tests.ClientLabelsTests holds the C# rules against (CI has neither the client repository nor Node).
//
//   node tools/xito-diff/xito-diff.mjs check --client C:/SourceCode/Client [--corpus <file>] [--poker <bundle>] [--xito <bundle>]
//       asks the client again and compares its verdicts with the corpus hand for hand: same client rules ⇒ same corpus.
//       Run it against every client build before trusting the frozen corpus again — the reference bundles and the build
//       the players are served (--poker <Client>/build/web-mobile/assets/poker/index.<md5>.js, --xito …/xito/index.<md5>.js).
//
// Options: --base <base bundle> (default <client>/_reference_original_js/base.js), --poker <poker bundle> (default
// <client>/_reference_original_js/poker.js), --xito <xito bundle> (default <client>/_reference_original_js/xito.js).
//
// What is the client's own code and what is transcribed here:
//   the client's     GameCard.decodeCard (MauBinh_CardLib.ts:46-52, the `base` bundle) — how a code becomes N (A = 14) and S,
//                    called with the page's gameID 7 as the betting page does (AlonePokerFullScreenGameView.ts, `new z;
//                    i.decodeCard(t, this.gameID)`); the whole module AloneCardLib.ts (the `poker` bundle) — getMark and
//                    every check it asks — evaluated in an empty context, its two imports stubbed;
//   transcribed      the thresholds by which the Xì Tố page turns getMark's number into words (:507-516) — and the `xito`
//                    bundle must hold that very chain, character for character but its local names, or the machine stops.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const FORMAT = '# xito-diff corpus v1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.XiTo.Tests/TestData/client-labels.txt');
const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
// Define.ts:348-361 — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51). Define.ts itself imports
// the engine and the views, so it is stubbed, never loaded.
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };
// AloneConfig.ts:19-29 — AloneCardLib asks only GameId.Binh, for encodeCard, whose value it never reads.
const ALONE_GAME_ID = { Tienlen: 1, Sam: 2, Bacay: 3, Binh: 4, Lieng: 5, Poker: 6, Xito: 7, Phom: 8, BlackJack: 13 };
// :507-516, the client's local names left free:
// 0===Y&&(j="MẬU THẦU"),Y>68&&(j="ĐÔI"),Y>136&&(j="THÚ"),Y>204&&(j="XÁM CÔ"),Y>272&&(j="SẢNH"),Y>340&&(j="THÙNG"),
// Y>408&&(j="CÙ LŨ"),Y>476&&(j="TỨ QUÝ"),Y>544&&(j="THÙNG PHÁ SẢNH") — then ";" in the reference bundle, "," in the build.
const WORDS = ['MẬU THẦU', 'ĐÔI', 'THÚ', 'XÁM CÔ', 'SẢNH', 'THÙNG', 'CÙ LŨ', 'TỨ QUÝ', 'THÙNG PHÁ SẢNH'];
const ABOVE = [68, 136, 204, 272, 340, 408, 476, 544];
const CHAIN = new RegExp(
  `var ([\\w$]+)=([\\w$]+)\\(([\\w$]+)\\),([\\w$]+)="";0===\\1&&\\(\\4="${WORDS[0]}"\\)`
  + ABOVE.map((above, i) => `,\\1>${above}&&\\(\\4="${WORDS[i + 1]}"\\)`).join('') + '[;,]');
// The 32 cards of Xì Tố on the wire: A (0-3) and 7 … K (24-51) (docs/HOP-DONG-XI-TO.md §1).
const DECK = [0, 1, 2, 3, ...Array.from({ length: 28 }, (_, i) => 24 + i)];
const COMBINATIONS = 201_376;
const PER_LINE = 64;

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) throw new Error(`The bundle has no module ${name}.`);
  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

const sha256 = (text) => crypto.createHash('sha256').update(text).digest('hex');

// One module of a bundle evaluated alone, its imports stubbed; what it exports.
function loadModule(bundlePath, name, stubs) {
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

const ENGINE = { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } };

function loadClient(options) {
  const card = loadModule(options.base, 'MauBinh_CardLib.ts', new Map([['cc', ENGINE], ['./Define.ts', { GameID: GAME_ID }]]));
  if (!card.exported?.GameCard) throw new Error('MauBinh_CardLib.ts exports no GameCard.');
  const lib = loadModule(options.poker, 'AloneCardLib.ts', new Map([['cc', ENGINE], ['./AloneConfig.ts', { GameId: ALONE_GAME_ID }]]));
  if (!lib.exported?.AloneCardLib?.getMark) throw new Error('AloneCardLib.ts exports no AloneCardLib.getMark.');
  const xito = fs.readFileSync(options.xito, 'utf8');
  const chain = CHAIN.exec(xito);
  if (!chain) throw new Error('The xito bundle no longer words getMark as AloneXitoFullScreenGameView.ts:507-516 did: read the client again.');
  return { GameCard: card.exported.GameCard, getMark: lib.exported.AloneCardLib.getMark, hashes: [card.sha256, lib.sha256, sha256(chain[0])] };
}

// The client's label of five cards as the Xì Tố page makes it, as the index of its words (0 "MẬU THẦU" … 8 "THÙNG PHÁ SẢNH").
function labelOf(client, codes) {
  const cards = codes.map((code) => {
    const card = new client.GameCard();
    card.decodeCard(code, GAME_ID.XITO);
    return card;
  });
  const mark = client.getMark(cards);
  let words = '';
  if (mark === 0) words = WORDS[0];
  ABOVE.forEach((above, i) => { if (mark > above) words = WORDS[i + 1]; });
  const label = WORDS.indexOf(words);
  if (label < 0) throw new Error(`The client gives ${codes} the mark ${mark}, which the page words as nothing.`);
  return label;
}

function permutations(items) {
  if (items.length <= 1) return [items];
  return items.flatMap((item, i) => permutations([...items.slice(0, i), ...items.slice(i + 1)]).map((rest) => [item, ...rest]));
}

const ORDERS = permutations([0, 1, 2, 3, 4]);

// Every hand of the 32 cards, codes ascending, in lexicographic order, with the one label the client gives it in all 120 orders.
function verdicts(options) {
  const client = loadClient(options);
  const labels = [];
  const n = DECK.length;
  for (let a = 0; a < n; a++) {
    for (let b = a + 1; b < n; b++) {
      for (let c = b + 1; c < n; c++) {
        for (let d = c + 1; d < n; d++) {
          for (let e = d + 1; e < n; e++) {
            const hand = [DECK[a], DECK[b], DECK[c], DECK[d], DECK[e]];
            const seen = new Set(ORDERS.map((order) => labelOf(client, order.map((i) => hand[i]))));
            if (seen.size !== 1) throw new Error(`The client labels ${hand} by the order of its cards: ${[...seen].map((i) => WORDS[i])}.`);
            labels.push([...seen][0]);
          }
        }
      }
    }
  }
  if (labels.length !== COMBINATIONS) throw new Error(`${labels.length} hands, not ${COMBINATIONS}.`);
  const [baseSha, pokerSha, xitoSha] = client.hashes;
  return {
    header: [FORMAT, `# base ${path.basename(options.base)} MauBinh_CardLib.ts sha256 ${baseSha}`, `# poker ${path.basename(options.poker)} AloneCardLib.ts sha256 ${pokerSha}`,
      `# xito ${path.basename(options.xito)} labels sha256 ${xitoSha}`,
      `# every five of the 32 cards (codes ${DECK.join(' ')}), codes ascending, in lexicographic order: one character a hand, ${PER_LINE} a line,`,
      `# the client's label — ${WORDS.map((words, i) => `${i} "${words}"`).join(', ')}`],
    labels: labels.join(''),
  };
}

function parse(args) {
  const [command, ...rest] = args;
  const options = { command };
  for (let i = 0; i < rest.length; i++) {
    const key = rest[i].replace(/^--/, '');
    if (!['client', 'out', 'corpus', 'base', 'poker', 'xito'].includes(key) || rest[i + 1] === undefined) throw new Error(`Unknown or empty option ${rest[i]}.`);
    options[key] = rest[++i];
  }
  if (!['generate', 'check'].includes(command)) throw new Error('Usage: xito-diff.mjs generate|check --client <client repository> [--out|--corpus <file>] [--base|--poker|--xito <bundle>]');
  if (options.client) {
    options.base ??= path.join(options.client, '_reference_original_js', 'base.js');
    options.poker ??= path.join(options.client, '_reference_original_js', 'poker.js');
    options.xito ??= path.join(options.client, '_reference_original_js', 'xito.js');
  }
  if (!options.base || !options.poker || !options.xito) throw new Error('Give the client with --client <repository>, or the three bundles with --base, --poker and --xito.');
  return options;
}

function main() {
  const options = parse(process.argv.slice(2));
  const { header, labels } = verdicts(options);
  const counts = [...labels].reduce((count, label) => count.set(label, (count.get(label) ?? 0) + 1), new Map());
  const tally = [...counts].sort().map(([label, n]) => `${label}:${n}`).join(' ');
  if (options.command === 'generate') {
    const out = path.resolve(options.out ?? DEFAULT_CORPUS);
    const lines = labels.match(new RegExp(`.{1,${PER_LINE}}`, 'g'));
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, `${[...header, ...lines, `# end ${labels.length}`].join('\n')}\n`);
    console.log(`xito-diff: ${labels.length} hands written to ${out} (${tally})`);
    return 0;
  }
  const corpus = path.resolve(options.corpus ?? DEFAULT_CORPUS);
  const kept = fs.readFileSync(corpus, 'utf8').split('\n').filter((line) => line !== '' && !line.startsWith('#')).join('');
  const differ = [...labels].findIndex((label, i) => label !== kept[i]);
  if (differ >= 0 || kept.length !== labels.length) {
    const at = differ >= 0 ? differ : Math.min(labels.length, kept.length);
    console.log(`xito-diff: the client and ${corpus} DIFFER at hand ${at}: client "${labels[at]}", corpus "${kept[at]}"`);
    return 1;
  }
  console.log(`xito-diff: the client (${path.basename(options.poker)}, ${path.basename(options.xito)}) labels all ${labels.length} hands as the corpus does (${tally})`);
  return 0;
}

try {
  process.exitCode = main();
} catch (error) {
  console.error(`xito-diff: ${error.message}`);
  process.exitCode = 2;
}
