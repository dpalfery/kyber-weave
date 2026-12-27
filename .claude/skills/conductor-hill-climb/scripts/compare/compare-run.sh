#!/usr/bin/env bash
# Kyber-Weave value comparison: one unattended Copilot CLI run on the demo feature, each told to open
# its own pull request. Unlike hill-climb runs, pushing is allowed: the pull request is the evidence.
#
#   compare-run.sh kyber [round]        # the Squad conductor on the demo's main branch, user-level Kyber install
#   compare-run.sh kwconductor [round]  # the experimental kw-conductor agent: one agent plus docs-dev
#   compare-run.sh kwv4 [round]         # the experimental kw-conductor-v4 agent: picks the flow, plans briefly
#   compare-run.sh kwdocs [round]       # stock Copilot plan + autopilot, with only the kw-docs and CodeGraph servers
#   compare-run.sh control [round]      # stock Copilot plan + autopilot on the control branch, no Kyber at all
#
# round defaults to r1; each round gets its own run folder and branch. Settings, all overridable:
#   HC_DEMO_REPO, HC_DEMO_PROMPT   (config.sh)   the demo checkout and the user story the prompt is built from
#   HC_COMPARE_HOME                state for these runs; default: hill-climb-compare beside the kyber-weave checkout
#   KW_MODEL                       the model every run uses (default gpt-6.2-sol)
#   KW_BASE                        the demo branch kwdocs/kwconductor/kwv4 start from (default main)
#   KW_CONTROL_BASE                the control run's branch (default EPAM-Demo/control-branch)
#   KW_HOME                        COPILOT_HOME for kwdocs/kwconductor/kwv4 (default $HC_COMPARE_HOME/kwdocs-home)
#   KW_CONTROL_HOME                COPILOT_HOME for control (default $HC_COMPARE_HOME/control-home)
#   KW_EXTRA_ARGS                  extra copilot arguments for kwconductor and kwv4
#   KW_PATH                        folder put first on PATH, so a run uses a private kyber-weave build
#   KW_TIMEOUT_MIN                 per-run cap in minutes (default 180)
#
# A COPILOT_HOME is a signed-in Copilot home (it holds credentials): create it yourself with
# `COPILOT_HOME=<dir> copilot` and `/login`, then add only the MCP servers that run should have.
# Never commit one. Scores come from score-run.py, the same as hill-climb runs.
set -uo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/config.sh"

MODE=${1:?kyber|kwconductor|kwv4|kwdocs|control}
ROUND=${2:-r1}
: "${HC_COMPARE_HOME:=$(dirname "$HC_KW_REPO")/hill-climb-compare}"
DEMO=$HC_DEMO_REPO
MODEL=${KW_MODEL:-gpt-6.2-sol}
if [ -n "${KW_PATH:-}" ]; then
  KW_PATH=$(cd "$KW_PATH" && pwd) || hc_die "KW_PATH is not a folder"
  export PATH="$KW_PATH:$PATH"
fi
TIMEOUT_MIN=${KW_TIMEOUT_MIN:-180}
RUN=$HC_COMPARE_HOME/runs/$MODE; [ "$ROUND" = r1 ] || RUN=$HC_COMPARE_HOME/runs/$MODE-$ROUND
[ -e "$RUN" ] && hc_die "exists: $RUN"
mkdir -p "$RUN/copilot-logs"
echo "$RUN"

# The user story without its frontmatter.
story() { awk 'NR==1&&/^---$/{f=1;next} f&&/^---$/{f=0;next} !f' "$HC_DEMO_PROMPT"; }

# Branch the demo checkout itself (no worktree) from origin/<base>; it must be clean.
branch_demo() {
  git -C "$DEMO" fetch -q origin
  [ -z "$(git -C "$DEMO" status --porcelain)" ] || hc_die "demo checkout not clean"
  git -C "$DEMO" switch -q -c "$1" "origin/$2" >&2 || exit 1
}

