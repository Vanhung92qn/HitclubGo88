#!/usr/bin/env node
// Sâm on the gen-B clients (Go88, Hitclub: bundle `samlocremake`): what the CLIENT suggests and lets a player send, for the
// server's PairStraights rules (backend/src/Games.SamLoc/PairStraights) to be held to.
//
//   node tools/sam-diff/go88-recommend.mjs generate --assets H:/out/go88_moi_PROJECT/assets --out <file>
//       [--seed <n>] [--tables <n>] [--leads <n>]
//   node tools/sam-diff/go88-recommend.mjs check --assets <dir> --corpus <file> [path options]
//       regenerates the corpus from its own header with the client at --assets and compares it line by line: the same
//       verdicts, or exit 1. Hitclub has the same files under other T### numbers:
//       --helpers subgames/samlocremake/scripts/T670 --controller subgames/samlocremake/scripts/T671/SamLocRemakeController.ts
//       --constant subgames/samlocremake/scripts/T671/SamLocRemakeConstant.ts --game scripts/T643/MessageCardGameHandler.ts
//
// The client lights the cards a player may pick and turns its PLAY button off when there is none (checkRecommend,
// SamLocRemakeController.ts:734-750); a dark card cannot be picked (GameCardSprite.ts:413); the PLAY button sends a pick only
// when it passes its own test (onBtnDanhBai, :1145-1168). Three sets come of it, for each (table, hand):
//   G  what the client suggests: the plays getListRecommendCards gives (SamLocRemakeCardBlockHelper.ts:3-23), the list
//      checkRecommend keeps;
//   B  what the client sends: every pick of lit cards that onBtnDanhBai sends; with nothing on the table every pick of the
//      hand, lit whole and the button on at the seat's turn (:619);
//   R  what the server's rules take: computed by Games.SamLoc.Tests.PairStraightsClientCorpusTests from the corpus.
// The test asks G ⊆ R, R ⊆ B, R = B when leading, and a named refusal for every play in B and not in R.
// After the random tables come a few built ones (crafted below): hands no deal brings to a table, on which the client still
// sends a play the rules refuse.
//
// What is the client's own code and what is written here:
//   the client's     the five helper modules of samlocremake whole (CardLib, CardsTypeHelper, GetCardsHeigherHelper,
//                    RecommendCardsHelper, CardBlockHelper; `import` lines dropped, each name they import given from the
//                    module that exports it, `export` dropped), the CARD_TYPE and ESamLocRemakePlayerState enums, the bodies
//                    of checkRecommend and onBtnDanhBai cut out of SamLocRemakeController.ts, GameCardSprite.decodeCard
//                    (scripts/T604) — all run in empty contexts;
//   written here     a card: N and S from decodeCard, isBlackFace, isSelected, and setCardSelected's guard (GameCardSprite.ts:
//                    413: a dark card is never picked); CardSet.setBlackFace (CardSet.ts:154-162) and getListCardSelected
//                    (:352-358: the picked cards in the order shown, a new array each call); the popup and the request as
//                    recorders; a hand shown weakest first — the client never sorts it, it shows the server's order, and the
//                    PairStraights server deals that order (a debt of the wiring, SO-LUAT §7): isThreePairsStraight and
//                    isFourPairsStraight read the cards in the order given (CardsTypeHelper.ts:45-58) and onBtnDanhBai sorts
//                    only a copy (:1148).
//
// Corpus lines, masks in hex over the hand's cards in ascending CODE order (bit i = the i-th smallest code):
//   T <table codes, 52-bit mask> <hand codes, 52-bit mask> <lit> <button 0|1> G <mask,…|-> B <mask,…|->
//   L <hand codes, 52-bit mask> <B as a 1,024-bit map over every pick of the hand, 256 hex digits>
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';

import { DECK, HAND, code, generator, rankOf } from './corpus.mjs';

const FORMAT = '# go88-recommend corpus v1';
const DEFAULT_SEED = 20261213;
const DEFAULT_TABLES = 8000;
const DEFAULT_LEADS = 1200;
const STREAM = { TABLE: 21, LEAD: 22 };

