// P5 (docs/HOP-DONG-POKER.md §7.3, §10, §12, §13.4): a new street. 753 {fP, tP, cmc, pots, mb}: fP the move that closed the
// street; then every seat's bet of the street and the table's bet back to 0 (PFS:2342-2345); the NEW board cards — from
// what the page already shows up to all of cmc — turned with an animation (PFS:2367-2426); the pots gathered (PMM:193): a
// pot of a new id is a new pot. The turn of tP starts only when the last new card has turned (PFS:2398-2408) — measured
// for the flop and for one card; the client then names its own hand from its cards and the board (getMark, PFS:2427-2447).
// A 753 with tP and NO new card gives nobody the turn (§13.4: the server never sends one).
import { card } from '../stub/poker-world.mjs';
import { sleep } from './lib.mjs';

const OTHER = { uid: 'b9', dn: 'banchoi09', chips: 100_000 };
const SHORT = { uid: 'c1', dn: 'banchoi10', chips: 6_000 };    // all in before the flop: a side pot after
const MY_HAND = [card(1, 0), card(13, 2)];                     // A♠ K♦
const FLOP = [card(1, 1), card(7, 3), card(2, 2)];             // A♣ 7♥ 2♦ — a pair of aces
const TURN = [card(13, 1)];                                     // K♣ — two pair
const RIVER = [card(1, 2)];                                     // A♦ — a full house
const FLOP_MS = 650;                                            // PFS:2387-2408: 0.05 + 0.05·2 + 0.03·2 + 0.1 + 0.17 + 0.17 s
const ONE_CARD_MS = 490;                                        // 0.05 + 0.1 + 0.17 + 0.17 s
const SLACK_MS = 250;

