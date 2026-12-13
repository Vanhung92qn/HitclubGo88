#!/usr/bin/env bash
# Staging run of the current checkout: starts the staging stack from scratch (deploy/compose.staging.yml over
# deploy/compose.yml: own network, throwaway database, no published port) through the rollout production uses
# (deploy/scripts/rollout.sh: the very images, by content tag, and the gamehost as its first colour), runs the end-to-end
# suites against it — the real client in a real browser, both codecs — and records a PASS for the commit. deploy.sh
# refuses a commit without one (P4 entry condition 7, docs/THIET-KE-P4.md §4.10).
# Runs on the VPS as `deploy`, invoked by tools/vps.sh after it has checked out the pushed commit.
# Usage: bash deploy/scripts/stage.sh [--keep] [--client <release id>] [--upgrade-from <commit>|production] [--self-test]
#                                     [--taixiu-self-test] [--suites <a,b,…>] [--continue] [--tables] | --down
#   --keep       leave the stack running afterwards (for tools/vps.sh load, or to look at it); default: take it down.
#   --tables     the card tables' thin slice (P6.L), which production does not run until step P6.6 opens the game: the
#                stack starts with the tables' switch — Tables__Servers=1,2 for the api (get-bid's servers[]), and one slot a
#                game host colour, blue 1 and green 2 — $STAGING_DIR/tables.env and tables-<colour>.env, which
#                deploy/compose.staging.yml reads when they are there (without
#                it, the stack is today's). Once the stack is up, game 1 (Tiến Lên), which V013 seeds closed, is opened by
#                the operator's own command (the worker's game-switch 1 open --by stage); a run that cannot open it fails
#                before any suite. The two Tiến Lên suites (tienlen-flow-msgpack, tienlen-flow-json: two players, the
#                host's books too) run after the others, or alone with --suites — never without --tables. Such a run
#                records NO PASS — what it tested is not what production runs — and, like every run of the pair, takes
#                the pair's earlier one away. A colour switch of a stack with tables retires the old colour's slot and
#                plays its rounds out (gamehost.sh, through the worker's tables-switch); this run switches no colour while
#                its suites run (the staging lock keeps load runs and drills out), and is not run with --upgrade-from.
#                A stack `--keep` left up is used by --suites only by a run
#                that asks for what it was started with: tables, or none.
#   --suites <a,b,…>
#                the loop for a suite that fails: only the suites named, in the order given (boot-to-login,
#                taixiu-flow-msgpack, taixiu-flow-json, taixiu-scenarios-msgpack, taixiu-scenarios-json, login-flow-msgpack,
#                login-flow-json, taixiu-self-test, login-self-test; with --tables, tienlen-flow-msgpack and
#                tienlen-flow-json too, and — by name only — tienlen-flow-four-msgpack, tienlen-flow-four-json,
#                tienlen-flow-scenarios-msgpack, tienlen-flow-scenarios-json; and sicbo-flow — a suite of every run since
#                it passed three runs in a row and its self-test (owner, 2026-10-12/13) — and, by name only,
#                sicbo-self-test: a run with either opens game 407 first, as an operator opens it; and baucua-flow — a suite
#                of every run since it passed three staging runs in a row and its self-test (the owner's rule of 2026-10-13,
#                as sicbo-flow's; 2026-10-17) — and, by name only, baucua-self-test: a run with either opens games 16 and 12
#                first). A stack `--keep` left
#                up is used AS IT IS — no build,
#                no boot, its database with what earlier runs left in it — when it runs this checkout's services
#                (verify-revision.sh: a commit that changed only the harness finds the stack of the commit before it), serves
#                the client asked for (or, none asked for, whatever client it serves), and no load run left its runtime
#                settings on it; else a fresh one is built, as always. It records NO PASS, whatever the suites say — a part
#                of the gate is not the gate — and the pair's earlier PASS goes all the same. Not with --upgrade-from (that
#                suite starts a stack of its own) and not with the self-test flags (name them in the list).
#   --continue   a suite that fails does not end the run: the rest run too, and the failures are listed at the end. Exit 1
#                with any; a full run with none records its PASS as ever.
#   --client     serve this release of the client store (staged by tools/vps.sh client-stage) instead of production's.
#   --upgrade-from <commit>|production
#                the upgrade suite first (review P5.6, C-4: staging always started from an empty database and one colour —
#                production's real path, a populated database migrated under a serving gamehost and a colour switch, ran
#                for the first time in production). The stack starts at <commit> — production's own, read from
#                ~/deploy-state/production.commit, when the word is `production` — on an empty database, through THAT
#                commit's scripts (its tags.sh, rollout.sh and compose files: the checkout moves to it, as production's
#                does); a player signs up and stays logged in (e2e/run.sh taixiu-upgrade, this commit's harness); this
#                commit is rolled out under it through rollout.sh — the migrator, then the gamehost's colours — and the
#                player, never reloaded, plays a round against one who signed up after. Then every suite below runs on
#                the upgraded stack. The record says which commit it was upgraded from ("upgradedFrom").
#   --self-test  after the suites pass, the login harness's self-test too (e2e/run.sh login-self-test: every mutation must
#                fail at its check) — here, not on production: 43 sign-ups, up to 43 locked players and 43 bus outages (a
#                run that fails early stops before them). Long: 4 h 12 min at 36b7b47, 3 h 56 min of it the self-test.
#   --taixiu-self-test
#                after the suites pass, the Tài Xỉu harness's self-test (e2e/run.sh taixiu-self-test: each mutation must fail
#                first at its check): 26 mutations, 54 sign-ups paced under the 30 an hour an address may make — ~2 h.
#   --down       only take down a stack left running (and its files); records nothing.
# The client served is production's current release (/srv/client/current, read-only), unless --client names another —
# resolved once, under the lock, and served from its release directory: a publish during the run changes neither what
# staging serves nor what its record says. The PASS record is per PAIR, ~/stage-results/<commit>.<client>.json: production
# changes only to a pair that passed together (deploy/scripts/stage-gate.sh). The pair's record goes when a run of it
# STARTS and comes back only with a PASS: one that outlived a later run that failed — an intermittent failure — still
# opened the gate (review P5.6, C-4).
# Environment (tests): CLIENT_STORE (the client store, default /srv/client), DEPLOY_STATE.
set -euo pipefail
cd "$(dirname "$0")/../.."

