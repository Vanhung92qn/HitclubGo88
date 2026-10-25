#!/usr/bin/env bash
# Runs the end-to-end harness in the official Playwright image (browsers come with the image: nothing is installed on the
# host). Runs on the VPS as `deploy`, invoked by tools/vps.sh after it has checked out the pushed commit.
#   bash e2e/run.sh boot-to-login [base-url]   the P2 acceptance harness (default base url: https://varder4.online/)
#   bash e2e/run.sh self-test [case...]        the same harness against a local stub: baseline + one mutation per check
#   bash e2e/run.sh login-flow [base-url] [msgpack|json]
#                                              the P3 + P4 acceptance harness: sign-up -> logout -> wrong password ->
#                                              sign-in -> reload -> tab returns, dead sockets, two tabs (kicks, ledger pushes
#                                              V15, the table list V1), interrupted logins, a locked account, two devices
#                                              (V3, V6, V7, V5) (login-flow.mjs), then
#                                              the new player's balance in the DATABASE. The run LOCKS its own player at the
#                                              end (V5), kills the bus listener for a few seconds (V7) and moves 1 coin of
#                                              its player to the safe and back (V15): host hooks below
#   bash e2e/run.sh taixiu-flow [base-url] [msgpack|json] [alone|shared]
#                                              the P5 acceptance harness (taixiu-flow.mjs): two players on two devices play two
#                                              rounds of Tài Xỉu on opposite sides, each balanced. What each must get is
#                                              computed from the round's bets, dice and rake (taixiu-rules.mjs) and compared
#                                              with the database and with what the client shows at the close and at its
#                                              reveal; then 1007, 1009, chat, ranking. Hooks below: taixiu-round,
#                                              taixiu-balances.
#                                              alone (default, staging): totals and player counts asserted outright.
#                                              shared (production, tools/vps.sh e2e-taixiu): real players share the rounds —
#                                              only the run's own positions and the change it causes; its two players are
#                                              marked as test accounts (hook mark-test-account), write no chat line and
#                                              must be absent from the ranking
#   bash e2e/run.sh taixiu-scenarios [base-url] [msgpack|json]
#                                              the flows the first scenario never walks (taixiu-scenarios.mjs): a window
#                                              opened mid-shake, a hidden tab, refused bets, a second bet on a side, the
#                                              statistics past their budget, the history's second page, a fresh page told
#                                              "waiting". Seven rounds and one idle: ~13 min. Staging only
#   bash e2e/run.sh taixiu-upgrade [base-url] [msgpack|json]
#                                              a player logged in before a rollout, playing after it: only from
#                                              deploy/scripts/stage.sh --upgrade-from (E2E_UPGRADE_SIGNAL, hook upgrade-rollout)
#   bash e2e/run.sh taixiu-self-test [base-url] [baseline] [mutation...]
#                                              taixiu-flow PASSes (MessagePack), and each of its mutations (taixiu-flow.mjs
#                                              MUTATIONS: the page's, the hooks', the second scenario's) FAILS first at the
#                                              check it targets; a mutated run stops there. Named: only those. 26 mutations,
#                                              54 sign-ups, paced under the 30 an hour an address may make
#                                              (E2E_SIGNUPS_BEFORE: those made just before, from the same address): ~2 h
#   bash e2e/run.sh tienlen-flow [base-url] [msgpack|json] [wire|books] [rounds|four|flows]
#                                              the card tables' harness (tienlen-flow.mjs), on the path a player takes —
#                                              the lobby's icon, the stake's tile (313), the table, SẴN SÀNG / BẮT ĐẦU,
#                                              whole rounds with the real buttons, a turn left to the machine, the result,
#                                              leaving. rounds (default): two players, two rounds, an illegal 253. four:
#                                              four players at a table of four (and a fifth at the table list), a tab
#                                              hidden in mid-round. flows: V12's second scenario — a tab hidden, a page
#                                              reloaded, a leave refused in mid-round, "leave" tapped in mid-round.
#                                              Every 252 is held against the harness's own money module
#                                              (tienlen-rules.mjs). wire (default): what the pages and the wire show.
#                                              books: also what the host's books hold — hooks tienlen-rounds and
#                                              tienlen-wallets below. E2E_TIENLEN_STAKE: the tile (default 1000).
#                                              The harness's own self-test needs no stack: node e2e/tienlen-self-test.mjs
#   bash e2e/run.sh sicbo-flow [base-url]       the Sicbo harness (sicbo-flow.mjs): two players open Sicbo (game 407) from the
#                                              lobby and play a round on Tài, Xỉu, Chẵn and Lẻ with the client's own chips
#                                              and gates. What each must get is computed from its stakes and the dice
#                                              (sicbo-rules.mjs) and held against pfe, the database (hook sicbo-round) and
#                                              the balances after (hook taixiu-balances); and the seats, the other's chips
#                                              (tbr lbd, the client's own), the MD5 committed before the bets, the chips
#                                              atlas, each socket's renewed token (update-token). A second round: player A's
#                                              socket dropped mid-round, the client back by itself with its stake, a bet
#                                              after, the money; player B's net on the 35 gates a bonus falls on; a
#                                              synthetic bonus fed to player A's own result path (client-side: the BigWin
#                                              banner). Then the four popups (history, statistics, top winners, players)
#                                              while a round's betting lasts, and every natural bonus seen. Staging only:
#                                              two sign-ups, a round to wait for, two to play, one to open the popups in
#   bash e2e/run.sh sicbo-self-test [base-url] [baseline] [mutation...]
#                                              sicbo-flow PASSes, and each of its mutations (sicbo-flow.mjs MUTATIONS) FAILS
#                                              first at the step it targets. Named: only those. 16 runs, 32 sign-ups paced
#                                              under the 30 an hour an address may make (E2E_SIGNUPS_BEFORE: those made just
#                                              before, from the same address): ~1 h 20 min
#   bash e2e/run.sh baucua-flow [base-url]      the Bầu Cua harness (baucua-flow.mjs), both versions: two players sign up once and
#                                              play a round of Lộc Thú (game 16, the Dual socket) and then of the classic game
#                                              (game 12, its own ws_bc), each opened from the lobby, with the client's own
#                                              chips and gates. What each must get is computed from its stakes and the dice
#                                              (baucua-rules.mjs) and held against the client's payment, the database (hook
#                                              baucua-round) and the balances after (hook taixiu-balances); and each sees the
#                                              other's chips (901 added, 1103 in all), a chat line, every gate's total; the
#                                              classic game's room within its 5 s join timer, d4, the leave with rid -1 and
#                                              the next join's soi cầu. Staging only: two sign-ups, two rounds
#   bash e2e/run.sh baucua-self-test [base-url] [baseline] [mutation...]
#                                              baucua-flow PASSes, and each of its mutations (baucua-flow.mjs MUTATIONS)
#                                              FAILS first at the step it targets. Named: only those. 11 runs, 22 sign-ups
#                                              paced under the 30 an hour an address may make: ~1 h
#   bash e2e/run.sh login-self-test [base-url] both codecs PASS, and each mutation (login-flow.mjs MUTATION) FAILS at the
#                                              check it targets. 43 sign-ups from the VPS's one address, ~11 an hour
#                                              (3 h 56 min at 36b7b47):
#                                              production allows 30 an hour per address (fixed window) — staging runs it
#                                              (stage --self-test); past the budget the last mutations fail at sign-up
# Artifacts: /home/deploy/e2e-artifacts/<UTC stamp>/ (self-test: <UTC stamp>-self-test/<case>/); the harness prints them.
# Exit code: the harness's (0 = PASS, 1 = FAIL, 2 = misconfiguration).
set -euo pipefail
cd "$(dirname "$0")"

usage() {
  echo "usage: run.sh boot-to-login [base-url] | self-test [case...] | login-flow [base-url] [msgpack|json] | login-self-test [base-url] | taixiu-flow [base-url] [msgpack|json] [alone|shared] | taixiu-scenarios [base-url] [msgpack|json] | taixiu-upgrade [base-url] [msgpack|json] | taixiu-self-test [base-url] [baseline] [mutation...] | tienlen-flow [base-url] [msgpack|json] [wire|books] [rounds|four|flows] | sicbo-flow [base-url] | sicbo-self-test [base-url] [baseline] [mutation...] | baucua-flow [base-url] | baucua-self-test [base-url] [baseline] [mutation...]" >&2
  exit 2
}
mode="${1:-}"
case "$mode" in boot-to-login | self-test | login-flow | login-self-test | taixiu-flow | taixiu-scenarios | taixiu-upgrade | taixiu-self-test | tienlen-flow | sicbo-flow | sicbo-self-test | baucua-flow | baucua-self-test) ;; *) usage ;; esac
shift

