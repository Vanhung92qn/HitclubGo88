#!/usr/bin/env node
// The Xì Tố raise slider (docs/THIET-KE-XI-TO.md X9, docs/VA-CLIENT.md): runs setBetsListView and getBetMoneyOnSliderWith of
// the client's AlonePokerRaisePopup.ts — cut out of the SOURCE text by name, nothing of it copied here — on fake tables, and
// prints the slider's distinct stops over every position 0..100. Xì Tố (gid 7) must stop at 0 (send disabled), b … 20b while
// below the cap, then the cap — exactly what the server takes (Round.RaiseRange); Liêng (5) and Poker (6) must stop where
// the original file stops.
//
//   git -C <Client> show main:assets/poker/_restored_scripts/r000/AlonePokerRaisePopup.ts > original.ts
//   node tools/xito-diff/raise-slider.mjs <Client>/assets/poker/_restored_scripts/r000/AlonePokerRaisePopup.ts original.ts
//
// Exit 0 when every table passes. Given the original file as the patched one, the gid 7 tables fail.
import fs from 'node:fs';
import vm from 'node:vm';

function method(text, name) {
  const at = text.indexOf(`    ${name}(`);
  if (at < 0) throw new Error(`no ${name}`);
  const open = text.indexOf('{', at);
  let depth = 0;
  for (let i = open; i < text.length; i++) {
    if (text[i] === '{') depth++;
    else if (text[i] === '}' && --depth === 0) return `function ${text.slice(at + 4, i + 1)}`;
  }
  throw new Error(`no end to ${name}`);
}

// rollupPluginModLoBabelHelpers.createForOfIteratorHelperLoose, as the popup uses it.
const forOf = (items) => { let i = 0; return () => (i < items.length ? { done: false, value: items[i++] } : { done: true }); };

function load(path) {
  const text = fs.readFileSync(path, 'utf8');
  const source = `({ setBetsListView: ${method(text, 'setBetsListView')}, getBetMoneyOnSliderWith: ${method(text, 'getBetMoneyOnSliderWith')} })`;
  return vm.runInContext(source, vm.createContext({ s: forOf }));
}

function stops(lib, gameID, bet, mine, others) {
  const player = (money) => ({ _money: money, _currentBet: 0, getCurrentState: () => 0 });
  const me = player(mine);
  const view = { gameID, bet, _currentMaxBet: 0, _thisPlayerView: me, players: [me, ...others.map(player)], sortList: (list) => list.sort((a, b) => a - b) };
  const popup = { _mostSteps: 0, hafl() {} };
  lib.setBetsListView.call(popup, view, () => {});
  const seen = [];
  for (let p = 0; p <= 100; p++) {
    const value = lib.getBetMoneyOnSliderWith.call(popup, p);
    if (seen.at(-1) !== value) seen.push(value);
  }
  return { limit: popup._betLimit, seen };
}

const [patched, original] = [load(process.argv[2]), load(process.argv[3])];
const tables = [
  ['cap 25b', 500, 12_500, [20_000]],
  ['cap 20b', 500, 10_000, [30_000]],
  ['cap 7b', 500, 3_500, [30_000]],
  ['cap 0.6b', 500, 300, [30_000]],
  ['cap 300b', 500, 150_000, [200_000, 400_000]],
  ['cap 20.5b', 500, 10_250, [30_000]],
];
let failures = 0;
for (const [name, bet, mine, others] of tables) {
  for (const gameID of [7, 5, 6]) {
    const now = stops(patched, gameID, bet, mine, others);
    const before = stops(original, gameID, bet, mine, others);
    const show = (r) => r.seen.map((v) => (v % bet === 0 ? `${v / bet}b` : `${v}`)).join(' ');
    if (gameID === 7) {
      // b ... min(20b, below the cap) by b, then the cap; 0 first (send disabled).
      const want = [0];
      for (let k = 1; k <= 20 && k * bet < now.limit; k++) want.push(k * bet);
      want.push(now.limit);
      const ok = JSON.stringify(want) === JSON.stringify(now.seen);
      failures += ok ? 0 : 1;
      console.log(`${ok ? 'OK  ' : 'FAIL'} gid 7 ${name}: ${show(now)}`);
    } else {
      const ok = JSON.stringify(now) === JSON.stringify(before);
      failures += ok ? 0 : 1;
      console.log(`${ok ? 'OK  ' : 'FAIL'} gid ${gameID} ${name}: unchanged (${now.seen.length} stops, last ${now.seen.at(-1)})`);
    }
  }
}
console.log(failures === 0 ? 'ALL OK' : `${failures} FAILED`);
process.exitCode = failures === 0 ? 0 : 1;