usage() {
  echo "usage: stage.sh [--keep] [--client <release id>] [--upgrade-from <commit>|production] [--self-test] [--taixiu-self-test] [--suites <a,b,...>] [--continue] [--tables] | --down" >&2
  exit 2
}
host=staging.platform.internal
base="https://$host/"
# The suites, by the names their records carry: what e2e/run.sh is asked for each. Status 1 for a name that is none.
suite_command() { # $1 = name: e2e/run.sh's arguments, one a line
  case "$1" in
    boot-to-login) printf '%s\n' boot-to-login "$base" ;;
    taixiu-flow-msgpack) printf '%s\n' taixiu-flow "$base" msgpack ;;
    taixiu-flow-json) printf '%s\n' taixiu-flow "$base" json ;;
    taixiu-scenarios-msgpack) printf '%s\n' taixiu-scenarios "$base" msgpack ;;
    taixiu-scenarios-json) printf '%s\n' taixiu-scenarios "$base" json ;;
    login-flow-msgpack) printf '%s\n' login-flow "$base" msgpack ;;
    login-flow-json) printf '%s\n' login-flow "$base" json ;;
    taixiu-self-test) printf '%s\n' taixiu-self-test "$base" ;;
    login-self-test) printf '%s\n' login-self-test "$base" ;;
    # The card tables' (--tables only): what the pages and the wire show, and what the host's books hold.
    tienlen-flow-msgpack) printf '%s\n' tienlen-flow "$base" msgpack books ;;
    tienlen-flow-json) printf '%s\n' tienlen-flow "$base" json books ;;
    # P6.7, by name only (--suites): a table of four, and V12's second scenario — a tab hidden, a page reloaded, a leave
    # refused and a leave asked for in mid-round.
    tienlen-flow-four-msgpack) printf '%s\n' tienlen-flow "$base" msgpack books four ;;
    tienlen-flow-four-json) printf '%s\n' tienlen-flow "$base" json books four ;;
    tienlen-flow-scenarios-msgpack) printf '%s\n' tienlen-flow "$base" msgpack books flows ;;
    tienlen-flow-scenarios-json) printf '%s\n' tienlen-flow "$base" json books flows ;;
    # Sicbo (game 407): two players, two rounds — the money against the rules and the books, a socket dropped mid-round, the
    # popups, the bonus; its self-test by name only (--suites).
    sicbo-flow) printf '%s\n' sicbo-flow "$base" ;;
    sicbo-self-test) printf '%s\n' sicbo-self-test "$base" ;;
    # Bầu Cua, both versions (games 16 and 12): two players, a round of each — the money against the rules and the books,
    # each other's chips, a chat line, the classic room's timer, d4, leave and soi cầu. By name only until three staging
    # passes in a row (the owner, 2026-10-13); its self-test by name only.
    baucua-flow) printf '%s\n' baucua-flow "$base" ;;
    baucua-self-test) printf '%s\n' baucua-self-test "$base" ;;
    *) return 1 ;;
  esac
}
# The sign-ups a suite makes from the browser containers' one address, for the self-tests' pacing (30 an hour an address,
# e2e/run.sh): two a Tài Xỉu, Tiến Lên or Sicbo run (two players, a browser context each), five a Tiến Lên run at a table of
# four (four players and one at the table list), one a login run; the Sicbo self-test two a run: its baseline and each
# mutation (tools/test_e2e_sicbo.py keeps the count).
suite_signups() { # $1 = name
  case "$1" in
    tienlen-flow-four-*) echo 5 ;;
    taixiu-flow-* | taixiu-scenarios-* | taixiu-upgrade | tienlen-flow-*) echo 2 ;;
    sicbo-flow) echo 2 ;;
    sicbo-self-test) echo 32 ;;
    baucua-flow) echo 2 ;;
    baucua-self-test) echo 22 ;;
    login-flow-*) echo 1 ;;
    *) echo 0 ;;
  esac
}
keep=0
down=0
self_test=0
taixiu_self_test=0
client=""
upgrade_from=""
suites_wanted=""
keep_going=0
tables=0
while [ $# -gt 0 ]; do
  case "$1" in
    --keep) keep=1 ;;
    --down) down=1 ;;
    --self-test) self_test=1 ;;
    --taixiu-self-test) taixiu_self_test=1 ;;
    --continue) keep_going=1 ;;
    --tables) tables=1 ;;
    --client)
      shift
      client="${1:-}"
      [[ "$client" =~ ^[0-9a-f]{16}$ ]] || usage
      ;;
    --upgrade-from)
      shift
      upgrade_from="${1:-}"
      [[ "$upgrade_from" =~ ^([0-9a-f]{40}|production)$ ]] || usage
      ;;
    --suites)
      shift
      suites_wanted="${1:-}"
      [[ "$suites_wanted" =~ ^[a-z0-9-]+(,[a-z0-9-]+)*$ ]] || usage
      ;;
    *) usage ;;
  esac
  shift
