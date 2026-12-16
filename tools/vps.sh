#!/usr/bin/env bash
# Workstation helper (Git Bash). Pushes the current commit to the VPS and acts on EXACTLY that commit.
#   tools/vps.sh test [slot]   run the whole test suite (incl. PostgreSQL-backed tests) on the VPS, and record its result
#                              for the commit (~/ci-results/<commit>.json, deploy/scripts/ci.sh): deploy refuses a commit
#                              whose CI did not pass.
#                              Each slot has its own checkout, lock and Docker project, so several agents can run CI at
#                              the same time. Default slot: the current branch name; a detached HEAD must name one (the
#                              e2e commands: SLOT=<slot>).
#   tools/vps.sh stage [--keep] [--client <release id>] [--upgrade-from <commit>|production] [--self-test] [--taixiu-self-test]
#                      [--suites <a,b,...>] [--continue] [--tables]
#                              build this commit's images, start the staging stack from scratch (own network, throwaway
#                              database, no published port), run the e2e suites against it (both codecs) and record a
#                              PASS: deploy refuses a commit without one. --keep leaves the stack up (for `load`).
#                              --client serves a release staged by client-stage instead of production's client.
#                              --upgrade-from starts the stack at that commit (production's own for `production`) by its
#                              own scripts, logs a player in, rolls THIS commit out under it, then runs the suites.
#                              --self-test adds the login harness's self-test (every mutation must fail at its check).
#                              --taixiu-self-test adds the Tài Xỉu harness's (each mutation must fail first at its check).
#                              --suites runs only the suites named, in that order, on the stack `stage --keep` left up
#                              when it is this checkout's (no build, no boot; else a fresh one), and records NO PASS;
#                              --continue goes on past a suite that fails and lists the failures at the end: the loop
#                              for a failing suite is `stage --keep --suites <names> --continue`.
#                              --tables: the card tables' thin slice (Tables__Slot=1, game 1 opened, the two Tiến Lên
#                              suites after the others); records NO PASS: production does not run the tables.
#   tools/vps.sh stage-down    take down a staging stack left up by `stage --keep`
#   tools/vps.sh load --steps P1,P2,... --ramp-per-second R --step-hold D [--final-hold D] [--codec msgpack|json] [--minigame true|false]
#                     [--reconnect true|false] [--switch-after D | --deploy-api-after D | --caddy-reload-after D | --kill-after D |
#                      --db-restart-after D | --bus-loss-after D | --stop-after D] [--runtime gamehost|loadgen:DOTNET_NAME=value ...]
#                     [--taixiu-bets-per-second R [--taixiu-bettor-every N] [--taixiu-window D] [--taixiu-bunch-last D]
#                      [--taixiu-chat-per-second R]] [--taixiu-refresh-money true|false]
#                     [--taixiu-phase betting|paying|closing] [--pin [--pin-slow-ms N]]
#                              load run against staging left up by `stage --keep` ON THIS COMMIT: players per step (a
#                              lobby and a minigame socket each), container CPU/memory and database connections sampled;
#                              with one disruption under the load (V9 switch, V10 api-only rollout, V11 Caddy reload, V13
#                              kill -9, V8 database restart, the bus cut, V7 full stop), its verdict; a run that bets on
#                              Tài Xỉu ends with a reconciliation, and its kill, switch or stop — aimed at a phase of the
#                              live round with --taixiu-phase — is judged on what became of that round (V5, V6, V7 of
#                              THIET-KE-P5). `closing` is the round's last moments of betting: a kill 0.3-0.8 s before the
#                              close (the host is not back for it: voided); a switch or a stop 4-2 s before it, where the
#                              driver told to stop closes the round itself — judged first on WHEN the old host was told to
#                              stop: outside 4-1.5 s before the close the run "missed its moment" and fails, run it again.
#                              A run that bets with nothing disrupted is V16 and has its verdict too (the rounds
#                              seen, the bets sent and taken, their p99 on the hold, the database's count and sum of them,
#                              the narrator's lag): the exit code is the verdict's. The V16 run: --steps 10000
#                              --ramp-per-second 200 --step-hold 30m --taixiu-bets-per-second 100 --taixiu-bunch-last 15s
#                              --taixiu-chat-per-second 2. Report in /home/deploy/load-reports/<UTC stamp>/
#                              (deploy/scripts/load.sh). Every run records the BOX (box.json): the host's CPU by window
#                              with what the hypervisor STOLE, and Caddy's and the generator's CPU per thousand frames —
#                              a run on a stolen box says so, and its latencies are not another run's.
#                              --pin (no disruption): the generator and Caddy on CPUs 0-2, the game host and PostgreSQL
#                              on 3-7 (docker update, in place), PostgreSQL's slow statements of the run counted by kind
#                              (from 20 ms, or --pin-slow-ms N), everything put back at the end and when killed; a
#                              pinned run's numbers are never laid beside an unpinned run's.
#   tools/vps.sh load-self-test [v9] [v10] [v11] [v8-gate] [v8-spread] [bus] [v6-void] [v6-guard] [v7-open] [v7-early] [v5-recover]
#                               [v16-closed] [v16-no-1002] [v16-slow-bets] [v16-slow-310] [v16-no-310] [v16-lag]
#                              each mutation of V9/V10/V11/V8 (no drain, HEAD as tag, no stream_close_delay, no database
#                              gate, no reconnect spread), of the bus loss, of Tài Xỉu's round driver for V6/V7/V5 (no
#                              hand-over, an open round handed over in its last seconds, no end of the round at a full
#                              stop, a settlement 3 s after the close, no refund on recovery) and of the game host
#                              for V16 (every bet refused "closed", no 1002, answers 100 ms late, cmd 310 answered 400 ms late or never, a
#                              narrator a second late) committed in the staging checkout (never pushed) and rolled out: its
#                              load run's verdict must FAIL at the check it targets (deploy/scripts/load-self-test.sh,
#                              ~45 min for the first six, staging left up by `stage --keep`)
#   tools/vps.sh taixiu-server-self-test [pay-the-loser] [rake-doubled] [rake-rate] [settle-early]
#                              each mutation of the SERVER's Tài Xỉu money (the losing side paid, the rake doubled, another
#                              rake rate, a settlement before the reveal) committed in the staging checkout (never pushed)
#                              and rolled out: the Tài Xỉu harness must FAIL first at the check it targets
#                              (deploy/scripts/taixiu-server-self-test.sh, ~50 min, staging left up by `stage --keep`)
#   tools/vps.sh migrator-drill [--old-order]
#                              on staging left up by `stage --keep`: a rollout whose migrator gives way sixty times and gives
#                              up (a session holds the migrations' table, as a backup would; the newest migration is made
#                              pending again; the api's and the worker's tags move) — everything that served must still
#                              serve, the same containers, the api answering, and the rollout must fail and say so; then
#                              staging is put back. --old-order: its self-test, and M3-1 seen on staging — under the one
#                              `up` of before the verdict must fail (deploy/scripts/migrator-drill.sh, ~5 min)
#   tools/vps.sh switch-drill [--self-test]
#                              on staging left up by `stage --keep`: the operator's switch drilled — Tài Xỉu closed while a
#                              round takes bets, that round played to its end, no round for a round and a half, the lease
#                              kept, what game-status says of its driver, a second close changing nothing, the next round
#                              within two of the driver's polls once opened — and the switch left OPEN whatever happened.
#                              --self-test: a game host whose opening statement lost the switch's condition is committed
#                              (never pushed) and rolled out, and the verdict must fail at exactly its three checks
#                              (deploy/scripts/switch-drill.sh, ~4 min; ~12 min with --self-test)
#   tools/vps.sh deploy        fast-forward main on the VPS and deploy it (main branch only; needs a stage PASS of this
#                              commit WITH the live client — deploy/scripts/stage-gate.sh): only the services whose content
#                              tag moved are recreated; the gamehost through its colours
#   tools/vps.sh deploy --without-staging
#                              the same, without a staging PASS - the owner's lab policy of 2026-10-11, while no real
#                              player plays (docs/VAN-HANH.md): CI must still have passed on this commit
#   tools/vps.sh rollback <commit>
#                              production back to an older commit of main, through the same gate (a PASS of that commit
#                              with the live client) and the same rollout; main stays where it is
#                              Neither deploy nor rollback starts while a backup runs (deploy/scripts/backup.sh): refused
#                              at once, nothing moved — run it again when the backup has ended. And a backup started
#                              while one of them runs exits at its lock.
#   tools/vps.sh ps            show the production stack and the gamehost colour that serves
#   tools/vps.sh portal <portal> init|deploy|ps
#                              a portal's own stack (deploy/scripts/portal.sh; docs/HUONG-DAN-DEPLOY.md "Stack cổng"): init makes its
#                              directory, .env and client store; deploy brings its stack to THIS commit (any branch, no staging gate);
#                              ps shows it. Never production's stack, checkout or lock.
#   tools/vps.sh portal <portal> client --build <dir> --build-info <file> --sha256-table <file> [--dry-run]
#   tools/vps.sh portal <portal> client-rollback | client-status
#                              a portal's client (tools/client_release.py --portal): publish the build the client lane handed over —
#                              file for file as its sha256 table lists it, build-info.json and the table beside it — into the portal's
#                              own store; switch back; show it. No staging gate; never Sunwin's store.
#   tools/vps.sh switch        restart production's gamehost onto its idle colour, same tag, no socket dropped
#                              (deploy/scripts/switch.sh: under production's lock, at production's recorded commit only)
#   tools/vps.sh client [dir]  publish a client web-mobile build as a new release (tools/client_release.py) — only a release
#                              that passed staging with the commit production runs (stage --client <id> on that commit);
#                              default dir: C:/SourceCode/Client/build/web-mobile. `client <dir> --without-staging --by <who>
#                              --note <why>`: the owner's explicit word instead of the PASS, said and logged on the VPS
#                              (without-staging.log); rollback is unchanged.
#   tools/vps.sh client-stage [dir]
#                              put a client build on the VPS as a release for staging only (`stage --client <id>`); the
#                              site keeps its release. Publishing it afterwards (`client`) sends nothing new.
#   tools/vps.sh client-rollback   switch the site back to the release live before the current one (same gate as client)
#   tools/vps.sh client-status     current release, activation history, store size
#   tools/vps.sh e2e [base-url]
#                              run the P2 end-to-end harness (real Chromium, official Playwright image) against base-url
#                              (default https://varder4.online/); basic-auth credentials, if the VPS .env has any, are read there.
#                              Exits with the harness's status; artifacts in /home/deploy/e2e-artifacts/<UTC stamp>/.
#   tools/vps.sh e2e-login [base-url] [msgpack|json]
#                              run the P3 login harness (sign-up, logout, wrong password, sign-in, reload) against
#                              base-url, then check the new player in the production database
#   tools/vps.sh e2e-login-self-test [base-url]
#                              both codecs must PASS, and each harness mutation must FAIL at the check it targets
#   tools/vps.sh e2e-tienlen [base-url] [msgpack|json]
#                              run the P6 Tien Len harness (two players, two whole rounds at the 1K tile of a table of two,
#                              the path a player takes, held to the rules and the independent money module; what the
#                              pages and the wire show, not the books) against base-url
#   tools/vps.sh e2e-taixiu [base-url] [msgpack|json]
#                              run the P5 Tài Xỉu harness (two players, two balanced rounds, each held to the rules, the
#                              database and what the client shows) against base-url — production: real players share its
#                              rounds, so only the run's own positions are asserted; its two players are marked as test
#                              accounts (out of the ranking), write no chat line, and keep what they win or lose
#   tools/vps.sh e2e-self-test [case...]
#                              prove every harness check fires: the harness against a local stub, clean and mutated
#                              (no production traffic). Artifacts in /home/deploy/e2e-artifacts/<UTC stamp>-self-test/.
# SSH aliases `varder4` (root) and `varder4-deploy` live in ~/.ssh/config; see docs/VAN-HANH.md.
set -euo pipefail
cd "$(git rev-parse --show-toplevel)"

