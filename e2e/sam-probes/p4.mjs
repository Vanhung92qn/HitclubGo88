// P4 (docs/HOP-DONG-SAM-LOC.md §5.6): the 701 in each way a round ends — what the client writes under each seat (lt, wcr),
// the seat that blocked a declaration still holding nine cards, and a win at the deal (no fP: the client deals by itself,
// then shows the result for tfeg + 2 s).
import { card } from '../stub/tienlen-world.mjs';
import { samFrames } from '../stub/sam-world.mjs';
import { MY_HAND, OTHER_HAND, TWO_OF_SPADES, endWith, row } from './hands.mjs';

const H = { uid: 'h1', dn: 'chuban01' };

export default {
  id: 'P4',
  title: 'the 701 of every ending: the words under each seat, the blocker\'s cards, a win at the deal',
  async run(s) {
    const world = s.world;
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;

    // One round dealt and ended with `frame`: the words the client wrote, by seat, and what it read of each row.
    const round = async (name, frame, { declaredBy = null, instant = false } = {}) => {
      await s.ready(page);
      let seq = await s.samSeq(page);
      if (!instant) {
        world.deal({ hands: { [me]: MY_HAND } });
        await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
        world.open(declaredBy ?? H.uid, { declared: declaredBy !== null });
        await s.samCall(page, 'SamFullScreenGameView.nextTurn', seq);
      }
      seq = await s.samSeq(page);
      const sentAt = Date.now();
      await endWith(s, page, frame, { instant });
      const calls = await s.samCalls(page, seq);
      const words = Object.fromEntries(calls.filter((c) => c.fn === 'GameBaiPlayerView.showResultText').map((c) => [c.uid, c.text]));
      const read = calls.filter((c) => c.fn === 'SamFullScreenGameView.runActionFinishForPlayer').map((c) => ({ uid: c.uid, net: c.net, lt: c.lt, wcr: c.wcr }));
      const waitedMs = Date.now() - sentAt;
      s.note(`${name}: words`, { words, read, waitedMs });
      return { words, read, calls, waitedMs };
    };

    // ---- a declaration blocked: I blocked H's declaration with my ace, nine cards left -------------------------------------------
    const ace = MY_HAND[9];
    let r = await round('blocked', samFrames.finished(
      { ...row(me, { mX: 19_600, m: 1_019_600, cs: MY_HAND.slice(0, 9), lt: 6 }), dCs: [ace] },
      [row(H.uid, { mX: -20_000, m: 980_000, cs: OTHER_HAND.slice(0, 9), lt: 1 })]), { declaredBy: H.uid });
    let t = await s.sam(page);
    s.check('blocked: "Chặn Sâm" under the blocker (fP, lt 6, above 0), "Bị Bắt Sâm" under the declarer (lt 1, below 0); the blocker\'s fP is read as a play and as its result row',
      r.words[me] === 'Chặn Sâm' && r.words[H.uid] === 'Bị Bắt Sâm' && r.read.length === 2 && r.read[0].uid === me
      && r.calls.some((c) => c.fn === 'SamFullScreenGameView.danhBai' && c.uid === me && c.cards === 1),
      { words: r.words, read: r.read });
    s.measure('P4.blocked: from the 701 to waiting again', r.waitedMs);

    // ---- a declaration that went through -----------------------------------------------------------------------------------------
    r = await round('won', samFrames.finished(
      { ...row(H.uid, { mX: 19_600, m: 1_019_600, lt: 5 }), dCs: [card(7, 0)] },
      [row(me, { mX: -20_000, m: 980_000, cs: MY_HAND, lt: 0 })]), { declaredBy: H.uid });
    s.check('won: "Ăn Sâm" under the declarer (lt 5, above 0); nothing under the seat that paid (lt 0)', r.words[H.uid] === 'Ăn Sâm' && r.words[me] === undefined, r.words);

    // ---- went out; I never played, and again holding a two -----------------------------------------------------------------------
    r = await round('never played', samFrames.finished(
      { ...row(H.uid, { mX: 14_700, m: 1_014_700, lt: 0 }), dCs: [card(7, 0)] },
      [row(me, { mX: -15_000, m: 985_000, cs: MY_HAND, lt: 2 })]));
    s.check('"Cóng" under a loser with lt 2', r.words[me] === 'Cóng' && r.words[H.uid] === undefined, r.words);
    r = await round('held twos', samFrames.finished(
      { ...row(H.uid, { mX: 12_740, m: 1_012_740, lt: 0 }), dCs: [card(7, 0)] },
      [row(me, { mX: -13_000, m: 987_000, cs: [card(3, 0), card(4, 1), TWO_OF_SPADES], lt: 4 })]));
    s.check('"Thối 2" under a loser with lt 4', r.words[me] === 'Thối 2', r.words);

    // ---- I went out on a two: I pay ------------------------------------------------------------------------------------------------
    r = await round('went out on a two', samFrames.finished(
      { ...row(me, { mX: -15_000, m: 985_000, lt: 3 }), dCs: [TWO_OF_SPADES] },
      [row(H.uid, { mX: 14_700, m: 1_014_700, cs: OTHER_HAND, lt: 0 })]));
    s.check('"Đền" under the seat that went out on a two (fP, lt 3, below 0); nothing under the seat it paid', r.words[me] === 'Đền' && r.words[H.uid] === undefined, r.words);

    // ---- a win at the deal --------------------------------------------------------------------------------------------------------
    r = await round('instant win', samFrames.instantWin([
      row(me, { mX: -20_000, m: 980_000, cs: MY_HAND }),
      row(H.uid, { mX: 19_600, m: 1_019_600, cs: OTHER_HAND, wcr: 2 })]), { instant: true });
    t = await s.sam(page);
    const dealtByItself = r.calls.find((c) => c.fn === 'SamFullScreenGameView.startGame' && c.instantWin);
    s.check('701 without fP: the client deals my ten cards by itself, then writes "Tứ Quý 2" (wcr 2) under the winner',
      dealtByItself !== undefined && dealtByItself.cards === 10 && r.words[H.uid] === 'Tứ Quý 2', { dealtByItself, words: r.words });
    s.measure('P4.instant win: from the 701 to waiting again (the deal, tfeg + 2 s)', r.waitedMs);
  },
};