# The image tag must match the Playwright version pinned in package.json (and the lockfile) exactly.
version="$(python3 -c 'import json; print(json.load(open("package.json"))["dependencies"]["playwright"])')"
locked="$(python3 -c 'import json; print(json.load(open("package-lock.json"))["packages"]["node_modules/playwright"]["version"])')"
if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || [ "$locked" != "$version" ]; then
  echo "FAIL: package.json must pin an exact playwright version equal to the lockfile's (package.json: $version, lockfile: $locked)" >&2
  exit 2
fi
image="mcr.microsoft.com/playwright:v${version}-noble"

root="$HOME/e2e-artifacts"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
mkdir -p "$root" "$HOME/.npm-e2e"
# Keep the 30 most recent runs; only directories named like the ones this script creates are ever removed.
find "$root" -mindepth 1 -maxdepth 1 -type d -regextype posix-extended \
  -regex '.*/[0-9]{8}T[0-9]{6}Z(-self-test)?' -printf '%f\n' | sort -r | tail -n +31 |
  while read -r old; do rm -rf -- "${root:?}/$old"; done

args=(
  --rm --init
  --user "$(id -u):$(id -g)"
  --cpus 4 --memory 4g
  --label platform.e2e=1
  -e HOME=/tmp
  -e npm_config_cache=/npm-cache -e npm_config_update_notifier=false -e npm_config_fund=false -e npm_config_audit=false
  -e PLAYWRIGHT_IMAGE="$image"
  -v "$PWD:/src:ro"
  -v "$HOME/.npm-e2e:/npm-cache"
  -v "$root:$root"
)
# Staging (deploy/scripts/stage.sh sets these): the browser container joins the staging network, and trusts the staging
# stack's own CA and nothing more — Chromium its keys (E2E_TRUST_SPKI), Node its root (NODE_EXTRA_CA_CERTS). Certificate
# verification stays on: a certificate from any other CA, or for another name, still fails.
if [ -n "${E2E_NETWORK:-}" ]; then args+=(--network "$E2E_NETWORK"); fi
if [ -n "${E2E_TRUST_SPKI:-}" ]; then args+=(-e E2E_TRUST_SPKI="$E2E_TRUST_SPKI"); fi
if [ -n "${E2E_CA_FILE:-}" ]; then args+=(-v "$E2E_CA_FILE:/trust/ca.crt:ro" -e NODE_EXTRA_CA_CERTS=/trust/ca.crt); fi
# The database the PASS check reads: production's, unless staging names its own. The same for the worker (V15's hook).
db_container="${E2E_DB_CONTAINER:-platform-postgres-1}"
worker_container="${E2E_WORKER_CONTAINER:-platform-worker-1}"
# The checkout stays read-only: dependencies are installed into a copy inside the container.
prepare='cp -r /src /tmp/e2e && cd /tmp/e2e && rm -rf node_modules && npm ci --loglevel=error'

# The bus listener's application_name (PostgresClusterBus.ListenerName).
bus_listener=platform-bus-listener

