// node --test e2e/blackjack-rules.test.mjs
// The second reading of Blackjack's money against the owner's rules by hand, then against the corpus the server's rules settled
// (testdata/blackjack-money.jsonl, kept true by Games.Blackjack.Tests.MoneyCorpusTests): every line, every player, every coin.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { count, handReturn, moneyOf } from './blackjack-rules.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const code = (rank, suit = 0) => (rank - 1) * 4 + suit;

test('a hand counts its best total', () => {
  assert.equal(count([code(1), code(13)]), 21);
  assert.equal(count([code(1), code(1), code(9)]), 21);
  assert.equal(count([code(13), code(12), code(2)]), 22);
  assert.equal(count([code(1), code(6)]), 17);
});

test('hands are paid by the rules image', () => {
  const natural = { cards: [code(1), code(13)], bet: 1000 };
  const nineteen = { cards: [code(10), code(9)], bet: 1000 };
  assert.equal(handReturn(natural, false, [code(10), code(9)]), 2500);
  assert.equal(handReturn(natural, true, [code(10), code(9)]), 2000); // After a split it is a plain 21.
  assert.equal(handReturn(natural, false, [code(13, 1), code(1, 1)]), 1000);
  assert.equal(handReturn(nineteen, false, [code(13, 1), code(1, 1)]), 0);
  assert.equal(handReturn(nineteen, false, [code(10), code(9)]), 1000);
  assert.equal(handReturn(nineteen, false, [code(10), code(8)]), 2000);
  assert.equal(handReturn(nineteen, false, [code(10), code(6), code(13)]), 2000);
  assert.equal(handReturn({ cards: [code(10), code(6), code(13)], bet: 1000 }, false, [code(10), code(6), code(13)]), 0);
});

test('the corpus: every player of every round, to the coin', () => {
  const lines = fs.readFileSync(path.join(here, 'testdata/blackjack-money.jsonl'), 'utf8').trim().split('\n').map((line) => JSON.parse(line));
  assert.equal(lines.length, 1500);
  const seen = { split: 0, double: 0, insurance: 0, surrender: 0, even: 0, pair: 0 };
  for (const line of lines) {
    const money = moneyOf(line);
    for (const [player, entry] of money) {
      assert.equal(entry.in, line.in[player], `round ${line.n}, player ${player}: in`);
      assert.equal(entry.back, line.back[player], `round ${line.n}, player ${player}: back`);
    }
    for (const seat of line.seats) {
      seen.split += seat.hands.length === 2 ? 1 : 0;
      seen.double += seat.hands.some((hand) => hand.cards.length === 3 && hand.bet > seat.bet) ? 1 : 0;
      seen.insurance += seat.insurance > 0 ? 1 : 0;
      seen.surrender += seat.exit === 1 ? 1 : 0;
      seen.even += seat.exit === 2 ? 1 : 0;
    }
    seen.pair += line.pairs.length;
  }
  for (const [what, times] of Object.entries(seen)) assert.ok(times > 3, `${what}: ${times}`);
});
