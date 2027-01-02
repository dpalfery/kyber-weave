---
id: adr/0103-kyberdash-looks-up-a-context-size-last-in-a-public-model-list
title: KyberDash looks a context size up in a public model list, last, and only where the tool's service is known
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2027-01-01
component: KyberDash
decided-by: []
supersedes: []
code-refs:
  - SessionContextWindows
  - ModelWindowLookup
  - ModelWindowList
  - IModelWindowSource
  - IModelWindowRepository
  - ModelWindowService
---

# ADR 0103: KyberDash looks a context size up in a public model list, last, and only where the tool's service is known

## Status

Accepted, 2027-01-01. It replaces decision 4 of [ADR 0030](0030-kyberdash-declared-context-window-provenance.md)
(there is no model catalog) and the order of sizes in its decision 6. It extends
[ADR 0101](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md): the per-turn size stays first.
ADR 0030 stays current for its other decisions, so this record names it here and does not list it in `supersedes`.

## Context

ADR 0030 decided that a size is never looked up from a model name. Its reasons were real: a catalog needs upkeep, and
it cannot know the tier, the variant or the setting a session ran with. Users still asked for one (issues 181 and 203).
The rule did not hold:

- ADR 0030 and a catalog shipped together in pull request 304, and the catalog held two vendors that had been made up.
- The C# rewrite (pull request 612) kept the "Refresh model windows" button and an empty table behind it. The button
  did nothing.
- A turn from a tool that gives no size showed no fullness, and nothing said which models were the cause.

## Decision

1. **The order is reported, declared, looked up, unknown.** A size a tool reports for a turn comes first
   ([ADR 0101](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md)), then a declared one, then a
   size looked up in the public list. With none of them, the size is unknown. Neither the report nor the page shows a
   fullness from the 200,000 default, as ADR 0030 decided and this record keeps.
2. **The list is LiteLLM's public model list, from one fixed address, downloaded only on request.** The operator's
   "Refresh model windows" button, or its route, downloads it. There is no schedule and no automatic download. A
   trimmed copy ships with KyberDash, cut down to the service and the size, so sizes work before the first refresh and
   offline. The newer of the shipped copy and the stored one is used.
3. **The lookup is per service, and never for Copilot.** A model name alone does not say where the model ran: OpenCode,
   Cursor and Antigravity can reach one model through many services, or run it locally with a smaller size. Only a
   tool whose services are fixed and known is looked up: Claude Code through `anthropic`, Codex through `openai` and
   `chatgpt`, where the size is unknown unless both have the model and agree. Every other tool keeps an unknown size for its models. Copilot reports its own size, and which service
   it uses changes that size, so a listed one would be a guess. A model with no entry, or with entries that
   disagree, is unknown. One of the tool's own services named in front of the model name, such as `openai/` for
   Codex, is dropped and proves nothing; a name with any other service in front matches no entry and is unknown. Names
   match exactly after a fixed normal form; nothing is matched by similarity.
4. **All or nothing for a session.** The list is used only when no turn of the session has a usable reported or
   declared size, and only when it knows every turn that sent input. The store keeps one source for a session, and a
   turn without a size is compared with the session's. Filling some turns would label a looked-up size as reported, or
   compare one model with the size of another. Turns of one session may still have different looked-up sizes.
5. **Fullness divides by the largest input the list allows.** The list gives a largest input (`max_input_tokens`) and a total window. The
   fullness numerator counts input tokens only, so the largest input is the limit that matches it.
6. **A looked-up size is labelled, and its fullness and warning are marked.** Fullness from it is `derived`, never
   `measured`. The compaction warning from it is `inferred`, and its text says the size was looked up. The stored
   source is `catalog`, and people see "looked up". This follows ADR 0030 decisions 3 and 5.