function option(name, fallback) {
  const at = process.argv.indexOf(name);
  return at < 0 ? fallback : process.argv[at + 1];
}

function fail(message) {
  console.error(`FAIL: ${message}`);
  process.exit(1);
}

const sha256 = (data) => crypto.createHash('sha256').update(data).digest('hex');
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

// `export enum NAME { A = 1, … }` of a file, as an object.
function enumOf(text, name, file) {
  const at = text.indexOf(`export enum ${name} {`);
  if (at < 0) fail(`${file} has no enum ${name}`);
  const values = {};
  for (const [, key, value] of bodyAt(text, at).matchAll(/(\w+) = (\d+),/g)) values[key] = Number(value);
  return { values, line: lineOf(text, at) };
}

// ── the client ───────────────────────────────────────────────────────────────────────────────────────────────────────
function loadClient(assets) {
  const helpers = path.resolve(assets, option('--helpers', 'subgames/samlocremake/scripts/T669'));
  const controllerPath = path.resolve(assets, option('--controller', 'subgames/samlocremake/scripts/T670/SamLocRemakeController.ts'));
  const constantPath = path.resolve(assets, option('--constant', 'subgames/samlocremake/scripts/T670/SamLocRemakeConstant.ts'));
  const gamePath = path.resolve(assets, option('--game', 'scripts/T642/MessageCardGameHandler.ts'));
  const spritePath = path.resolve(assets, option('--sprite', 'scripts/T604/GameCardSprite.ts'));
  const sources = [];
  const read = (file) => {
    const text = fs.readFileSync(file, 'utf8');
    sources.push(`${path.basename(file)} ${sha256(text).slice(0, 16)}`);
    return text;
  };

  const constant = read(constantPath);
  const CARD_TYPE = enumOf(constant, 'CARD_TYPE', constantPath).values;
  for (const name of ['SINGLE', 'PAIRS', 'THREE_OF_A_KIND', 'FOUR_OF_A_KIND', 'THREE_PAIRS_STRAIGHT', 'STRAIGHT', 'FOUR_PAIRS_STRAGHT']) {
    if (!(name in CARD_TYPE)) fail(`CARD_TYPE has no ${name}`);
  }

  const GAME = enumOf(read(gamePath), 'GAME', gamePath).values;
  if (GAME.SAM === undefined) fail('GAME has no SAM');

  // GameCardSprite is constructed once by the client's own code, for a bound it fills by hand (RecommendCardsHelper.ts:24-26).
  class GameCardSprite {
    constructor() {
      this.N = 0;
      this.S = 0;
    }
  }

  const exported = {};
  // A module whole, `import` lines dropped and every name they import given; what it exports, as an object.
  function load(file, given) {
    const text = read(file);
    const body = [];
    const names = [];
    for (const line of text.split('\n')) {
      const imported = /^import (?:\{ ([\w, ]+) \}|(\w+)) from "([^"]+)";$/.exec(line);
      if (imported) {
        for (const name of (imported[1] ?? imported[2]).split(', ')) {
          if (!(name in given)) fail(`${path.basename(file)} imports ${name} from ${imported[3]}: not given`);
        }
        continue;
      }
      if (/^import /.test(line)) fail(`${path.basename(file)}: an import this machine does not read: ${line}`);
      const named = /^export (?:const (\w+) = |function (\w+)\()/.exec(line);
      if (named) {
        names.push(named[1] ?? named[2]);
        body.push(line.slice('export '.length));
      } else if (/^export /.test(line)) {
        fail(`${path.basename(file)}: an export this machine does not read: ${line}`);
      } else {
        body.push(line);
      }
    }
    const module = vm.runInNewContext(`(function () {\n${body.join('\n')}\nreturn { ${names.join(', ')} };\n})()`, { ...given }, { filename: path.basename(file) });
    Object.assign(exported, module);
    return module;
  }

  const notCalled = () => fail('a client function this machine never calls was called');
  load(path.join(helpers, 'SamLocRemakeCardLib.ts'), { GameCard: notCalled, GameID: {} });
  load(path.join(helpers, 'SamLocRemakeCardsTypeHelper.ts'), exported);
  load(path.join(helpers, 'SamLocRemakeGetCardsHeigherHelper.ts'), exported);
  load(path.join(helpers, 'SamLocRemakeRecommendCardsHelper.ts'), { ...exported, GameCardSprite, CARD_TYPE });
  load(path.join(helpers, 'SamLocRemakeCardBlockHelper.ts'), exported);

  const controller = read(controllerPath);
  const PlayerState = enumOf(controller, 'ESamLocRemakePlayerState', controllerPath).values;
  const methodOf = (head) => {
    const at = controller.indexOf(`  ${head} {`);
    if (at < 0) fail(`${controllerPath} has no ${head}`);
    const body = bodyAt(controller, at);
    return { body, line: lineOf(controller, at), end: lineOf(controller, at + body.length) };
  };
  const recommend = methodOf('checkRecommend(t)');
  const button = methodOf('onBtnDanhBai()');
  const said = { popup: null, sent: null };
  const context = vm.createContext({
    ...exported,
    ESamLocRemakePlayerState: PlayerState,
    CommonPrefabsManager: { getInstance: () => ({ showPopupMessageUtil: (message) => { said.popup = message; } }) },
    SamLocRemakeRequestHandler: { getInstance: () => ({ requestDanhBai: (codes) => { said.sent = codes; } }) },
  });
  const checkRecommend = vm.runInContext(`(function (t) ${recommend.body})`, context, { filename: 'SamLocRemakeController.ts#checkRecommend' });
  const onBtnDanhBai = vm.runInContext(`(function () ${button.body})`, context, { filename: 'SamLocRemakeController.ts#onBtnDanhBai' });

  const sprite = read(spritePath);
  const decodeAt = sprite.indexOf('  decodeCard(t, e = -1) {');
  if (decodeAt < 0) fail(`${spritePath} has no decodeCard(t, e = -1)`);
  const decodeCard = vm.runInContext(
    `(function (t, e) { if (e === undefined) e = -1; ${bodyAt(sprite, decodeAt).slice(1, -1)} })`,
    vm.createContext({ GAME }),
  );

  console.log(`client ${assets}: checkRecommend ${path.basename(controllerPath)}:${recommend.line}-${recommend.end}, `
    + `onBtnDanhBai :${button.line}-${button.end}, CARD_TYPE ${path.basename(constantPath)}, decodeCard ${path.basename(spritePath)}:${lineOf(sprite, decodeAt)}`);
  return { exported, checkRecommend, onBtnDanhBai, decodeCard, GAME, PlayerState, said, sources };
}

