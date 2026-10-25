#!/usr/bin/env node
// The Liêng differential machine: the label the CLIENT gives three cards against the server's (backend/src/Games.Lieng,
// Hand.Label). The client labels its own hand when it is turned up — "SÁP", "LIÊNG", "BỘ ĐỘI" or "n Điểm"
// (AloneLiengFullScreenGameView.ts:501) — and the result's label of the same hand comes from the server's `rh`
// (rankToText, :134-138). One rule a branch off and a player sees "LIÊNG" turn into "3 Điểm" on the result, no error
// anywhere. So the two are compared on EVERY hand: the 22,100 sets of three cards of a deck, each in all six orders.
//
//   node tools/lieng-diff/lieng-diff.mjs generate --client C:/SourceCode/Client [--out <file>]
//       asks the client's SHIPPED code (run headless, nothing of it copied here) for the label of every hand and writes the
//       corpus — by default backend/tests/Games.Lieng.Tests/TestData/client-labels.txt, which
//       Games.Lieng.Tests.ClientLabelsTests holds the C# rules against (CI has neither the client repository nor Node).
//
//   node tools/lieng-diff/lieng-diff.mjs check --client C:/SourceCode/Client [--corpus <file>] [--lieng <bundle>]
//       asks the client again and compares its verdicts with the corpus line for line: same client rules ⇒ same lines.
//       Run it against every client build before trusting the frozen corpus again — the reference bundle and the build
//       the players are served (--lieng <Client>/build/web-mobile/assets/lieng/index.<md5>.js).
//
// Options: --base <base bundle> (default <client>/_reference_original_js/base.js), --lieng <lieng bundle> (default
// <client>/_reference_original_js/lieng.js).
//
// What is the client's own code and what is transcribed here:
//   the client's     GameCard.decodeCard (MauBinh_CardLib.ts:46-52, the `base` bundle) — how a code becomes N (A = 14,
//                    and for Liêng 2 = 15); checkSap, checkLieng, checkBoDoi, getDiem, sortVector and their swap helper
//                    (AloneLiengFullScreenGameView.ts:571-625, 779-783, the `lieng` bundle) — cut out of the bundle text and
//                    evaluated in an empty context;
//   transcribed      the ORDER in which latBaiLieng asks them (:501: SÁP, then LIÊNG, then BỘ ĐỘI, else points) — and the
//                    bundle must hold that very line, character for character but its local names, or the machine stops.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const FORMAT = '# lieng-diff corpus v1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.Lieng.Tests/TestData/client-labels.txt');
const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
// Define.ts:348-361 — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51). Define.ts itself imports
// the engine and the views, so it is stubbed, never loaded.
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };
const LABEL_FUNCTIONS = ['checkBoDoi', 'checkLieng', 'checkSap', 'getDiem', 'sortVector'];
// :501, the client's local names left free: this.checkSap(T)?L="SÁP":this.checkLieng(T)?L="LIÊNG":this.checkBoDoi(T)?L="BỘ ĐỘI":(L=this.getDiem(T)+" Điểm"
const ORDER = /this\.checkSap\(([\w$]+)\)\?([\w$]+)="SÁP":this\.checkLieng\(\1\)\?\2="LIÊNG":this\.checkBoDoi\(\1\)\?\2="BỘ ĐỘI":\(\2=this\.getDiem\(\1\)\+" Điểm"/;
const COMBINATIONS = 22_100;

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) throw new Error(`The bundle has no module ${name}.`);
  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

// The text of `function(…){…}` starting at `from`, braces matched (the bodies hold no string with a brace).
function functionAt(text, from) {
  const open = text.indexOf('{', from);
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    if (text[i] === '{') depth++;
    else if (text[i] === '}' && --depth === 0) return text.slice(from, i + 1);
  }
  throw new Error(`No end to the function at ${from}.`);
}

const sha256 = (text) => crypto.createHash('sha256').update(text).digest('hex');

// GameCard of the `base` bundle, its two imports stubbed.
function loadGameCard(basePath) {
  const text = moduleText(fs.readFileSync(basePath, 'utf8'), 'MauBinh_CardLib.ts');
  const stubs = new Map([
    ['cc', { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } }],
    ['./Define.ts', { GameID: GAME_ID }],
  ]);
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
  vm.runInContext(text, context, { filename: 'MauBinh_CardLib.ts' });
  if (!exported?.GameCard) throw new Error('MauBinh_CardLib.ts exports no GameCard.');
  return { GameCard: exported.GameCard, sha256: sha256(text) };
}

// The five label functions of the `lieng` bundle and their swap helper, cut out and evaluated alone.
function loadLabels(liengPath) {
  const text = moduleText(fs.readFileSync(liengPath, 'utf8'), 'AloneLiengFullScreenGameView.ts');
  if (!ORDER.test(text)) throw new Error('The bundle no longer asks SÁP, LIÊNG, BỘ ĐỘI, then points (AloneLiengFullScreenGameView.ts:501): read the client again.');
  const parts = {};
  for (const name of LABEL_FUNCTIONS) {
    const found = [...text.matchAll(new RegExp(`[\\w$]+\\.${name}=function\\(`, 'g'))];
    if (found.length !== 1) throw new Error(`The bundle defines ${name} ${found.length} times, not once.`);
    parts[name] = functionAt(text, found[0].index + found[0][0].indexOf('function'));
  }
  const swap = parts.sortVector.match(/\b([\w$]+)\(e,t,l\)/);
  if (!swap) throw new Error('sortVector swaps through no helper the machine knows.');
  const helperAt = text.indexOf(`function ${swap[1]}(`);
  if (helperAt < 0) throw new Error(`The swap helper ${swap[1]} is not in the module.`);
  const helper = functionAt(text, helperAt);
  const source = `(function(){${helper};return {${LABEL_FUNCTIONS.map((n) => `${n}:${parts[n]}`).join(',')}};})()`;
  const view = vm.runInContext(source, vm.createContext({}), { filename: 'AloneLiengFullScreenGameView.labels' });
  return { view, sha256: sha256(source + ORDER.exec(text)[0]) };
}