if [ -n "$(git status --porcelain)" ]; then
  echo "working tree is dirty: commit first, so the VPS runs what git recorded" >&2
  exit 1
fi
sha="$(git rev-parse HEAD)"

# The staging stack's lock (stage.sh, load.sh and load-self-test.sh find it on fd 9), taken BEFORE the shared staging
# checkout moves: taken after, a run waiting for it had already switched the checkout under the one holding it, which
# then recorded a PASS for a commit whose images it never built (review P4.6 round 1).
# A run that waits for it says so: it waited in silence, for as long as a load run holds it (review P4.6 round 2).
staging_lock='set -e; mkdir -p "$HOME/staging"; exec 9> "$HOME/staging/.lock";
  flock -n 9 || { echo "waiting for the staging lock (a stage, load or stage-down runs)" >&2; flock 9; };'
# Production's lock (deploy.sh finds it on fd 7; tools/client_release.py takes it too): one change at a time, the gate
# checked and the deploy checkout moved under it.
production_lock='set -e; mkdir -p "$HOME/deploy-state"; exec 7> "$HOME/deploy-state/production.lock";
  flock -n 7 || { echo "waiting for the production lock (a deploy, rollback, switch or client change runs)" >&2; flock 7; };'
# The backup's lock (deploy/scripts/backup.sh: one backup at a time), which a deploy or a rollback takes too — under
# production's lock, before its gate there and before anything moves — and keeps for as long as it runs. pg_dump holds
# every table ACCESS SHARE until it is done, and a migration that meets it gives way sixty times, then gives up
# (LiveMigration): so a deploy does not START while a backup runs, and a backup started during a deploy finds its own lock
# taken and exits as it does when another backup runs. Neither waits for the other. On fd 6: the deploy.sh of whatever
# commit is deployed inherits it — an older commit's knows nothing of it — and it is released when the command ends.
# Opened for reading: the file is backup.sh's, never truncated here; made, with its directory, as backup.sh makes them.
backup_lock='(umask 077; mkdir -p "$HOME/backups"; : >> "$HOME/backups/.lock"); exec 6< "$HOME/backups/.lock";
  flock -n 6 || { echo "refused: a backup is running (deploy/scripts/backup.sh holds $HOME/backups/.lock): a migration would give way to it, then give up. Run this again once the backup has ended." >&2; exit 1; };'
