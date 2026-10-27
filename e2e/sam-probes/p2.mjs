// P2 (docs/HOP-DONG-SAM-LOC.md §3.1): a Sâm table whose 202 carries NO tfbs — what the frame's plain snapshot sends today.
// The player sits, is dealt, and the asking starts: what does the bar of "Báo Sâm" do? (Control: P1, the same with tfbs.)
import { MY_HAND } from './hands.mjs';
import { sleep } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };

export default {
  id: 'P2',
  title: 'a 202 without tfbs: the bar of the asking',
  async run(s) {
    const world = s.world;
    world.table.tfbs = null;
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    let t = await s.sam(page);
    s.check('a 202 without tfbs leaves the length of the bar NaN', t.declareSeconds === 'NaN', t.declareSeconds);
    await s.ready(page);
    const seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND } });
    const dealt = await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    await sleep(3_000);
    t = await s.sam(page);
    s.check('the two buttons still come up, the bar shows NaN and never moves: nothing tells the player how long is left',
      dealt !== null && t.buttons.sam && t.buttons.noSam && t.bar.on && t.bar.progress === 'NaN', { buttons: t.buttons, bar: t.bar });
  },
};
