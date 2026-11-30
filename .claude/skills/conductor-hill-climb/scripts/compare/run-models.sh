#!/usr/bin/env bash
# The same comparison mode on several models, one after another, each in its own round.
#   run-models.sh <mode> <first-round-number> <model> [<model> ...]
#   e.g. run-models.sh kwconductor 17 claude-opus-5.5 claude-sonnet-5.5
# Every compare-run.sh setting (KW_BASE, KW_HOME, ...) passes through from the environment.
set -uo pipefail
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
source "$HERE/../config.sh"
MODE=${1:?mode}; n=${2:?first round number}; shift 2
[ $# -gt 0 ] || hc_die "name at least one model"
for m in "$@"; do
  hc_log "$(date +%H:%M) start r$n $m"
  git -C "$HC_DEMO_REPO" switch -q main
  KW_MODEL=$m "$HERE/compare-run.sh" "$MODE" "r$n"
  hc_log "$(date +%H:%M) end r$n $m exit=$?"
  git -C "$HC_DEMO_REPO" switch -q main || true
  n=$((n+1))
done
