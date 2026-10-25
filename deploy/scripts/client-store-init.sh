#!/usr/bin/env bash
# One-time setup of the client release store, run as root on the VPS: /srv/client owned by deploy.
# tools/client_release.py publishes into it over ssh (as deploy); Caddy mounts it read-only (deploy/compose.yml, which
# refuses to start without it rather than letting Docker create it owned by root).
# Idempotent: re-running only (re)sets owners and modes; it never deletes or moves anything.
# Usage (as root): bash deploy/scripts/client-store-init.sh
set -euo pipefail

DEPLOY_USER="deploy"
STORE="/srv/client"

if [ "$(id -u)" -ne 0 ]; then
  echo "run as root" >&2
  exit 1
fi
id "$DEPLOY_USER" >/dev/null

# Hard links (objects <-> releases) need one filesystem: everything lives under one directory.
install -d -m 0755 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "$STORE" "$STORE/objects" "$STORE/releases" "$STORE/manifests"
install -d -m 0700 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "$STORE/incoming"

# Prove the result instead of trusting the exit codes above.
for directory in "$STORE" "$STORE/objects" "$STORE/releases" "$STORE/manifests" "$STORE/incoming"; do
  owner="$(stat -c %U "$directory")"
  if [ "$owner" != "$DEPLOY_USER" ]; then
    echo "FAIL: $directory is owned by $owner, expected $DEPLOY_USER" >&2
    exit 1
  fi
done
sudo -u "$DEPLOY_USER" test -w "$STORE/objects" || { echo "FAIL: $DEPLOY_USER cannot write $STORE/objects" >&2; exit 1; }
ls -ld "$STORE" "$STORE"/*
echo "client store ready: $STORE (next: tools/vps.sh client from the workstation)"
