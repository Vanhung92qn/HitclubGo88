# Sourced, never run: exports the image tag of every service for this checkout, by content (tools/service_tags.py,
# docs/THIET-KE-P4.md §4.7.3) — API_TAG, GAMEHOST_TAG, MIGRATOR_TAG, WORKER_TAG, LOADGEN_TAG — and the tags the gamehost
# colours run, from the stack's colour state (gamehost.sh env) — GAMEHOST_BLUE_TAG and GAMEHOST_GREEN_TAG, GAMEHOST_TAG
# for a colour that never ran. Every compose command renders the whole file, both colours included, so both must be
# set; and set to what runs, so that a compose command that did touch a colour would not recreate it.
# Usage (from the checkout's root, under set -e): source deploy/scripts/tags.sh <project> <gamehost state file>
# Assignments, then eval: a failure inside $(…) given straight to eval would be lost.
service_tags="$(python3 tools/service_tags.py)"
eval "$service_tags"
export API_TAG GAMEHOST_TAG MIGRATOR_TAG WORKER_TAG ADMIN_TAG LOADGEN_TAG
colour_tags="$(bash deploy/scripts/gamehost.sh env "$1" "$2")"
eval "$colour_tags"
export GAMEHOST_BLUE_TAG="${GAMEHOST_BLUE_TAG:-$GAMEHOST_TAG}" GAMEHOST_GREEN_TAG="${GAMEHOST_GREEN_TAG:-$GAMEHOST_TAG}"
unset service_tags colour_tags GAMEHOST_ACTIVE