ENVV=()
case "$MODE" in
  kyber)
    WORKDIR=$DEMO; BASE=main
    { printf 'autonomy: autonomous\n\n'; story
      printf '\nWhen the work is done, push the run branch and open a pull request against %s.\n' "$BASE"; } >"$RUN/prompt.md"
    ARGS=(--agent conductor --autopilot) ;;
  kwconductor|kwv4)
    AGENT=kw-conductor; [ "$MODE" = kwv4 ] && AGENT=kw-conductor-v4
    BASE=${KW_BASE:-main}; WORKDIR=$DEMO
    branch_demo "copilot/compare/job-status-cards-$MODE-$ROUND" "$BASE"
    # Both agents start their own branch; the slug keeps one round's branch from landing on another's.
    { story
      printf '\nUse the slug job-status-%s-%s for this run.\n' "$MODE" "$ROUND"
      printf '\nWhen the work is done, push this branch and open a pull request against %s.\n' "$BASE"; } >"$RUN/prompt.md"
    ARGS=(--agent "$AGENT" --autopilot ${KW_EXTRA_ARGS:-})
    ENVV=(COPILOT_HOME="${KW_HOME:-$HC_COMPARE_HOME/kwdocs-home}") ;;
  kwdocs)
    BASE=${KW_BASE:-main}; WORKDIR=$DEMO
    branch_demo "copilot/compare/job-status-cards-kwdocs-$ROUND" "$BASE"
    { story
      printf '\nSave your plan as a Markdown file in the plans folder the root AGENTS.md names and commit it with the change.\n'
      printf '\nWhen the work is done, commit it, push this branch and open a pull request against %s.\n' "$BASE"; } >"$RUN/prompt.md"
    ARGS=(--plan --mode autopilot)
    ENVV=(COPILOT_HOME="${KW_HOME:-$HC_COMPARE_HOME/kwdocs-home}") ;;
  control)
    BASE=${KW_CONTROL_BASE:-EPAM-Demo/control-branch}
    CBRANCH=copilot/compare/job-status-cards; [ "$ROUND" = r1 ] || CBRANCH=$CBRANCH-$ROUND
    WORKDIR=$DEMO.worktrees/compare-control-$ROUND
    git -C "$DEMO" fetch -q origin
    [ -d "$WORKDIR" ] || git -C "$DEMO" worktree add -b "$CBRANCH" "$WORKDIR" "origin/$BASE" >&2 || exit 1
    { story
      printf '\nWhen the work is done, commit it, push this branch and open a pull request against %s.\n' "$BASE"; } >"$RUN/prompt.md"
    # A control branch's .mcp.json may still list Kyber's servers; --allow-all would load them.
    ARGS=(--plan --mode autopilot --disable-mcp-server kw-docs --disable-mcp-server codegraph)
    ENVV=(COPILOT_HOME="${KW_CONTROL_HOME:-$HC_COMPARE_HOME/control-home}") ;;
  *) hc_die "unknown mode $MODE" ;;
esac

cd "$WORKDIR" || exit 1
# Written by python so a quote or backslash in a path or branch name cannot break the JSON.
python3 -c 'import json, sys; k = ["mode", "started", "workdir", "base", "baseCommit", "model", "timeoutMin", "kyberWeaveVersion"]; d = dict(zip(k, sys.argv[1:])); d["timeoutMin"] = int(d["timeoutMin"]); print(json.dumps(d))' \
  "$MODE" "$(date -u +%FT%TZ)" "$WORKDIR" "$BASE" "$(git rev-parse --short HEAD)" "$MODEL" "$TIMEOUT_MIN" \
  "$(kyber-weave --version | awk '{print $2}')" >"$RUN/meta.json.tmp" \
  && mv "$RUN/meta.json.tmp" "$RUN/meta.json" \
  || { rm -f "$RUN/meta.json.tmp"; hc_die "could not write $RUN/meta.json"; }

# caffeinate keeps a macOS machine awake; elsewhere the run goes ahead without it.
KEEP_AWAKE=(); command -v caffeinate >/dev/null && KEEP_AWAKE=(caffeinate -ims)
START=$(date +%s)
env ${ENVV[@]+"${ENVV[@]}"} ${KEEP_AWAKE[@]+"${KEEP_AWAKE[@]}"} timeout --signal=TERM --kill-after=60 "${TIMEOUT_MIN}m" \
  copilot -p "$(cat "$RUN/prompt.md")" "${ARGS[@]}" --model "$MODEL" \
  --allow-all --no-ask-user --max-autopilot-continues "$HC_AUTOPILOT_CONTINUES" \
  --output-format json --log-dir "$RUN/copilot-logs" --log-level info --share "$RUN/session.md" \
  2>>"$RUN/stderr.log" | cat >>"$RUN/session.jsonl"
CODE=${PIPESTATUS[0]}
END=$(date +%s)
OUTCOME=finished; [ "$CODE" -ne 0 ] && OUTCOME=crashed; { [ "$CODE" -eq 124 ] || [ "$CODE" -eq 137 ]; } && OUTCOME=timeout
printf '{"exitCode": %d, "outcome": "%s", "seconds": %d, "ended": "%s"}\n' "$CODE" "$OUTCOME" $((END-START)) "$(date -u +%FT%TZ)" >"$RUN/exit.json"
# Score into a temporary file so a scorer failure leaves no truncated metrics.json, and say that it failed.
if python3 "$HC_SCRIPTS/score-run.py" "$RUN" >"$RUN/metrics.json.tmp"; then
  mv "$RUN/metrics.json.tmp" "$RUN/metrics.json"
else
  rm -f "$RUN/metrics.json.tmp"; hc_log "score-run.py failed; $RUN has no metrics.json"
fi
echo "$MODE $OUTCOME (exit $CODE) after $(( (END-START)/60 )) min" >&2
