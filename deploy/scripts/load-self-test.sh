#!/usr/bin/env bash
# Self-test of the load verdicts (docs/THIET-KE-P4.md §7): each mutation of V9, V10 and V11 — the design's own — is
# applied as a commit in the staging checkout (never pushed) and rolled out; the load run that checks it must then FAIL
# at the check it targets — and only there, with what the mutation sets off by construction (load-verdict.py
# --failed-exactly): a run that broke otherwise (nothing came back, the database never answered) failed the target too, and
# passed (review P4.6 round 2). Then this commit is rolled out again. A verdict that cannot fail proves nothing.
#   V9  no drain (both session.Drain() calls gone)   -> "every socket ended with 1012"
#   V10 HEAD as every service's tag                  -> "the gamehost's container stayed the same throughout"
#                                                       (and the gamehost recreated: "not one socket ended or failed")
#   V11 no stream_close_delay                        -> "not one socket ended or failed"
#   V8  no gate (DatabaseGate with 1,000 permits)    -> "the gamehost's database connections stayed within its gate"
#   V8  no spread (patch 5.1's 2 s of the generator) -> "the attempts at the door were spread"
#   bus no resync after the listener reconnects       -> "the lobbies resynced after each"
# And of V5, V6 and V7 of docs/THIET-KE-P5.md §7, each a mutation of Tài Xỉu's round driver (RoundDriver.cs) under a run that
# bets, its disruption aimed at a phase of the round (load.sh --taixiu-phase):
#   V6  the draining driver ends its round instead of offering its lease (a switch in betting)
#                                                     -> "not one round was voided during the run"
#                                                        (that round: "the round live at the switch was settled")
#   V6  the drain's guard is up only past the close: it offers an OPEN round in its last seconds (a switch at the close)
#                                                     -> "the old colour had closed the round when the new one took the lease"
#   V7  the drain skips "nobody took the lease: end the round" (a stop in betting)
#                                                     -> "the round the stop met was ended before the container had exited"
#                                                        (so: "no round was live once the container had exited")
#   V7  every settlement comes 3 s after its close, the stopping driver's too (a stop at the close)
#                                                     -> "the round it met was settled no earlier than 9000 ms after it closed"
#   V5  recovery never refunds the round it froze (a kill at the close: the driver is not back for it)
#                                                     -> "the round the kill met ended as the owner's E7 decides"
#                                                        (the game stands still: "no round is stuck past its schedule",
#                                                        "the ledger and the rounds reconciled clean after the run")
# And of V16, the run that bets with nothing disrupted — each a mutation of the game host under such a run, which must turn
# its verdict red where the mutation shows and nowhere else:
#   v16-closed     the host's view of the round never shows one taking bets: every bet is refused "betting closed"
#                                                     -> "betting closed refused no more than"
#                                                        (none is taken: "the host took the bets of the rounds the hold lasted")
#   v16-no-1002    the narrator never tells a new round: the bettors bet on the round their snapshot showed, then never
#                                                     -> "the hold saw the game's rounds"
#                                                        (so: "the host took the bets of the rounds the hold lasted", and a
#                                                        p99 over too few answers: "the hold's bets were answered within")
#   v16-slow-bets  every bet's answer waits 100 ms    -> "the hold's bets were answered within"
#   v16-slow-310   the reader that answers a balance refresh waits 400 ms before each of its reads
#                                                     -> "the hold's balance refreshes (cmd 310) were all answered, within"
#   v16-no-310     a balance refresh is never answered -> "the generator ended with no problem of its own" and
#                                                        "the hold's balance refreshes (cmd 310) were all answered, within"
#                                                        (lobby.refresh.unanswered: the lobbies of the players who do not bet)
#   v16-lag        the narrator tells a close or a new round only once it is 0.55 s old
#                                                     -> "the narrator told every close within",
#                                                        "the narrator told every new round within"
#                                                        (and taixiu.narrations{retell} = 0 in the run's metrics lines:
#                                                        every one of them is still told, none retold)
# Runs on the VPS as `deploy`, invoked by tools/vps.sh load-self-test, on the staging stack `stage --keep` left up for this
# commit. Holds the staging lock throughout; load.sh runs inside it. ~45 min for the first six (250 players; the two V8 ones
# 2,500); each of Tài Xỉu's eleven adds a gamehost build, a run of 5 min and a rollout back.
# Exit code: failures.
# Usage: bash deploy/scripts/load-self-test.sh [v9] [v10] [v11] [v8-gate] [v8-spread] [bus] [v6-void] [v6-guard] [v7-open]
#                                              [v7-early] [v5-recover]
#                                              [v16-closed] [v16-no-1002] [v16-slow-bets] [v16-slow-310] [v16-no-310] [v16-lag]
#        (default: all seventeen)
#        bash deploy/scripts/load-self-test.sh --check [the same names]
#        Touches nothing — no staging stack, no commit: only tells, for each mutation, whether it still changes the file it
#        names. A mutation whose line was rewritten changes nothing, and is found here, in the tests of any checkout
#        (tools/test_load_self_test.py), not at the end of a build on staging.
#        bash deploy/scripts/load-self-test.sh --list [the same names]
#        Touches nothing either: one line a mutation — its name, the file it changes, the checks its run must fail at
#        ("|" between them), its sed program and the arguments its load run is given, a tab between the five. What the
#        tests hold to the verdict's own tests (tools/test_load_verdict.py: SELF_TEST) and to the drill each mutation of
#        the round driver shows under, and what a mutation is applied from to see that it still compiles.
set -uo pipefail
cd "$(dirname "$0")/../.."

