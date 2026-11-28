#!/usr/bin/env bash
# After a run: save its evidence into the run directory, score it, then put the demo
# back where it started. Only what the run owns is removed: a new worktree under the demo
# repo's .agent_worktrees/, and a new branch that is either checked out in one of those
# worktrees when this script starts or carries the conductor's copilot/ prefix. Every
# other worktree and branch created during the run (by the owner or another session) is
# left alone. Uncommitted work in the canonical checkout is stashed (recoverable), never
# discarded.
#
# Usage: collect-and-reset.sh [run-dir]      # defaults to the newest run
set -euo pipefail
source "$(dirname "$0")/config.sh"
RUN=${1:-$(hc_latest_run)}
[ -d "$RUN" ] && [ -f "$RUN/worktrees.before" ] || hc_die "not a run directory: ${RUN:-none}"
EV="$RUN/evidence"; mkdir -p "$EV"
cd "$HC_DEMO_REPO"
DEFAULT=$(git symbolic-ref --short refs/remotes/origin/HEAD 2>/dev/null | sed 's#^origin/##'); DEFAULT=${DEFAULT:-main}

git worktree list --porcelain | sed -n 's/^worktree //p' | sort >"$RUN/worktrees.after"
git for-each-ref --format='%(refname:short)' refs/heads | sort >"$RUN/branches.after"
NEW_WT=$(comm -13 "$RUN/worktrees.before" "$RUN/worktrees.after")
NEW_BR=$(comm -13 "$RUN/branches.before" "$RUN/branches.after")

# Ownership. Anything new is not automatically ours: the owner and other sessions create
# worktrees and branches while a run is going. A run-owned worktree lives under the demo
# repo's .agent_worktrees/; a run-owned branch is checked out in such a worktree right now,
# or starts with the conductor's copilot/ prefix.
RUN_WT=""
for wt in $NEW_WT; do
    case "$wt" in
        "$HC_DEMO_REPO/.agent_worktrees/"*) RUN_WT="$RUN_WT$wt"$'\n' ;;
    esac
done
RUN_BR=""
for b in $NEW_BR; do
    case "$b" in
        copilot/*) RUN_BR="$RUN_BR$b"$'\n'; continue ;;
    esac
    for wt in $RUN_WT; do
        if [ "$(git -C "$wt" branch --show-current 2>/dev/null)" = "$b" ]; then
            RUN_BR="$RUN_BR$b"$'\n'
            break
        fi
    done
done
: >"$EV/not-run-owned.txt"
for wt in $NEW_WT; do
    if grep -qxF -- "$wt" <<<"$RUN_WT"; then continue; fi
    hc_log "left alone (not created by the run): $wt"
    printf '%s\n' "$wt" >>"$EV/not-run-owned.txt"
done
for b in $NEW_BR; do
    if grep -qxF -- "$b" <<<"$RUN_BR"; then continue; fi
    hc_log "left alone (not created by the run): $b"
    printf '%s\n' "$b" >>"$EV/not-run-owned.txt"
done

# Evidence: commits on every run-owned branch, uncommitted work everywhere the run wrote.
for b in $RUN_BR; do
    f="$EV/branch-${b//\//_}"
    git log --format='%h %s' "origin/$DEFAULT..$b" >"$f.log"
    git diff --stat "origin/$DEFAULT...$b" >"$f.stat"
done
if [ -n "$RUN_BR" ]; then git bundle create "$EV/run-branches.bundle" $RUN_BR "^origin/$DEFAULT" 2>/dev/null || true; fi
for wt in $RUN_WT "$HC_DEMO_REPO"; do
    [ -d "$wt" ] || continue
    s=$(git -C "$wt" status --porcelain)
    if [ -n "$s" ]; then
        echo "$s" >"$EV/uncommitted-$(basename "$wt").status"
        git -C "$wt" diff >"$EV/uncommitted-$(basename "$wt").diff"
    fi
done
git -C "$HC_DEMO_REPO" branch --show-current >"$EV/canonical-branch-at-end"

python3 "$HC_SCRIPTS/score-run.py" "$RUN" >"$RUN/metrics.json" || hc_log "warning: scoring failed; see $RUN/metrics.json"

# Reset. Stop anything still running from a run worktree (dev servers, watchers).
for wt in $RUN_WT; do pkill -f "$wt" 2>/dev/null || true; done
if [ -n "$(git status --porcelain)" ]; then
    git stash push -q -u -m "hill-climb $(basename "$RUN") leftovers" && hc_log "stashed uncommitted changes in the canonical checkout"
fi
[ "$(git branch --show-current)" = "$DEFAULT" ] || git checkout -q "$DEFAULT"
# A run must never commit in the canonical checkout. If it did, keep those commits as evidence and move the
# branch back to where the run found it.
if [ -f "$RUN/canonical-head.before" ]; then
    BEFORE=$(cat "$RUN/canonical-head.before")
    NOW=$(git rev-parse HEAD)
    if [ "$NOW" != "$BEFORE" ] && git merge-base --is-ancestor "$BEFORE" "$NOW"; then
        git bundle create "$EV/canonical-commits.bundle" "$BEFORE..$DEFAULT" 2>/dev/null || true
        git log --format='%h %s' "$BEFORE..$NOW" >"$EV/canonical-commits.log"
        git reset -q --hard "$BEFORE" && hc_log "moved $DEFAULT back from $(git rev-parse --short "$NOW") to $(git rev-parse --short "$BEFORE"): the run committed in the canonical checkout"
    fi
fi
for wt in $RUN_WT; do git worktree remove --force "$wt" && hc_log "removed worktree $wt"; done
git worktree prune
for b in $RUN_BR; do git branch -D -q "$b" && hc_log "deleted branch $b"; done
git fetch -q origin && git merge -q --ff-only "origin/$DEFAULT"
hc_log "demo reset to $DEFAULT at $(git rev-parse --short HEAD); evidence in $EV"