# What the harness asks of the host (login-flow.mjs hostHook): the database, out of the browser container's reach. A
# request is <artifacts>/hooks/<id>.request, a JSON object; its answer <id>.done, written whole. Each touches only what
# the run made, or what the run is testing:
#   lock-player {username}  V5: locks the run's own player (e2e + 9 digits) as an administrator's SQL would — no event
#   bus-outage {seconds}    V7: kills the bus listener (by its application_name), then keeps killing it every 10 ms for
#                           that long, from one session in the database: a listener comes back within a second
#   bus-back                V7: waits for that to end, then for the listener to LISTEN again, and says when (epoch ms) and
#                           how many times the loop killed it (2 or more: it came back and was killed again)
#   taixiu-round {sid}      a Tài Xỉu session as the database holds it, in one statement: status, dice, matched, the rake
#                           and durations it runs under, its business day; every bet in the order placed and every
#                           position, with what each got — named only for the harness's own players (e2e + 9 digits), by
#                           player id for the others; each side's total; its escrow — how many accounts, their balance
#                           (none: null, never 0) — and the house rake booked for it
#   taixiu-balances {usernames}
#                           the main balances of the run's own players (e2e + 9 digits)
#   mark-test-account {username}
#                           production: marks the run's own player (e2e + 9 digits) as a test account, kept out of the
#                           daily ranking — the worker's e2e-mark-test-account command, in the worker's container.
#                           {"ok":false,"error":"not supported"} from a worker whose image does not list the command
#                           (label platform.worker.commands): the harness fails its step by that name
#   upgrade-rollout {}      stage.sh --upgrade-from: tells stage.sh the player is logged in (E2E_UPGRADE_SIGNAL/ready),
#                           waits for its rollout of the commit under test to end (done | failed) and says how it went
#   tienlen-rounds {usernames}
#                           the card rounds of Tiến Lên (game 1) the run's own players (e2e + 9 digits) were dealt
#                           into, oldest first, in one statement: status (1 playing, 2 settled), stake, hold, seats dealt,
#                           the rake it runs under, its base (collected) and its rake once settled, the rake BOOKED for
#                           it on the house's accounts, and every seat's row — hold, net, rake, balance after, turns
#   tienlen-wallets {usernames}
#                           the main balance and the table wallet of the run's own players; a wallet that is not there
#                           is null, never 0
#   sicbo-round {gn}        a Sicbo round (game 407) as the database holds it, in one statement: status, dice, bonus; its
#                           escrow (kind 21) — how many accounts, their balance (none: null, never 0); and each of the
#                           run's own players' position — stake, returned — and its bets summed by gate. Other players'
#                           positions are not listed (on staging there are none)
#   baucua-round {gid, usernames}
#                           the newest Bầu Cua round of game gid (16 or 12) that one of the run's own players bet in, in one
#                           statement: status, dice; its escrow (kind 23) — how many accounts, their balance (none: null,
#                           never 0); and each of the run's own players' position — stake, returned — and its bets summed by
#                           gate. Other players' positions are not listed
#   ledger-transfer {username, to, amount, key}
#                           V15: moves coins between the run's own player's main and safe (to: to-safe | to-main) through
#                           the real ledger — the worker's e2e-transfer command, in the worker's container — and says when
#                           it began, when its transaction committed and when it ended (epoch ms)
hook_field() { # $1 = request file, $2 = field: its value, empty if absent or the file is not JSON
  python3 -c 'import json, sys; print(json.load(open(sys.argv[1])).get(sys.argv[2], ""))' "$1" "$2" 2>/dev/null || true
}
db_query() { # $1 = SQL: the first column of the answer, -At
  docker exec "$db_container" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1" 2>/dev/null || true
}
hook_lock_player() { # $1 = username: prints the answer
  if ! [[ "$1" =~ ^e2e[0-9]{9}$ ]]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
  local locked
  locked="$(db_query "WITH l AS (UPDATE identity.player SET status = 2 WHERE username = '$1' AND status = 1 RETURNING 1) SELECT count(*) FROM l")"
  if [[ "$locked" =~ ^[0-9]+$ ]]; then echo "{\"ok\":true,\"locked\":$locked}"; else echo '{"ok":false,"error":"the update failed"}'; fi
}
# pg_terminate_backend only ever in the SELECT list or an aggregate's FILTER — evaluated on the rows the WHERE kept. In the
# WHERE itself the planner orders the quals as it likes: a staging run killed EVERY backend of the database that way, the
# loop's own and the api's (2026-10-06). Never this session either.
listener_rows="FROM pg_stat_activity WHERE datname = 'platform' AND application_name = '$bus_listener' AND pid <> pg_backend_pid()"
hook_kill_listener() { # prints the answer
  local killed
  killed="$(db_query "SELECT count(*) FILTER (WHERE pg_terminate_backend(pid)) $listener_rows")"
  if [[ "$killed" =~ ^[1-9][0-9]*$ ]]; then echo "{\"ok\":true,\"killed\":$killed}"; else echo '{"ok":false,"error":"no bus listener found"}'; fi
}
hook_listener_back() { # $1 = the outage loop's output: prints the answer (when the live listener ran its LISTEN)
  local at killed
  killed="$(grep -oE 'killed [0-9]+' "$1" 2> /dev/null | tail -n1 | grep -oE '[0-9]+' || true)"
  for _ in $(seq 1 300); do
    at="$(db_query "SELECT (extract(epoch FROM query_start) * 1000)::bigint FROM pg_stat_activity WHERE datname = 'platform' AND application_name = '$bus_listener' AND query LIKE 'LISTEN%' ORDER BY query_start DESC LIMIT 1")"
    if [[ "$at" =~ ^[0-9]+$ ]]; then echo "{\"ok\":true,\"listenedAtMs\":$at,\"killedDuringOutage\":${killed:-0}}"; return; fi
    sleep 0.1
  done
  echo '{"ok":false,"error":"no bus listener came back within 30 s"}'
}
hook_ledger_transfer() { # $1 = username, $2 = to-safe | to-main, $3 = amount, $4 = key: prints the answer
  # Checked here as well as by the command itself (HarnessTransfer): nothing else ever reaches docker exec.
  if ! [[ "$1" =~ ^e2e[0-9]{9}$ ]]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
  if ! [[ "$2" =~ ^to-(safe|main)$ && "$3" =~ ^[1-9][0-9]{0,2}$ && "$4" =~ ^[A-Za-z0-9_-]{8,64}$ ]]; then
    echo '{"ok":false,"error":"to must be to-safe or to-main, amount 1 to 999, key 8 to 64 of [A-Za-z0-9_-]"}'
    return
  fi
  local answer
  answer="$(docker exec "$worker_container" dotnet Platform.Worker.dll e2e-transfer "$1" "$2" "$3" "$4" 2> /dev/null | tail -n1 || true)"
  if python3 -c 'import json, sys; sys.exit(0 if json.loads(sys.argv[1]).get("ok") is True else 1)' "$answer" 2> /dev/null; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the transfer failed"}'
  fi
}
# What a self-test run's mutation makes the hooks say (taixiu-flow.mjs MUTATIONS, hook-*): set by taixiu_flow for the run
# whose hooks it serves, none otherwise.
hook_mutation=none
db_json() { # $1 = SQL: its one answer; status 1 when the query failed — never an empty answer in its place
  docker exec "$db_container" psql -U platform_owner -d platform -At -v ON_ERROR_STOP=1 -c "$1" 2>/dev/null
}
hook_taixiu_round() { # $1 = sid: prints the answer
  if ! [[ "$1" =~ ^[1-9][0-9]{0,11}$ ]]; then echo '{"ok":false,"error":"sid must be a positive whole number"}'; return; fi
  # A hook mutation changes what is SAID of the database, never the database: the account kind the escrow is looked for
  # under (20 is the round escrow's; 21 finds none), the rake the round is said to run under, what winners are said to
  # have been paid.
  local escrow_kind=20 rake_bp='r.rake_bp' payout='rp.payout' answer
  case "$hook_mutation" in
    hook-escrow-missing) escrow_kind=21 ;;
    hook-escrow-missing-settled) escrow_kind='(CASE WHEN r.status = 3 THEN 21 ELSE 20 END)' ;;
    hook-rake-bp) rake_bp='(r.rake_bp + 200)' ;;
    hook-payout-off) payout='(rp.payout + (rp.payout > 0)::int)' ;;
  esac
  # Names only of the harness's own players: on production the round is real players' too — their bets and outcomes are
  # needed to resolve it by the rules, their names are not.
  local own="p.username ~ '^e2e[0-9]{9}\$'"
  # One statement, one snapshot: the escrow, the sides and the bets agree in it whoever is betting meanwhile. The escrow
  # is counted and summed, never read as "0 when missing": an account that is not there read as emptied (review P5.6, C-3).
  if answer="$(db_json "SELECT json_build_object(
      'ok', true, 'sid', r.sid, 'status', r.status, 'matched', r.matched, 'dice', json_build_array(r.die1, r.die2, r.die3),
      'rakeBp', $rake_bp, 'minStake', r.min_stake, 'betMs', r.bet_ms, 'payMs', r.pay_ms,
      'settledDay', to_char(r.settled_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD'),
      'today', to_char(clock_timestamp() AT TIME ZONE 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD'),
      'escrowAccounts', (SELECT count(*) FROM ledger.account AS a WHERE a.kind = $escrow_kind AND a.owner_id = r.id),
      'escrow', (SELECT sum(a.balance) FROM ledger.account AS a WHERE a.kind = $escrow_kind AND a.owner_id = r.id),
      'rakeBooked', coalesce((SELECT sum(e.amount) FROM ledger.transaction AS t
                                JOIN ledger.entry AS e ON e.transaction_id = t.id
                                JOIN ledger.account AS a ON a.id = e.account_id
                               WHERE t.reference_kind = 2 AND t.reference_id = r.id AND a.kind = 30), 0),
      'sides', coalesce((SELECT json_object_agg(CASE s.side WHEN 1 THEN 'tai' ELSE 'xiu' END,
                                                json_build_object('stake', s.stake, 'players', s.players))
                           FROM game.round_side AS s WHERE s.round_id = r.id), '{}'::json),
      'bets', coalesce((SELECT json_agg(json_build_object('id', b.id, 'player', b.player_id,
                                                          'username', CASE WHEN $own THEN p.username END,
                                                          'displayName', CASE WHEN $own THEN p.display_name END,
                                                          'side', b.side, 'amount', b.amount, 'refund', b.refund)
                                        ORDER BY b.id)
                          FROM game.bet AS b JOIN identity.player AS p ON p.id = b.player_id
                         WHERE b.round_id = r.id), '[]'::json),
      'positions', coalesce((SELECT json_agg(json_build_object('player', rp.player_id,
                                                               'username', CASE WHEN $own THEN p.username END,
                                                               'displayName', CASE WHEN $own THEN p.display_name END,
                                                               'side', rp.side, 'stake', rp.stake, 'refund', rp.refund,
                                                               'payout', $payout, 'rake', rp.rake)
                                             ORDER BY rp.player_id)
                               FROM game.round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                              WHERE rp.round_id = r.id), '[]'::json))
    FROM game.round AS r WHERE r.game_id = 100 AND r.sid = $1")"; then
    if [ -n "$answer" ]; then echo "$answer"; else echo '{"ok":false,"error":"no such session"}'; fi
  else
    echo '{"ok":false,"error":"the query failed"}'
  fi
}
# The one-shot commands the worker's image says it has (label platform.worker.commands, space-separated). A worker is
# asked only for a command it lists: given any other first argument, Platform.Worker starts the whole worker a second
# time inside the container (Program.cs falls through to the host) — on production, beside the one that serves.
worker_has() { # $1 = command
  local commands
  commands="$(docker inspect -f '{{index .Config.Labels "platform.worker.commands"}}' "$worker_container" 2> /dev/null || true)"
  [[ " $commands " == *" $1 "* ]]
}
hook_mark_test_account() { # $1 = username: prints the answer
  if ! [[ "$1" =~ ^e2e[0-9]{9}$ ]]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
  if [ "$hook_mutation" = hook-mark-noop ]; then echo '{"ok":true,"marked":false,"selfTest":"nothing was marked"}'; return; fi
  # Self-test only (a mutated run): the marking is stood in for, so that the run reaches its ranking on a staging stack
  # whose worker cannot mark yet — the mutation itself is the board the page hears (taixiu-flow.mjs rank-lists-own).
  if [ "$hook_mutation" = rank-lists-own ]; then echo '{"ok":true,"marked":true,"selfTest":"stood in for: nothing was marked"}'; return; fi
  if ! worker_has e2e-mark-test-account; then echo '{"ok":false,"error":"not supported"}'; return; fi
  local answer
  answer="$(docker exec "$worker_container" dotnet Platform.Worker.dll e2e-mark-test-account "$1" 2> /dev/null | tail -n1 || true)"
  if python3 -c 'import json, sys; sys.exit(0 if json.loads(sys.argv[1]).get("ok") is True else 1)' "$answer" 2> /dev/null; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the mark failed"}'
  fi
}
# The rollout of an upgrade run is stage.sh's (the real rollout.sh, under the staging lock): this hook only passes the
# word — the player is logged in — and waits for stage.sh's: done, with whether the gamehost changed colour, or failed.
upgrade_rollout_timeout=2580
hook_upgrade_rollout() { # prints the answer
  local signal="${E2E_UPGRADE_SIGNAL:-}" waited=0
  if [ -z "$signal" ] || [ ! -d "$signal" ]; then echo '{"ok":false,"error":"not an upgrade run (stage.sh --upgrade-from)"}'; return; fi
  : > "$signal/ready"
  while [ "$waited" -lt "$upgrade_rollout_timeout" ]; do
    if [ -e "$signal/done" ]; then
      if [ "$(cat "$signal/done")" = switched ]; then echo '{"ok":true,"switched":true}'; else echo '{"ok":true,"switched":false}'; fi
      return
    fi
    if [ -e "$signal/failed" ]; then echo '{"ok":false,"error":"the rollout failed (stage.sh says why)"}'; return; fi
    sleep 1
    waited=$((waited + 1))
  done
  echo '{"ok":false,"error":"the rollout did not end in time"}'
}
hook_taixiu_balances() { # $1 = request file: prints the answer
  local names list="" name
  names="$(python3 -c 'import json, sys; print(" ".join(json.load(open(sys.argv[1])).get("usernames", [])))' "$1" 2>/dev/null || true)"
  for name in $names; do
    if ! [[ "$name" =~ ^e2e[0-9]{9}$ ]]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
    list="$list${list:+,}'$name'"
  done
  if [ -z "$list" ]; then echo '{"ok":false,"error":"no usernames"}'; return; fi
  local answer
  answer="$(db_query "SELECT json_build_object('ok', true, 'balances', coalesce(json_object_agg(p.username, a.balance), '{}'::json))
    FROM identity.player AS p JOIN ledger.account AS a ON a.kind = 1 AND a.owner_id = p.id WHERE p.username IN ($list)")"
  if [ -n "$answer" ]; then echo "$answer"; else echo '{"ok":false,"error":"the query failed"}'; fi
}
# The usernames of a request as a quoted SQL list — every one a player of the harness, or nothing at all.
hook_own_usernames() { # $1 = request file: prints 'a','b' — empty when there is none or one is not the harness's
  local names list="" name
  names="$(python3 -c 'import json, sys; print(" ".join(json.load(open(sys.argv[1])).get("usernames", [])))' "$1" 2>/dev/null || true)"
  for name in $names; do
    if ! [[ "$name" =~ ^e2e[0-9]{9}$ ]]; then return; fi
    list="$list${list:+,}'$name'"
  done
  printf '%s' "$list"
}
# The two hooks of tienlen-flow.mjs (E2E_TIENLEN_HOST_BOOKS=1). Written from the card tables' migration as it stood on
# the store's branch (game.card_round, game.card_round_seat; ledger account kinds: 1 main, 3 the player's table wallet,
# 30 the house's rake, 32 the rake of card rounds on its way there; a round's transactions carry reference_kind 3) and
# NOT YET RUN against a database: the thin slice (P6.L) runs them first — a column that was renamed since fails the
# query, and the harness's step says "the query failed", never a number.
hook_tienlen_wallets() { # $1 = request file: prints the answer
  local list answer
  list="$(hook_own_usernames "$1")"
  if [ -z "$list" ]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
  # A table wallet that does not exist reads as null: "no account" must never read as "emptied".
  if answer="$(db_json "SELECT json_build_object('ok', true, 'wallets', coalesce(json_object_agg(p.username, json_build_object(
      'main', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = p.id),
      'stack', (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 3 AND a.owner_id = p.id))), '{}'::json))
    FROM identity.player AS p WHERE p.username IN ($list)")" && [ -n "$answer" ]; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the query failed"}'
  fi
}
hook_tienlen_rounds() { # $1 = request file: prints the answer
  local list answer
  list="$(hook_own_usernames "$1")"
  if [ -z "$list" ]; then echo '{"ok":false,"error":"not a player of the harness"}'; return; fi
  local own="p.username ~ '^e2e[0-9]{9}\$'"
  if answer="$(db_json "SELECT json_build_object('ok', true, 'rounds', coalesce(json_agg(json_build_object(
      'id', r.id, 'table', r.table_id, 'status', r.status, 'stake', r.stake, 'hold', r.hold, 'dealt', r.dealt, 'rakeBp', r.rake_bp,
      'collected', r.collected, 'rake', r.rake,
      'rakeBooked', coalesce((SELECT sum(e.amount) FROM ledger.transaction AS t
                                JOIN ledger.entry AS e ON e.transaction_id = t.id
                                JOIN ledger.account AS a ON a.id = e.account_id
                               WHERE t.reference_kind = 3 AND t.reference_id = r.id AND a.kind IN (30, 32)), 0),
      'seats', (SELECT json_agg(json_build_object('seat', s.seat, 'username', CASE WHEN $own THEN p.username END,
                                                  'hold', s.hold, 'net', s.net, 'rake', s.rake, 'balanceAfter', s.balance_after,
                                                  'turns', s.turns, 'machineTurns', s.machine_turns) ORDER BY s.seat)
                  FROM game.card_round_seat AS s JOIN identity.player AS p ON p.id = s.player_id WHERE s.round_id = r.id)) ORDER BY r.id), '[]'::json))
    FROM game.card_round AS r
   WHERE r.game_id = 1
     AND EXISTS (SELECT 1 FROM game.card_round_seat AS s JOIN identity.player AS p ON p.id = s.player_id
                  WHERE s.round_id = r.id AND p.username IN ($list))")" && [ -n "$answer" ]; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the query failed"}'
  fi
}
serve_hooks() { # $1 = artifacts directory of the run; runs until killed
  local dir="$1/hooks" request id seconds answer outage=""
  mkdir -p "$dir"
  while true; do
    for request in "$dir"/*.request; do
      [ -e "$request" ] || continue
      id="${request%.request}"
      case "$(hook_field "$request" op)" in
        lock-player) answer="$(hook_lock_player "$(hook_field "$request" username)")" ;;
        bus-outage)
          seconds="$(hook_field "$request" seconds)"
          if ! [[ "$seconds" =~ ^[0-9]+$ ]] || [ "$seconds" -lt 1 ] || [ "$seconds" -gt 30 ]; then
            answer='{"ok":false,"error":"seconds must be 1 to 30"}'
          else
            answer="$(hook_kill_listener)"
            docker exec "$db_container" psql -U platform_owner -d platform -q -c "DO \$\$
              DECLARE
                stop timestamptz := clock_timestamp() + make_interval(secs => $seconds);
                killed int := 0;
                now_killed int;
              BEGIN
                WHILE clock_timestamp() < stop LOOP
                  PERFORM pg_stat_clear_snapshot();
                  SELECT count(*) FILTER (WHERE pg_terminate_backend(pid)) INTO now_killed $listener_rows;
                  killed := killed + now_killed;
                  PERFORM pg_sleep(0.01);
                END LOOP;
                RAISE NOTICE 'killed %', killed;
              END \$\$" > "$dir/bus-outage.log" 2>&1 &
            outage=$!
          fi
          ;;
        bus-back)
          if [ -n "$outage" ]; then wait "$outage" 2> /dev/null || true; outage=""; fi
          answer="$(hook_listener_back "$dir/bus-outage.log")"
          ;;
        taixiu-round) answer="$(hook_taixiu_round "$(hook_field "$request" sid)")" ;;
        taixiu-balances) answer="$(hook_taixiu_balances "$request")" ;;
        tienlen-rounds) answer="$(hook_tienlen_rounds "$request")" ;;
        tienlen-wallets) answer="$(hook_tienlen_wallets "$request")" ;;
        sicbo-round) answer="$(hook_sicbo_round "$(hook_field "$request" gn)")" ;;
        baucua-round) answer="$(hook_baucua_round "$request")" ;;
        mark-test-account) answer="$(hook_mark_test_account "$(hook_field "$request" username)")" ;;
        upgrade-rollout) answer="$(hook_upgrade_rollout)" ;;
        ledger-transfer)
          answer="$(hook_ledger_transfer "$(hook_field "$request" username)" "$(hook_field "$request" to)" \
            "$(hook_field "$request" amount)" "$(hook_field "$request" key)")"
          ;;
        *) answer='{"ok":false,"error":"unknown operation"}' ;;
      esac
      printf '%s\n' "$answer" > "$id.tmp"
      mv "$id.tmp" "$id.done"
      rm -f "$request"
    done
    sleep 0.1
  done
}
# The hook of sicbo-flow.mjs: a Sicbo round by its number (V014: game.sicbo_round, game.sicbo_round_player, game.sicbo_bet;
# its escrow is ledger account kind 21 owned by the round). A hook mutation changes what is SAID of the database, never the
# database: hook-returned-off says each position got one coin more than it did.
hook_sicbo_round() { # $1 = gn: prints the answer
  if ! [[ "$1" =~ ^[1-9][0-9]{0,11}$ ]]; then echo '{"ok":false,"error":"gn must be a positive whole number"}'; return; fi
  local returned='rp.returned' answer
  case "$hook_mutation" in
    hook-returned-off) returned='(rp.returned + 1)' ;;
  esac
  # One statement, one snapshot. The escrow is counted and summed, never read as "0 when missing".
  if answer="$(db_json "SELECT json_build_object(
      'ok', true, 'gn', r.gn, 'status', r.status, 'dice', json_build_array(r.die1, r.die2, r.die3),
      'bonus', CASE WHEN r.bonus_gate IS NULL THEN NULL ELSE json_build_object('gate', r.bonus_gate, 'multiplier', r.bonus_multiplier) END,
      'escrowAccounts', (SELECT count(*) FROM ledger.account AS a WHERE a.kind = 21 AND a.owner_id = r.id),
      'escrow', (SELECT sum(a.balance) FROM ledger.account AS a WHERE a.kind = 21 AND a.owner_id = r.id),
      'players', coalesce((SELECT json_agg(json_build_object(
                    'username', p.username, 'stake', rp.stake, 'returned', $returned,
                    'bets', (SELECT json_object_agg(g.gate, g.amount)
                               FROM (SELECT b.gate, sum(b.amount)::bigint AS amount FROM game.sicbo_bet AS b
                                      WHERE b.round_id = r.id AND b.player_id = rp.player_id GROUP BY b.gate) AS g)) ORDER BY p.username)
                  FROM game.sicbo_round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                 WHERE rp.round_id = r.id AND p.username ~ '^e2e[0-9]{9}\$'), '[]'::json))
    FROM game.sicbo_round AS r WHERE r.game_id = 407 AND r.gn = $1")" && [ -n "$answer" ]; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the query failed, or there is no such round"}'
  fi
}
# The hook of baucua-flow.mjs: the newest round of a Bầu Cua game (V021: game.baucua_round, game.baucua_round_player,
# game.baucua_bet; its escrow is ledger account kind 23 owned by the round) that one of the run's own players bet in. A hook
# mutation changes what is SAID of the database, never the database: hook-returned-off says each position got one coin more
# than it did, hook-escrow-missing looks for the escrow under a kind no account has.
hook_baucua_round() { # $1 = request file: prints the answer
  local gid list returned='rp.returned' escrow_kind=23 answer
  gid="$(hook_field "$1" gid)"
  if ! [[ "$gid" =~ ^(12|16)$ ]]; then echo '{"ok":false,"error":"gid must be 12 or 16"}'; return; fi
  list="$(hook_own_usernames "$1")"
  if [ -z "$list" ]; then echo '{"ok":false,"error":"no usernames, or one that is not a player of the harness"}'; return; fi
  case "$hook_mutation" in
    hook-returned-off) returned='(rp.returned + 1)' ;;
    hook-escrow-missing) escrow_kind=0 ;;
  esac
  # One statement, one snapshot. The escrow is counted and summed, never read as "0 when missing".
  if answer="$(db_json "SELECT json_build_object(
      'ok', true, 'gid', r.game_id, 'gn', r.gn, 'status', r.status, 'dice', json_build_array(r.die1, r.die2, r.die3),
      'escrowAccounts', (SELECT count(*) FROM ledger.account AS a WHERE a.kind = $escrow_kind AND a.owner_id = r.id),
      'escrow', (SELECT sum(a.balance) FROM ledger.account AS a WHERE a.kind = $escrow_kind AND a.owner_id = r.id),
      'players', coalesce((SELECT json_agg(json_build_object(
                    'username', p.username, 'stake', rp.stake, 'returned', $returned,
                    'bets', (SELECT json_object_agg(g.gate, g.amount)
                               FROM (SELECT b.gate, sum(b.amount)::bigint AS amount FROM game.baucua_bet AS b
                                      WHERE b.round_id = r.id AND b.player_id = rp.player_id GROUP BY b.gate) AS g)) ORDER BY p.username)
                  FROM game.baucua_round_player AS rp JOIN identity.player AS p ON p.id = rp.player_id
                 WHERE rp.round_id = r.id AND p.username ~ '^e2e[0-9]{9}\$'), '[]'::json))
    FROM game.baucua_round AS r
   WHERE r.id = (SELECT max(rp.round_id) FROM game.baucua_round_player AS rp
                   JOIN identity.player AS p ON p.id = rp.player_id
                   JOIN game.baucua_round AS g ON g.id = rp.round_id
                  WHERE g.game_id = $gid AND p.username IN ($list))")" && [ -n "$answer" ]; then
    echo "$answer"
  else
    echo '{"ok":false,"error":"the query failed, or no round of the game holds a bet of these players"}'
  fi
}

# One login-flow run (one codec, one mutation) in its own container, its hooks served meanwhile. Artifacts:
# $root/$stamp/<name>/.
login_flow() { # $1 = name, $2 = base url, $3 = codec, $4 = mutation
  local dir="$root/$stamp/$1" status=0 hooks
  mkdir -p "$dir"
  serve_hooks "$dir" &
  hooks=$!
  docker run "${args[@]}" -e BASE_URL="$2" -e CODEC="$3" -e MUTATION="$4" -e E2E_ARTIFACTS_DIR="$dir" \
    "$image" bash -c "$prepare && exec node login-flow.mjs" || status=$?
  kill "$hooks" 2> /dev/null || true
  wait "$hooks" 2> /dev/null || true
  return "$status"
}

# The player a PASSing run created must exist in the production database exactly as sign-up promises: its two ledger
# accounts, one sign-up grant of 10,000,000, and that balance — read from the database, not from the client.
check_player_in_database() { # $1 = summary.json of the run
  local username balance
  username="$(python3 -c 'import json, sys; print(json.load(open(sys.argv[1]))["username"])' "$1")"
  [[ "$username" =~ ^[a-z0-9]{6,20}$ ]] || { echo "FAIL: no valid username in $1" >&2; return 1; }
  balance="$(docker exec "$db_container" psql -U platform_owner -d platform -At -c "
    SELECT (SELECT a.balance FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = p.id)
           || '/' || (SELECT count(*) FROM ledger.account AS a WHERE a.kind IN (1, 2) AND a.owner_id = p.id)
           || '/' || (SELECT count(*) FROM ledger.transaction AS t WHERE t.idempotency_key = 'signup:' || p.id)
      FROM identity.player AS p WHERE p.username = '$username'")"
  if [ "$balance" != "10000000/2/1" ]; then
    echo "FAIL: database: player $username has balance/accounts/grants '$balance', expected 10000000/2/1" >&2
    return 1
  fi
  echo "PASS database: player $username has 10000000 on its main account, 2 accounts, 1 sign-up grant"
}

# A mutated run must FAIL, and FIRST at the check it targets: a step that failed before it means the mutation broke
# something earlier, and the target proved nothing (review P4.6 round 2: a match anywhere among the failed steps passed).
expect_failure_at() { # $1 = name, $2 = exit code of the run, $3 = substring of the step that must fail first
  local failed first
  failed="$(python3 -c 'import json, sys; print("\n".join(json.load(open(sys.argv[1]))["failedSteps"]))' "$root/$stamp/$1/summary.json" 2>/dev/null || true)"
  first="$(head -n 1 <<< "$failed")"
  if [ "$2" -eq 1 ] && grep -qF -- "$3" <<< "$first"; then
    echo "PASS self-test $1: failed first at '$3' as it must"
    return 0
  fi
  echo "FAIL self-test $1: exit $2, failed steps: ${failed:-none} (expected the first failure at '$3')" >&2
  return 1
}

# A self-test's sign-ups (taixiu-self-test, sicbo-self-test) are limited to 30 an hour per address (IdentityEndpoints: a
# fixed window, the same on staging), and every run signs two players up from the one address the browser containers share.
# Paced so that no hour holds more than the limit — where the server's window starts is not known here — counting those the
# caller made just before (E2E_SIGNUPS_BEFORE: stage.sh's own suites). Past the limit a mutated run fails at its sign-up, not
# at its check.
signup_limit=30
signups=()
signups_before() { # puts on record the sign-ups made just before (E2E_SIGNUPS_BEFORE); exits 2 for one that is no count
  local before="${E2E_SIGNUPS_BEFORE:-0}"
  [[ "$before" =~ ^[0-9]{1,2}$ ]] || { echo "$mode: E2E_SIGNUPS_BEFORE must be a count, not '$before'" >&2; exit 2; }
  for _ in $(seq 1 "$before"); do signups+=("$(date +%s)"); done
}
pace_signups() { # $1 = the sign-ups the next run makes
  local now wait
  while true; do
    now="$(date +%s)"
    while [ ${#signups[@]} -gt 0 ] && [ "${signups[0]}" -le $((now - 3600)) ]; do signups=("${signups[@]:1}"); done
    if [ $((${#signups[@]} + $1)) -le "$signup_limit" ]; then break; fi
    wait=$((signups[0] + 3601 - now))
    echo "$mode: ${#signups[@]} sign-ups in the last hour (the limit is $signup_limit): waiting $wait s"
    sleep "$wait"
  done
  for _ in $(seq 1 "$1"); do signups+=("$now"); done
}

# One taixiu-flow run (one codec) in its own container, its hooks served meanwhile. Artifacts: $root/$stamp/<name>/.
taixiu_flow() { # $1 = name, $2 = base url, $3 = codec, $4 = mutation (none), $5 = scenario (rounds), $6 = alone (true)
  local dir="$root/$stamp/$1" status=0 hooks
  mkdir -p "$dir"
  # The hooks of this run say what its mutation makes them say (hook-*); the page's mutations are the harness's own.
  hook_mutation="${4:-none}"
  serve_hooks "$dir" &
  hooks=$!
  docker run "${args[@]}" -e BASE_URL="$2" -e CODEC="$3" -e MUTATION="${4:-none}" -e SCENARIO="${5:-rounds}" \
    -e E2E_ALONE="${6:-true}" -e E2E_ARTIFACTS_DIR="$dir" \
    "$image" bash -c "$prepare && exec node taixiu-flow.mjs" || status=$?
  kill "$hooks" 2> /dev/null || true
  wait "$hooks" 2> /dev/null || true
  hook_mutation=none
  return "$status"
}
codec_of() { # $1 = the codec asked for, or empty: msgpack or json
  local codec="${1:-msgpack}"
  [ "$codec" = msgpack ] || [ "$codec" = json ] || usage
  printf '%s' "$codec"
}

# One tienlen-flow run (one codec) in its own container, its hooks served meanwhile. Artifacts: $root/$stamp/<name>/.
# The browser container is never handed the local stub's switch: a run of this script is a run against a stack.
tienlen_flow() { # $1 = name, $2 = base url, $3 = codec, $4 = 1 to ask the host's books as well, else 0, $5 = scenario
  local dir="$root/$stamp/$1" status=0 hooks
  mkdir -p "$dir"
  serve_hooks "$dir" &
  hooks=$!
  docker run "${args[@]}" -e BASE_URL="$2" -e CODEC="$3" -e E2E_TIENLEN_HOST_BOOKS="$4" -e SCENARIO="$5" -e E2E_TIENLEN_STAKE="${E2E_TIENLEN_STAKE:-1000}" \
    -e E2E_ARTIFACTS_DIR="$dir" "$image" bash -c "$prepare && exec node tienlen-flow.mjs" || status=$?
  kill "$hooks" 2> /dev/null || true
  wait "$hooks" 2> /dev/null || true
  return "$status"
}

# One sicbo-flow run in its own container, its hooks served meanwhile. Artifacts: $root/$stamp/<name>/.
sicbo_flow() { # $1 = name, $2 = base url, $3 = mutation (none)
  local dir="$root/$stamp/$1" status=0 hooks
  mkdir -p "$dir"
  # The hooks of this run say what its mutation makes them say (hook-*); the other mutations are the harness's own.
  hook_mutation="${3:-none}"
  serve_hooks "$dir" &
  hooks=$!
  docker run "${args[@]}" -e BASE_URL="$2" -e MUTATION="${3:-none}" -e E2E_ARTIFACTS_DIR="$dir" \
    "$image" bash -c "$prepare && exec node sicbo-flow.mjs" || status=$?
  kill "$hooks" 2> /dev/null || true
  wait "$hooks" 2> /dev/null || true
  hook_mutation=none
  return "$status"
}

# The Sicbo harness's mutations, one a line: name|the start of the step that must fail FIRST (the round number left out).
# Every mutation of sicbo-flow.mjs has its line here and every line its mutation (tools/test_e2e_sicbo.py).
sicbo_mutations() {
  cat << 'SICBO_SPECS'
drop-cbr|player A: its bets are taken (cbr: pbd = its stakes)
drop-lbd|player B: player A's bets reach it under player A's seat (tbr lbd)
others-hook-silent|player B: the client flies player A's chips from player A's seat
md5-off|the result is the one committed before the bets
wam-off|player A: its win is what the rules pay (pfe wam)
hook-returned-off|the database holds the bets and paid what the rules give
stale-token|player A: its token is renewed after the join (update-token on "/"), and its requests from then on carry the new one
drop-mst|player A: its socket dropped mid-round as a lost network drops it
resume-pbd-off|player A: back at the table in round
rebet-unheard|player A: it bets again after the reconnect
bigwin-hook-silent|player A (client-side: a synthetic bonus fed to its own result path, not the server's): BigWin3979.showWinGateBonus runs
history-off|player A: History opens from the table's menu
statistics-off|player A: Statistics open
top-winners-off|player A: Top winners open
players-off|player A: the players list opens
SICBO_SPECS
}

# One baucua-flow run in its own container, its hooks served meanwhile. Artifacts: $root/$stamp/<name>/.
baucua_flow() { # $1 = name, $2 = base url, $3 = mutation (none)
  local dir="$root/$stamp/$1" status=0 hooks
  mkdir -p "$dir"
  # The hooks of this run say what its mutation makes them say (hook-*); the other mutations are the harness's own.
  hook_mutation="${3:-none}"
  serve_hooks "$dir" &
  hooks=$!
  docker run "${args[@]}" -e BASE_URL="$2" -e MUTATION="${3:-none}" -e E2E_ARTIFACTS_DIR="$dir" \
    "$image" bash -c "$prepare && exec node baucua-flow.mjs" || status=$?
  kill "$hooks" 2> /dev/null || true
  wait "$hooks" 2> /dev/null || true
  hook_mutation=none
  return "$status"
}

# The Bầu Cua harness's mutations, one a line: name|the step that must fail FIRST, whole.
# Every mutation of baucua-flow.mjs has its line here and every line its mutation (tools/test_e2e_baucua.py).
baucua_mutations() {
  cat << 'BAUCUA_SPECS'
answer-gold-off|Lộc Thú: player A: its bets are taken, its gold after each (900)
others-added-off|Lộc Thú: player B sees player A's chips (901: the chips added)
others-totals-off|Classic: player B sees player A's chips (1103: what it holds in all)
dice-off|Lộc Thú: the result is the database's dice (907 rt)
d4-missing|Classic: the result carries d4, the third die again (1104 rt)
wm-off|Classic: player A: it is paid what the rules give, its gold after (1104 wm, m)
hook-returned-off|Lộc Thú: the database holds the bets and paid what the rules give
hook-escrow-missing|Lộc Thú: the database holds the bets and paid what the rules give
htr-off|Classic: player A's next join shows the round last in its soi cầu (202 htr)
drop-chat|Lộc Thú: both players hear player A's chat line (102)
BAUCUA_SPECS
}

if [ "$mode" = baucua-flow ]; then
  base="${1:-https://varder4.online/}"
  echo "e2e: baucua-flow $base in $image"
  baucua_flow baucua "$base" none
  exit $?
fi

if [ "$mode" = baucua-self-test ]; then
  base="${1:-https://varder4.online/}"
  [ $# -eq 0 ] || shift
  wanted=("$@")
  for name in "${wanted[@]}"; do
    if [ "$name" != baseline ] && ! baucua_mutations | grep -q "^$name|"; then
      echo "baucua-self-test: no mutation '$name'; known: baseline $(baucua_mutations | cut -d'|' -f1 | paste -sd' ' -)" >&2
      exit 2
    fi
  done
  is_wanted() { # $1 = baseline or a mutation: asked for by name, or nothing was named
    [ ${#wanted[@]} -eq 0 ] || printf '%s\n' "${wanted[@]}" | grep -qxF -- "$1"
  }
  # Two sign-ups a run, paced under the 30 an hour an address may make (pace_signups).
  signups_before
  echo "e2e: baucua-self-test $base in $image"
  failures=0
  ran=0
  if is_wanted baseline; then
    status=0
    pace_signups 2
    baucua_flow baucua-baseline "$base" none || status=$?
    if [ "$status" -ne 0 ]; then echo "FAIL self-test baucua-baseline: exit $status" >&2; failures=$((failures + 1)); fi
    ran=$((ran + 1))
  fi
  # The list on its own descriptor: nothing a run starts can read a line of it in the loop's place.
  while IFS='|' read -r mutation step <&5; do
    is_wanted "$mutation" || continue
    status=0
    pace_signups 2
    baucua_flow "baucua-mutation-$mutation" "$base" "$mutation" || status=$?
    expect_failure_at "baucua-mutation-$mutation" "$status" "$step" || failures=$((failures + 1))
    ran=$((ran + 1))
  done 5< <(baucua_mutations)
  if [ "$failures" -ne 0 ]; then echo "baucua-self-test: $failures failure(s) in $ran run(s)" >&2; exit 1; fi
  echo "baucua-self-test: PASS ($ran run(s))"
  exit 0
fi

if [ "$mode" = sicbo-flow ]; then
  base="${1:-https://varder4.online/}"
  echo "e2e: sicbo-flow $base in $image"
  sicbo_flow sicbo "$base" none
  exit $?
fi

if [ "$mode" = sicbo-self-test ]; then
  base="${1:-https://varder4.online/}"
  [ $# -eq 0 ] || shift
  wanted=("$@")
  for name in "${wanted[@]}"; do
    if [ "$name" != baseline ] && ! sicbo_mutations | grep -q "^$name|"; then
      echo "sicbo-self-test: no mutation '$name'; known: baseline $(sicbo_mutations | cut -d'|' -f1 | paste -sd' ' -)" >&2
      exit 2
    fi
  done
  is_wanted() { # $1 = baseline or a mutation: asked for by name, or nothing was named
    [ ${#wanted[@]} -eq 0 ] || printf '%s\n' "${wanted[@]}" | grep -qxF -- "$1"
  }
  # Two sign-ups a run, paced under the 30 an hour an address may make (pace_signups).
  signups_before
  echo "e2e: sicbo-self-test $base in $image"
  failures=0
  ran=0
  if is_wanted baseline; then
    status=0
    pace_signups 2
    sicbo_flow sicbo-baseline "$base" none || status=$?
    if [ "$status" -ne 0 ]; then echo "FAIL self-test sicbo-baseline: exit $status" >&2; failures=$((failures + 1)); fi
    ran=$((ran + 1))
  fi
  # The list on its own descriptor: nothing a run starts can read a line of it in the loop's place.
  while IFS='|' read -r mutation step <&5; do
    is_wanted "$mutation" || continue
    status=0
    pace_signups 2
    sicbo_flow "sicbo-mutation-$mutation" "$base" "$mutation" || status=$?
    expect_failure_at "sicbo-mutation-$mutation" "$status" "$step" || failures=$((failures + 1))
    ran=$((ran + 1))
  done 5< <(sicbo_mutations)
  if [ "$failures" -ne 0 ]; then echo "sicbo-self-test: $failures failure(s) in $ran run(s)" >&2; exit 1; fi
  echo "sicbo-self-test: PASS ($ran run(s))"
  exit 0
fi

if [ "$mode" = tienlen-flow ]; then
  base="${1:-https://varder4.online/}"
  codec="${2:-msgpack}"
  [ "$codec" = msgpack ] || [ "$codec" = json ] || usage
  case "${3:-wire}" in
    wire) books=0 ;;
    books) books=1 ;;
    *) usage ;;
  esac
  scenario="${4:-rounds}"
  case "$scenario" in rounds | four | flows) ;; *) usage ;; esac
  echo "e2e: tienlen-flow $base codec=$codec ${3:-wire} $scenario in $image"
  tienlen_flow "tienlen-$scenario-$codec" "$base" "$codec" "$books" "$scenario"
  exit $?
fi

if [ "$mode" = taixiu-flow ]; then
  base="${1:-https://varder4.online/}"
  codec="$(codec_of "${2:-}")"
  case "${3:-alone}" in
    alone) alone=true ;;
    shared) alone=false ;;
    *) usage ;;
  esac
  echo "e2e: taixiu-flow $base codec=$codec ${3:-alone} in $image"
  taixiu_flow "taixiu-$codec" "$base" "$codec" none rounds "$alone"
  exit $?
fi

if [ "$mode" = taixiu-scenarios ]; then
  base="${1:-https://varder4.online/}"
  codec="$(codec_of "${2:-}")"
  echo "e2e: taixiu-scenarios $base codec=$codec in $image"
  taixiu_flow "taixiu-scenarios-$codec" "$base" "$codec" none flows true
  exit $?
fi

if [ "$mode" = taixiu-upgrade ]; then
  base="${1:-https://varder4.online/}"
  codec="$(codec_of "${2:-}")"
  if [ -z "${E2E_UPGRADE_SIGNAL:-}" ] || [ ! -d "$E2E_UPGRADE_SIGNAL" ]; then
    echo "taixiu-upgrade is run by deploy/scripts/stage.sh --upgrade-from: it rolls the stack out under the run (E2E_UPGRADE_SIGNAL)" >&2
    exit 2
  fi
  echo "e2e: taixiu-upgrade $base codec=$codec in $image"
  taixiu_flow "taixiu-upgrade-$codec" "$base" "$codec" none upgrade true
  exit $?
fi

# The Tài Xỉu harness's mutations, one a line: name|scenario|alone or shared|the start of the step that must fail FIRST.
# Every mutation of taixiu-flow.mjs has its line here and every line its mutation (tools/test_e2e_taixiu.py).
taixiu_mutations() {
  cat << 'SPECS'
drop-1004|rounds|alone|round 1 player A: its balancing refund shown at the close
drop-1008|rounds|alone|round 1 player A: both sides' totals and players shown
drop-1011|rounds|alone|chat (1011): the line shows in both windows
drop-1007|rounds|alone|session detail (1007): shown for the session just played
double-bet|rounds|alone|round 1 player A: 60000 on Tài taken
reveal-hook-silent|rounds|alone|round 1 player A: watched
gold-hook-silent|rounds|alone|round 1 player A: watched
late-1003|rounds|alone|round 1 player A: no balance moved before its own reveal
wrong-1003-dice|rounds|alone|round 1 player A: at its reveal the dice and the winning side shown are the round's
bump-1004-gx|rounds|alone|round 1 player A: at its reveal the win text is what the rules pay
bump-1004-gbb|rounds|alone|round 1 player A: after the close both sides show the matched total
bump-1007-rf|rounds|alone|session detail (1007): its dice, their sum, the side lit and every bet
bump-1009-po|rounds|alone|bet history (1009): each session as the database holds it
wrong-rank-total|rounds|alone|ranking: this run's winner is listed with its net
hook-rake-bp|rounds|alone|round 1: played under the approved rules
hook-escrow-missing|rounds|alone|round 1: the escrow holds the stakes while betting is open
hook-payout-off|rounds|alone|round 1: the database stored what the rules give
hook-escrow-missing-settled|rounds|alone|round 1: to the coin
hook-mark-noop|rounds|shared|player A: marked as a test account by the host
rank-lists-own|rounds|shared|ranking: this run's players are absent from the board
drop-1000-second|flows|alone|round 1 player A: a second bet on the same side adds up
drop-cmd1|flows|alone|round 1 player A: the other side refused
snapshot-result-as-waiting|flows|alone|round 1 player B: opened mid-shake
drop-1005-rejoin|flows|alone|round 3 player B: back from a hidden tab: its window is the live page's
drop-1007-refused|flows|alone|statistics: ">" onto the session still playing
history-next-dead|flows|alone|bet history: page 2
SPECS
}

if [ "$mode" = taixiu-self-test ]; then
  base="${1:-https://varder4.online/}"
  [ $# -eq 0 ] || shift
  wanted=("$@")
  for name in "${wanted[@]}"; do
    if [ "$name" != baseline ] && ! taixiu_mutations | grep -q "^$name|"; then
      echo "taixiu-self-test: no mutation '$name'; known: baseline $(taixiu_mutations | cut -d'|' -f1 | paste -sd' ' -)" >&2
      exit 2
    fi
  done
  is_wanted() { # $1 = baseline or a mutation: asked for by name, or nothing was named
    [ ${#wanted[@]} -eq 0 ] || printf '%s\n' "${wanted[@]}" | grep -qxF -- "$1"
  }
  # Two sign-ups a run, paced under the 30 an hour an address may make (pace_signups).
  signups_before

  echo "e2e: taixiu-self-test $base in $image"
  failures=0
  ran=0
  if is_wanted baseline; then
    status=0
    pace_signups 2
    taixiu_flow taixiu-baseline "$base" msgpack none rounds true || status=$?
    if [ "$status" -ne 0 ]; then echo "FAIL self-test taixiu-baseline: exit $status" >&2; failures=$((failures + 1)); fi
    ran=$((ran + 1))
  fi
  # The list on its own descriptor: nothing a run starts can read a line of it in the loop's place.
  while IFS='|' read -r mutation scenario sharing step <&5; do
    is_wanted "$mutation" || continue
    status=0
    pace_signups 2
    taixiu_flow "taixiu-mutation-$mutation" "$base" msgpack "$mutation" "$scenario" "$([ "$sharing" = alone ] && echo true || echo false)" || status=$?
    expect_failure_at "taixiu-mutation-$mutation" "$status" "$step" || failures=$((failures + 1))
    ran=$((ran + 1))
  done 5< <(taixiu_mutations)
  if [ "$failures" -ne 0 ]; then echo "taixiu-self-test: $failures failure(s) in $ran run(s)" >&2; exit 1; fi
  echo "taixiu-self-test: PASS ($ran run(s))"
  exit 0
fi

if [ "$mode" = login-flow ]; then
  base="${1:-https://varder4.online/}"
  codec="${2:-msgpack}"
  echo "e2e: login-flow $base codec=$codec in $image"
  status=0
  login_flow "$codec" "$base" "$codec" none || status=$?
  if [ "$status" -eq 0 ]; then check_player_in_database "$root/$stamp/$codec/summary.json" || status=1; fi
  exit "$status"
elif [ "$mode" = login-self-test ]; then
  base="${1:-https://varder4.online/}"
  echo "e2e: login-self-test $base in $image"
  failures=0
  for codec in msgpack json; do
    status=0
    login_flow "baseline-$codec" "$base" "$codec" none || status=$?
    if [ "$status" -ne 0 ]; then echo "FAIL self-test baseline-$codec: exit $status" >&2; failures=$((failures + 1)); continue; fi
    check_player_in_database "$root/$stamp/baseline-$codec/summary.json" || failures=$((failures + 1))
  done
  for spec in "silent-login|wrong password: \"" "bad-signature|sign-up: lobby logged in" "drop-binary|sign-up: lobby logged in" \
              "wait-for-logout-reply|tab return: lobby logged out" "logout-throws|tab return: lobby logged out" \
              "keep-stale-logoutcb|pending re-login: the logout logged out" \
              "keep-logoutcb-on-close|reconnect: no re-login callback outlives" \
              "no-reconnect|reconnect: a new lobby socket logged in" \
              "double-relogin|reconnect: one LogOut on the dead socket" \
              "stale-ws-token|two tabs: tab A's new socket carries the new login's wsToken" \
              "kick-reason-4|live tabs: tab A logged out silently" \
              "kicked-tab-keeps-sockets|live tabs: tab A closes the sockets it logged in with" \
              "shared-flag-overwritten|ended re-login: IS_LAST_LOGIN_SUCCEED still" \
              "refused-login-stays|offline device: its LogIn refused with" \
              "refused-reopening|offline device: back online, one lobby socket opened" \
              "logged-out-tab-reconnects|quiet tab: a tab return on a logged-out page" \
              "ignore-lost-socket|interrupted sign-in: closed before the login was answered" \
              "interrupted-load-left|interrupted page load: closed before the login was answered" \
              "popup-refade-lost|empty 502: a message shown again right after OK" \
              "locked-load-left|locked page load: the player told why" \
              "no-quick-reconnect|quick reconnect: a new lobby socket and a new minigame socket logged in" \
              "reconnect-storm|outage: while every opening is refused, the lobby reconnects at the ping loop's pace" \
              "quick-reconnect-unguarded|tab return after a drop: one new socket per path" \
              "double-init-orphan|double init: two logins in a row open one minigame socket" \
              "drop-pushed-310|ledger push (to-safe): both tabs show" \
              "drop-table-list|table list: answered, and asked once" \
              "lobby-removes-every-show-listener|table list: back on the lobby, the reconnect handlers of both sockets hear" \
              "off-lobby-no-quick-reconnect|table list offline: a dropped lobby socket is back logged in" \
              "refused-login-stays-off-lobby|table list offline: back online, its LogIn refused" \
              "no-minigame-quick-reconnect|minigame drop: only the minigame socket closed" \
              "minigame-reconnect-storm|outage: while every opening is refused" \
              "ping-loop-counts-from-pong|slow quick reconnect: its LogIn unanswered, one lobby socket" \
              "hidden-tab-reconnects|hidden tab: both sockets closed while hidden, and none opened" \
              "kick-unheard|bus outage: the page logged out after the kick" \
              "sweep-via-targetoff|no code removed every show/hide listener of the page" \
              "sweep-via-removeall|no code removed every show/hide listener of the page" \
              "console-silenced|the page's console reaches the recorder" \
              "sweep-watch-unwired|the page watch reports to the recorder" \
              "touch-listener-throws|no event-listener error swallowed by the engine" \
              "update-throws|no component error caught by the engine" \
              "click-listener-throws|logout: lobby logged out, both tokens forgotten"; do
    mutation="${spec%%|*}"
    status=0
    login_flow "mutation-$mutation" "$base" msgpack "$mutation" || status=$?
    expect_failure_at "mutation-$mutation" "$status" "${spec#*|}" || failures=$((failures + 1))
  done
  if [ "$failures" -ne 0 ]; then echo "login-self-test: $failures failure(s)" >&2; exit 1; fi
  echo "login-self-test: PASS"
  exit 0
fi

if [ "$mode" = boot-to-login ]; then
  base="${1:-https://varder4.online/}"
  # Gate credentials are read here, on the VPS, at run time, and handed to the container by NAME: the values never appear
  # on a command line, in the repository or in a log.
  read_env() { # $1 = key: its value in the platform .env, one level of surrounding quotes removed; empty if absent
    local line
    line="$(grep -m1 "^$1=" /opt/platform-env/.env 2>/dev/null || true)"
    line="${line#*=}"
    case "$line" in
      \"*\") line="${line#\"}"; line="${line%\"}" ;;
      \'*\') line="${line#\'}"; line="${line%\'}" ;;
    esac
    printf '%s' "$line"
  }
  if [ "${E2E_NO_GATE_CREDENTIALS:-}" = 1 ]; then
    # Staging: never read production's .env for a run that does not target production.
    LAB_GATE_USER=""
    LAB_GATE_PASSWORD=""
  else
    LAB_GATE_USER="$(read_env LAB_GATE_USER)"
    LAB_GATE_PASSWORD="$(read_env LAB_GATE_PASSWORD)"
  fi
  export LAB_GATE_USER LAB_GATE_PASSWORD
  if [ "${E2E_NO_GATE_CREDENTIALS:-}" = 1 ]; then
    echo "e2e: staging run: production's .env not read, no gate credentials"
  elif [ -n "$LAB_GATE_USER" ] && [ -n "$LAB_GATE_PASSWORD" ]; then
    echo "e2e: gate credentials found in /opt/platform-env/.env"
  else
    echo "e2e: no LAB_GATE_USER / LAB_GATE_PASSWORD in /opt/platform-env/.env: running without gate credentials"
  fi
  echo "e2e: boot-to-login $base in $image"
  BASE_URL="$base" docker run "${args[@]}" -e BASE_URL -e LAB_GATE_USER -e LAB_GATE_PASSWORD \
    -e E2E_ARTIFACTS_DIR="$root/$stamp" "$image" bash -c "$prepare && exec node boot-to-login.mjs"
else
  echo "e2e: self-test ${*:-(all cases)} in $image"
  docker run "${args[@]}" -e SELFTEST_CONCURRENCY="${SELFTEST_CONCURRENCY:-6}" \
    -e E2E_ARTIFACTS_DIR="$root/$stamp-self-test" "$image" \
    bash -c "$prepare && exec node self-test.mjs \"\$@\"" self-test "$@"
fi
