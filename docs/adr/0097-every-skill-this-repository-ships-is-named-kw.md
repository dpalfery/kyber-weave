---
id: adr/0097-every-skill-this-repository-ships-is-named-kw
title: Every skill this repository ships or uses is named kw-<what it does>
doc-type: adr
status: current
owner: dpalfery
last-reviewed: 2026-12-30
component: KyberSquad
decided-by: []
code-refs:
  - KwSkillNames
  - KwSkillCatalog
  - SquadRetiredSkills
---

# ADR 0097: Every skill this repository ships or uses is named kw-<what it does>

## Status

Accepted, 2026-12-27. The rule binds new skills now. The skills that predate it are renamed, merged or retired in
later pull requests; until then `SkillNamingTests` lists each one, and that list only shrinks.

Amended 2026-12-30: thirteen skills were renamed, without merging or retiring any: `kw-app-docs-standard`,
`kw-architecture-decision-record`, `kw-cli`, `kw-codegraph`, `kw-create-pull-request`, `kw-docs-authoring`,
`kw-docs-integrity-review`, `kw-docs-onboarding`, `kw-model-profile`, `kw-review-council`, `kw-security-review`,
`kw-setup-dev-environment` and `kw-spec-conductor`.

Amended 2026-12-30: the nine on-demand skills Kyber-Weave shipped are withdrawn. Their guidance moved into the
standard templates, and this repository keeps them, unchanged but for the name, as `dp-` skills in
`docs/standards/skills` for its own use. Points 1 and 6 say so.

## Context

A lead agent picks one skill from the user's prompt, using only each skill's name and description. Squad installs 28
skills into every harness, with about 11,000 characters of descriptions. Several overlap, some share a name with an
agent, an MCP server or a harness's own command, and no written rule said how to name one. Overlap makes the agent
pick wrongly, and every description costs context in every session.

There are two kinds of skill. A **listed skill** is installed into the harness, which always shows its name and
description. An **on-demand skill** is attached to a coding standard or role and loaded by name through the kw-docs
`load_skill` tool ([ADR 0093](0093-kw-skills-load-on-demand-through-kw-docs.md), which calls it a "KW skill"). Once
every skill starts with `kw-`, that older term no longer tells the two apart, so new text says "on-demand skill".

## Decision

1. **The name is `kw-<what it does>`, and the folder has the same name.** This covers every skill the repository ships
   or uses: `products/kyber-squad/skills`, `.apm/skills`, `products/kyber-squad/standards/skills`,
   `docs/standards/skills` and `.claude/skills`. A skill in one of the last two roots that is kept for this
   repository's own use and not shipped, such as a withdrawn one, may be named `dp-<what it does>` instead, so its
   name says it does not ship.
2. **No skill has the name of an agent or an MCP server.** The servers are `kw-docs`, `kw-dash` and `kw-arbiter`.
   Existing agents keep their names.
3. **The description says when to use the skill, in at most 350 characters.**
4. **Other people's repositories are not bound.** A skill in a user's own repository may have any valid name.
5. **A listed skill gets no alias when it is renamed.** An alias would put both names in the list, which is the problem
   being fixed. Release notes and `squad doctor` name the replacement.
6. **A withdrawn on-demand skill is a warning, not an alias.** Users' own `<scope>.skills.yml` files hold the old
   names. `KwSkillNames.Withdrawn` lists them, and `docs validate` reports one that neither pool has as the warning
   `KW-DOC-SKILL-008`, which says the standard template states the guidance. A repository skill with the name wins.
7. **An update leaves no empty skill folder behind.** `squad update` and `squad uninstall` delete each folder they
   empty inside `skills/<name>`. A folder that still holds a file stays.

`SkillNamingTests` checks points 1 to 3, except whether a description says when to use the skill. A reviewer checks that.

## Alternatives Considered

- **Prefix only the skills whose names clash.** Rejected: a reader could not tell from a name whether a skill is ours,
  and each new harness command could cause another clash.
- **Rename everything first, then merge.** Rejected: it renames skills that are about to be merged or removed, and
  forces every open change to a skill to rebase onto moved files.
- **Make `docs validate` enforce the prefix.** Rejected: it runs in users' repositories, which the rule does not bind.

## Consequences

- A new skill with a wrong name fails the content tests.
- A pull request that renames, trims or removes a listed old skill also deletes its line from `SkillNamingTests`.
- `product-owner` and `bug-crusher` stop sharing a name between agent and skill once their skills are renamed. The
  shared-name mechanism of [ADR 0036](0036-primary-agent-canonical-skill-entry-point.md) then has no members.
- Dashboard usage history keeps the old names, so a renamed skill's chart splits at the rename.