// A card as the client holds it.
function cardOf(client, serverCode) {
  const card = {
    N: 0,
    S: 0,
    serverCode: 0,
    gameID: client.GAME.SAM,
    isBlackFace: false,
    isSelected: false,
    setBlackFace(t = true) { this.isBlackFace = t; },
    // GameCardSprite.ts:413: the selection changes unless it is the same, and a dark card is never picked.
    setCardSelected(t) { if (!(this.isSelected === t || (this.isBlackFace && t))) this.isSelected = t; },
  };
  client.decodeCard.call(card, serverCode, client.GAME.SAM);
  return card;
}

// The client's own hand: CardSet.setBlackFace (CardSet.ts:154-162), getListCardSelected (:352-358), getListCardIDSelected.
function cardSetOf(cards) {
  return {
    listCardNodes: cards,
    setBlackFace(t) { for (const card of cards) card.setBlackFace(!!t); },
    getListCardSelected() { return cards.filter((card) => card.isSelected); },
    getListCardIDSelected() { return cards.filter((card) => card.isSelected).map((card) => card.serverCode); },
  };
}

const byStrength = (a, b) => rankOf(a) - rankOf(b) || (a % 4) - (b % 4);
const mask52 = (codes) => codes.reduce((mask, c) => mask | (1n << BigInt(c)), 0n).toString(16).padStart(13, '0');