done
if [ "$down" -eq 1 ] && { [ "$keep" -eq 1 ] || [ -n "$client" ] || [ -n "$upgrade_from" ] || [ "$self_test" -eq 1 ] || [ "$taixiu_self_test" -eq 1 ] \
  || [ -n "$suites_wanted" ] || [ "$keep_going" -eq 1 ] || [ "$tables" -eq 1 ]; }; then usage; fi
# The upgrade's colour switch would void the card rounds in progress, and it is a deploy's proof, which a run with tables
# never records.
if [ "$tables" -eq 1 ] && [ -n "$upgrade_from" ]; then
  echo "stage: --tables is not run with --upgrade-from: a run with the card tables records nothing for the gate, and a colour switch voids the card rounds in progress (step P6.6)" >&2
  exit 2
fi
# The suites of this run, in order. Named (--suites): those and no other — a part of the gate, which records nothing.
wanted=()
if [ -n "$suites_wanted" ]; then
  if [ -n "$upgrade_from" ] || [ "$self_test" -eq 1 ] || [ "$taixiu_self_test" -eq 1 ]; then usage; fi
  IFS=, read -r -a wanted <<< "$suites_wanted"
  for name in "${wanted[@]}"; do
    if ! suite_command "$name" > /dev/null; then
      echo "stage: no suite '$name' (boot-to-login taixiu-flow-msgpack taixiu-flow-json taixiu-scenarios-msgpack taixiu-scenarios-json login-flow-msgpack login-flow-json taixiu-self-test login-self-test sicbo-flow sicbo-self-test baucua-flow baucua-self-test; with --tables: tienlen-flow-msgpack tienlen-flow-json tienlen-flow-four-msgpack tienlen-flow-four-json tienlen-flow-scenarios-msgpack tienlen-flow-scenarios-json)" >&2
      exit 2
    fi
    # A stack without the card tables has no table to sit at: the suite could only fail, after a build.
    if [[ "$name" == tienlen-flow-* ]] && [ "$tables" -eq 0 ]; then
      echo "stage: suite '$name' needs the card tables: add --tables" >&2
      exit 2
    fi
  done
else
  wanted=(boot-to-login taixiu-flow-msgpack taixiu-flow-json taixiu-scenarios-msgpack taixiu-scenarios-json login-flow-msgpack login-flow-json sicbo-flow baucua-flow)
  if [ "$tables" -eq 1 ]; then wanted+=(tienlen-flow-msgpack tienlen-flow-json); fi
  if [ "$taixiu_self_test" -eq 1 ]; then wanted+=(taixiu-self-test); fi
  if [ "$self_test" -eq 1 ]; then wanted+=(login-self-test); fi
