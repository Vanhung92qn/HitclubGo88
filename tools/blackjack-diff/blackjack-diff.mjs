#!/usr/bin/env node
// The Blackjack differential machine: what the CLIENT says of cards against the server's rules (backend/src/Games.Blackjack).
// The client counts and labels hands itself and decides which buttons to show (docs/HOP-DONG-BLACKJACK.md §7); the server decides
// what those hands are paid. A rule a branch off and a player sees "21" paid as a loss, or a Split button the server refuses, no
// error anywhere. So the two are compared on every hand a round can hold.
//
//   node tools/blackjack-diff/blackjack-diff.mjs generate --client C:/SourceCode/Client [--out <file>]
//       asks the client's SHIPPED code (run headless, nothing of it copied here) and writes the corpus — by default
//       backend/tests/Games.Blackjack.Tests/TestData/client-hands.txt, which Games.Blackjack.Tests.ClientHandsTests holds the C#
//       rules against (CI has neither the client repository nor Node).
//
//   node tools/blackjack-diff/blackjack-diff.mjs check --client C:/SourceCode/Client [--corpus <file>] [--blackjack <bundle>] [--base <bundle>]
//       asks the client again and compares it with the corpus line by line. Run it against every client build before trusting the
//       frozen corpus again (--blackjack <Client>/build/web-mobile/assets/blackjack/index.<md5>.js).
//
// What is the client's own code, taken from the bundle:
//   GameCard.decodeCard (MauBinh_CardLib.ts:46-52, `base`), with gameID 13 as the page calls it;
//   findBestPoint, setPoint, isBlackJack (AloneBlackJackPointIndicator.ts:152-187, `blackjack`), setPoint's label captured where it
//   calls _setPoint; canSplit (AloneBlackjackFullScreenGameView.ts:1504-1520, `blackjack`).
//
// What a line is:
//   H <codes,> <points> <label> <labelAfterSplit> <isBlackjack 0|1>   every hand of ranks A…10 a round can reach (hard count before the last
//                                                                     card at most 20: a hand stops at 21), one suit pattern;
//   P <a> <b> <points> <label> <labelAfterSplit> <isBlackjack> <canSplit 0|1>   every ordered pair of the 52 cards.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';

const FORMAT = '# blackjack-diff corpus v1';
const HERE = path.dirname(fileURLToPath(import.meta.url));
const DEFAULT_CORPUS = path.resolve(HERE, '../../backend/tests/Games.Blackjack.Tests/TestData/client-hands.txt');
const GAME_ID_BLACK_JACK = 13; // Define.ts:361
// AloneBlackJackPointIndicator.ts:316-322, and :178 is checked to pick among them so (loadClient).
const LABELS = { QUAC: 0, DU: 1, NGU_LINH: 2, XI_DACH: 3, XI_BANG: 4 };

function functionText(bundle, marker) {
  const at = bundle.indexOf(marker);
  if (at < 0) throw new Error(`The bundle has no ${marker}.`);
  if (bundle.indexOf(marker, at + marker.length) >= 0) throw new Error(`The bundle has ${marker} twice: which one is it?`);
  const start = at + marker.length - 'function'.length;
  let depth = 0;
  for (let i = bundle.indexOf('{', start); i < bundle.length; i++) {
    if (bundle[i] === '{') depth++;
    else if (bundle[i] === '}' && --depth === 0) return bundle.slice(start, i + 1);
  }
  throw new Error(`The bundle's ${marker} never closes.`);
}

// The minified helper createForOfIteratorHelperLoose the client's findBestPoint iterates with, under its local name `s`.
const FOR_OF = (items) => {
  let i = 0;
  return () => (i < items.length ? { done: false, value: items[i++] } : { done: true });
};

