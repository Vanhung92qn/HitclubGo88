// A table HOST for the stub world (tienlen-world.mjs), for the end-to-end harness's own self-test
// (../tienlen-self-test.mjs): where the probes' stub is told every frame by the probe, this one PLAYS — it deals, takes
// 253 / 254 by the rules, moves for a seat whose time ran out, holds and settles money, tells the result, keeps books —
// so that two real clients can play whole rounds against it, as they will against the real host at P6.L.
// It is a stand-in and nothing more:
//   - what it SENDS follows the wire contract (docs/HOP-DONG-TIEN-LEN.md): the frames are the world's, with the two things
//     the world leaves to its probes put right here (a waiting snapshot carries no pS / rmC; a chop's frame carries mX);
//   - its rules of play are a short reading of the rule sheet, enough to take or refuse what a page sends;
//   - its MONEY is settled by the harness's own module (../tienlen-rules.mjs). It is therefore no second opinion on the
//     money — the corpus of the backend's settlement is (../tienlen-rules.test.mjs) — it exists so that each CHECK of the
//     harness can be seen to fail: a mutation below makes this host wrong in exactly one way, as a broken server would be.
// One table (the world's), any number of rounds. Times are the design's (THIET-KE-P6 §5.3): a turn 20 s + 1 s, the first
// turn 2.5 s more, the result phase tfeg + 1.5 s.
import { LEAVE_REFUSED, frames, sorted } from './tienlen-world.mjs';
import { APPROVED_RAKE_BP, HOLD_IN_STAKES, chopPriceOf, kindOf, rankOf, settleRound, suitOf } from '../tienlen-rules.mjs';

/** What each mutation breaks (STUB_SERVER_MUTATION) — and so the check of the harness that must fail first. */
export const HOST_MUTATIONS = {
  none: 'a host that follows the contract',
  'no-ready-echo': 'cmd 5 of a seat is told to the others and never echoed to the seat that sent it',
  'deal-12-cards': 'a 250 carries twelve cards',
  'pass-as-empty-play': 'a pass is told as a play of no cards (pS 1, dCs [])',
  'result-without-fp': 'the 252 of a round played out has no fP: the seat that went out is one more row of ps',
  'pay-wrong-seat': 'the round is settled with the nets of the winner and of a loser exchanged',
  'rake-zero': 'the round is settled without a rake',
  // What the books say (the harness asks them only with E2E_TIENLEN_HOST_BOOKS=1).
  'no-310-after-hold': 'no 310 is pushed to a seat when its hold is taken',
  'stack-not-emptied': "the books keep a seat's table wallet at its hold after the round is settled",
  'rake-not-booked': "the books show no rake on the house's account for the round",
  // A seat that comes back, the result's time, the machine (V13, V15, V17, V39).
  'no-lr': 'cmd 100 never names the room of a seated player (lr)',
  'leave-refusal-changed': "a LeaveRoom in mid-round is refused in words one character off the client's own",
  'rmT-from-join': 'a resume snapshot tells a whole bar (rmT 20000) whatever is left of the turn',
  'resume-pass-forgotten': 'a resume snapshot tells a seat that passed in the trick as in the round (pS 1, not 2)',
  'deal-during-result': 'the next round is dealt a second after the result, while the pages still show it',
  'machine-early': 'the machine moves for a seat two seconds before the end of its turn',
};

const WORDS = {
  nobodyReady: 'Chưa có người chơi nào sẵn sàng.',                 // g
  notYourTurn: 'Chưa tới lượt của bạn.',                           // h
  badPlay: 'Bài đánh không hợp lệ!',                               // i
  mustLead: 'Bạn đang được đánh trước, hãy ra bài.',                // j
  busy: 'Hệ thống đang bận, vui lòng thử lại.',                     // d
};
const TURN_BAR_MS = 20_000;
const TURN_MARGIN_MS = 1_000;
const DEAL_ANIMATION_MS = 2_500;
const RESULT_MARGIN_MS = 1_500;
const HAND = 13;