fi
STAGING_DIR="$HOME/staging"
RESULTS_DIR="$HOME/stage-results"
CLIENT_STORE="${CLIENT_STORE:-/srv/client}"
DEPLOY_STATE="${DEPLOY_STATE:-$HOME/deploy-state}"

mkdir -p "$STAGING_DIR" "$RESULTS_DIR"
# The machine's samples the worker mounts read-only (deploy/compose.yml): made as deploy, never left to Docker to make as root.
mkdir -p "$DEPLOY_STATE/host-sample" 2>/dev/null || true
chmod 700 "$STAGING_DIR"
# One staging stack on the VPS: a second run (another agent, a load run) waits for this one. tools/vps.sh takes the lock
# BEFORE it moves the shared checkout and hands it over on fd 9: taken here, after the checkout, a queued run switched the
# checkout under a running one, which then recorded a PASS for a commit whose images it never built (review P4.6 round 1).
if [ "$(readlink -f /proc/self/fd/9 2>/dev/null)" != "$(readlink -f "$STAGING_DIR/.lock")" ]; then
  exec 9> "$STAGING_DIR/.lock"
fi
flock 9

# The commit, for its PASS record. Images are tagged by content (tags.sh), not by it.
GIT_SHA="$(git rev-parse HEAD)"
project=platform-staging
env_file="$STAGING_DIR/.env"
# --tables: the card tables' one switch for the api and both game host colours (deploy/compose.staging.yml reads it when it
# is there). Never a runtime-*.env: that name says a load run's settings, and a stack carrying them is never used as it is.
tables_env="$STAGING_DIR/tables.env"
# The stack's gamehost colours (gamehost.sh): a fresh stack starts blue.
state="$STAGING_DIR/gamehost.env"
# --suites: a stack left up (`--keep`) is used as it is when it is this checkout's — its services at this checkout's
# content tags, healthy, one gamehost colour, this checkout's Caddyfile (verify-revision.sh) — serves the client asked
# for, runs as a staged commit does (no runtime settings of a load run on it), and has the card tables exactly when this
# run asks for them (--tables). Anything else: a fresh one.
reuse=0
if [ "$down" -eq 0 ] && [ -n "$suites_wanted" ] && [ -f "$env_file" ]; then
  kept_root="$(sed -n 's/^STAGING_CLIENT_ROOT=//p' "$env_file")"
  kept_client="$(basename "$kept_root")"
  kept_tables=0
  if [ -f "$tables_env" ]; then kept_tables=1; fi
  if [[ "$kept_client" =~ ^[0-9a-f]{16}$ ]] && { [ -z "$client" ] || [ "$client" = "$kept_client" ]; } \
    && [ "$kept_root" = "$CLIENT_STORE/releases/$kept_client" ] && ! compgen -G "$STAGING_DIR/runtime-*.env" > /dev/null \
    && [ "$kept_tables" -eq "$tables" ] \
    && bash deploy/scripts/verify-revision.sh "$project" "$state" > /dev/null 2>&1; then
    reuse=1
    client="$kept_client"
  fi
fi
if [ "$down" -eq 0 ]; then
  if [ -z "$client" ]; then
    client="$(basename "$(readlink -f "$CLIENT_STORE/current")")"
  fi
  client_root="$CLIENT_STORE/releases/$client"
  if ! [[ "$client" =~ ^[0-9a-f]{16}$ ]] || [ ! -f "$client_root/index.html" ]; then
    echo "stage: client release '$client' is not in the store (tools/vps.sh client-stage puts it there)" >&2
    exit 2
  fi
  client_id="$client"
  # The commit the upgrade suite starts from: production's own, as its record names it, or the one named. It must be
  # stageable by its own scripts — the rollout of P4.3 and the staging overlay it runs under.
  if [ "$upgrade_from" = production ]; then
    upgrade_from="$(cat "$DEPLOY_STATE/production.commit" 2> /dev/null || true)"
    if ! [[ "$upgrade_from" =~ ^[0-9a-f]{40}$ ]]; then
      echo "stage: production's commit is not on record ($DEPLOY_STATE/production.commit says '${upgrade_from:-nothing}'): name the commit to upgrade from" >&2
      exit 2
    fi
  fi
  if [ -n "$upgrade_from" ]; then
    if [ "$upgrade_from" = "$GIT_SHA" ]; then
      echo "stage: --upgrade-from names the commit under test ($GIT_SHA): there is nothing to upgrade" >&2
      exit 2
    fi
    for needed in deploy/scripts/rollout.sh deploy/scripts/tags.sh deploy/scripts/gamehost.sh deploy/compose.yml deploy/compose.staging.yml; do
      if ! git cat-file -e "$upgrade_from:$needed" 2> /dev/null; then
        echo "stage: commit $upgrade_from is not here, or predates $needed: it cannot be staged by its own scripts" >&2
        exit 2
      fi
    done
  fi
  # This pair's PASS goes now, and comes back only if this run passes: a record left from an earlier run would open the
  # gate for a pair whose latest run failed, or was killed before it could say. A run of --suites takes it too, and
  # gives none back: its suites are the pair's latest word, and they are not all of them.
  rm -f -- "$RESULTS_DIR/$GIT_SHA.$client_id.json"