// What the client does for a seat to play `hand` on `onTable` (empty: it leads), the hand shown weakest first.
function verdicts(client, onTable, hand) {
  const shown = hand.slice().sort(byStrength).map((c) => cardOf(client, c));
  const tableCards = onTable.slice().sort(byStrength).map((c) => cardOf(client, c));
  const position = new Map(hand.slice().sort((a, b) => a - b).map((c, i) => [c, i]));
  const maskOf = (cards) => cards.reduce((mask, card) => mask | (1 << position.get(card.serverCode)), 0);
  const self = {
    _thisPlayerView: { state: client.PlayerState.DANH_BAI },
    myCardSet: cardSetOf(shown),
    btnDanhBai: { active: true },
    listCardOnTable: tableCards,
    listRecommendCards: null,
    _khongThaoTac: true,
  };

  let suggested = [];
  if (tableCards.length > 0) {
    // The seat's turn: every card lit and the button on (:619), then what the play on the table leaves lit (:730, :734-750).
    client.checkRecommend.call(self, tableCards);
    suggested = [...new Set(self.listRecommendCards.map(maskOf))].sort((a, b) => a - b);
  }

  const lit = shown.filter((card) => !card.isBlackFace);
  const sent = [];
  if (self.btnDanhBai.active) {
    for (let pick = 1; pick < 1 << lit.length; pick++) {
      lit.forEach((card, i) => card.setCardSelected(((pick >> i) & 1) === 1));
      client.said.popup = null;
      client.said.sent = null;
      client.onBtnDanhBai.call(self);
      const chosen = shown.filter((card) => card.isSelected);
      if (client.said.sent !== null) {
        if (client.said.popup !== null || client.said.sent.length !== chosen.length || client.said.sent.some((c, i) => c !== chosen[i].serverCode)) {
          fail(`the PLAY button sent ${client.said.sent} for the pick ${chosen.map((card) => card.serverCode)}`);
        }
        sent.push(maskOf(chosen));
      } else if (client.said.popup === null) {
        fail(`the PLAY button neither sent nor refused the pick ${chosen.map((card) => card.serverCode)}`);
      }
    }
    lit.forEach((card) => card.setCardSelected(false));
  }

  return { lit: maskOf(lit), button: self.btnDanhBai.active, suggested, sent: sent.sort((a, b) => a - b) };
}

// ── the corpus ───────────────────────────────────────────────────────────────────────────────────────────────────────
const SUITS = [0, 1, 2, 3];
const TWO = 15;
const ACE = 14;
const valueRank = (value) => (value === 1 ? ACE : value === 2 ? TWO : value);
const pairsFrom = (rng, low, pairs) => Array.from({ length: pairs }, (_, k) => rng.suits(2).map((s) => code(low + k, s))).flat();

// What may lie on the table: every shape the PairStraights rules play, the highest and lowest of each, twos on purpose.
export const TABLE_KINDS = ['single', 'single two', 'pair', 'pair of twos', 'triple', 'three twos', 'four', 'straight', 'three pairs', 'four pairs'];
function table(rng) {
  const kind = rng.pick([8, 7, 7, 3, 5, 2, 10, 9, 10, 9]);
  switch (kind) {
    case 0: return { kind, cards: [code(3 + rng.below(12), rng.below(4))] };
    case 1: return { kind, cards: [code(TWO, rng.below(4))] };
    case 2: { const r = 3 + rng.below(12); return { kind, cards: rng.suits(2).map((s) => code(r, s)) }; }
    case 3: return { kind, cards: rng.suits(2).map((s) => code(TWO, s)) };
    case 4: { const r = 3 + rng.below(12); return { kind, cards: rng.suits(3).map((s) => code(r, s)) }; }
    case 5: return { kind, cards: rng.suits(3).map((s) => code(TWO, s)) };
    case 6: { const r = 3 + rng.below(12); return { kind, cards: SUITS.map((s) => code(r, s)) }; }
    case 7: {
      const length = 3 + rng.below(8);
      const lowest = 1 + rng.below(15 - length);
      return { kind, cards: Array.from({ length }, (_, k) => code(valueRank(lowest + k), rng.below(4))) };
    }
    case 8: return { kind, cards: pairsFrom(rng, 3 + rng.below(11), 3) };
    default: return { kind, cards: pairsFrom(rng, 3 + rng.below(10), 4) };
  }
}