// ---- the rules of play, as far as a stand-in needs them -----------------------------------------------------------------------------
const strength = (code) => rankOf(code) * 4 + suitOf(code);
// What a set of cards makes: a card, a pair, three or four of a kind, a run of three cards or more, three or four pairs in
// a row — never through the twos — or nothing (null).
function shapeOf(cards) {
  const ranks = cards.map(rankOf).sort((x, y) => x - y);
  const top = Math.max(...cards.map(strength));
  const same = ranks.every((rank) => rank === ranks[0]);
  if (cards.length <= 4 && same) return { kind: ['card', 'pair', 'three', 'four'][cards.length - 1], length: cards.length, top };
  const run = ranks.every((rank, i) => i === 0 || rank === ranks[i - 1] + 1);
  if (cards.length >= 3 && run && ranks[ranks.length - 1] < 15) return { kind: 'run', length: cards.length, top };
  const set = kindOf(cards);
  return set === 'threePairs' || set === 'fourPairs' ? { kind: set, length: cards.length, top } : null;
}
// A play on what lies on the table: the same shape and length and a higher top card — or a chop.
function beats(play, onTable) {
  const [mine, theirs] = [shapeOf(play), shapeOf(onTable)];
  if (mine === null || theirs === null) return false;
  if (mine.kind === theirs.kind && mine.length === theirs.length) return mine.top > theirs.top;
  return chopPriceOf(play, onTable) !== null;
}
// A hand nobody wins with at the deal, by a wide margin: no four twos or threes, fewer than five pairs, not every rank,
// both colours. (The stand-in has no instant win: it never deals one.)
function plain(hand) {
  const counts = new Array(16).fill(0);
  for (const code of hand) counts[rankOf(code)] += 1;
  const pairs = counts.reduce((sum, n) => sum + Math.floor(n / 2), 0);
  const ranks = counts.slice(3, 15).filter((n) => n > 0).length;
  const red = hand.filter((code) => suitOf(code) >= 2).length;
  return counts[15] < 4 && counts[3] < 4 && pairs < 5 && ranks < 12 && red > 0 && red < HAND;
}
// A small generator of its own (mulberry32): the same deals in every run.
function seeded(seed) {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// firstRound: 'played' (a deal nobody wins at once), or 'instant-win' — the table's first round is won at the deal, so
// that the harness's reading of THAT result is seen to work too (a real host deals one now and then).
// pollAnswer: when the answer to a seated page's own balance poll (cmd 310) is sent. 'now' (default); or with the
// balance READ when the poll came, before the hold: 'before-deal' — just before the next 250, as staging saw it
// (2026-10-11): the host right, its push after the 250 sets the page's balance; 'after-deal' — after the 250 AND after
// the host's own push: the page is left showing the balance before the hold, and the harness must say so.
// pushAt: whether the host's push of a seat's balance (310) goes just 'before' or just 'after' (default) the 250 of the
// hold and the 252 of the settlement — the real host's gateway and table send them on two paths, with no order.
export function installTienLenHost(world, { mutation = 'none', seed = 20261010, firstRound = 'played', pollAnswer = 'now', pushAt = 'after' } = {}) {
  if (!Object.hasOwn(HOST_MUTATIONS, mutation)) throw new Error(`no such mutation of the host: ${mutation}`);
  if (!['played', 'instant-win'].includes(firstRound)) throw new Error(`no such first round: ${firstRound}`);
  if (!['now', 'before-deal', 'after-deal'].includes(pollAnswer)) throw new Error(`no such poll answer: ${pollAnswer}`);
  if (!['before', 'after'].includes(pushAt)) throw new Error(`no such push order: ${pushAt}`);
  const random = seeded(seed);
  const host = { mutation, round: null, rounds: [], stacks: new Map(), houseRake: 0, resultUntil: 0, nextRoundId: 1, timer: null, lateReady: new Set(), heldAnswers: [] };
  const playerOf = (uid) => [...world.front.identity.players.values()].find((p) => String(p.id) === uid);
  const usernameOf = (uid) => playerOf(uid).username;
  const table = () => world.table;
  const is = (name) => mutation === name;

  // The world's 202 writes pS and rmC in every row; the contract has them in a RESUME snapshot alone (§4.2).
  const conformant = (one) => {
    const snapshot = one.snapshot.bind(one);
    one.snapshot = (forUid, options) => {
      const frame = snapshot(forUid, options);
      if (frame[1].re !== 1) for (const row of frame[1].ps) { delete row.pS; delete row.rmC; }
      if (frame[1].re === 1 && is('rmT-from-join')) frame[1].rmT = TURN_BAR_MS;
      if (frame[1].re === 1 && is('resume-pass-forgotten')) for (const row of frame[1].ps) if (row.pS === 2) row.pS = 1;
      return frame;
    };
  };
  conformant(world.table);
  const resetTable = world.resetTable.bind(world);
  world.resetTable = (options) => { const fresh = resetTable(options); conformant(fresh); return fresh; };
  // A new owner is told (203, then a 202 to every seat) only at a table that WAITS (HOP-DONG-TIEN-LEN §5.2): an owner
  // who leaves while the result is shown hands the table on when the result phase is over. (A 202 that reaches a page
  // still showing a result cancels the removal of a seat it had put off — TLFS:1450, 1470-1474: the seat stays drawn.)
  const changeOwner = world.changeOwner.bind(world);
  world.changeOwner = (uid, options) => {
    const wait = host.resultUntil - Date.now();
    if (wait > 0) setTimeout(() => { if (table().seat(uid) !== null) changeOwner(uid, options); }, wait);
    else changeOwner(uid, options);
  };
  if (is('no-lr')) world.lrFor = () => null;
  // A seated page's own balance poll, read now and answered later (pollAnswer). Never left unanswered for long.
  const flushAnswers = () => {
    for (const [connection, frame] of host.heldAnswers.splice(0)) if (connection.open) connection.send(frame);
  };
  if (pollAnswer !== 'now') {
    world.script.onLobbyCommand = (connection, body) => {
      if (body.cmd !== 310 || world.seatOf(connection) === null) return false;
      host.heldAnswers.push([connection, frames.money({ gold: connection.player.gold, safe: connection.player.safe })]);
      setTimeout(flushAnswers, 3_000);
      return true;
    };
  }
  if (is('leave-refusal-changed')) {
    world.script.onLeaveRoom = (connection) => {
      const seat = world.seatOf(connection);
      if (seat === null || !table().playing || !seat.dealt) return false;
      connection.send(frames.leaveRefused(`${LEAVE_REFUSED}.`));
      return true;
    };
  }

  const seatsInOrder = () => [...table().players].sort((x, y) => x.sit - y.sit);
  const nextToAct = (after) => {
    const round = host.round;
    const order = round.dealt;
    for (let step = 1; step <= order.length; step++) {
      const uid = order[(order.indexOf(after) + step) % order.length];
      if (!round.passed.has(uid) && round.hands.get(uid).length > 0) return uid;
    }
    return after;
  };

  function arm(uid, ms) {
    clearTimeout(host.timer);
    world.turn(uid);
    host.round.turn = uid;
    host.round.turnStartedAt = Date.now();
    host.timer = setTimeout(() => machineMove(uid), is('machine-early') ? ms - 2_000 : ms);
  }

  // ---- a round ----
  function start(owner) {
    const t = table();
    const dealtSeats = seatsInOrder().filter((p) => (p.owner || p.ready) && p.bound !== null);
    if (dealtSeats.length < 2) {
      owner.bound.send(frames.error(WORDS.nobodyReady));
      return;
    }
    const hold = HOLD_IN_STAKES * t.stake;
    if (dealtSeats.some((p) => playerOf(p.uid).gold < hold)) {
      owner.bound.send(frames.error(WORDS.busy));
      return;
    }
    // The hold first, the cards after (§5.6): main − hold, the table wallet + hold; the label at the seat does not move.
    for (const p of dealtSeats) {
      playerOf(p.uid).gold -= hold;
      host.stacks.set(p.uid, (host.stacks.get(p.uid) ?? 0) + hold);
    }
    if (firstRound === 'instant-win' && host.rounds.length === 0) {
      wonAtTheDeal(dealtSeats, hold);
      return;
    }
    let hands;
    do {
      const deck = Array.from({ length: 52 }, (_, code) => code);
      for (let last = deck.length - 1; last > 0; last--) {
        const at = Math.floor(random() * (last + 1));
        [deck[last], deck[at]] = [deck[at], deck[last]];
      }
      hands = dealtSeats.map((_, i) => sorted(deck.slice(i * HAND, (i + 1) * HAND)));
    } while (!hands.every(plain));
    const first = dealtSeats[Math.floor(random() * dealtSeats.length)].uid;
    const round = { id: host.nextRoundId++, tableId: t.rid, status: 1, stake: t.stake, hold, rakeBp: is('rake-zero') ? 0 : APPROVED_RAKE_BP,
      dealt: dealtSeats.map((p) => p.uid), hands: new Map(dealtSeats.map((p, i) => [p.uid, hands[i]])), passed: new Set(), onTable: null, owner: null,
      moves: [], turns: new Map(dealtSeats.map((p) => [p.uid, 0])), machineTurns: new Map(dealtSeats.map((p) => [p.uid, 0])), turn: first, collected: null, rake: null, seats: null };
    host.round = round;
    host.rounds.push(round);
    host.lateReady.clear();
    if (pollAnswer === 'before-deal') flushAnswers();
    const pushHold = () => { if (!is('no-310-after-hold')) for (const p of dealtSeats) p.bound?.send(frames.money(playerOf(p.uid))); };
    if (pushAt === 'before') pushHold();
    // The world's own deal: the flags of the table and a 250 to each seat dealt in (its own hand alone).
    world.deal({ first, hands: Object.fromEntries(is('deal-12-cards') ? [...round.hands].map(([uid, hand]) => [uid, hand.slice(0, HAND - 1)]) : round.hands) });
    if (is('deal-12-cards')) for (const p of dealtSeats) p.hand = [...round.hands.get(p.uid)];
    if (pushAt === 'after') pushHold();
    if (pollAnswer === 'after-deal') flushAnswers();
    arm(first, DEAL_ANIMATION_MS + TURN_BAR_MS + TURN_MARGIN_MS);
  }

  // A move the rules took: told to the table, and the round goes on or ends.
  function took(uid, cards, byMachine) {
    const round = host.round;
    const t = table();
    const seat = t.seat(uid);
    round.turns.set(uid, round.turns.get(uid) + 1);
    if (byMachine) round.machineTurns.set(uid, round.machineTurns.get(uid) + 1);
    if (cards === null) {
      round.passed.add(uid);
      seat.passed = true;
      round.moves.push({ uid, pass: true });
      let next = nextToAct(uid);
      // Everybody else has passed: the table is cleared and the seat whose play lies there leads anything.
      if (round.dealt.every((one) => one === round.owner || round.passed.has(one) || round.hands.get(one).length === 0)) {
        next = round.owner;
        round.passed.clear();
        round.onTable = null;
        t.onTable = [];
        for (const p of t.players) p.passed = false;
      }
      world.toTable(is('pass-as-empty-play') ? [5, { cmd: 251, fP: { uid, pS: 1, dCs: [] }, tP: { uid: next } }] : frames.passed(uid, next));
      arm(next, TURN_BAR_MS + TURN_MARGIN_MS);
      return;
    }
    const price = round.owner === uid || round.onTable === null ? null : chopPriceOf(cards, round.onTable);
    const hand = round.hands.get(uid).filter((code) => !cards.includes(code));
    round.hands.set(uid, hand);
    seat.hand = [...hand];
    seat.left = hand.length;
    round.onTable = cards;
    round.owner = uid;
    t.onTable = [...cards];
    if (hand.length === 0) {
      finish(uid, cards);
      return;
    }
    round.moves.push({ uid, pass: false, cards, chop: price === null ? null : price * round.stake });
    const next = nextToAct(uid);
    world.toTable(frames.played(uid, cards, next, price === null ? undefined : price * round.stake));
    arm(next, TURN_BAR_MS + TURN_MARGIN_MS);
  }

  function machineMove(uid) {
    const round = host.round;
    if (round === null || round.turn !== uid) return;
    // A pass where a pass is allowed; the lowest card alone where the seat leads (Round.TimeoutMove).
    took(uid, round.onTable === null ? [round.hands.get(uid)[0]] : null, true);
  }

  // The one hand the stand-in lets win at the deal, when a run asks for it: the last seat dealt in holds every rank from
  // the three to the ace ("sảnh rồng", whR 10). No 250: ONE 252 without fP, a row a seat with its thirteen cards (§6.6 B).
  function wonAtTheDeal(dealtSeats, hold) {
    const t = table();
    const winner = dealtSeats[dealtSeats.length - 1].uid;
    const dragon = sorted([...[3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 1].map((face, i) => (face - 1) * 4 + (i % 4)), 7]);
    const rest = Array.from({ length: 52 }, (_, code) => code).filter((code) => !dragon.includes(code));
    for (let last = rest.length - 1; last > 0; last--) {
      const at = Math.floor(random() * (last + 1));
      [rest[last], rest[at]] = [rest[at], rest[last]];
    }
    const others = dealtSeats.filter((p) => p.uid !== winner);
    const round = { id: host.nextRoundId++, tableId: t.rid, status: 1, stake: t.stake, hold, rakeBp: is('rake-zero') ? 0 : APPROVED_RAKE_BP,
      dealt: dealtSeats.map((p) => p.uid), hands: new Map([[winner, dragon], ...others.map((p, i) => [p.uid, sorted(rest.slice(i * HAND, (i + 1) * HAND))])]),
      moves: [], turns: new Map(dealtSeats.map((p) => [p.uid, 0])), machineTurns: new Map(dealtSeats.map((p) => [p.uid, 0])), collected: null, rake: null, seats: null };
    host.round = round;
    host.rounds.push(round);
    host.lateReady.clear();
    if (!is('no-310-after-hold')) for (const p of dealtSeats) p.bound?.send(frames.money(playerOf(p.uid)));
    const result = { instantWin: true, rows: round.dealt.map((uid) => ({ uid, cards: round.hands.get(uid), kind: uid === winner ? 10 : null })) };
    // The client deals the hand itself, then shows the result two seconds longer (§8).
    settle(round, winner, result, DEAL_ANIMATION_MS + t.resultMs + 2_000 + RESULT_MARGIN_MS,
      (row) => frames.instantWin(round.dealt.map((uid) => ({ ...row(uid), cs: round.hands.get(uid), ...(uid === winner ? { whR: 10 } : {}) }))));
  }

  function finish(winner, lastPlay) {
    const round = host.round;
    const others = round.dealt.filter((uid) => uid !== winner);
    const result = { instantWin: false, winner: { uid: winner, lastPlay }, rows: others.map((uid) => ({ uid, cards: round.hands.get(uid) })) };
    settle(round, winner, result, table().resultMs + RESULT_MARGIN_MS, (row) => (is('result-without-fp')
      ? frames.instantWin([{ ...row(winner), cs: lastPlay }, ...others.map((uid) => ({ ...row(uid), cs: round.hands.get(uid) }))])
      : frames.finished({ ...row(winner), dCs: lastPlay }, others.map((uid) => ({ ...row(uid), cs: round.hands.get(uid) })))));
  }

  // The round is over: settled in the books — the table wallets back, the nets, the rake — and THEN told (252), with
  // what the books now say; a 310 to each seat follows.
  function settle(round, winner, result, phaseMs, frameOf) {
    clearTimeout(host.timer);
    const t = table();
    const others = round.dealt.filter((uid) => uid !== winner);
    const settled = settleRound({ stake: round.stake, rakeBp: round.rakeBp, dealt: round.dealt, moves: round.moves, result });
    const nets = new Map(settled.nets);
    if (is('pay-wrong-seat')) {
      nets.set(winner, settled.nets.get(others[0]));
      nets.set(others[0], settled.nets.get(winner));
    }
    round.collected = settled.collected;
    round.rake = settled.rake;
    round.rakeBooked = is('rake-not-booked') ? 0 : settled.rake;
    host.houseRake += round.rakeBooked;
    round.seats = round.dealt.map((uid) => {
      const player = playerOf(uid);
      player.gold += round.hold + nets.get(uid);
      host.stacks.set(uid, host.stacks.get(uid) - (is('stack-not-emptied') ? 0 : round.hold));
      t.seat(uid).gold = player.gold;
      return { seat: t.seat(uid).sit, uid, username: player.username, hold: round.hold, net: nets.get(uid), rake: uid === winner ? settled.rake : 0, balanceAfter: player.gold,
        turns: round.turns.get(uid), machineTurns: round.machineTurns.get(uid) };
    });
    round.status = 2;
    const frame = frameOf((uid) => ({ uid, m: playerOf(uid).gold, mX: nets.get(uid) }));
    host.round = null;
    host.resultUntil = Date.now() + phaseMs;
    world.endRound();
    for (const p of t.players) p.ready = false;
    const pushSettled = () => { for (const uid of round.dealt) t.seat(uid)?.bound?.send(frames.money(playerOf(uid))); };
    if (pushAt === 'before') pushSettled();
    world.toTable(frame);
    if (pushAt === 'after') pushSettled();
    if (is('deal-during-result')) {
      setTimeout(() => {
        for (const uid of round.dealt) if (table().seat(uid) !== null) table().seat(uid).ready = true;
        if (host.round === null && table().owner !== null) start(table().owner);
      }, 1_000);
    }
    // The seats that said "ready" while the result was shown are told to the others when it is over (§5.3, 6).
    setTimeout(() => {
      for (const uid of host.lateReady) {
        const seat = table().seat(uid);
        if (seat !== null && seat.ready) world.toTable(frames.ready(uid), seat);
      }
      host.lateReady.clear();
    }, phaseMs);
  }

  // ---- what a seat sends at the table ----
  world.script.onRoomCommand = (connection, rid, body) => {
    const seat = world.seatOf(connection);
    if (seat === null || seat.bound !== connection) return false;
    const round = host.round;
    if (body.cmd === 5) {
      if (round !== null) return true;                                  // a dealt seat's "ready" in mid-round: nothing to do
      const showing = Date.now() < host.resultUntil;
      if (seat.owner) {
        if (showing) {
          connection.send(frames.error(WORDS.busy));
          for (const p of table().players) if (p.ready) connection.send(frames.ready(p.uid));
        } else start(seat);
        return true;
      }
      seat.ready = true;
      if (showing) {
        // Taken for the next round: echoed to the sender now, told to the others when the result is over.
        host.lateReady.add(seat.uid);
        if (!is('no-ready-echo')) connection.send(frames.ready(seat.uid));
        return true;
      }
      world.toTable(frames.ready(seat.uid), is('no-ready-echo') ? seat : null);
      return true;
    }
    if (body.cmd !== 253 && body.cmd !== 254) return false;
    if (round === null || !round.dealt.includes(seat.uid)) {
      connection.send(frames.error(WORDS.badPlay));
      return true;
    }
    if (round.turn !== seat.uid) {
      connection.send(frames.error(WORDS.notYourTurn));
      return true;
    }
    if (body.cmd === 254) {
      if (round.onTable === null) connection.send(frames.error(WORDS.mustLead));
      else took(seat.uid, null, false);
      return true;
    }
    const cs = body.cs;
    const hand = round.hands.get(seat.uid);
    const ok = Array.isArray(cs) && cs.length >= 1 && cs.length <= HAND && cs.every((code) => Number.isInteger(code) && code >= 0 && code <= 51)
      && new Set(cs).size === cs.length && cs.every((code) => hand.includes(code)) && shapeOf(cs) !== null && (round.onTable === null || beats(cs, round.onTable));
    if (!ok) connection.send(frames.error(WORDS.badPlay));
    else took(seat.uid, sorted(cs), false);
    return true;
  };

  // ---- the books, as the harness's host hooks read them (run.sh answers the same questions from the database) ----
  host.hook = (request) => {
    const own = (username) => /^e2e[0-9]{9}$/.test(username);
    const names = Array.isArray(request.usernames) ? request.usernames : [];
    if (names.length === 0 || !names.every(own)) return { ok: false, error: 'not a player of the harness' };
    const players = names.map((name) => world.front.identity.players.get(name) ?? null);
    if (players.some((p) => p === null)) return { ok: false, error: 'no such player' };
    if (request.op === 'tienlen-wallets') {
      return { ok: true, houseRake: host.houseRake,
        wallets: Object.fromEntries(players.map((p) => [p.username, { main: p.gold, stack: host.stacks.get(String(p.id)) ?? 0 }])) };
    }
    if (request.op === 'tienlen-rounds') {
      const uids = new Set(players.map((p) => String(p.id)));
      return { ok: true, rounds: host.rounds.filter((round) => round.dealt.some((uid) => uids.has(uid))).map((round) => ({
        id: round.id, table: round.tableId, status: round.status, stake: round.stake, hold: round.hold, dealt: round.dealt.length, rakeBp: round.rakeBp,
        collected: round.collected, rake: round.rake, rakeBooked: round.rakeBooked ?? 0,
        seats: round.seats ?? round.dealt.map((uid) => ({ seat: table().seat(uid)?.sit ?? null, username: usernameOf(uid), hold: round.hold, net: null, rake: null, balanceAfter: null, turns: null, machineTurns: null })),
      })) };
    }
    return { ok: false, error: 'unknown operation' };
  };
  host.stop = () => clearTimeout(host.timer);
  return host;
}