check=false
list=false
case "${1:-}" in
  --check) check=true; shift ;;
  # As a check, it needs no staging stack and takes no lock.
  --list) check=true; list=true; shift ;;
esac

STAGING_DIR="$HOME/staging"
project=platform-staging
state="$STAGING_DIR/gamehost.env"
env_file="$STAGING_DIR/.env"
compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")

rollout() { ( source deploy/scripts/tags.sh "$project" "$state" && bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}" ); }
if [ "$check" != true ]; then
  [ -f "$env_file" ] || { echo "load-self-test: no staging stack (tools/vps.sh stage --keep first)" >&2; exit 2; }
  if [ -n "$(git status --porcelain)" ]; then
    echo "load-self-test: the staging checkout has changes: refusing to commit mutations on top of them" >&2
    exit 2
  fi
  # The lock of stage.sh and load.sh, held for every rollout here; load.sh, run inside it, finds it on fd 9 — and so does
  # this script when tools/vps.sh took it before moving the checkout.
  if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
    exec 9> "$STAGING_DIR/.lock"
  fi
  flock 9

  here="$(git rev-parse HEAD)"
  logs="$HOME/load-reports/self-test-$(date -u +%Y%m%dT%H%M%SZ)"
  mkdir -p "$logs"
  if ! bash deploy/scripts/verify-revision.sh "$project" "$state" > "$logs/before.log" 2>&1; then
    echo "load-self-test: staging does not run this checkout ($here): tools/vps.sh stage --keep on this commit first" >&2
    exit 2
  fi
fi

# $1 name, $2 file, $3 sed program, $4 the checks that must FAIL — exactly those, "|" between them — then load.sh's
# arguments.
mutate() {
  local name="$1" file="$2" program="$3" expected="$4" status=0 out
  shift 4
  if [ "$list" = true ]; then
    printf '%s\t%s\t%s\t%s\t%s\n' "$name" "$file" "$expected" "$program" "$*"
    return 0
  fi
  if [ "$check" = true ]; then
    # Only whether the mutation still finds its line: the file as it is, against what the mutation would make of it.
    if [ ! -f "$file" ] || sed "$program" "$file" | cmp -s - "$file"; then
      echo "FAIL $name: the mutation changes nothing in $file (did its line change?)"
      return 1
    fi
    echo "ok   $name: changes $file"
    return 0
  fi
  echo "=== $name ($file)"
  sed -i "$program" "$file"
  if git diff --quiet; then
    echo "FAIL $name: the mutation changed nothing (did $file change?)"
    return 1
  fi
  git -c user.name=load-self-test -c user.email=load-self-test@localhost commit --quiet -am "mutation $name (staging only, never pushed)"
  if ! rollout > "$logs/$name-rollout.log" 2>&1; then
    echo "FAIL $name: its rollout failed ($logs/$name-rollout.log)"
    restore "$name"
    return 1
  fi
  bash deploy/scripts/load.sh "$@" > "$logs/$name-load.log" 2>&1 || status=$?
  restore "$name"
  out="$(sed -n 's/.*verdict exit [0-9]*; files in //p' "$logs/$name-load.log" | tail -1)"
  local checks difference
  IFS='|' read -r -a checks <<< "$expected"
  if [ "$status" -eq 1 ] && difference="$(python3 -B deploy/scripts/load-verdict.py --failed-exactly "$out/verdict.txt" "${checks[@]}" 2>&1)"; then
    echo "PASS $name: its load run failed at '$expected', and nowhere else"
    sed 's/^/    /' "$out/verdict.txt"
    return 0
  fi
  echo "FAIL $name: load.sh exit $status, expected a FAIL at '$expected' and nowhere else: ${difference:-no verdict}"
  { cat "$out/verdict.txt" 2>/dev/null || tail -20 "$logs/$name-load.log"; } | sed 's/^/    /'
  return 1
}
restore() { # $1 = name: back to this commit, rolled out
  git checkout --quiet --force --detach "$here"
  rollout > "$logs/$1-back.log" 2>&1 || echo "WARNING: rolling back after $1 failed ($logs/$1-back.log): tools/vps.sh stage --keep again"
}

failures=0
# Tài Xỉu's runs: the hold outlasts the wait for the phase (two rounds at most), the disruption, and the whole round the
# verdict wants after it.
taixiu_run=(--steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 300s --taixiu-bets-per-second 5)
taixiu=backend/src/Platform.GameHost/Games/TaiXiu
driver="$taixiu/RoundDriver.cs"
# V16's runs: four whole rounds fit in the hold (65 s each), 450 bets a round from 25 bettors — each far inside the host's
# budget of a socket, so a bet delayed by a mutation never finds its bettor waiting on three.
v16_run=(--steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 300s --taixiu-bets-per-second 10)
for one in "${@:-v9 v10 v11 v8-gate v8-spread bus v6-void v6-guard v7-open v7-early v5-recover v16-closed v16-no-1002 v16-slow-bets v16-slow-310 v16-no-310 v16-lag}"; do
  for name in $one; do
    case "$name" in
      v9) mutate v9-no-drain backend/src/Platform.GameHost/Realtime/SocketDrain.cs '/^\s*session\.Drain();$/d' \
            "every socket ended with 1012" \
            --steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 200s --switch-after 30s || failures=$((failures + 1)) ;;
      v10) mutate v10-head-tags tools/service_tags.py \
            's/commit = git(repo, "log", "-1", "--format=%H", "--", \*paths).strip()/commit = git(repo, "rev-parse", "HEAD").strip()/' \
            "the gamehost's container stayed the same throughout|not one socket ended or failed" \
            --steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 480s --deploy-api-after 20s || failures=$((failures + 1)) ;;
      v11) mutate v11-no-stream-close-delay deploy/caddy/Caddyfile '/^\s*stream_close_delay 5m$/d' \
            "not one socket ended or failed" \
            --steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 100s --caddy-reload-after 20s || failures=$((failures + 1)) ;;
      v8-gate) mutate v8-no-gate backend/src/Platform.GameHost/Realtime/DatabaseGate.cs             's/public const int Permits = 24;/public const int Permits = 1000;/'             "the gamehost's database connections stayed within its gate"             --steps 2500 --ramp-per-second 200 --step-hold 10s --final-hold 240s --db-restart-after 40s || failures=$((failures + 1)) ;;
      v8-spread) mutate v8-no-spread backend/src/Platform.LoadGen/LoadRun.cs             's/public TimeSpan ReconnectSpread { get; init; } = TimeSpan.FromSeconds(2);/public TimeSpan ReconnectSpread { get; init; } = TimeSpan.Zero;/'             "the attempts at the door were spread"             --steps 2500 --ramp-per-second 200 --step-hold 10s --final-hold 240s --db-restart-after 40s || failures=$((failures + 1)) ;;
      bus) mutate bus-no-resync backend/src/Platform.Infrastructure/Cluster/PostgresClusterBus.cs '/^\s*Deliver(null);$/d' \
            "the lobbies resynced after each" \
            --steps 250 --ramp-per-second 100 --step-hold 10s --final-hold 150s --bus-loss-after 20s || failures=$((failures + 1)) ;;
      # No offer: nobody can take the lease, so the drain goes on to "no successor" and refunds the open round — on a
      # colour switch. (The token is never cancelled there: the offer is taken as made without being asked, the drain
      # waits its three seconds for a successor that cannot come, and the code still compiles.)
      v6-void) mutate v6-void-no-hand-over "$driver" \
            's/var offered = await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken);/var offered = cancellationToken.IsCancellationRequested ? await WithinBudgetAsync(token => _store.OfferLeaseAsync(lease, token), cancellationToken) : true;/' \
            "not one round was voided during the run|the round live at the switch was settled" \
            "${taixiu_run[@]}" --switch-after 30s --taixiu-phase betting || failures=$((failures + 1)) ;;
      # The guard only past the close: with seconds of betting left the drain offers its OPEN round, and the new colour —
      # it asks for the lease every second — takes it before the close, closes the round at its time and settles it nine
      # seconds later. Nothing is voided and nothing is late: only WHO closed the round shows, by when the lease was taken.
      # (The store hands no offered lease over once an open round is past its close time — NoCloseOverdue: should the new
      # colour's turn fall after the close, the old colour closes the round after all and the run passes. Run it again.)
      v6-guard) mutate v6-guard-open-round-handed-over "$driver" \
            's/round\.ClosesAt - now < HandOverGuard \&\& drain\.GaveUpClosing != round\.Id/round.ClosesAt - now < TimeSpan.Zero \&\& drain.GaveUpClosing != round.Id/' \
            "the old colour had closed the round when the new one took the lease" \
            "${taixiu_run[@]}" --switch-after 30s --taixiu-phase closing || failures=$((failures + 1)) ;;
      # The host leaves with its round open; started again, it takes the round up — too late for V7. (Nobody took the
      # lease: the drain is done there, in place of ending the round.)
      v7-open) mutate v7-open-round-left "$driver" \
            's/return await EndRoundAsync(lease, round, cancellationToken);/return null;/' \
            "the round the stop met was ended before the container had exited|no round was live once the container had exited" \
            "${taixiu_run[@]}" --stop-after 30s --taixiu-phase betting || failures=$((failures + 1)) ;;
      # Every settlement 3 s after its close: the constant itself, the line taixiu-server-self-test.sh's settle-early
      # rewrites. No ONE line of the drain settles early: EndRoundAsync waits for the settlement to be due on this host's
      # clock AND hands the same delay to the statement, which holds it on the database's — the wait alone gone, the
      # database answers "not yet" until it is due; the statement's delay alone gone, the drain still waits. With the
      # constant both agree: the stopping driver settles the round it closed 3 s after the close, at the end of its wait
      # for a successor — before a client has shown the dice.
      v7-early) mutate v7-early-settlement "$driver" \
            's/public static readonly TimeSpan SettleDelay = RoundParameters.ClientRevealDelay + RevealMargin;/public static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(3);/' \
            "the round it met was settled no earlier than 9000 ms after it closed" \
            "${taixiu_run[@]}" --stop-after 30s --taixiu-phase closing || failures=$((failures + 1)) ;;
      # The round whose close was missed is frozen and stays so: no round opens after it, and a minute past its schedule the
      # reconciliation says the game stands still (GameKeepsItsSchedule).
      v5-recover) mutate v5-recover-no-refund "$driver" \
            's/if (await _store.VoidAsync(lease, round.Id, stop))/if (stop.IsCancellationRequested \&\& await _store.VoidAsync(lease, round.Id, stop))/' \
            "the round the kill met ended as the owner's E7 decides|no round is stuck past its schedule|the ledger and the rounds reconciled clean after the run" \
            "${taixiu_run[@]}" --kill-after 30s --taixiu-phase closing || failures=$((failures + 1)) ;;
      # No round ever takes bets by this host's clock (before its own opening): the quick refusal answers every bet.
      v16-closed) mutate v16-closed-round-view "$taixiu/TaiXiuRoundView.cs" \
            's/time.GetUtcNow() < round.ClosesAt ? round : null;/time.GetUtcNow() < round.OpensAt ? round : null;/' \
            "the host took the bets of the rounds the hold lasted|betting closed refused no more than" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      # The frames of a new round go out without their 1002 (the totals alone): no client learns of the round. The run bets
      # on the round a snapshot showed it as it logged in, if that one took bets, and on none after.
      v16-no-1002) mutate v16-no-new-round "$taixiu/TaiXiuNarrator.cs" \
            's/var newRound = Shared.Of(TaiXiuFrames.NewRound(current.Sid), TaiXiuFrames.Totals(default, default));/var newRound = Shared.Of(TaiXiuFrames.Totals(default, default));/' \
            "the hold saw the game's rounds|the host took the bets of the rounds the hold lasted|the hold's bets were answered within" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      # Its bet written and committed, the answer waits: twice the 50 ms V16 gives a bet at p99.
      v16-slow-bets) mutate v16-slow-bets "$taixiu/TaiXiuCommands.cs" \
            's/^        return request.Reply(placed switch$/        await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);\n&/' \
            "the hold's bets were answered within" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      # The reader every balance asked for goes through (cmd 310, and a login's) waits 400 ms before each read it makes:
      # every refresh is answered — late, past the quarter second V16 gives one at p99 — and nothing else is touched: a bet
      # does not go through it, and a login in the ramp is judged by nothing.
      v16-slow-310) mutate v16-slow-refresh backend/src/Platform.GameHost/Realtime/CoalescingReader.cs \
            's/^            var reading = _database.BoundedAsync(token => ReadAsync(keys, token), stop);$/            await Task.Delay(TimeSpan.FromMilliseconds(400), stop);\n&/' \
            "the hold's balance refreshes (cmd 310) were all answered, within" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      # Read, shown to nobody (no balance is below zero): a bettor's lobby still gets the push its bets set off, the others'
      # wait for an answer that never comes — the generator's problem (lobby.refresh.unanswered), and the hold's refreshes
      # not all answered.
      v16-no-310) mutate v16-no-refresh-answer backend/src/Platform.GameHost/Realtime/ZoneCommands.cs \
            's/return request.Reply(ServerFrames.RefreshMoney(shown.Gold, shown.Safe));/return shown.Gold < 0 ? request.Reply(ServerFrames.RefreshMoney(shown.Gold, shown.Safe)) : null;/' \
            "the generator ended with no problem of its own|the hold's balance refreshes (cmd 310) were all answered, within" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      # A close or a new round the narrator has read, it tells only once the transition is 0.55 s old by the database's
      # clock (TaiXiuRoundView.Since) — past the half second a host has to learn of a transition and tell it, and under
      # the 0.7 s from which the narrator no longer tells it but retells it (TaiXiuNarrator.RetoldAfter): its frames
      # still go out, 0.45 s before their zones' deadline (ToldLateAfter). Only a step that carries a change waits; the
      # totals and the chat are told as ever, and the bets still fall inside their rounds.
      # What the run MUST show beside the two checks: taixiu.narrations{retell} = 0 in its metrics lines (the gamehosts'
      # own, in the run's logs). One retell, and a round came as a snapshot — no 1002: the generator bets on it without
      # counting it, and "the bettors bet in every round the hold saw" fails, a check this mutation does not name.
      # That is what a fixed wait in EVERY step did (0.6 s, the mutation before this one): a transition read while a
      # step slept was told 0.95 s and more after its commit — past the bound of retelling for one in three, by the
      # arithmetic of review P5.6 round 2, NC-3; never run on staging in that form.
      v16-lag) mutate v16-narrator-held-back "$taixiu/TaiXiuNarrator.cs" \
            's/^        if (current.Id != round.Id)$/        if ((current.Id != round.Id || current.Status != round.Status) \&\& TimeSpan.FromMilliseconds(550) - view.Since(current.ClosedAt ?? current.OpensAt) is { Ticks: > 0 } held) { await Task.Delay(held, stop); }\n&/' \
            "the narrator told every close within|the narrator told every new round within" \
            "${v16_run[@]}" || failures=$((failures + 1)) ;;
      *) echo "FAIL unknown mutation $name"; failures=$((failures + 1)) ;;
    esac
  done
done
if [ "$list" = true ]; then
  exit "$failures"
fi
if [ "$check" = true ]; then
  echo "load-self-test: $failures mutation(s) that change nothing"
  exit "$failures"
fi
bash deploy/scripts/verify-revision.sh "$project" "$state" > "$logs/after.log" 2>&1 || {
  echo "FAIL staging no longer runs $here after the self-test ($logs/after.log)"
  failures=$((failures + 1))
}
echo "load-self-test: $failures failure(s); logs in $logs"
exit "$failures"