function loadClient(options) {
  const blackjack = fs.readFileSync(options.blackjack, 'utf8');
  // The bundle names its labels (`_i.QUAC`) and defines the numbers apart from the class; the restored source that is built spells them.
  const source = fs.readFileSync(path.join(options.client, 'assets/blackjack/_restored_scripts/r000/AloneBlackJackPointIndicator.ts'), 'utf8').replaceAll(String.fromCharCode(13), '');
  if (!source.includes('n > 21 ? o = 0 : i.length >= 3 && 21 === n ? o = 1 : 2 === i.length && 21 === n && (o = t ? 1 : 3);')) {
    throw new Error('The client no longer labels hands as AloneBlackJackPointIndicator.ts:178 did: read it again.');
  }
  const base = fs.readFileSync(options.base, 'utf8');
  const context = vm.createContext({
    s: FOR_OF,
    n: { BINH: 4, POKER: 6, BACAY: 3, BLACK_JACK: GAME_ID_BLACK_JACK },
    _i: LABELS,
  });
  const evaluate = (text) => vm.runInContext(`(${text})`, context);

  const decodeCard = evaluate(functionText(base, 'e.decodeCard=function'));
  const indicator = {
    findBestPoint: evaluate(functionText(blackjack, '.findBestPoint=function')),
    setPoint: evaluate(functionText(blackjack, 'r.setPoint=function')),
    isBlackJack: evaluate(functionText(blackjack, '.isBlackJack=function')),
    _setPoint(point, label) { this.said = { point, label }; },
  };
  const canSplit = evaluate(functionText(blackjack, '.canSplit=function'));
  const card = (code) => {
    const it = { getCode: () => code };
    decodeCard.call(it, code, GAME_ID_BLACK_JACK);
    it.getCard = () => it;
    return it;
  };
  return {
    say(codes) {
      const cards = codes.map(card);
      indicator.setPoint(cards, false);
      const { point, label } = indicator.said;
      indicator.setPoint(cards, true);
      const afterSplit = indicator.said.label;
      return { point, label, afterSplit, blackjack: indicator.isBlackJack(cards) ? 1 : 0 };
    },
    canSplit: (a, b) => (canSplit({ _hand_2: { cards: [] }, _cards: [card(a), card(b)] }) ? 1 : 0),
  };
}

// Hands of ranks 1 (ace) … 10, each multiset once, a hand ending when its hard count passes 20.
function* reachable() {
  function* grow(ranks, hard, lowest) {
    if (ranks.length) yield ranks;
    if (hard > 20) return;
    for (let rank = lowest; rank >= 1; rank--) yield* grow([...ranks, rank], hard + rank, rank);
  }
  yield* grow([], 0, 10);
}

function lines(client) {
  const out = [FORMAT];
  for (const ranks of reachable()) {
    const codes = ranks.map((rank, index) => ((rank - 1) * 4) + (index % 4));
    const said = client.say(codes);
    out.push(`H ${codes.join(',')} ${said.point} ${said.label} ${said.afterSplit} ${said.blackjack}`);
  }
  for (let a = 0; a < 52; a++) {
    for (let b = 0; b < 52; b++) {
      const said = client.say([a, b]);
      out.push(`P ${a} ${b} ${said.point} ${said.label} ${said.afterSplit} ${said.blackjack} ${client.canSplit(a, b)}`);
    }
  }
  return out;
}

function main() {
  const [command, ...rest] = process.argv.slice(2);
  const options = {};
  for (let i = 0; i < rest.length; i += 2) options[rest[i].replace(/^--/, '')] = rest[i + 1];
  if (!options.client || !['generate', 'check'].includes(command)) {
    console.error('usage: blackjack-diff.mjs generate|check --client <Client> [--out <file>] [--corpus <file>] [--blackjack <bundle>] [--base <bundle>]');
    process.exit(2);
  }
  options.blackjack ??= path.join(options.client, '_reference_original_js/blackjack.js');
  options.base ??= path.join(options.client, '_reference_original_js/base.js');
  const written = lines(loadClient(options));
  if (written.length < 2_704 + 1_000) throw new Error(`Only ${written.length} lines: the enumeration saw too little.`);
  if (command === 'generate') {
    const file = options.out ?? DEFAULT_CORPUS;
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, written.join('\n') + '\n');
    console.log(`${written.length - 1} hands written to ${file}`);
    return;
  }
  const corpus = fs.readFileSync(options.corpus ?? DEFAULT_CORPUS, 'utf8').trimEnd().split('\n');
  let differ = 0;
  for (let i = 0; i < Math.max(corpus.length, written.length); i++) {
    if (corpus[i] !== written[i] && differ++ < 20) console.error(`line ${i + 1}: corpus ${corpus[i]} / client ${written[i]}`);
  }
  console.log(`${written.length - 1} hands compared, ${differ} differ`);
  process.exit(differ === 0 ? 0 : 1);
}

main();
