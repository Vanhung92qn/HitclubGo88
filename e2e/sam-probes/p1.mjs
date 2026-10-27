// P1 (docs/HOP-DONG-SAM-LOC.md §5.1, §5.4, §7): the deal of ten cards and the asking.
//   a. how long after a 700 the client shows its two buttons and the "Báo Sâm" bar (when its tenth card has landed), how
//      long the bar runs, and what "Không Sâm" / "Báo Sâm" send;
//   b. a 703 that opens the play BEFORE the tenth card has landed: do the two buttons come back in the middle of the play?
// The answer to (b) sets the least time the server must keep the asking open.
import { MY_HAND, endWith, plainEnd } from './hands.mjs';
import { samSpans, sleep } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };

export default {
  id: 'P1',
  title: 'the deal of ten cards, the two buttons and the bar of the asking, and a 703 that comes before the deal is over',
  async run(s) {
    const world = s.world;
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    let t = await s.sam(page);
    s.check('a Sâm table: two seats, the bar\'s length read from tfbs (10 s), nobody asked yet',
      t.seats === 2 && t.declareSeconds === '10' && !t.buttons.sam && !t.bar.on, { seats: t.seats, declareSeconds: t.declareSeconds, buttons: t.buttons, bar: t.bar });

    // ---- a. the deal, the buttons, "Không Sâm" -------------------------------------------------------------------------------
    await s.ready(page);
    let seq = await s.samSeq(page);
    let sentAt = Date.now();
    world.deal({ hands: { [me]: MY_HAND } });
    const dealt = await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    t = await s.sam(page);
    s.measure('P1.a: from the 700 to the two buttons (the tenth card landed)', dealt ? dealt.at - sentAt : null);
    s.check('the 700 deals ten cards in the order sent; when the tenth has landed the two buttons and the bar are up, PLAYING, nothing else',
      dealt !== null && dealt.samButtons && t.state === 'PLAYING' && t.hand.join() === MY_HAND.join() && t.buttons.sam && t.buttons.noSam && t.bar.on
      && !t.buttons.play && !t.buttons.pass && t.others[0].cards === 10,
      { dealt, state: t.state, hand: t.hand, buttons: t.buttons, bar: t.bar, others: t.others[0]?.cards });
    const barStart = dealt ? dealt.at : Date.now();
    await sleep(10_500);
    const samples = await s.samSamples(page, barStart);
    const emptied = samples.find((x) => x.bar.progress === '0');
    s.measure('P1.a: from the two buttons to an empty bar', emptied ? emptied.at - barStart : null);
    t = await s.sam(page);
    s.check('the bar runs out by itself in some 9 s and the client does nothing then: the buttons stay up, no frame is sent',
      emptied !== undefined && emptied.at - barStart < 10_000 && t.buttons.sam && t.buttons.noSam
      && !world.front.wire.some((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd >= 704 && w.atMs >= sentAt),
      { emptiedAfterMs: emptied ? emptied.at - barStart : null, buttons: t.buttons });
    let from = world.front.wire.length;
    if (!(await s.tapSam(page, 'no-sam'))) throw new Error('"Không Sâm" takes no tap');
    const answer = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 704, 5_000, '704', from).catch(() => null);
    t = await s.sam(page);
    s.check('"Không Sâm" sends [5,"Simms",rid,{cmd:704, ib:false}] and hides both buttons at once, before any answer',
      answer !== null && answer.frame[2] === world.table.rid && answer.frame[3].ib === false && !t.buttons.sam && !t.buttons.noSam,
      { sent: answer?.frame ?? null, buttons: t.buttons });
    seq = await s.samSeq(page);
    world.decline(me);
    const huy = await s.samCall(page, 'GameBaiPlayerView.showResultText', seq, (c) => c.uid === me);
    s.check('702 for the seat itself: "Huỷ Sâm" under it', huy !== null && huy.text === 'Huỷ Sâm', huy);
    seq = await s.samSeq(page);
    world.open(H.uid);
    const turn = await s.samCall(page, 'SamFullScreenGameView.nextTurn', seq);
    t = await s.sam(page);
    s.check('703 without fP opens the play: the bar is gone, the leader\'s clock runs, no button of mine (it is not my turn)',
      turn !== null && turn.uid === H.uid && !t.bar.on && !t.buttons.sam && !t.buttons.play && t.others[0].clock,
      { turn, bar: t.bar, buttons: t.buttons, clock: t.others[0].clock });
    await endWith(s, page, plainEnd(s, H.uid, me));

    // ---- "Báo Sâm" sends ib:true -----------------------------------------------------------------------------------------------
    await s.ready(page);
    seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND } });
    await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    from = world.front.wire.length;
    if (!(await s.tapSam(page, 'sam'))) throw new Error('"Báo Sâm" takes no tap');
    const declared = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 704, 5_000, '704', from).catch(() => null);
    s.check('"Báo Sâm" sends {cmd:704, ib:true}', declared !== null && declared.frame[3].ib === true, declared?.frame ?? null);
    seq = await s.samSeq(page);
    world.open(me, { declared: true });
    const mine = await s.samCall(page, 'SamFullScreenGameView.nextTurn', seq);
    await sleep(300);
    t = await s.sam(page);
    s.check('703 {tP:{uid: me, ib:true}}: "Báo Sâm" under me, my clock, ĐÁNH BÀI and no BỎ LƯỢT (I lead)',
      mine !== null && t.me.words === 'Báo Sâm' && t.me.clock && t.buttons.play && !t.buttons.pass && !t.buttons.sam,
      { words: t.me.words, clock: t.me.clock, buttons: t.buttons });
    await endWith(s, page, plainEnd(s, H.uid, me));

    // ---- b. a 703 before the tenth card has landed ---------------------------------------------------------------------------
    await s.ready(page);
    seq = await s.samSeq(page);
    sentAt = Date.now();
    world.deal({ hands: { [me]: MY_HAND } });
    await sleep(400);
    const openedAt = Date.now();
    world.open(me);
    const late = await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    await sleep(500);
    t = await s.sam(page);
    const all = await s.samSamples(page, openedAt);
    const backUp = samSpans(all, (x) => x.buttons.sam && x.buttons.play, Date.now());
    s.measure('P1.b: the 703 sent this long after the 700; the tenth card landed this long after it', { openedAfterMs: openedAt - sentAt, landedAfterMs: late ? late.at - sentAt : null });
    s.check('a 703 sent 0.4 s after the 700: when the tenth card lands the client puts the two buttons and the bar back up, over ĐÁNH BÀI — in the middle of the play',
      late !== null && late.samButtons && t.buttons.sam && t.buttons.noSam && t.bar.on && t.buttons.play && backUp.length > 0,
      { late, buttons: t.buttons, bar: t.bar, spans: backUp });
    await endWith(s, page, plainEnd(s, H.uid, me));
    t = await s.sam(page);
    s.measure('P1.b: after the result of that round, back to waiting, the two buttons are still up', t.buttons.sam && t.buttons.noSam);
  },
};