# Production's commit as tools/client_release.py's gate reads it: the last deploy or rollback that went through. Marked
# "unknown <commit>" before the deploy checkout moves, written once deploy.sh — its rollout and verify-revision — passed: a
# deploy that failed half-way (api and worker new, the gamehost old) leaves no commit a client could be paired with (review
# P4.6 round 2: the gate read the checkout, which the failed deploy had already moved).
# A commit also becomes the last line of production's history, ten distinct commits kept, and its staging records are copied
# where no stage.sh prunes them: deploy/scripts/prune-images.sh never prunes the images they name, and the gate finds them
# for a rollback (deploy/scripts/production-record.sh — this checkout's, sent as text: the deploy checkout may be an older
# commit's). A record that cannot be written stops the command: set -e ignores a failure inside an && list, and the deploy
# went on with the old record — the client gate then paired a client with a commit production no longer ran (review P4.6
# round 3).
production_record() { # $1 = what to record
  echo "record_production '$1' || { echo 'cannot record the commit production runs' >&2; exit 1; };"
}

# A run's commit — a stage, a load run, a CI or an e2e run: one ref per RUN, never moved, deleted when this tool ends; its trap
# is set before the push, so a push that failed half-way leaves none either. One shared branch, force-pushed before the run
# waited for its lock, was moved by the next run meanwhile, and the commit fetched under the lock was gone ("reference is not
# a tree") when nothing else reached it (review P4.6 round 2); one ref per commit, never deleted, grew without bound and
# slowed every fetch (round 4). A run killed outright (SIGKILL runs no trap) leaves its ref: deploy/scripts/prune-run-refs.sh,
# run on the VPS by every later run, deletes it a day on (round 5).
push_run_ref() { # $1 = the family: staged, ci/<slot>, e2e/<slot> or portal/<portal>
  run_ref="refs/heads/$1/$sha-$(date -u +%Y%m%dT%H%M%SZ)-$$"
  trap 'git push --quiet vps --delete "$run_ref" 2> /dev/null || true' EXIT
  git push --quiet vps "HEAD:$run_ref"
}

