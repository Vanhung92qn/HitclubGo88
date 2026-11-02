// B2 (docs/HOP-DONG-BLACKJACK.md §5, §6): the deal, with pair bets won and lost. 1002 {b, uid} goes up from the seat's pair button; its answer's tbP is the total on that seat. The
// 1003's first entry is the dealer: its up card, and a back the client draws itself; every seat gets its two cards. wbpe marks the seat whose pair was hit; wbpm is what the
// bettor's pair won, m the wallet with it: shown once, on the bettor, about 2,5 s after the animation. A wrong pair's money is simply gone. The deal's animation lasts what
// backend BlackjackClock.DealAnimation says, and the checking bar comes up after it.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const DEAL_ANIMATION_3_ENTRIES_MS = (1.6 + 0.5 + 0.18 * 5 + 0.9) * 1000;   // backend BlackjackClock.DealAnimation(3)

export default {
  id: 'B2',
  title: 'pair bets: 1002 up and back; 1003 two seats, one pair hit; wbpm shown once; the animation as the clock says',
  async run(s) {
    const world = s.world;
    const table = world.table;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;

    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    await s.waitTable(page, (t, b) => t.me.bet === b, table.stake);
    world.placeBet(OTHER.uid, 2_000);
    await s.waitTable(page, (t) => t.players.some((p) => p.uid === 'b2' && p.pairShown));

    // Its pair bet on the other seat, a tap on that seat's button.
    const sentPair = await s.press(page, 'pair', 1002, OTHER.uid);
    s.check('a tap on a seat\'s pair button sends 1002 {b, uid}', sentPair?.frame[3].b === table.stake && sentPair.frame[3].uid === OTHER.uid, { body: sentPair?.frame[3] });
    await s.waitTable(page, (t, b) => t.players.some((p) => p.uid === 'b2' && p.pairTotal === b), table.stake);
    let t = await s.table(page);
    const moneyAfterPair = table.seat(me).gold;
    s.check('1002\'s tbP is the total on that seat, m the bettor\'s wallet', t.players.find((p) => p.uid === OTHER.uid).pairTotal === table.stake && t.me.money === moneyAfterPair, { me: t.me.money, expected: moneyAfterPair });
    await s.shot(page, 'pair-bet');

    // The other seat's pair on the player, which misses.
    world.placePair(OTHER.uid, me, 500);

    // The deal: the other's 8 8 pays the player's pair.
    const up = card(10, 1);
    const seq = await s.seq(page);
    const dealtAt = Date.now();
    world.deal({ up, hands: { [me]: [card(9), card(7)], [OTHER.uid]: [card(8), card(8, 1)] }, pairs: { [me]: { on: [OTHER.uid], won: 6_000 } } });
    const finished = await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    const animation = finished.at - dealtAt;
    s.measure('1003 → the animation ended (ms)', animation);
    s.check('the animation lasts what the clock says for 3 entries', Math.abs(animation - DEAL_ANIMATION_3_ENTRIES_MS) <= 1_000, { animation, clock: DEAL_ANIMATION_3_ENTRIES_MS });
    await sleep(300);
    t = await s.table(page);
    s.check('the dealer shows its up card and a back the client drew', JSON.stringify(t.dealer) === JSON.stringify([up, -1]), { dealer: t.dealer });
    const mine = t.me;
    const theirs = t.players.find((p) => p.uid === OTHER.uid);
    s.check('every seat holds its two cards', JSON.stringify(mine.cards) === JSON.stringify([card(9), card(7)]) && JSON.stringify(theirs.cards) === JSON.stringify([card(8), card(8, 1)]), { mine: mine.cards, theirs: theirs.cards });
    s.check('wbpe marks the seat whose pair was hit', theirs.pairTag === 1, { pairTag: theirs.pairTag });
    s.check('the checking bar is up, for 7 s', t.game === 'CHECKING' && t.checkingBar === true && (await s.call(page, 'AloneBlackjackFullScreenGameView.startChecking', seq, (c) => c.seconds === 7, 1_000)) !== null, { game: t.game, bar: t.checkingBar });
    s.check('the buttons of a ten up: Chịu thua (it has 16), no insurance', t.buttons.surrender && !t.buttons.insurance && !t.buttons.evenMoney, { buttons: t.buttons });
    await s.shot(page, 'dealt');

    await sleep(4_000);
    const calls = await s.calls(page, seq);
    const paid = namesOf(calls, 'payBetPairChipsForPlayer');
    s.check('wbpm pays the bettor once, with the wallet', paid.length === 1 && paid[0].uid === me && paid[0].amount === 6_000 && paid[0].gold === table.seat(me).gold, { paid });
    s.check('the wallet shows m', (await s.table(page)).me.money === table.seat(me).gold, { money: (await s.table(page)).me.money, expected: table.seat(me).gold });
    s.check('the pair won is told on the bettor alone', namesOf(calls, 'showMoneyFxForPlayer').every((c) => c.uid === me), { fx: namesOf(calls, 'showMoneyFxForPlayer') });
    await s.shot(page, 'pair-paid');

    // To the end: the wallet is never set to anything but what was told.
    const before = await s.seq(page);
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.hit);
    await s.press(page, 'stand', 1009);
    const last = world.finish({ dealer: [up, card(9)], results: { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    s.check('the frame carries the dealer\'s whole hand', JSON.stringify(last[1].ps[0].hand.cs) === JSON.stringify([up, card(9)]));
    await waitForRest(s, page, before);
    const told = new Set([table.seat(me).gold]);
    const set = moneySet(await s.calls(page, before), me);
    s.check('after the 1012 the wallet shows what m said', set.length > 0 && set.every((m) => told.has(m)), { set, told: [...told] });
  },
};