fi

compose=(docker compose -p "$project" -f deploy/compose.yml -f deploy/compose.staging.yml --env-file "$env_file")
all_profiles=(--profile load --profile blue --profile green)

source deploy/scripts/tags.sh "$project" "$state"
if [ "$reuse" -eq 0 ]; then
  # A fresh stack: the previous one, its database and its files go first.
  if [ -f "$env_file" ]; then
    "${compose[@]}" "${all_profiles[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  fi
  # The database's volume even when no env file was left to run compose with (a stack that died half made): the next
  # stack must start empty.
  docker volume rm "${project}_pgdata" >/dev/null 2>&1 || true
  rm -rf "$STAGING_DIR/loadgen" "$STAGING_DIR/ca" "$STAGING_DIR/upgrade"
  # A load run's runtime settings (load.sh --runtime) never outlive its stack: a staged commit runs as production would.
  # Nor do the card tables of a run with --tables: a run without them gets today's stack.
  rm -f "$state" "$STAGING_DIR"/runtime-*.env "$tables_env" "$STAGING_DIR"/tables-*.env
  source deploy/scripts/tags.sh "$project" "$state"
  if [ "$down" -eq 1 ]; then
    rm -f "$env_file"
    echo "stage: $project is down"
    exit 0
  fi
fi
mkdir -p "$STAGING_DIR/loadgen" "$STAGING_DIR/ca"

if [ "$reuse" -eq 0 ]; then
  # Passwords made for this stack alone (hex: nothing Compose would expand), never printed, gone with the stack.
  (
    umask 077
    {
      echo "POSTGRES_PASSWORD=$(openssl rand -hex 32)"
      echo "PLATFORM_APP_PASSWORD=$(openssl rand -hex 32)"
      # compose.yml requires both (${…:?}) for the admin and the migrator: without them Compose refuses the whole file.
      echo "PLATFORM_BACKOFFICE_PASSWORD=$(openssl rand -hex 32)"
      echo "ADMIN_TOTP_KEY=$(openssl rand -hex 32)"
      echo "STAGING_DIR=$STAGING_DIR"
      echo "STAGING_UID=$(id -u)"
      echo "STAGING_GID=$(id -g)"
      echo "STAGING_CLIENT_ROOT=$client_root"
    } > "$env_file"
  )
  # The table servers: the api lists both slots, and each colour holds its own — what lets a colour switch play the
  # rounds out instead of voiding them (docs/THIET-KE-P6.md §4.4).
  if [ "$tables" -eq 1 ]; then
    echo "Tables__Servers=1,2" > "$tables_env"
    echo "Tables__Slot=1" > "$STAGING_DIR/tables-blue.env"
    echo "Tables__Slot=2" > "$STAGING_DIR/tables-green.env"
  fi
fi

teardown() {
  # An upgrade suite that ended half-way left the checkout at the commit it started from: back to the one under test,
  # whose compose files the stack is taken down with.
  if [ -n "$upgrade_from" ]; then
    git checkout --quiet --force --detach "$GIT_SHA" 2> /dev/null || true
  fi
  if [ "$keep" -eq 0 ]; then
    "${compose[@]}" "${all_profiles[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
    rm -rf "$STAGING_DIR/loadgen" "$STAGING_DIR/ca" "$STAGING_DIR/upgrade" "$env_file" "$state" "$STAGING_DIR"/runtime-*.env "$tables_env" "$STAGING_DIR"/tables-*.env
  fi
}
trap teardown EXIT

if [ "$reuse" -eq 1 ]; then
  echo "stage: using the stack left up for this checkout as it is (client release $client_id): no build, no fresh database"
elif [ -z "$upgrade_from" ]; then
  echo "stage: building and starting $project at $GIT_SHA, client release $client_id"
  bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"