// A hand that cannot hold the table's cards, built so that the interesting things happen: the table's own ranks, fours of a
// kind, pairs in a row (twos on top among them), twos, long runs.
function hand(rng, onTable) {
  const used = new Set(onTable);
  const free = [];
  for (let c = 0; c < DECK; c++) if (!used.has(c)) free.push(c);
  const size = rng.below(5) === 0 ? 1 + rng.below(HAND) : HAND;
  const cards = [];
  const take = (c) => {
    const at = free.indexOf(c);
    if (at >= 0 && cards.length < size) { free.splice(at, 1); cards.push(c); }
  };
  const pairsOf = (low, pairs) => { for (let k = 0; k < pairs; k++) for (const s of rng.suits(2 + rng.below(2))) take(code(low + k, s)); };

  const mode = rng.pick([6, 8, 7, 4, 9, 6, 5, 6, 5]);
  if (mode === 1) for (const c of onTable) for (const s of rng.suits(4)) take(code(rankOf(c), s));
  if (mode === 2) { const r = 3 + rng.below(13); for (const s of SUITS) take(code(r, s)); }
  if (mode === 3) { const r = 3 + rng.below(11); for (const rank of [r, r + 1 + rng.below(12 - r)]) for (const s of SUITS) take(code(rank, s)); }
  if (mode === 4) { const pairs = 3 + rng.below(2); pairsOf(3 + rng.below(14 - pairs), pairs); }
  if (mode === 5) { const r = 3 + rng.below(12); for (const s of SUITS) take(code(r, s)); pairsOf(3 + rng.below(10), 3 + rng.below(2)); }
  if (mode === 6) for (const s of rng.suits(1 + rng.below(3))) take(code(TWO, s));
  if (mode === 7) pairsOf(rng.below(2) === 0 ? 13 : 12, rng.below(2) === 0 ? 3 : 4);
  if (mode === 8) { const lowest = 1 + rng.below(6); for (let k = 0; k < 8; k++) for (const s of rng.suits(1 + rng.below(2))) take(code(valueRank(lowest + k), s)); }
  rng.shuffle(free);
  while (cards.length < size) cards.push(free.pop());
  return cards.sort((a, b) => a - b);
}

// Hands that win at the deal, so never reach a table, on which the client sends a play the rules refuse; random hands almost
// never are one. On three pairs from `low` (suits ♠♣):
//   five pairs in a row from low − 1 (low ≤ 11): the four pairs from low − 1 are suggested and light the table's lowest rank,
//     the three pairs from low + 1 light the rest, so the four pairs from `low` can be picked and the button sends them —
//     refusal 18 (FourPairStraightFromTheTablesLowestPair); the hand is five pairs (InstantWinKind.FivePairs);
//   the four twos and the pairs Q, K, A: the four twos are suggested and light the twos, the three pairs Q-K-A light the rest,
//     so Q-Q-K-K-A-A-2-2 can be picked and is sent — refusal 17 (FourPairStraightWithTwosOnLowerThreePairs); the hand is the
//     four twos (InstantWinKind.FourTwos).
const QUEEN = 12;
function* crafted() {
  const pairsOfSuits = (low, pairs, suits) => Array.from({ length: pairs }, (_, k) => suits.map((s) => code(low + k, s))).flat();
  for (let low = 4; low <= 11; low++) {
    yield { onTable: pairsOfSuits(low, 3, [0, 1]), cards: [...pairsOfSuits(low - 1, 1, [0, 1]), ...pairsOfSuits(low, 3, [2, 3]), ...pairsOfSuits(low + 3, 1, [0, 1])] };
  }

  for (let low = 3; low <= 11; low++) {
    yield { onTable: pairsOfSuits(low, 3, [0, 1]), cards: [...SUITS.map((s) => code(TWO, s)), ...pairsOfSuits(QUEEN, 3, [2, 3])] };
  }
}