// The client's label of three cards as latBaiLieng makes it, in one character: S, L, B or the points.
function labelOf(view, GameCard, codes) {
  const cards = codes.map((code) => {
    const card = new GameCard();
    card.decodeCard(code, GAME_ID.LIENG);
    return card;
  });
  const text = view.checkSap(cards) ? 'SÁP' : view.checkLieng(cards) ? 'LIÊNG' : view.checkBoDoi(cards) ? 'BỘ ĐỘI' : `${view.getDiem(cards)} Điểm`;
  if (text === 'SÁP') return 'S';
  if (text === 'LIÊNG') return 'L';
  if (text === 'BỘ ĐỘI') return 'B';
  const points = /^(\d) Điểm$/.exec(text);
  if (!points) throw new Error(`The client labelled ${codes} "${text}".`);
  return points[1];
}

const ORDERS = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];

// Every hand, ascending codes, with the one label the client gives it in all six orders.
function verdicts(options) {
  const { GameCard, sha256: baseSha } = loadGameCard(options.base);
  const { view, sha256: liengSha } = loadLabels(options.lieng);
  const lines = [];
  for (let a = 0; a < 52; a++) {
    for (let b = a + 1; b < 52; b++) {
      for (let c = b + 1; c < 52; c++) {
        const hand = [a, b, c];
        const labels = new Set(ORDERS.map((order) => labelOf(view, GameCard, order.map((i) => hand[i]))));
        if (labels.size !== 1) throw new Error(`The client labels ${hand} by the order of its cards: ${[...labels]}.`);
        lines.push(`${a} ${b} ${c} ${[...labels][0]}`);
      }
    }
  }
  if (lines.length !== COMBINATIONS) throw new Error(`${lines.length} hands, not ${COMBINATIONS}.`);
  return {
    header: [FORMAT, `# base ${path.basename(options.base)} MauBinh_CardLib.ts sha256 ${baseSha}`, `# lieng ${path.basename(options.lieng)} labels sha256 ${liengSha}`,
      '# a line: three card codes ascending, then the client\'s label — S "SÁP", L "LIÊNG", B "BỘ ĐỘI", 0-9 "n Điểm"'],
    lines,
  };
}

function parse(args) {
  const [command, ...rest] = args;
  const options = { command };
  for (let i = 0; i < rest.length; i++) {
    const key = rest[i].replace(/^--/, '');
    if (!['client', 'out', 'corpus', 'base', 'lieng'].includes(key) || rest[i + 1] === undefined) throw new Error(`Unknown or empty option ${rest[i]}.`);
    options[key] = rest[++i];
  }
  if (!['generate', 'check'].includes(command)) throw new Error('Usage: lieng-diff.mjs generate|check --client <client repository> [--out|--corpus <file>] [--base <bundle>] [--lieng <bundle>]');
  if (options.client) {
    options.base ??= path.join(options.client, '_reference_original_js', 'base.js');
    options.lieng ??= path.join(options.client, '_reference_original_js', 'lieng.js');
  }
  if (!options.base || !options.lieng) throw new Error('Give the client with --client <repository>, or both bundles with --base and --lieng.');
  return options;
}

function main() {
  const options = parse(process.argv.slice(2));
  const { header, lines } = verdicts(options);
  const counts = lines.reduce((count, line) => count.set(line.at(-1), (count.get(line.at(-1)) ?? 0) + 1), new Map());
  const tally = [...counts].sort().map(([label, n]) => `${label}:${n}`).join(' ');
  if (options.command === 'generate') {
    const out = path.resolve(options.out ?? DEFAULT_CORPUS);
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, `${[...header, ...lines, `# end ${lines.length}`].join('\n')}\n`);
    console.log(`lieng-diff: ${lines.length} hands written to ${out} (${tally})`);
    return 0;
  }
  const corpus = path.resolve(options.corpus ?? DEFAULT_CORPUS);
  const kept = fs.readFileSync(corpus, 'utf8').split('\n').filter((line) => line !== '' && !line.startsWith('#'));
  const differ = lines.findIndex((line, i) => line !== kept[i]);
  if (differ >= 0 || kept.length !== lines.length) {
    const at = differ >= 0 ? differ : Math.min(lines.length, kept.length);
    console.log(`lieng-diff: the client and ${corpus} DIFFER at hand ${at}: client "${lines[at]}", corpus "${kept[at]}"`);
    return 1;
  }
  console.log(`lieng-diff: the client (${path.basename(options.lieng)}) labels all ${lines.length} hands as the corpus does (${tally})`);
  return 0;
}

try {
  process.exitCode = main();
} catch (error) {
  console.error(`lieng-diff: ${error.message}`);
  process.exitCode = 2;
}