else
  # The upgrade suite starts where production stands: the stack at <upgrade_from>, on an empty database, brought up by
  # THAT commit's own scripts — the checkout moves to it, as production's deploy checkout stood at it, so that every
  # path Compose renders (the Caddyfile's mount) is the one the rollout of this commit will find again.
  # This commit's harness first, out of the checkout: it runs across the move, and the old commit has none.
  echo "stage: upgrade suite: building and starting $project at $upgrade_from by its own scripts, client release $client_id"
  mkdir -p "$STAGING_DIR/upgrade/signal"
  cp -r e2e "$STAGING_DIR/upgrade/e2e"
  git checkout --quiet --force --detach "$upgrade_from"
  # Its own tags (its service_tags.py, on its tree), in a subshell: this commit's stay this shell's.
  (
    source deploy/scripts/tags.sh "$project" "$state"
    bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"
  )
fi

# The staging CA (Caddy's own, created at startup for the site). Root: Node trusts it (NODE_EXTRA_CA_CERTS) and so
# does the load generator. Chromium is given the keys of the chain Caddy presents (root and intermediate): it trusts
# those, and nothing else.
pki=/data/caddy/pki/authorities/local
for _ in $(seq 1 60); do
  if docker exec "$project-caddy-1" test -s "$pki/intermediate.crt"; then break; fi
  sleep 0.5
done
docker cp -q "$project-caddy-1:$pki/root.crt" "$STAGING_DIR/ca/root.crt"
docker cp -q "$project-caddy-1:$pki/intermediate.crt" "$STAGING_DIR/ca/intermediate.crt"
spki_of() { openssl x509 -in "$1" -pubkey -noout | openssl pkey -pubin -outform der | openssl dgst -sha256 -binary | base64; }
E2E_TRUST_SPKI="$(spki_of "$STAGING_DIR/ca/root.crt"),$(spki_of "$STAGING_DIR/ca/intermediate.crt")"
export E2E_TRUST_SPKI
export E2E_NETWORK="${project}_backend"
export E2E_CA_FILE="$STAGING_DIR/ca/root.crt"
export E2E_DB_CONTAINER="$project-postgres-1"
export E2E_WORKER_CONTAINER="$project-worker-1"
export E2E_NO_GATE_CREDENTIALS=1

# --tables: game 1 (Tiến Lên) is opened the way an operator opens it (docs/VAN-HANH.md "Tạm dừng một game"): V013 seeds its
# switch closed, and no game opens itself. Once it is, nothing else changes it here: on a stack used as it is, it is
# already open (changed:false, exit 0). A worker that cannot open it — no V013 (3), no database (4), no such command (2),
# no container (1) — ends the run before any suite.
if [ "$tables" -eq 1 ]; then
  switch_code=0
  switch_said="$(docker exec "$project-worker-1" dotnet Platform.Worker.dll game-switch 1 open --by stage --note "thin slice" 2>&1)" || switch_code=$?
  if [ "$switch_code" -ne 0 ]; then
    echo "stage: FAIL game 1 (Tien Len) could not be opened: game-switch exited $switch_code (${switch_said:-it said nothing}) — no suite ran; no PASS recorded for $GIT_SHA" >&2
    exit 1
  fi
  echo "stage: game 1 (Tien Len) is open: $switch_said"
  echo "stage: the card tables are on (the api lists slots 1 and 2; blue holds 1, green 2) — a colour switch of this stack retires the old slot and plays its rounds out"
fi

# A Sicbo suite: game 407 is opened the way an operator opens it, as it is in production (V014 seeds its switch closed). A
# worker that cannot open it ends the run before any suite. Runs without a Sicbo suite leave it as V014 seeded it.
if printf '%s\n' "${wanted[@]}" | grep -qxE 'sicbo-flow|sicbo-self-test'; then
  switch_code=0
  switch_said="$(docker exec "$project-worker-1" dotnet Platform.Worker.dll game-switch 407 open --by stage --note "sicbo suite" 2>&1)" || switch_code=$?
  if [ "$switch_code" -ne 0 ]; then
    echo "stage: FAIL game 407 (Sicbo) could not be opened: game-switch exited $switch_code (${switch_said:-it said nothing}) — no suite ran; no PASS recorded for $GIT_SHA" >&2
    exit 1
  fi
  echo "stage: game 407 (Sicbo) is open: $switch_said"
fi

# A Bầu Cua suite: games 16 (Lộc Thú) and 12 (the classic game) opened as an operator opens them, as they are in production
# (V021 and V028 seed their switches closed). A worker that cannot open one ends the run before any suite.
if printf '%s\n' "${wanted[@]}" | grep -qxE 'baucua-flow|baucua-self-test'; then
  for gid in 16 12; do
    switch_code=0
    switch_said="$(docker exec "$project-worker-1" dotnet Platform.Worker.dll game-switch "$gid" open --by stage --note "baucua suite" 2>&1)" || switch_code=$?
    if [ "$switch_code" -ne 0 ]; then
      echo "stage: FAIL game $gid (Bau Cua) could not be opened: game-switch exited $switch_code (${switch_said:-it said nothing}) — no suite ran; no PASS recorded for $GIT_SHA" >&2
      exit 1
    fi
    echo "stage: game $gid (Bau Cua) is open: $switch_said"
  done