function* corpus(client, seed, tables, leads) {
  const counts = { kinds: TABLE_KINDS.map(() => 0), suggested: 0, sent: 0, dark: 0, leadSent: 0, crafted: 0 };
  const list = (masks) => (masks.length === 0 ? '-' : masks.map((m) => m.toString(16)).join(','));
  const line = (onTable, cards) => {
    const { lit, button, suggested, sent } = verdicts(client, onTable, cards);
    counts.suggested += suggested.length;
    counts.sent += sent.length;
    counts.dark += button ? 0 : 1;
    return `T ${mask52(onTable)} ${mask52(cards)} ${lit.toString(16)} ${button ? 1 : 0} G ${list(suggested)} B ${list(sent)}`;
  };
  for (let i = 0; i < tables; i++) {
    const rng = generator(seed, STREAM.TABLE, i);
    const { kind, cards: onTable } = table(rng);
    const cards = hand(rng, onTable);
    counts.kinds[kind]++;
    yield line(onTable, cards);
  }

  for (const { onTable, cards } of crafted()) {
    if (new Set([...onTable, ...cards]).size !== onTable.length + cards.length || cards.length !== HAND) fail('a built hand is not ten cards off the table');
    counts.crafted++;
    yield line(onTable, cards.sort((a, b) => a - b));
  }

  for (let i = 0; i < leads; i++) {
    const rng = generator(seed, STREAM.LEAD, i);
    const cards = hand(rng, []);
    const { sent } = verdicts(client, [], cards);
    const map = new Uint8Array(128);
    for (const m of sent) map[m >> 3] |= 1 << (m & 7);
    counts.leadSent += sent.length;
    yield `L ${mask52(cards)} ${Buffer.from(map).toString('hex')}`;
  }

  console.log(`tables ${tables} (${TABLE_KINDS.map((name, k) => `${name} ${counts.kinds[k]}`).join(', ')}) and ${counts.crafted} built: ${counts.suggested} plays suggested, `
    + `${counts.sent} picks sent, ${counts.dark} with the PLAY button off; leads ${leads}: ${counts.leadSent} picks sent`);
}

const mode = process.argv[2];
const assets = option('--assets');
if (!['generate', 'check'].includes(mode) || !assets) {
  console.error('usage: go88-recommend.mjs generate|check --assets <gen-B client assets dir> (--out <file> | --corpus <file>) [options]');
  process.exit(2);
}

const client = loadClient(assets);
if (mode === 'generate') {
  const seed = Number(option('--seed', DEFAULT_SEED));
  const tables = Number(option('--tables', DEFAULT_TABLES));
  const leads = Number(option('--leads', DEFAULT_LEADS));
  const out = option('--out') ?? fail('--out <file>');
  const lines = [FORMAT, `# seed ${seed} tables ${tables} leads ${leads}`, `# client ${client.sources.join(' · ')}`, ...corpus(client, seed, tables, leads)];
  fs.writeFileSync(out, `${lines.join('\n')}\n`);
  console.log(`wrote ${out}: ${lines.length - 3} lines, body sha256 ${sha256(lines.slice(3).join('\n')).slice(0, 16)}`);
} else {
  const file = option('--corpus') ?? fail('--corpus <file>');
  const frozen = fs.readFileSync(file, 'utf8').split('\n').filter((line) => line.length > 0);
  if (frozen[0] !== FORMAT) fail(`${file} is not a ${FORMAT}`);
  const head = /^# seed (\d+) tables (\d+) leads (\d+)$/.exec(frozen[1]) ?? fail(`${file}: no seed line`);
  console.log(`frozen ${frozen[2]}`);
  const body = frozen.slice(3);
  let at = 0;
  for (const line of corpus(client, Number(head[1]), Number(head[2]), Number(head[3]))) {
    if (line !== body[at]) fail(`line ${at + 4} of ${file} differs:\n  frozen ${body[at]}\n  now    ${line}`);
    at++;
  }
  if (at !== body.length) fail(`${file} has ${body.length} lines, the client gives ${at}`);
  console.log(`OK: ${at} lines, the same verdicts; body sha256 ${sha256(body.join('\n')).slice(0, 16)}`);
}
