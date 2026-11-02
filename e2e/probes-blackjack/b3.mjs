// B3 (docs/HOP-DONG-BLACKJACK.md §5, §6): the dealer shows an ace. Round 1: a hand of 16 gets BẢO HIỂM, no Chịu thua; a tap sends 1006; 1006's answer takes the insrc off the wallet and
// sets the mark; the dealer has a blackjack: 1012 from the checking phase pays insurance 2:1 — the hand lost, mX the insurance's return, net 0. Round 2: a blackjack gets LẤY TIỀN HOÀ; a tap
// sends 1005; its answer pays once; the dealer has none and plays on; the seat that took it is in no entry of the 1012 and its wallet stays. Round 3: nobody takes anything, the dealer has
// none: 1004 opens the turns as it does for any up card.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const ACE = card(1, 2);

async function dealtAgainstAnAce(s, page, me, hand) {
  const world = s.world;
  world.openBetting();
  await s.waitTable(page, (t) => t.game === 'BETTING');
  await s.press(page, 'bet', 1001);
  await s.waitTable(page, (t, b) => t.me.bet === b, world.table.stake);
  world.placeBet(OTHER.uid, 2_000);
  const seq = await s.seq(page);
  world.deal({ up: ACE, hands: { [me]: hand, [OTHER.uid]: [card(5), card(9)] } });
  await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
  await sleep(500);
}

export default {
  id: 'B3',
  title: 'an ace up: insurance and a dealer blackjack from the checking phase; even money and play on; neither',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;

    // Round 1.
    await dealtAgainstAnAce(s, page, me, [card(9), card(7)]);
    let t = await s.table(page);
    s.check('16 against an ace: BẢO HIỂM, not Chịu thua nor Lấy tiền hoà', t.buttons.insurance && !t.buttons.surrender && !t.buttons.evenMoney, { buttons: t.buttons });
    await s.shot(page, 'insurance-offered');
    const insured = await s.press(page, 'insurance', 1006);
    s.check('a tap sends 1006 {}', Boolean(insured) && Object.keys(insured.frame[3]).length === 1, { body: insured?.frame[3] });
    const seat = table.seat(me);
    const cost = Math.floor(b / 2);
    seat.gold -= cost;
    seat.insurance = cost;
    world.toTable([5, { cmd: 1006, uid: me, insrc: cost, m: seat.gold }]);
    await s.waitTable(page, (t) => t.me.insured);
    t = await s.table(page);
    s.check('1006: the wallet is m, the mark is on', t.me.money === seat.gold && t.me.insured && t.me.bet === b, { me: t.me });
    await s.shot(page, 'insured');

    // The dealer's blackjack, from the checking phase: no fP, the insurance paid 2:1 (returned = 3 × cost), the hand lost: pr −1 though the money is up.
    let seq = await s.seq(page);
    const end = world.finish({ dealer: [ACE, card(13)], results: { [me]: { returned: 3 * cost, net: 3 * cost - b, result: -1 }, [OTHER.uid]: { returned: 0 } } });
    s.check('the frame has fP {}', Object.keys(end[1].fP).length === 0, { fP: end[1].fP });
    await s.waitTable(page, (t) => t.game === 'FINISHED');
    await s.waitTable(page, (t) => t.dealer.length === 2 && t.dealer[1] !== -1, undefined, 8_000);
    t = await s.table(page);
    s.check('from the checking phase, the hole card is turned', t.dealer[1] === card(13), { dealer: t.dealer });
    await s.shot(page, 'dealer-blackjack');
    await waitForRest(s, page, seq);
    let calls = await s.calls(page, seq);
    s.check('no previousTurn for fP {} did anything: the wallet set once, to m', JSON.stringify(moneySet(calls, me)) === JSON.stringify([seat.gold]), { set: moneySet(calls, me), m: seat.gold });
    s.check('a hand lost with the insurance won: the chips go to the dealer, mX − bet comes back', namesOf(calls, 'payChipsForDealer').filter((c) => c.uid === me).length === 1 && namesOf(calls, 'payChipsForPlayer').filter((c) => c.uid === me).map((c) => c.amount).join() === String(3 * cost - b), { toDealer: namesOf(calls, 'payChipsForDealer'), toPlayer: namesOf(calls, 'payChipsForPlayer') });
    s.measure('1012 with insurance: the numbers shown', namesOf(calls, 'showMoneyFxForPlayer').filter((c) => c.uid === me).map((c) => c.amount));
    s.check('the insurance mark goes with the round', (await s.table(page)).me.insured === false);

    // Round 2.
    await dealtAgainstAnAce(s, page, me, [card(1), card(13)]);
    t = await s.table(page);
    s.check('a blackjack against an ace: LẤY TIỀN HOÀ alone', t.buttons.evenMoney && !t.buttons.insurance && !t.buttons.surrender, { buttons: t.buttons });
    await s.shot(page, 'even-money-offered');
    seq = await s.seq(page);
    const taken = await s.press(page, 'evenMoney', 1005);
    s.check('a tap sends 1005 {}', Boolean(taken));
    // Even money: the stake and as much again.
    seat.gold += 2 * b;
    seat.exit = true;
    world.toTable([5, { cmd: 1005, uid: me, m: seat.gold, mX: b }]);
    await s.call(page, 'AloneBlackjackFullScreenGameView.takeEventMoneyResponse', seq);
    await sleep(300);
    t = await s.table(page);
    s.check('1005: the wallet is m', t.me.money === seat.gold, { money: t.me.money, m: seat.gold });
    await s.shot(page, 'even-money-paid');

    // The checking ends; the other seat plays; the 1012 tells it alone.
    await sleep(4_000);
    world.nextTurn(OTHER.uid);
    await sleep(800);
    t = await s.table(page);
    s.check('the seat that took even money gets no turn buttons', !t.buttons.hit && !t.buttons.stand, { buttons: t.buttons });
    seq = await s.seq(page);
    const finished = world.finish({ dealer: [ACE, card(6), card(10)], results: { [OTHER.uid]: { returned: 0 } }, last: OTHER.uid, lastState: 3 });
    s.check('the seat that took even money is in no entry', !finished[1].ps.some((e) => e.uid === me) && finished[1].fP.uid === OTHER.uid, { ps: finished[1].ps });
    await waitForRest(s, page, seq);
    calls = await s.calls(page, seq);
    s.check('and its wallet is left alone', moneySet(calls, me).every((m) => m === seat.gold) && !namesOf(calls, 'payChipsForDealer').some((c) => c.uid === me), { set: moneySet(calls, me), toDealer: namesOf(calls, 'payChipsForDealer') });
    s.check('the hole card was turned, then the dealer\'s third', namesOf(calls, 'dealCardForDealer').map((c) => c.code).join() === `${card(6)},${card(10)}`, { dealt: namesOf(calls, 'dealCardForDealer') });

    // Round 3.
    await dealtAgainstAnAce(s, page, me, [card(10), card(8)]);
    await sleep(4_000);
    seq = await s.seq(page);
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.hit && t.game === 'PLAYING');
    t = await s.table(page);
    s.check('insurance not bought: 1004 opens its turn, the offer goes', t.game === 'PLAYING' && t.me.insured === false, { game: t.game });
    await sleep(600);
    s.check('the offer has slid away', !(await s.table(page)).buttons.insurance);
    s.check('the checking bar has gone', (await s.table(page)).checkingBar === false);
    await s.shot(page, 'no-insurance-play');
  },
};
