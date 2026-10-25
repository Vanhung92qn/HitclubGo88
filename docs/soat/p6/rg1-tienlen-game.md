# rg1 — P6.5a, Tiến Lên Miền Nam behind the card-table frame

Reviewed: worktree `C:\SourceCode-c`, branch `p6/tienlen-game`, tip `88fe4c4`, diff `8de2daf...88fe4c4`.
Read-only on every `C:\SourceCode*` checkout except my own scratch worktree (below). One round, as asked.

## Result

| Severity | Count |
|---|---|
| CRITICAL | 0 |
| HIGH | 0 |
| MEDIUM | 1 |
| LOW | 6 |

No path was found by which a player reaches a hidden card, a wrong amount, a voided legal round or a thrown
`Begin` / `Handle` / `Elapsed`. The one MEDIUM is the answer to the question put about structure: it is not reachable
by a player and does not block the step.

Source touched outside the new files: `Round.cs` (+`ViewOf`, 26 lines) and one `ProjectReference` in
`Platform.GameHost.csproj`. No file of the frame, the gateway, the ledger or the three seams is in the diff.

---

## M1 (MEDIUM, CONFIRMED) — a hand in a public frame is kept out by the tests, not by the structure

**What the structure does forbid.** A frame that carries a seat's own cards cannot reach another seat:
`RoundView` has an `internal` constructor (`RoundView.cs:22`), `Games.TienLen` grants no `InternalsVisibleTo`, only
`Round.ViewOf` builds one and it takes the hand of the seat it is asked for (`Round.cs:312-332`); `DealFrame` and
`ResumeFrame` say `Seat => View.Seat` (`TienLenFrameTypes.cs:23, 41`); the table takes the recipient from the frame
(`TableAudience.cs:102-108, 167-171`) and refuses a view that names another seat (`TableActor.Seats.cs:357`). That
half holds by types.

**What it does not forbid.** `TienLenRound` holds the whole `RoundState`, whose `Seats[i].Hand` and `HandOf` are
public (`Round.cs:102, 122`), and the three public frames take open values: `PlayedFrame` a `Combination` (anybody
can make one of any cards with the public `Combination.Classify`), a `long` and a `long?`; `ResultFrame` a
`RoundOutcome`, which has a public constructor (`Round.cs:74`). So "a `TableFrame` has no place for a hand" and
"`RoundOutcome` exists only once the round is over" (THIET-KE-P6 §5.4 point 4; `TienLenFrameTypes.cs:95`) are true of
the code as written and of nothing else. `TienLenPlugInTests` checks the frames' parameter TYPES against a list of
names (`PublicValues`), not where their values come from.

**The case, run.** In the scratch worktree I added to `TienLenRound.Told`, in the `TurnPassed` branch:

```csharp
tell.Add(new Narration.Public(new ResultFrame(
    new RoundOutcome(passed.NextSeat, InstantWin: null,
        state.OnTable ?? Combination.Classify(CardSet.Of(state.Seats[0].Hand.Lowest)),
        [.. state.Seats.Select(held => new SeatHand(held.Seat, held.Hand))]),
    _seats, [.. state.Seats.Select(held => new SeatPayout(held.Seat, 0, 0))])));
```

It builds with 0 warnings; `Platform.Architecture.Tests.TienLenPlugInTests` stays green, 3 of 3 (the V2 structure
check); `TienLenGameTests` goes red, 2 of 50. Shipped, every socket at the table — viewers too — would read every
seat's cards in a 252 at each pass. The mutation is reverted (`git status` of the scratch worktree shows only my test
file). The author's own mutation list says the same thing from the other side: "251 shows the lowest card of the next
seat" compiled and was caught by scan (a), and a hidden card told as a number by scan (b) alone.

**Judgement.** Mis-ADDRESSING a hand is closed by structure. Mis-BUILDING a public frame is open in exactly one file,
`TienLenRound.cs` (256 lines), and there the two scans of V1 are the only guard. That is an acceptable place to stand
for this step, on two conditions: the scans stay in the default run (they are plain `[Fact]`s today), and nobody reads
§5.4 point 4 as more than it is.

**Smallest fix I would accept** — either of:
1. Correct the three sentences (§5.4 point 4; `TienLenFrameTypes.cs:95`; the header of `TienLenRound.cs:16-19`) to say
   what holds by structure and what by V1. No code.
