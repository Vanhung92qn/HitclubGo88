// P5 (docs/HOP-DONG-SAM-LOC.md §5.2-5.5): 702 for another seat, a 703 that opens the play without a declaration, a chop's
// +/- effect (703 fP.mX), a pass that ends the trick at a table of two.
import { card } from '../stub/tienlen-world.mjs';
import { MY_HAND, TWO_OF_SPADES, endWith, plainEnd } from './hands.mjs';
import { sleep } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };

export default {
  id: 'P5',
  title: '702 for another seat, an opening without a declaration, a chop\'s effect, a pass that ends the trick',
  async run(s) {
    const world = s.world;
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    await s.ready(page);
    let seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND } });
    await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);

    seq = await s.samSeq(page);
    world.decline(H.uid);
    const huy = await s.samCall(page, 'GameBaiPlayerView.showResultText', seq, (c) => c.uid === H.uid);
    let t = await s.sam(page);
    s.check('702 for the other seat: "Huỷ Sâm" under it, and MY two buttons stay up', huy !== null && huy.text === 'Huỷ Sâm' && t.buttons.sam && t.buttons.noSam, { huy, buttons: t.buttons });

    seq = await s.samSeq(page);
    world.open(me);
    await s.samCall(page, 'SamFullScreenGameView.nextTurn', seq);
    await sleep(300);
    t = await s.sam(page);
    let said = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showResultText');
    s.check('703 {tP:{uid: me}} without ib: no "Báo Sâm" anywhere; my clock, ĐÁNH BÀI, no BỎ LƯỢT, the buttons and the bar gone',
      said.every((c) => c.text !== 'Báo Sâm') && t.me.clock && t.buttons.play && !t.buttons.pass && !t.buttons.sam && !t.bar.on, { said, buttons: t.buttons, bar: t.bar });

    // My two (as the server took it), chopped by the other seat's four sevens: +10,000 for it, -10,000 for me.
    seq = await s.samSeq(page);
    world.play(me, [TWO_OF_SPADES], H.uid);
    await s.samCall(page, 'SamFullScreenGameView.danhBai', seq, (c) => c.uid === me);
    world.play(H.uid, [card(7, 0), card(7, 1), card(7, 2), card(7, 3)], me, 10_000);
    await s.samCall(page, 'SamFullScreenGameView.danhBai', seq, (c) => c.uid === H.uid);
    await sleep(300);
    const fx = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showWinFx' || c.fn === 'GameBaiPlayerView.showLoseFx');
    s.check('703 with fP.mX 10000: the chopper shows +10,000 and the seat that played the two −10,000 (showWinFx / showLoseFx)',
      fx.some((c) => c.fn.endsWith('showWinFx') && c.uid === H.uid && c.winning === 10_000) && fx.some((c) => c.fn.endsWith('showLoseFx') && c.uid === me && c.winning === 10_000), fx);
    t = await s.sam(page);
    s.check('after the chop it is my turn to answer: ĐÁNH BÀI and BỎ LƯỢT', t.buttons.pass && t.me.clock, { buttons: t.buttons });

    // I pass: at a table of two that is the end of the trick — the client clears the table by counting the pass.
    seq = await s.samSeq(page);
    world.pass(me, H.uid, { newTrick: true });
    await s.samCall(page, 'SamFullScreenGameView.nextTurn', seq);
    await sleep(300);
    t = await s.sam(page);
    said = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showResultText').map((c) => `${c.uid}:${c.text}`);
    s.check('one pass at a table of two ends the trick: "Bỏ" under me, then the table is cleared, the passes counted back to 0',
      said.includes(`${me}:Bỏ`) && t.onTable.length === 0 && t.passes === 0 && t.newTrick, { said, onTable: t.onTable, passes: t.passes, newTrick: t.newTrick });
    await endWith(s, page, plainEnd(s, H.uid, me));
  },
};
