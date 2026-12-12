// The client's own Mậu Binh rule code, run headless.
//
// The rules the client knows sit inside its table view (`AloneBinhFullScreenGameView.ts` of the shipped `binh` bundle):
// the row score `getMark` and its checks, the three comparisons it uses to say "Binh Lủng" while the player arranges,
// and `getMarkMauBinh`, which decides whether the BÁO BINH button shows. The view itself needs the engine, so it is not
// loaded: each rule method is cut out of the SHIPPED bundle text by name and evaluated in an empty `vm` context, with
// the three names the methods use from outside supplied here (`o` the for-of helper, `k` GameCard, `M` GameId). The card
// class comes from the `base` bundle the same way tools/tlmn-diff loads it. Nothing of the client is copied into this
// repository: the bundles' paths are arguments.
//
// Wire order of a hand (cs): [0..4] the five-card row the client labels "Chi 1", [5..9] "Chi 2", [10..12] the three-card
// row "Chi 3". The client holds it reversed (AloneBinhFullScreenGameView.ts:579-591: card i of `cs` is its card 12 − i,
// _chi1 = its cards 0..2, _chi2 = 3..7, _chi3 = 8..12), and every function below is called the way the view calls it.

import crypto from 'node:crypto';
import fs from 'node:fs';
import vm from 'node:vm';

const MODULE_PREFIX = 'System.register("chunks:///_virtual/';
const VIEW_MODULE = 'AloneBinhFullScreenGameView.ts';
const CARD_MODULE = 'MauBinh_CardLib.ts';

// Define.ts — the only values GameCard.decodeCard compares with (MauBinh_CardLib.ts:51), and AloneConfig.ts:23 Binh = 4.
const GAME_ID = { BACAY: 3, XITO: 7, BINH: 4, TIENLEN: 1, POKER: 6, LIENG: 5, SAM: 2, PHOM: 8, BLACK_JACK: 13 };
const ALONE_GAME_ID = { Binh: 4 };

// Every method a rule calls, and nothing that touches the engine.
const RULE_METHODS = [
  'getMark', 'checkTPS', 'checkTuQuy', 'checkCuLu', 'checkThung', 'checkSanh', 'checkSam', 'checkThu', 'checkDoi',
  'sortVector', 'sortVector2', 'indexA', 'push', 'eraseObject',
  'sosanhChi1', 'sosanhChi2vsChi1', 'sosanhChi3vsChi2', 'getDoi', 'getThu', 'getThung', 'getSpecialCard',
  'getMarkMauBinh', 'checkMauBinh3Sanh', 'checkMauBinh3Thung', 'checkMauBinh6Doi', 'checkMauBinhDongHoa',
  'checkMauBinhSanhRong', 'checkSanhRongDongHoa', 'listSort', 'listSodu',
];

function moduleText(bundle, name) {
  const start = bundle.indexOf(MODULE_PREFIX + name + '"');
  if (start < 0) {
    throw new Error(`The bundle has no module ${name}.`);
  }

  const next = bundle.indexOf(MODULE_PREFIX, start + MODULE_PREFIX.length);
  return bundle.slice(start, next < 0 ? bundle.length : next);
}

// `s.<name>=function(…){…}` exactly once in the module; the body is cut by brace depth, string literals skipped.
function methodSource(text, name) {
  const marker = `s.${name}=function`;
  const at = text.indexOf(marker);
  if (at < 0 || text.indexOf(marker, at + 1) >= 0) {
    throw new Error(`The view has ${at < 0 ? 'no' : 'more than one'} method ${name}.`);
  }

  let i = text.indexOf('{', at + marker.length);
  let depth = 0;
  for (; i < text.length; i++) {
    const ch = text[i];
    if (ch === '"' || ch === "'" || ch === '`') {
      for (i++; text[i] !== ch; i++) {
        if (text[i] === '\\') i++;
      }
    } else if (ch === '{') {
      depth++;
    } else if (ch === '}' && --depth === 0) {
      return 'function' + text.slice(at + marker.length, i + 1);
    }
  }

  throw new Error(`The method ${name} does not end.`);
}

// Babel's loose for-of helper over an array: all the view's rule methods ever iterate.
function forOf(array) {
  let index = 0;
  return () => (index >= array.length ? { done: true } : { done: false, value: array[index++] });
}