fi

suites=()
failed=()
# The sign-ups this run made so far (suite_signups): what the Tài Xỉu self-test is told to pace itself after. Those of
# earlier runs on a stack used as it is are not known here.
signups=0
# A suite that fails ends the run — or, with --continue, is noted and the rest still run: the run fails at its end.
suite_failed() { # $1 = name
  if [ "$keep_going" -eq 1 ]; then
    echo "stage: FAIL at e2e $1 — going on (--continue)" >&2
    failed+=("$1")
  else
    echo "stage: FAIL at e2e $1 — no PASS recorded for $GIT_SHA" >&2
    exit 1
  fi
}
run_suite() { # $1 = name
  local name="$1" arguments
  mapfile -t arguments < <(suite_command "$name")
  echo "stage: e2e $name"
  if [ "$name" = taixiu-self-test ] || [ "$name" = sicbo-self-test ]; then export E2E_SIGNUPS_BEFORE="$signups"; fi
  if [ "$name" = baucua-self-test ]; then export E2E_SIGNUPS_BEFORE="$signups"; fi
  signups=$((signups + $(suite_signups "$name")))
  if bash e2e/run.sh "${arguments[@]}"; then
    suites+=("$name")
  else
    suite_failed "$name"
  fi
}
if [ -n "$upgrade_from" ]; then
  # The upgrade: a player signs up and stays logged in on the old stack (e2e/run.sh taixiu-upgrade, started from this
  # commit's copy — it says "ready" through its upgrade-rollout hook and waits); then THIS commit is rolled out under it by
  # the one path production takes — rollout.sh: images, the migrator on the database the old commit left, api, worker,
  # Caddy's reload, then the gamehost through its colours — and the harness is told how it went, and plays on.
  signal="$STAGING_DIR/upgrade/signal"
  serving() { bash deploy/scripts/gamehost.sh env "$project" "$state" | sed -n 's/^GAMEHOST_ACTIVE=//p'; }
  served_before="$(serving)"
  echo "stage: e2e taixiu-upgrade (a player logs in on $upgrade_from; $GIT_SHA is then rolled out under it)"
  E2E_UPGRADE_SIGNAL="$signal" bash "$STAGING_DIR/upgrade/e2e/run.sh" taixiu-upgrade "$base" msgpack &
  harness=$!
  while [ ! -e "$signal/ready" ]; do
    if ! kill -0 "$harness" 2> /dev/null; then
      wait "$harness" || true
      echo "stage: FAIL at e2e taixiu-upgrade — it ended before its player was logged in on $upgrade_from; no PASS recorded for $GIT_SHA" >&2
      exit 1
    fi
    sleep 1
  done
  echo "stage: upgrade suite: the player is logged in — rolling out $GIT_SHA over $upgrade_from"
  git checkout --quiet --force --detach "$GIT_SHA"
  source deploy/scripts/tags.sh "$project" "$state"
  if bash deploy/scripts/rollout.sh "$project" "$state" -- "${compose[@]}"; then
    # Whole, then renamed into place: the hook reads the word the moment the file is there.
    if [ "$(serving)" != "$served_before" ]; then echo switched > "$signal/done.tmp"; else echo same > "$signal/done.tmp"; fi
    mv "$signal/done.tmp" "$signal/done"
  else
    : > "$signal/failed"
    wait "$harness" || true
    echo "stage: FAIL the rollout of $GIT_SHA over $upgrade_from failed — no PASS recorded" >&2
    exit 1
  fi
  signups=$((signups + $(suite_signups taixiu-upgrade)))
  # The stack is this commit's now, whatever the harness says of the round it played: a failure is a suite's.
  if wait "$harness"; then
    suites+=("taixiu-upgrade")
  else
    suite_failed taixiu-upgrade
  fi
fi
for name in "${wanted[@]}"; do
  run_suite "$name"
done

if [ "${#failed[@]}" -gt 0 ]; then
  echo "stage: FAIL at e2e ${failed[*]} — ${#failed[@]} of $((${#failed[@]} + ${#suites[@]})) suite(s) failed (passed: ${suites[*]:-none}); no PASS recorded for $GIT_SHA" >&2
  exit 1