7. **A refused download leaves the stored list as it was.** The document is refused as a whole when it is not a JSON
   object, or holds fewer than 1,000 or more than 50,000 usable sizes, so an empty but valid file cannot wipe the
   list and a made-up one cannot flood the store. A size over 100,000,000 is not usable. A download that
   cannot be reached, takes too long, is too large or is not a usable list changes nothing stored. The operator is
   told one of a fixed set of reasons, never text from the remote side.
8. **A refresh recalculates what it changed, and only that.** Sessions that used a model whose looked-up size changed
   are rebuilt. They are chosen, queued and rebuilt while no other projection runs, so telemetry can keep arriving and
   a refresh that stops part-way leaves them for the next pass. The answer says how many could not be rebuilt.
   When a size changed, the refresh runs a normal maintenance pass: besides those sessions it reads the outline of
   every stored session and recalculates all totals, so its time also grows with the store.
   Sessions stored before this change stay unknown until
   they get new records or a refresh changes their size.

## Objections from ADR 0030, answered

- **"It needs maintaining."** It does, by the public, not by this repository. The operator pulls a new copy on
  request. The shipped copy is a file in this repository and is replaced by hand.
- **"The list is edited by the public, so a size can be wrong."** True, and it is why the size comes last, is never
  shown as measured and is marked `inferred` in a warning. A wrong size gives a wrong percentage, and the label says
  where it came from.
- **"It cannot know what the session ran with."** Still true. A looked-up size is the most the service accepts for the
  model. It is not proof of what the tool was set to use: a setting, a tier or a local load can make the real size
  smaller. The session can therefore be fuller than shown, never emptier, as long as the list is right.
  Codex shows how far apart the two can be: on 2027-01-01 it reported 258,400 or 475,000 for models the list gives
  922,000. Codex reports its size on every turn seen so far, so the list is not used for those turns. This is why decisions 3 and 4 refuse every case
  where the service or the model is not certain, and why a tool's own size always wins.

## Alternatives rejected

- **Keep ADR 0030's rule.** The button does nothing and most sessions show no fullness.
- **A schedule, or a download at start.** The operator asked for a request, and a network call nobody started is a
  surprise.
- **Accept a model when every service in the list agrees, or read the service from a prefix in the name.** A tool
  that can reach any service, or a local model, is then guessed at.
- **Fill single turns of a session.** See decision 4.
- **Divide by the total window.** The numerator has input tokens only.
- **A new stored value for "looked up" basis.** The stored basis allows `measured` and `derived`, and `derived` also
  covers locally counted text. The harness answer counts its looked-up sessions instead.

## Consequences

- A Claude Code or Codex session with no reported and no declared size gets a fullness, labelled "looked up", when the
  list gives a size for every model it used (decisions 3 and 4). When the list does not, it stays unknown.
- A refresh that is refused, or whose download fails, says why and leaves everything as it was. If the store fails
  later in the refresh, the new list can already be stored, and the next pass rebuilds the sessions it changes.
- A local model, or one reached through a router, stays unknown. The maintenance panel lists the models that have no
  known size.
- The refresh route refuses a request that carries an `Origin` header, as every route that changes something does.
  A browser adds that header to every `POST`, so the button on the dashboard page is refused and the page says so. The
  route works for a local program such as `curl`. Whether the server may accept its own page is not decided here.
- A session whose captured text was deleted and that gets no new records is not rebuilt by a refresh, so its size
  stays as it was until it does. A session whose id two tools use is not rebuilt either. The refresh counts both as not
  rebuilt.

## Related

- [ADR 0030](0030-kyberdash-declared-context-window-provenance.md): the provenance and the order this record changes
- [ADR 0101](0101-kyberdash-stores-the-context-size-each-tool-reports-per-turn.md): the per-turn reported size
- [KyberDash architecture](../dash/architecture.md#context-size-per-turn): where the lookup sits and what the routes answer
- [Runbook](../dash/runbook.md#status-and-maintenance-panels): what the operator sees, and the `curl` command