2. Pin what is already true: today `TienLenRound.cs` dereferences no hand at all (the only `.Hands` in it reads seat
   numbers, line 64; the only outcome it touches is the one the rules' event hands it, line 163). About ten lines in
   `TienLenPlugInTests`: in that file no `.Hand\b`, `HandOf`, `.Lowest`, `.Highest`, `Combination.Classify`,
   `new RoundOutcome`, `new SeatHand`, `new CardsPlayed`, `new RoundFinished`, and `.Hands` on line 64's comparison
   only. A source check, like the rest of V2, so it raises the bar and proves nothing (a positional deconstruction of
   `SeatState` walks past it); the mutation above and both of the author's would then be red at V2 as well.

---

## LOW (one line each)

- L1 (CONFIRMED / INFERRED) — `FrameValues.TryInteger` (frame code, read by `TienLenRound.CardCodes`, `TienLenRound.cs:219`)
  takes any JSON number whose double is whole: `8.0`, `8e0`, `0.8e1` are played as card 8 (confirmed), and `1e-400` or
  `-0.0` would be read as card 0 (by reading); only the sender's own cards on its own turn.
- L2 (INFERRED) — `RoundTranscript.Decode` sizes its list from the two count bytes before it has read one move
  (`RoundTranscript.cs:183-184`): about 60 hostile bytes allocate ~1.5 MB; its input is our own store, never a player.
- L3 (INFERRED) — `Replay` cannot prove the machine bit: a bit set on a human's pass, or cleared on a machine's move,
  replays clean (`RoundTranscript.cs:226`); a reconciler may count the record's bits against `machine_turns`, no more.
- L4 (INFERRED) — which instant-win list a record is replayed under lives only in `TienLenGame.IsOpening` and the text
  `{"opening":…}` (`TienLenGame.cs:64, 79-83`); the replaying side may not reference the host — put text → list beside
  `RoundTranscript.Replay` when the reconciler is written.
- L5 (INFERRED) — `TienLenGame.HoldFor(stake, dealt)` throws for `dealt` outside 2…4 (`Settlement.RequireStake`) where
  the seam says "pure, above 0"; all three callers pass 2…4 today (`TableActor.Round.cs:189, 768`; `TableRooms.cs:182`).
- L6 (INFERRED) — on a page reload the bar starts 0.27–0.39 s after the 202 was sent (probe S2) with an `rmT` measured
  at the send, so the 1 s margin is 0.6–0.7 s there; the code implements the lead's numbers exactly.

---

## What I tried and could not break

Scratch worktree: **`C:\SourceCode-rv1`** (detached at `88fe4c4`), left in place. It holds one untracked file,
`backend/tests/Platform.GameHost.Tests/TienLen/Rv1ReviewTests.cs` (four throwaway tests, all green on the unmodified
tip), and build output. Nothing is committed anywhere. Only `Platform.GameHost.Tests` (filtered to that class) and the
three `TienLenPlugInTests` were run.

**1. Hidden cards.**
- By reading: every path a frame leaves by. 250 — one `Narration.Private` a seat, from that seat's view. 251 — the
  combination of the rules' own `CardsPlayed`. 202 `re:1` — `cs` in the row of the view's seat only, a count and a
  status elsewhere, `ldc` the play on the table. Viewer, mid-round sitter, seat not dealt — the frame's plain snapshot,
  in which the game has no say (`TableActor.Seats.cs:330-345`). Rejoin before the first move, mid-trick — the view of
  the seat asked; in the result phase — the plain waiting snapshot; "after the seat finished" does not exist in this
  game (the round ends with the first empty hand). 252 — built by `IRoundResult.Tell`, called at one place, after
  `Applied` (`TableActor.Round.cs:674, 736`); a refused, invalid, unknown or conflicting settlement tells nothing.
  The record's bytes go to `SettleRequest` and nowhere else (grep of every `.Record`).
- `ToString()`, logs, messages, tags: `RoundView`, `TienLenRound`, `TienLenResult` are classes with no `ToString`;
  the records that hold hands print an `ImmutableArray`'s type name; the game writes no log line; the frame logs an
  exception's type and stack, never its message (`TableLog.Describe`); the rules' messages that name cards name
  played or chopped ones; metric tags are fixed words.
- CONFIRMED by an independent non-interference probe at the game layer (not the author's code): 3,000 bomb-heavy
  rounds of 2 / 3 / 4 seats, a third of them stopped in mid-round; for each seat, every card it had not seen (the
  other hands' unplayed cards and the undealt ones) permuted, the same commands replayed; the seat's 250, every 251
  and a 202 `re:1` after EVERY step compared as text: 8,380 seat streams, 474,500 frames, 184,168 cards moved, all
  equal — while 13,442 of 17,615 streams of the seats whose cards did change differed (the probe is not blind).

**2. Money mapping.**
- By reading: `TienLenRound.End` copies `RoundSettlement` field by field; the rate the round computes with is the rate
  the hold recorded (`Rules.RakeBasisPoints`, one property); `Rake = ⌊Collected × rate / 10,000⌋` exactly, so the
  brake's upper bound is met with equality; `Collected ≤ (seats − 1) × hold` because no loser's bill passes 100 cards
  (`SeatSettlement`'s guard); every stake served is a multiple of 100, so the 2% never rounds; all arithmetic is
  `long`, the largest amount 3 × 10⁹. `Settlement.RequireChops` cannot refuse a legal round: a bomb is either
  disjoint from everything the outcome names or is the very next chop / the finishing play, which `MayBeNamed`
  leaves out. The 252's `mX` and `m` are the store's rows. The store's own constraints on `p6/store`
  (`V013_card_tables.sql`: `ck_card_round_money`, `ck_card_round_seat_net`) ask nothing more than `CheckEnd` does.
- CONFIRMED: 40,000 rounds through `TienLenRound` (13,322 / 13,340 / 13,338 of 2 / 3 / 4 seats; stakes 100, 500,
  1,000 and 10,000,000; 4% machine moves; hands clumped to make bombs): 27,153 chops, 11 chops that end the round,
  2,897 winners below zero, 7,779 rounds with a loser above zero, 2,123 with a seat chopped more than once, 437
  3♠ finishes, 328 with a seat that never played, 18,109 instant wins. On every end: each line of the frame's
  `CheckEnd` and of the store's brake; the 252's row for every seat equal to its net and balance; each chop that did
  not end the round told on its own 251 at price × stake and the one that did on none; the record decoded, replayed
  under the round's own parameter and settled again equal seat by seat, base and rake included. Worst loss seen 64
  stakes (hold 100). No exception.

**3. Totality.**
- CONFIRMED: 31 bodies of a 253 (no `cs`, null, a number, a string, an object, empty, 14 cards, 13 cards not held,
  duplicates, −1, 52, 8.5, 2⁶³, 2⁶⁴, ±1e400, strings, booleans, nested arrays and objects) × 7 seats (to act, dealt
  and not to act, not dealt, −1, 99, `int.MaxValue`, `int.MinValue`) × three commands (253, 254, an unknown one):
  a refusal each time, in the contract's words, never an exception. A token of before, of nobody, and a second use of
  a token that was taken: `Unchanged`. Both codecs refuse a repeated key before a body exists (`WireCodec.cs:37, 263-266`).
- By reading: the token the frame hands back is always the round's current one (every `Moved` asks for a new clock,
  never `Keep`), so `Elapsed` never answers `Unchanged` to the frame; a refusal leaves the clock alone; a round has
  at most 49 plays and 196 moves, so it ends; no frame builder can throw on a legal state.

**4. The round record.**
- CONFIRMED: 400,000 mutated or random byte strings (one byte set, one bit flipped, cut short, extended, a byte
  removed, two swapped, random): 382,846 refused, every one with `FormatException`; 17,154 read, and each of those
  re-encodes to exactly the bytes it was read from (one spelling); of those `Replay` took 7,012 and refused 10,142
  with `InvalidOperationException`; nothing else was thrown. Longest real record 325 bytes, most moves 108.
- By reading: the format is length-prefixed, seats and cards strictly ascending, no byte left over — two rounds cannot
  share bytes. What is NOT in the bytes (stake, rate, players, the instant-win list) is beside them, by design.

**5. Clocks.**
- By reading, against HOP-DONG-TIEN-LEN §7–8: turn 21,000 ms (bar 20,000 + 1,000); first turn 23,500 (the client's bar
  starts 1.94–2.08 s after the 250, ends ≤ 22.08 s); result 6,500 (client leaves "playing" at 5,000); instant win
  11,000 (client: its own deal ≤ 2.08 s + `tfeg` + 2 s = 9.08 s). `rmT` = clock left − 1,000, clamped to 20,000 by the
  builder; a rejoin during the deal animation shows a bar that ends at least 1 s before the server acts; a clock the
  frame lengthened for a quiet is capped at what the round asked (`ClockLeft`), which errs short. The server acts
  while a bar still shows time only when one-way latency exceeds the margin (L6).