fi
# The checkout is still the one built and tested (the lock is held from before tools/vps.sh moved it; this catches
# anything that moved it without the lock).
if [ "$(git rev-parse HEAD)" != "$GIT_SHA" ] || [ -n "$(git status --porcelain --untracked-files=no)" ]; then
  echo "stage: FAIL the checkout moved during the run ($GIT_SHA -> $(git rev-parse HEAD)) — no PASS recorded" >&2
  exit 1
fi
if [ -n "$suites_wanted" ] || [ "$tables" -eq 1 ]; then
  # A part of the gate, or a stack production does not run (--tables): said, and never recorded.
  if [ "$keep" -eq 1 ]; then
    echo "stage: $project left running (tools/vps.sh stage-down removes it)"
  fi
  if [ "$tables" -eq 1 ]; then
    echo "stage: the suites passed (${suites[*]}) at $GIT_SHA with client release $client_id on a stack with the card tables on — NO PASS recorded: production does not run the tables (tools/vps.sh stage without --tables records one)"
  else
    echo "stage: the suites asked for passed (${suites[*]}) at $GIT_SHA with client release $client_id — NO PASS recorded: --suites runs a part of the gate (tools/vps.sh stage records one)"
  fi
  exit 0
fi
# Records of before P4.6 — <commit>.json, one per commit, naming its client — paired up first: the stage.sh of such a
# commit, run again for another client, overwrites it, and the pair it proved (production may have run it for days) would
# lose its proof (review P4.6 round 2).
for legacy in "$RESULTS_DIR"/*.json; do
  name="$(basename "$legacy" .json)"
  [[ "$name" =~ ^[0-9a-f]{40}$ ]] || continue
  legacy_client="$(sed -n 's/.*"client":"\([0-9a-f]\{16\}\)".*/\1/p' "$legacy")"
  if [ -n "$legacy_client" ] && [ ! -e "$RESULTS_DIR/$name.$legacy_client.json" ]; then
    # Whole, then renamed into place: a torn copy names no pair, and the gate of an older commit reads nothing else.
    cp -p "$legacy" "$RESULTS_DIR/.$name.$legacy_client.json.tmp"
    mv -f "$RESULTS_DIR/.$name.$legacy_client.json.tmp" "$RESULTS_DIR/$name.$legacy_client.json"
  fi
done
# The images this PASS is for — those the tested containers of production's services ran, by id: production may run only
# these very images (deploy/scripts/stage-gate.sh), never the same tags rebuilt since — pruned, then built again from base
# images that moved — which staging never tested (review P4.6 round 2: image identity was assumed). The serving gamehost
# colour only (a stopped one is not tested); the migrator has exited.
tested_images() {
  local service container
  for service in postgres migrator api worker admin caddy gamehost-blue gamehost-green; do
    container="$(docker ps -a --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=$service" \
      --format '{{.ID}} {{.State}}' | awk -v service="$service" '$2 == "running" || service == "migrator" { print $1; exit }')"
    if [ -n "$container" ]; then
      docker inspect --format '"{{.Config.Image}}":"{{.Image}}"' "$container"
    fi
  done | sort -u | paste -sd, -
}
images="$(tested_images)"
# All seven: postgres, migrator, api, worker, admin, caddy and the serving gamehost colour — a record that names fewer leaves a
# service's image unchecked by the gate.
if [ "$(tr ',' '\n' <<< "$images" | grep -c .)" -ne 7 ]; then
  echo "stage: FAIL the tested images of production's seven services were not all found ($images) — no PASS recorded" >&2
  exit 1
fi
# The record the gate looks for (deploy/scripts/stage-gate.sh), one per pair: written whole, then renamed into place.
result="$RESULTS_DIR/$GIT_SHA.$client_id.json"
# "upgradedFrom" only for a run that began at another commit: the gate can ask for it once it is to be required.
upgraded=""
if [ -n "$upgrade_from" ]; then upgraded=",\"upgradedFrom\":\"$upgrade_from\""; fi
printf '{"commit":"%s","client":"%s","passedAt":"%s","suites":["%s"]%s,"images":{%s}}\n' \
  "$GIT_SHA" "$client_id" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$(IFS=,; echo "${suites[*]}" | sed 's/,/","/g')" "$upgraded" "$images" > "$result.tmp"
mv "$result.tmp" "$result"
# Keep the 100 most recent records (pairs: a commit staged with two clients has two), and every record of production's last
# commits — the ones prune-images.sh keeps the images of (review P4.6 round 4).
STAGE_RESULTS="$RESULTS_DIR" bash deploy/scripts/prune-records.sh
echo "stage: PASS $GIT_SHA with client release $client_id (${suites[*]}) — recorded in $result"
if [ "$keep" -eq 1 ]; then
  echo "stage: $project left running (tools/vps.sh stage-down removes it)"
fi
