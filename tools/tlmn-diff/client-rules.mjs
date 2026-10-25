// The client's own Tiến Lên rule code, run headless.
//
// Two modules of the client's `base` bundle hold every rule the client knows: `MauBinh_CardLib.ts` (class GameCard:
// how a card code is decoded) and `DemLa_CardLib.ts` (shapes, and "the first set in this hand that beats that play").
// Both are pure — no engine call, no global — so the SHIPPED JavaScript is cut out of the bundle text and evaluated in
// an empty `vm` context whose only global is the bundle format's `System.register`. Nothing of the client is copied
// into this repository: the bundle's path is an argument.
//
// What the two modules do not contain is how the table view USES them. Those three decisions are transcribed below,
// each next to the client lines it mirrors (TLFS = Client/assets/tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts):
//   classify()   — the shapes the PLAY button accepts                         TLFS:461
//   canSend()    — would the PLAY button send these cards on that table?      TLFS:447-466 (onDanhBai)
//   selectable() — which cards may be picked, and is the PLAY button there?   TLFS:1315-1363 (checkCard)

import crypto from 'node:crypto';
import fs from 'node:fs';
import vm from 'node:vm';

const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
const RULE_MODULES = ['MauBinh_CardLib.ts', 'DemLa_CardLib.ts'];

// Define.ts:348-361 — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51). Define.ts itself
// imports the engine and the views, so it is stubbed, never loaded.
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };

// One character per shape in a corpus: nothing, single, pair, triple, four of a kind, straight, three and four pair-straights.
export const LABEL = { NONE: '-', SINGLE: '1', PAIR: '2', TRIPLE: '3', FOUR: '4', STRAIGHT: 'S', THREE_PAIRS: 'X', FOUR_PAIRS: 'Y' };

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) {
    throw new Error(`The bundle has no module ${name}.`);
  }

  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

/** Loads the two rule modules of a `base` bundle and answers the client's verdicts. */
export function loadClientRules(bundlePath) {
  const bundle = fs.readFileSync(bundlePath, 'utf8');
  const registry = new Map();
  const stubs = new Map([
    ['cc', { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } }],
    ['./Define.ts', { GameID: GAME_ID }],
  ]);
  const context = vm.createContext({
    System: {
      register(id, dependencies, factory) {
        const exported = {};
        const declaration = factory((key, value) => {
          if (typeof key === 'object') {
            Object.assign(exported, key);
          } else {
            exported[key] = value;
          }

          return value;
        });
        dependencies.forEach((dependency, index) => {
          const module = stubs.get(dependency) ?? registry.get(dependency);
          if (!module) {
            throw new Error(`${id} imports ${dependency}, which is neither a rule module nor a stub.`);
          }

          declaration.setters[index](module);
        });
        declaration.execute();
        registry.set('./' + id.replace('chunks:///_virtual/', ''), exported);
      },
    },
  });

  const modules = RULE_MODULES.map((name) => {
    const text = moduleText(bundle, name);
    vm.runInContext(text, context, { filename: name });
    return { name, sha256: crypto.createHash('sha256').update(text).digest('hex') };
  });

  const GameCard = registry.get('./MauBinh_CardLib.ts').GameCard;
  const Lib = registry.get('./DemLa_CardLib.ts').default;
  const card = (code) => {
    const decoded = new GameCard();
    decoded.decodeCard(code, GAME_ID.TIENLEN);
    return decoded;
  };

  // TLFS:461 — one card is always sent as it is; two or more must be one of these six after sortVector(n, false).
  function classify(codes) {
    const n = codes.map(card);
    if (n.length === 0) return LABEL.NONE;
    if (n.length === 1) return LABEL.SINGLE;
    Lib.sortVector(n, false);
    if (Lib.isPairs(n)) return LABEL.PAIR;
    if (Lib.isThreeOfAKind(n)) return LABEL.TRIPLE;
    if (Lib.isFourOfAKind(n)) return LABEL.FOUR;
    if (Lib.isStraight(n)) return LABEL.STRAIGHT;
    if (Lib.isThreePairsStraight(n)) return LABEL.THREE_PAIRS;
    if (Lib.isFourPairsStraight(n)) return LABEL.FOUR_PAIRS;
    return LABEL.NONE;
  }

  // TLFS:447-466, branch for branch. `n` are the selected cards, `t` the cards of the play on the table.
  function canSend(selectedCodes, tableCodes) {
    const n = selectedCodes.map(card);
    const t = tableCodes.map(card);
    if (n.length === 0) return false; // "Bạn chưa chọn bài để đánh!"
    if (n.length >= 2) {
      Lib.sortVector(n, false);
      if (!(Lib.isPairs(n) || Lib.isThreeOfAKind(n) || Lib.isFourOfAKind(n) || Lib.isStraight(n) || Lib.isThreePairsStraight(n) || Lib.isFourPairsStraight(n))) {
        return false; // "Bài đánh không hợp lệ!"
      }

      if (t.length > 0) {
        if (Lib.isFourPairsStraight(n) && Lib.isThreePairsStraight(t)) {
          // sent as it is
        } else if (Lib.getRecommendCards(t, n).length !== n.length) {
          return false;
        }
      }
    } else if (t.length > 0 && n.length !== t.length) {
      return false;
    }

    return true; // sendDanhBai()
  }

  // TLFS:1315-1363. With nothing on the table every card may be picked. Otherwise the client asks the library for an
  // answer from the whole hand; none ⇒ the PLAY button is hidden and every card greyed; else the cards that may be
  // picked are the union of the library's answers over EVERY subset of the hand.
  function selectable(handCodes, tableCodes) {
    if (tableCodes.length === 0) {
      return { play: true, codes: new Set(handCodes) };
    }

    const t = tableCodes.map(card);
    const i = handCodes.map(card);
    const e = Lib.getRecommendCards(t, i);
    if (e.length === 0) {
      return { play: false, codes: new Set() };
    }

    const picked = new Set(e.map((c) => c.serverCode));
    for (let size = 1; size <= i.length; size++) {
      const subsets = [];
      Lib.getCombination(i, i.length, size, subsets);
      for (const subset of subsets) {
        for (const c of Lib.getRecommendCards(t, subset)) {
          picked.add(c.serverCode);
        }
      }
    }

    return { play: true, codes: picked };
  }

  return { modules, classify, canSend, selectable };
}