export default {
  id: 'P5',
  title: '753 clears the street\'s bets, turns the new board cards, gathers the pots; the turn only after the last card; the client names its hand',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.join(SHORT);
    world.setReady(OTHER.uid);
    world.setReady(SHORT.uid);
    await s.waitTable(page, (t) => t.players.length === 3);
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: SHORT.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (t) => t.hand.length === 2 && t.hand[0] !== -1);
    await sleep(2_500);
    world.act(OTHER.uid, 2, 2 * b, SHORT.uid);
    world.act(SHORT.uid, 5, SHORT.chips, me);
    world.act(me, 2, SHORT.chips, OTHER.uid);
    await sleep(800);

    // One street turned: the bets cleared, the new cards turned, the pots gathered, the turn after the last card.
    const street = async (closing, cards, pots) => {
      const seq = await s.seq(page);
      world.street({ closing, cards, next: me, pots });
      const took = await s.call(page, 'AlonePokerFullScreenGameView.handleMessage', seq, (c) => c.cmd === 753);
      const turned = await s.call(page, 'AlonePokerFullScreenGameView.newTurnRound', seq);
      // After the 753's own newTurnRound: a 751 sent just before may still give its turn after `seq`.
      const turn = turned ? await s.call(page, 'AlonePokerFullScreenGameView.nextTurn', turned.seq, (c) => c.uid === me) : null;
      await sleep(1_500);
      const calls = await s.calls(page, seq);
      return { took, turned, turn, labels: calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer'), t: await s.table(page) };
    };

    // The flop: the call that closed the betting before it; the short seat all in — one pot so far.
    const flop = await street({ uid: OTHER.uid, pS: 2, bet: SHORT.chips }, FLOP, [{ id: 0, m: 3 * SHORT.chips }]);
    let t = flop.t;
    s.check('753: the closing move told (fP), then every seat\'s bet of the street and the table\'s bet back to 0', t.players.every((p) => p.bet === 0) && t.maxBet === 0
      && t.players.find((p) => p.uid === OTHER.uid)?.money === table.seat(OTHER.uid).chips, { players: t.players, maxBet: t.maxBet });
    s.check('…the flop turned: the board is cmc, in its order', JSON.stringify(t.board) === JSON.stringify(FLOP), { board: t.board });
    s.check('…the pots gathered: one pot, id 0', JSON.stringify(t.pots) === JSON.stringify([{ id: 0, money: 3 * SHORT.chips }]), { pots: t.pots });
    const flopMs = flop.turn && flop.took ? flop.turn.at - flop.took.at : null;
    s.measure('flop: 753 taken → the turn (ms)', flopMs);
    s.check('the turn of tP only when the flop\'s last card has turned (~0.65 s)', Boolean(flop.turn) && flopMs !== null
      && Math.abs(flopMs - FLOP_MS) <= SLACK_MS, { measured: flopMs, expected: FLOP_MS });
    s.check('…then XEM, TỐ, ÚP', t.buttons.check && t.buttons.raise && t.buttons.fold && !t.buttons.call, { buttons: t.buttons });
    s.check('the client names its own hand from its cards and the board: "ĐÔI"', flop.labels.some((l) => l.uid === me && l.text === 'ĐÔI' && !l.win),
      { labels: flop.labels });
    await s.shot(page, 'flop');

    // The turn: a bet called between the two seats still able to bet — a pot of a new id, the side pot.
    world.act(me, 3, 0, OTHER.uid);
    world.act(OTHER.uid, 4, 4 * b, me);
    const turnPots = [{ id: 0, m: 3 * SHORT.chips }, { id: 1, m: 8 * b }];
    const turn = await street({ uid: me, pS: 2, bet: 4 * b }, TURN, turnPots);
    t = turn.t;
    s.check('the turn card: the board is all of cmc, the one new card added', JSON.stringify(t.board) === JSON.stringify([...FLOP, ...TURN]), { board: t.board });
    s.check('…a pot of a new id is a new pot; the old one kept', JSON.stringify(t.pots) === JSON.stringify(turnPots.map((p) => ({ id: p.id, money: p.m }))), { pots: t.pots });
    const turnMs = turn.turn && turn.took ? turn.turn.at - turn.took.at : null;
    s.measure('turn: 753 taken → the turn (ms)', turnMs);
    s.check('…the turn of tP after the one new card has turned (~0.5 s)', Boolean(turn.turn) && turnMs !== null && Math.abs(turnMs - ONE_CARD_MS) <= SLACK_MS,
      { measured: turnMs, expected: ONE_CARD_MS });
    s.check('…its hand named again: "THÚ"', turn.labels.some((l) => l.uid === me && l.text === 'THÚ'), { labels: turn.labels });

    // The river.
    world.act(me, 3, 0, OTHER.uid);
    const river = await street({ uid: OTHER.uid, pS: 3, bet: 0 }, RIVER, turnPots);
    t = river.t;
    const riverMs = river.turn && river.took ? river.turn.at - river.took.at : null;
    s.measure('river: 753 taken → the turn (ms)', riverMs);
    s.check('the river: five cards, the turn after the last (~0.5 s), its hand named "CÙ LŨ"', JSON.stringify(t.board) === JSON.stringify([...FLOP, ...TURN, ...RIVER])
      && riverMs !== null && Math.abs(riverMs - ONE_CARD_MS) <= SLACK_MS && river.labels.some((l) => l.uid === me && l.text === 'CÙ LŨ'),
      { board: t.board, measured: riverMs, labels: river.labels });
    await s.shot(page, 'river');

    // A 753 with tP and no new card: nobody gets the turn — the buttons gone, no clock.
    const seq = await s.seq(page);
    world.toTable([5, { cmd: 753, tP: { uid: me }, cmc: [...FLOP, ...TURN, ...RIVER], pots: turnPots, mb: 0 }]);
    await sleep(2_000);
    t = await s.table(page);
    const turns = (await s.calls(page, seq)).filter((c) => c.fn === 'AlonePokerFullScreenGameView.nextTurn');
    s.check('a 753 with tP and no new card gives nobody the turn: no nextTurn, no button (§13.4)', turns.length === 0 && !t.buttons.check && !t.buttons.raise
      && !t.buttons.fold && t.board.length === 5, { turns, buttons: t.buttons, board: t.board });
  },
};