# A CI or e2e run's slot: its own ref family, checkout and Docker project on the VPS, named after the branch. A detached HEAD
# names none: every detached worktree became slot "head", and runs started together shared one checkout, moved under each
# other, and one database, removed under the one still testing (review P4.6 round 5).
slot_of() { # $1 = the slot asked for, or empty
  local name="${1:-$(git rev-parse --abbrev-ref HEAD)}"
  if [ "$name" = HEAD ]; then
    echo "a detached HEAD names no slot: check out a branch, or name one (tools/vps.sh test <slot>; SLOT=<slot> tools/vps.sh e2e…)" >&2
    return 1
  fi
  printf '%s' "$name" | tr -c 'A-Za-z0-9' '-' | tr 'A-Z' 'a-z'
}

# A run holds its slot on the VPS from before its checkout moves to its end; a second run of the slot waits, and says so.
slot_lock() { # $1 = the lock file, under $HOME
  echo "set -e; mkdir -p \"\$(dirname \"\$HOME/$1\")\"; exec 8> \"\$HOME/$1\";
    flock -n 8 || { echo 'waiting for the slot (another run of it is in progress)' >&2; flock 8; };"
}

# The refs past runs left on the VPS, deleted a day on. Sunwin's repository runs its production's copy of the sweep (review P4.6
# round 7: never the commit under test's); this repository has no production of Sunwin's (the owner, 2026-12-16), so the run's
# own checkout sweeps its own bare repository, /srv/git/hitclubgo88.git. A sweep that fails stops no run: it is housekeeping
# (round 6).
prune_run_refs='{ [ ! -f deploy/scripts/prune-run-refs.sh ] || PLATFORM_GIT=/srv/git/hitclubgo88.git bash deploy/scripts/prune-run-refs.sh || echo "warning: the refs of past runs were not swept" >&2; };'
# The staging checkout leaves no untracked file behind: one — a load run killed while it wrote its V10 probe — made
# service_tags.py refuse every later stage, load and stage-down until someone removed it by hand (review P4.6 round 2).
# Staging only: it is scratch; the deploy checkout is not.
staging_clean='git clean -fdq;'