function loadGameCard(baseBundle) {
  const text = moduleText(baseBundle, CARD_MODULE);
  const exported = {};
  const context = vm.createContext({
    System: {
      register(id, dependencies, factory) {
        const declaration = factory((key, value) => {
          if (typeof key === 'object') Object.assign(exported, key);
          else exported[key] = value;
          return value;
        });
        const stubs = {
          cc: { cclegacy: { _RF: { push() {}, pop() {} } }, _decorator: { ccclass: () => (target) => target, property: () => () => {} } },
          './Define.ts': { GameID: GAME_ID },
        };
        dependencies.forEach((dependency, index) => {
          if (!(dependency in stubs)) throw new Error(`${id} imports ${dependency}, which is not stubbed.`);
          declaration.setters[index](stubs[dependency]);
        });
        declaration.execute();
      },
    },
  });
  vm.runInContext(text, context, { filename: CARD_MODULE });
  return { GameCard: exported.GameCard, sha256: sha256(text) };
}

const sha256 = (text) => crypto.createHash('sha256').update(text).digest('hex');

/** Loads the rule methods of the shipped `binh` bundle and the card class of the shipped `base` bundle. */
export function loadClientRules(binhPath, basePath) {
  const binh = fs.readFileSync(binhPath, 'utf8');
  const { GameCard, sha256: cardSha256 } = loadGameCard(fs.readFileSync(basePath, 'utf8'));
  const view = moduleText(binh, VIEW_MODULE);
  const sources = RULE_METHODS.map((name) => [name, methodSource(view, name)]);
  const factory = vm.runInNewContext(
    '(function (o, k, M) { var p = {};\n' + sources.map(([name, source]) => `p.${name} = ${source};`).join('\n') + '\nreturn p; })',
    {},
    { filename: VIEW_MODULE + '#rules' },
  );
  const proto = factory(forOf, GameCard, ALONE_GAME_ID);

  const card = (code) => {
    const decoded = new GameCard();
    decoded.decodeCard(code, GAME_ID.BINH);
    return decoded;
  };
  const cards = (codes) => codes.map(card);
  const item = (decoded) => ({ getCard: () => decoded });

  // A view with nothing but the rules and the hand: client order, as startGame lays it out (AloneBinh…:579-591).
  function arranged(cs) {
    if (cs.length !== 13) throw new Error('A hand is thirteen cards.');
    const view = Object.create(proto);
    view._thisPlayerCards = cs.map((_, i) => item(card(cs[12 - i])));
    view._chi1 = view._thisPlayerCards.slice(0, 3);
    view._chi2 = view._thisPlayerCards.slice(3, 8);
    view._chi3 = view._thisPlayerCards.slice(8, 13);
    return view;
  }

  const rows = (view) => [view._chi1, view._chi2, view._chi3].map((row) => row.map((i) => i.getCard()));

  return {
    modules: { [VIEW_MODULE]: sha256(view), [CARD_MODULE]: cardSha256 },
    methods: Object.fromEntries(sources.map(([name, source]) => [name, sha256(source)])),

    /** getMark of one row, the cards in the order given. */
    mark: (codes) => Object.create(proto).getMark(cards(codes)),

    /** sosanhChi1(a, b): two three-card rows. */
    compareThree: (a, b) => Object.create(proto).sosanhChi1(cards(a), cards(b)),

    /** sosanhChi3vsChi2(a, b): two five-card rows. */
    compareFive: (a, b) => Object.create(proto).sosanhChi3vsChi2(cards(a), cards(b)),

    /** sosanhChi2vsChi1(five, three): a five-card row against a three-card row (used by tools/maubinh-diff/go88-labels.mjs). */
    compareFiveWithThree: (five, three) => Object.create(proto).sosanhChi2vsChi1(cards(five), cards(three)),

    /** getSpecialCard(row, t), t = 1 "Chi 1" … 3 "Chi 3" (AloneBinh…:3629-3636). */
    multiplier: (codes, t) => Object.create(proto).getSpecialCard(cards(codes), t),

    /**
     * What the view decides for a hand laid out in wire order (updateTextBinh, AloneBinh…:2865-2980): the local code of
     * getMarkMauBinh (0, or 10…16), and the two comparisons whose `>= 0` keeps "Binh Lủng" off — middle against the
     * three-card row (sosanhChi2vsChi1) and the "Chi 1" row against the middle (sosanhChi3vsChi2).
     */
    hand(cs) {
      const view = arranged(cs);
      const [front, middle, back] = rows(view);
      const codes = [...view._chi1, ...view._chi2, ...view._chi3].map((i) => i.getCard().encodeCard());
      return {
        natural: view.getMarkMauBinh(codes),
        middleOverFront: view.sosanhChi2vsChi1(middle, front),
        backOverMiddle: view.sosanhChi3vsChi2(back, middle),
      };
    },
  };
}
