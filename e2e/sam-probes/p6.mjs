// P6 (docs/HOP-DONG-SAM-LOC.md §2): a table of five seats — where each seat is drawn around me, which is the order of play
// (ascending seats, counter-clockwise), and the deal's ten card backs at every other seat.
import { MY_HAND } from './hands.mjs';

const OTHERS = [{ uid: 'h1', dn: 'chuban01' }, { uid: 'b1', dn: 'ban01' }, { uid: 'b2', dn: 'ban02' }, { uid: 'b3', dn: 'ban03' }];

export default {
  id: 'P6',
  title: 'a table of five: the seats around me in the order of play, and the deal',
  async run(s) {
    const world = s.world;
    world.table.seats = 5;
    for (const other of OTHERS) world.join(other);
    const { page, player } = await s.playerAtTable({ seats: 5 });
    const me = player.uid;
    let t = await s.sam(page);
    const where = Object.fromEntries(t.others.filter((o) => !o.empty).map((o) => [o.uid, { node: o.node, x: o.x, y: o.y }]));
    s.measure('P6: the four other seats as drawn', where);
    // I sit at the lowest free seat, 4; the seats after me, 0 to 3, go right, top right, top left, left.
    s.check('Mu 5: four other seats drawn, my seat 4; seat 0 at the right (opponent-003), 1 top right (004), 2 top left (001), 3 left (002)',
      t.seats === 5 && t.mySit === 4 && where.h1?.node === 'opponent-003' && where.b1?.node === 'opponent-004' && where.b2?.node === 'opponent-001' && where.b3?.node === 'opponent-002'
      && where.h1.x > 0 && where.b3.x < 0 && where.b1.y > where.h1.y && where.b2.y > where.b3.y,
      { seats: t.seats, mySit: t.mySit, where });
    for (const other of OTHERS.slice(1)) world.setReady(other.uid);
    await s.ready(page);
    const seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND } });
    await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    t = await s.sam(page);
    s.check('a deal to five seats: ten cards for me, ten backs at each of the four others, my two Sâm buttons up',
      t.hand.length === 10 && t.others.every((o) => o.empty || o.cards === 10) && t.buttons.sam, { hand: t.hand.length, others: t.others.map((o) => o.cards), buttons: t.buttons });
  },
};