checkout() { # $1 = working copy on the VPS, $2 = the commit (default: this checkout's)
  echo "set -e; mkdir -p $(dirname "$1"); [ -d $1/.git ] || git clone --quiet /srv/git/hitclubgo88.git $1; cd $1;" \
       "git fetch --quiet --prune origin '+refs/heads/*:refs/remotes/origin/*';" \
       "git checkout --quiet --force --detach ${2:-$sha};"
}

case "${1:-}" in
  # This repository is the Hitclub/Go88 line (the owner, 2026-12-16): its stacks are the portals' alone (portal <portal> …, below).
  # Every command that drives Sunwin's stack — its production (/opt/platform, /srv/client) or its staging — is Sunwin's repository's.
  stage | stage-down | load | load-self-test | taixiu-server-self-test | migrator-drill | switch-drill | deploy | rollback | switch | ps \
    | client | client-stage | client-rollback | client-status)
    echo "$1 refused: tools/vps.sh $1 drives Sunwin's stack; this is the Hitclub/Go88 repository (tools/vps.sh portal <hitclub|go88> …)" >&2
    exit 1
    ;;
  test)
    slot="$(slot_of "${2:-}")" || exit 2
    push_run_ref "ci/$slot"
    ssh varder4-deploy "$(slot_lock "ci/.lock-$slot") $(checkout "/home/deploy/ci/$slot") $prune_run_refs CI_SLOT=$slot bash deploy/scripts/ci.sh"
    ;;
  stage|stage-down)
    # Its own checkout and branch: a staging run never moves the deploy checkout or a CI slot.
    if [ "$1" = stage ]; then
      shift
      for argument in "$@"; do
        # Words stage.sh knows, and nothing a shell would read as more than a word: the line is sent as it is.
        [[ "$argument" =~ ^(--keep|--self-test|--taixiu-self-test|--client|[0-9a-f]{16}|--upgrade-from|production|[0-9a-f]{40}|--suites|--continue|--tables|[a-z0-9-]+(,[a-z0-9-]+)*)$ ]] || { echo "usage: tools/vps.sh stage [--keep] [--client <release id>] [--upgrade-from <commit>|production] [--self-test] [--taixiu-self-test] [--suites <a,b,...>] [--continue] [--tables]" >&2; exit 2; }
      done
      run="bash deploy/scripts/stage.sh $*"
    else
      run="bash deploy/scripts/stage.sh --down"
    fi
    push_run_ref staged
    ssh varder4-deploy "$staging_lock $(checkout /home/deploy/stage) $staging_clean $prune_run_refs $run"
    ;;
  load | load-self-test | taixiu-server-self-test | migrator-drill | switch-drill)
    script="deploy/scripts/$1.sh"
    shift
    run="bash $script"
    # Only when there are arguments: printf prints its format once with none at all, and the script would be handed one —
    # the empty word (taixiu-server-self-test with no names: "no mutation ''").
    if [ $# -gt 0 ]; then run="$run$(printf ' %q' "$@")"; fi
    push_run_ref staged
    ssh varder4-deploy "$staging_lock $(checkout /home/deploy/stage) $staging_clean $prune_run_refs $run"
    ;;
  deploy | rollback)
    lab=""
    if [ "$1" = deploy ] && [ "${2:-}" = --without-staging ] && [ $# -eq 2 ]; then
      lab="export GATE_WITHOUT_STAGING=1;"
      echo "deploy WITHOUT staging: the owner's lab policy (CI is still asked)" >&2
    elif [ "$1" = deploy ] && [ "${2:-}" = --without-staging ] && [ "${3:-}" = --without-ci ] && [ $# -eq 3 ]; then
      # Small changes only (owner, 2026-10-13): a change of the core logic runs CI first.
      lab="export GATE_WITHOUT_STAGING=1 GATE_WITHOUT_CI=1;"
      echo "deploy WITHOUT staging and WITHOUT CI: the owner's lab policy for small changes" >&2
    elif [ "$1" = deploy ] && [ $# -gt 1 ]; then
      echo "usage: tools/vps.sh deploy [--without-staging [--without-ci]]" >&2
      exit 2
    fi
    if [ "$1" = deploy ]; then
      if [ "$(git rev-parse --abbrev-ref HEAD)" != "main" ]; then
        echo "deploy only from main" >&2
        exit 1
      fi
      target="$sha"
    else
      # Back to a commit main has been through: it is on the VPS already, and nothing is pushed.
      [ $# -eq 2 ] || { echo "usage: tools/vps.sh rollback <commit of main>" >&2; exit 2; }
      if ! target="$(git rev-parse --verify --quiet "$2^{commit}")"; then
        echo "rollback: no commit $2" >&2
        exit 2
      fi
      if ! git merge-base --is-ancestor "$target" main; then
        echo "rollback: $target is not on main: only a commit main has been through goes back to production" >&2
        exit 2
      fi
      # Its deploy.sh runs: one older than the gamehost's colours ran the gamehost as one service beside the two colours of
      # the running stack (review P4.6 round 2).
      if ! git cat-file -e "$target:deploy/scripts/gamehost.sh" 2> /dev/null; then
        echo "rollback: $target predates the gamehost's colours (deploy/scripts/gamehost.sh): its deploy cannot run on this stack" >&2
        exit 2
      fi
    fi
    gate="$target"
    if [ "$1" = rollback ]; then
      # A commit from before CI recorded its results (deploy/scripts/ci-record.py) cannot have one: the gate is told, and
      # asks the rest of it. A deploy is never such a commit: it is this checkout's.
      if ! git cat-file -e "$target:deploy/scripts/ci-record.py" 2> /dev/null; then
        gate="$gate --before-ci-records"
      fi
      # The migrations it knows, as __EFMigrationsHistory names them: the gate refuses a database ahead of them.
      gate="$gate --knows $(git ls-tree --name-only "$target" backend/src/Platform.Infrastructure/Persistence/Migrations/ \
        | sed -n 's#^.*/\([0-9]\{14\}_[A-Za-z0-9]*\)\.cs$#\1#p' | tr '\n' ' ')"
    fi
    # The gate (deploy/scripts/stage-gate.sh, this checkout's) is checked BEFORE anything moves on the VPS, then again
    # under the production lock before the deploy checkout moves. A refused deploy must leave the deploy checkout where it
    # was: running containers bind-mount files from it (the Caddyfile), and a restart would read files of a commit that
    # never deployed — e.g. a Caddyfile that needs PLATFORM_SITE_HOST, in a Caddy container created without it: site down.
    # deploy.sh checks once more, with the gate of the commit it deploys.
    if ! ssh varder4-deploy "$lab bash -s -- $gate" < deploy/scripts/stage-gate.sh; then
      exit 1
    fi
    if [ "$1" = deploy ]; then
      git push --quiet vps "HEAD:refs/heads/main"
    fi
    # stdin carries the gate's script to `bash -s`; nothing after it reads stdin. Then production's copies of its records go
    # back where every reader looks — deploy.sh runs the target's own gate and image pruning (review P4.6 rounds 6 and 7).
    ssh varder4-deploy "$lab $production_lock $backup_lock bash -s -- $gate;
      $(cat deploy/scripts/production-record.sh)
      restore_production_records || { echo 'cannot put back the staging records production keeps' >&2; exit 1; };
      $(production_record "unknown $target") $(checkout /opt/platform "$target")" \
      "bash deploy/scripts/deploy.sh; $(production_record "$target")" < deploy/scripts/stage-gate.sh
    # Verify from OUTSIDE the VPS, through Caddy and TLS, that the public site runs what was deployed: the api's image is
    # tagged by content (tools/service_tags.py), with the last commit that touched its inputs — of the deployed commit.
    if [ "$target" = "$sha" ]; then
      api_tag="$(python tools/service_tags.py | sed -n 's/^API_TAG=//p')"
    else
      # The target's own service_tags.py: its images were tagged by the algorithm of the commit that built them, not this
      # checkout's. The worktree goes whatever happens (review P4.6 round 2: a failure left it behind).
      tree="$(mktemp -d)"
      trap 'git worktree remove --force "$tree" 2> /dev/null || true' EXIT
      git worktree add --quiet --detach "$tree" "$target"
      api_tag="$(python "$tree/tools/service_tags.py" --repo "$tree" | sed -n 's/^API_TAG=//p')"
    fi
    live="$(curl -fsS https://varder4.online/health/version \
      | python -c 'import json, sys; print(json.load(sys.stdin)["revision"])')"
    if [ "$live" != "$api_tag" ]; then
      echo "FAIL: https://varder4.online's api runs revision $live, the deployed commit's api is $api_tag" >&2
      exit 1
    fi
    echo "live api revision = $api_tag (commit $target)"
    ;;
  switch)
    # This checkout's switch.sh, piped: the deploy checkout's may predate it.
    ssh varder4-deploy "$production_lock cd /opt/platform; bash -s" < deploy/scripts/switch.sh
    ;;
  ps)
    ssh varder4-deploy "cd /opt/platform && bash deploy/scripts/gamehost.sh status platform \$HOME/deploy-state/platform-gamehost.env &&" \
      "docker ps -a --filter label=com.docker.compose.project=platform --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}'"
    ;;
  portal)
    # A portal's stack (deploy/scripts/portal.sh): its own checkout, ref family and lock on the VPS — never production's (/opt/platform,
    # production.lock), whose stack it never touches. init and deploy act on THIS commit; ps moves nothing: the door mounts its Caddyfile
    # from the checkout, which a deploy alone may move.
    if [ $# -ge 3 ] && [[ "$2" =~ ^[a-z][a-z0-9]{1,31}$ ]] && [[ "$3" =~ ^client(-rollback|-status)?$ ]]; then
      # The portal's client: its own store, no gate. The server half is this commit's tools/client_release.py (hence the clean tree),
      # which refuses Sunwin's names and binds the store to the portal.
      case "$3" in
        client) python tools/client_release.py publish --portal "$2" "${@:4}" ;;
        client-rollback) python tools/client_release.py rollback --portal "$2" "${@:4}" ;;
        client-status) python tools/client_release.py status --portal "$2" "${@:4}" ;;
      esac
      exit $?
    fi
    if [ $# -ne 3 ] || ! [[ "$2" =~ ^[a-z][a-z0-9]{1,31}$ ]] || ! [[ "$3" =~ ^(init|deploy|ps)$ ]]; then
      echo "usage: tools/vps.sh portal <portal> init|deploy|ps|client|client-rollback|client-status" >&2
      exit 2
    fi
    if [ "$3" = ps ]; then
      ssh varder4-deploy "cd /home/deploy/portals/$2/repo && bash deploy/scripts/portal.sh ps $2"
    else
      push_run_ref "portal/$2"
      ssh varder4-deploy "$(slot_lock "portals/.lock-$2") $(checkout "/home/deploy/portals/$2/repo") $prune_run_refs bash deploy/scripts/portal.sh $3 $2"
    fi
    ;;
  client)
    # The server half of the tool is this commit's tools/client_release.py, piped over ssh (hence the clean tree).
    python tools/client_release.py publish --build "${2:-C:/SourceCode/Client/build/web-mobile}" "${@:3}"
    ;;
  client-stage)
    python tools/client_release.py stage --build "${2:-C:/SourceCode/Client/build/web-mobile}"
    ;;
  client-rollback)
    python tools/client_release.py rollback
    ;;
  client-status)
    python tools/client_release.py status
    ;;
  e2e|e2e-self-test|e2e-login|e2e-login-self-test|e2e-taixiu|e2e-tienlen)
    # Same transport as `test`, with its own refs, lock and checkout per slot, so it never races a CI run.
    slot="$(slot_of "${SLOT:-}")" || exit 2
    if [ "$1" = e2e ] || [ "$1" = e2e-login ] || [ "$1" = e2e-login-self-test ] || [ "$1" = e2e-taixiu ] || [ "$1" = e2e-tienlen ]; then
      base="${2:-https://varder4.online/}"
      if ! [[ "$base" =~ ^https?://[^/@[:space:]]+(/[^[:space:]]*)?$ ]]; then
        echo "base url must look like https://host/ (no credentials, no spaces)" >&2
        exit 2
      fi
      case "$1" in
        e2e) run="bash e2e/run.sh boot-to-login $(printf '%q' "$base")" ;;
        e2e-login)
          codec="${3:-msgpack}"
          [ "$codec" = msgpack ] || [ "$codec" = json ] || { echo "codec must be msgpack or json" >&2; exit 2; }
          run="bash e2e/run.sh login-flow $(printf '%q' "$base") $codec" ;;
        e2e-login-self-test) run="bash e2e/run.sh login-self-test $(printf '%q' "$base")" ;;
        e2e-tienlen)
          codec="${3:-msgpack}"
          [ "$codec" = msgpack ] || [ "$codec" = json ] || { echo "codec must be msgpack or json" >&2; exit 2; }
          run="bash e2e/run.sh tienlen-flow $(printf '%q' "$base") $codec wire rounds" ;;
        e2e-taixiu)
          codec="${3:-msgpack}"
          [ "$codec" = msgpack ] || [ "$codec" = json ] || { echo "codec must be msgpack or json" >&2; exit 2; }
          # shared: the base url is a site real players are on (staging has no address out here) — the run asserts its own
          # positions only, marks its players as test accounts and leaves no chat line (review P5.6, C-10).
          run="bash e2e/run.sh taixiu-flow $(printf '%q' "$base") $codec shared" ;;
      esac
    else
      shift
      run="bash e2e/run.sh self-test"
      if [ $# -gt 0 ]; then run="$run$(printf ' %q' "$@")"; fi
    fi
    push_run_ref "e2e/$slot"
    ssh varder4-deploy "$(slot_lock "e2e/.lock-$slot") $(checkout "/home/deploy/e2e/$slot") $prune_run_refs $run"
    ;;
  *)
    echo "usage: tools/vps.sh test [slot] | stage [--keep] [--client <id>] [--upgrade-from <commit>|production] [--self-test] [--taixiu-self-test] [--suites <a,b,...>] [--continue] [--tables] | stage-down | load --steps ... | taixiu-server-self-test [name...] | migrator-drill [--old-order] | switch-drill [--self-test] | deploy [--without-staging [--without-ci]] | rollback <commit> | ps | portal <portal> init|deploy|ps|client|client-rollback|client-status | switch | client [build-dir] | client-rollback | client-status | e2e [base-url] | e2e-self-test [case...] | e2e-login [base-url] [msgpack|json] | e2e-login-self-test [base-url] | e2e-taixiu [base-url] [msgpack|json] | e2e-tienlen [base-url] [msgpack|json]" >&2
    exit 2
    ;;
esac
