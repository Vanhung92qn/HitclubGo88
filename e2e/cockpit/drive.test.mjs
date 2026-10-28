// node --test e2e/cockpit/drive.test.mjs — the cockpit's choice rules (drive.js) on known hands: what a shedding brain
// leads and answers (Tiến Lên by rank then suit, Sâm by rank only), the melds a Phỏm brain lays — each one a meld by the
// lane's independent rules (e2e/phom-rules.mjs isMeld) — and the rows a Mậu Binh brain arranges (bottom ≥ middle ≥ top).
// drive.js runs in a bare sandbox: building the rules needs no engine. COCKPIT_DRIVE points at another drive.js (a mutant).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';
import { isMeld } from '../phom-rules.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const window = {};
vm.runInNewContext(fs.readFileSync(process.env.COCKPIT_DRIVE || path.join(here, 'drive.js'), 'utf8'), { window, setTimeout, console });
const { tienLen, sam, phomMelds, binhPlan, pkEval, pkCmp } = window.__drive._rules;
const name = (c) => window.__drive.name(c);

// "As" → 0, "Kh" → 51, as e2e/phom-rules.test.mjs writes cards.
const C = (text) => {
  const face = { A: 1, J: 11, Q: 12, K: 13 }[text.slice(0, -1)] ?? Number(text.slice(0, -1));
  return (face - 1) * 4 + 'scdh'.indexOf(text.at(-1));
};
const S = (text) => (text ? text.split(' ').map(C) : []);
const N = (text) => S(text).map(name).join(' ');
const choice = (rules, hand, table, mayPass) => {
  const p = rules.choose(S(hand), S(table), mayPass, new Set());
  return p ? `${p.k.type} ${p.cards.map(name).join(' ')}` : 'pass';
};

test('a shedding brain leads a combination holding its lowest card', () => {
  assert.equal(choice(tienLen, '3s 3c 7d 9s Kh', '', false), `pair ${N('3s 3c')}`);
  assert.equal(choice(tienLen, '3s 4c 5d 6s 10h', '', false), `straight ${N('3s 4c 5d 6s')}`);
});

test('a lowest card that would go alone gives way to the longest play without a 2 — except 3♠', () => {
  assert.equal(choice(tienLen, '4d 6c 6d 9s', '', false), `pair ${N('6c 6d')}`);
  assert.equal(choice(tienLen, '3s 6c 6d 9s', '', false), `single ${N('3s')}`);
  assert.equal(choice(tienLen, '4d 2c 2d 9s', '', false), `single ${N('4d')}`);
});

test('a shedding brain answers with the same kind and length, the lowest that is still higher, else passes', () => {
  assert.equal(choice(tienLen, '7d 7h 9s', '5s 5c', true), `pair ${N('7d 7h')}`);
  assert.equal(choice(tienLen, '7s 8c 9d Qs', '4s 5c 6d', true), `straight ${N('7s 8c 9d')}`);
  assert.equal(choice(tienLen, '10s Jc', '9d 9h', true), 'pass');
});

test('Tiến Lên ranks a single by suit too; Sâm by rank only', () => {
  assert.equal(choice(tienLen, '7s 8s', '7h', true), `single ${N('8s')}`);
  assert.equal(choice(tienLen, '7h 9s', '7s', true), `single ${N('7h')}`);
  assert.equal(choice(sam, '7h 9s', '7s', true), `single ${N('9s')}`);
});

test('the Phỏm brain lays melds of the rules and throws the rest', () => {
  const { melds, deadwood } = phomMelds(S('3s 4s 5s 7d 7h 7c Kh Qd 2c'));
  assert.equal(melds.length, 2);
  for (const meld of melds) assert.ok(isMeld(meld), `not a meld: ${meld.map(name).join(' ')}`);
  // [...x]: an array of this realm — one made in the sandbox is never deep-strict-equal to one made here.
  assert.deepEqual([...deadwood].sort((a, b) => a - b), S('2c Qd Kh').sort((a, b) => a - b));
});

test('the Mậu Binh brain arranges bottom ≥ middle ≥ top with all thirteen cards', () => {
  const hand = S('2d Kd Qd 9d 7d 8s 8h Kc 6s Qs 3h 2h 5s');
  const plan = binhPlan(hand);
  assert.ok(plan);
  assert.deepEqual([...plan.back, ...plan.middle, ...plan.front].sort((a, b) => a - b), hand.slice().sort((a, b) => a - b));
  assert.equal(pkEval(plan.back)[0], 5, 'the five diamonds go to the bottom as a flush');
  assert.ok(pkCmp(pkEval(plan.back), pkEval(plan.middle)) >= 0);
  assert.ok(pkCmp(pkEval(plan.middle), pkEval(plan.front)) >= 0);
});

test('the row comparison the order check rests on: a top of A K Q over a middle of A 9 7 5 3 would foul', () => {
  // Best-of-thirteen, then best-of-the-rest cannot itself put a row above the one below it; the order check guards the
  // comparison, and at the table the client's own "Binh Lủng" label stops a submit.
  assert.ok(pkCmp(pkEval(S('Ah 9s 7d 5c 3h')), pkEval(S('As Kd Qc'))) < 0);
  assert.ok(pkCmp(pkEval(S('9h 9s 7d 5c 3h')), pkEval(S('As Kd Qc'))) > 0, 'a pair in the middle beats a high card on top');
  assert.ok(pkCmp(pkEval(S('9h 9s 7d 5c 3h')), pkEval(S('Js Jd 2c'))) < 0, 'a higher pair on top fouls');
});
