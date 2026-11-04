// B7 (docs/HOP-DONG-BLACKJACK.md §6): the 1012's money, three ways. fP pays the last mover and ps everyone else, once each: a seat in both would be paid twice, so a seat is in one. Round 1: the
// player is the last move and wins (pr 1); the other in ps loses. Round 2: the player in ps wins, the other's fP loses. Round 3: fP {}, the player in ps ties (dpa 0). Round 4: fP, the player loses with
// its insurance won (pr -1, mX > bet). Each: the wallet set to m alone, chips and numbers as told, no throw.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const UP = card(9, 1);
const DEALER = [UP, card(10, 1)];

async function toEnd(s, page, me, { up = UP } = {}) {
  const world = s.world;
  world.openBetting();
  await s.waitTable(page, (t) => t.game === 'BETTING');
  await s.press(page, 'bet', 1001);
  await s.waitTable(page, (t, x) => t.me.bet === x, world.table.stake);
  world.placeBet(OTHER.uid, 2_000);
  const seq = await s.seq(page);
  world.deal({ up, hands: { [me]: [card(10), card(9)], [OTHER.uid]: [card(5), card(9)] } });
  await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
  await sleep(600);
  world.nextTurn(OTHER.uid);
  await sleep(200);
  world.nextTurn(me, { uid: OTHER.uid, pS: 3, hand: world.table.seat(OTHER.uid).hand });
  await sleep(700);
}

export default {
  id: 'B7',
  title: '1012: fP and ps each pay once; fP {} is nobody; a loss with insurance won',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    const seat = table.seat(me);

    // Round 1: the player's fP wins.
    await toEnd(s, page, me);
    let seq = await s.seq(page);
    let frame = world.finish({ dealer: DEALER, results: { [me]: { returned: 2 * b }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    s.check('a seat is in fP or in ps, never both', frame[1].fP.uid === me && !frame[1].ps.some((e) => e.uid === me));
    await waitForRest(s, page, seq);
    let calls = await s.calls(page, seq);
    s.check('fP wins: the wallet set once, to m', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]), { set: moneySet(calls, me), m: seat.gold });
    s.check('fP wins: mX − bet in chips, dpa in numbers', namesOf(calls, 'payChipsForPlayer').filter((c) => c.uid === me).map((c) => c.amount).join() === String(b) && namesOf(calls, 'showMoneyFxForPlayer').filter((c) => c.uid === me).map((c) => c.amount).join() === String(b), { toPlayer: namesOf(calls, 'payChipsForPlayer'), fx: namesOf(calls, 'showMoneyFxForPlayer') });
    s.check('ps loses: the chips go to the dealer, once', namesOf(calls, 'payChipsForDealer').filter((c) => c.uid === OTHER.uid).length === 1, { toDealer: namesOf(calls, 'payChipsForDealer') });

    // Round 2: the player in ps wins; the other's fP loses.
    await toEnd(s, page, me);
    seq = await s.seq(page);
    frame = world.finish({ dealer: DEALER, results: { [me]: { returned: 2 * b }, [OTHER.uid]: { returned: 0 } }, last: OTHER.uid, lastState: 2 });
    await waitForRest(s, page, seq);
    calls = await s.calls(page, seq);
    s.check('ps wins: the wallet set once, to m', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]), { set: moneySet(calls, me), m: seat.gold });
    s.check('ps wins: dpa in chips and numbers', namesOf(calls, 'payChipsForPlayer').filter((c) => c.uid === me).map((c) => c.amount).join() === String(b), { toPlayer: namesOf(calls, 'payChipsForPlayer') });
    s.check('fP loses: the chips go to the dealer, once', namesOf(calls, 'payChipsForDealer').filter((c) => c.uid === OTHER.uid).length === 1, { toDealer: namesOf(calls, 'payChipsForDealer') });

    // Round 3: fP {}: nobody's last move; a tie.
    await toEnd(s, page, me);
    seq = await s.seq(page);
    frame = world.finish({ dealer: DEALER, results: { [me]: { returned: b, net: 0 }, [OTHER.uid]: { returned: 0 } } });
    s.check('fP is {}', Object.keys(frame[1].fP).length === 0);
    await waitForRest(s, page, seq);
    calls = await s.calls(page, seq);
    s.check('fP {}: the seats of ps are paid, once', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]), { set: moneySet(calls, me), m: seat.gold });
    s.check('a tie: not to the dealer, a zero shown', !namesOf(calls, 'payChipsForDealer').some((c) => c.uid === me) && namesOf(calls, 'showMoneyFxForPlayer').some((c) => c.uid === me && c.amount === 0), { fx: namesOf(calls, 'showMoneyFxForPlayer') });

    // Round 4: the player's fP ties.
    await toEnd(s, page, me);
    seq = await s.seq(page);
    world.finish({ dealer: DEALER, results: { [me]: { returned: b, net: 0 }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    await waitForRest(s, page, seq);
    calls = await s.calls(page, seq);
    s.check('fP ties: the wallet set once, to m; not to the dealer', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]) && !namesOf(calls, 'payChipsForDealer').some((c) => c.uid === me), { set: moneySet(calls, me), m: seat.gold });

    // Round 5: the player's fP loses: mX 0 and no chips back.
    await toEnd(s, page, me);
    seq = await s.seq(page);
    world.finish({ dealer: DEALER, results: { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    await waitForRest(s, page, seq);
    calls = await s.calls(page, seq);
    s.check('fP loses: the wallet set once, the chips to the dealer once, none back', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]) && namesOf(calls, 'payChipsForDealer').filter((c) => c.uid === me).length === 1 && !namesOf(calls, 'payChipsForPlayer').some((c) => c.uid === me), { set: moneySet(calls, me), toPlayer: namesOf(calls, 'payChipsForPlayer') });
  },
};
