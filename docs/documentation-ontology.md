---
id: documentation-ontology
title: The documentation ontology
doc-type: reference
status: current
component: DocGraph
owner: dpalfery
last-reviewed: 2026-12-06
decided-by:
  - adr/0010-keywords-prefix-coverage-and-oov-idf
lead: frontmatter
sections:
  frontmatter:
    keywords:
      - frontmatter keys
  rules-and-standards:
    keywords:
      - rule or standard
      - placement test
      - rules folder
---

# The documentation ontology

The ontology is the opinion at the centre of Kyber-Weave. It says that a repository's
documentation is not a folder of Markdown but a **typed, owned, cross-referenced corpus**
— and that the difference is enforceable.

Everything else in [DocGraph](docgraph/architecture.md) follows from this file: the
conformance gates check documents against it, and the retrieval ranking reads the identity
it declares.

## Frontmatter

Every governed document opens with a YAML frontmatter block. Keys are hyphenated and bind
to the parser by name; unknown keys are ignored, so adding your own metadata never breaks
parsing.

```yaml
---
id: docgraph/architecture
title: DocGraph architecture
doc-type: architecture
status: current
component: DocGraph
source-root: src/KyberWeave.Application/Docs
owner: dpalfery
last-reviewed: 2026-08-01
code-refs:
  - DocumentIndex
  - DocumentCorpus
---
```

| Key | Meaning |
|---|---|
| `id` | Permanent, unique slug. Other documents reference this, never the file path. |
| `title` | Human title. Distinct from the H1 only when the H1 needs to be shorter. |
| `doc-type` | One of the closed set below. Decides which other keys are required. |
| `status` | Currency of the document, from the closed set below. |
| `component` | The unit of the system this document covers. Must exist in [catalog.md](catalog.md). |
| `source-root` | Repository-relative path to that component's source. Must exist on disk. |
| `technology` | The stack a coding standard, rule or skill governs. Declared in configuration, and equal to the folder the document sits in. Rejected on any other doc-type. |
| `role` | The role a standard, rule or skill governs (`conductor`, `architect`, `reviewer`, `devops`). Declared in `ontology.roles`, and equal to the folder the document sits in. Rejected on any other doc-type. |
| `builds-on` | The one declared technology this standard builds on. A task in this technology also receives the parent's rules and skills. One level only. |
| `owner` | Who answers for it. Must exist in [catalog.md](catalog.md). |
| `last-reviewed` | ISO `yyyy-MM-dd`. Any other format is an error, not a warning. |
| `keywords` | Domain synonyms, acronyms, or search aliases that route natural-language and specialized queries to this document. Optional. `aliases` is accepted as an internal synonym for the same list; retrieval reads the unified `Keywords` view. Empty items fail `KW-DOC-SPEC-002`. |
| `lead` | Optional section slug naming the leaf `docs_answer_question_from_repo_documentation` returns when the query is an exact document `id`. Defaults to the preamble (`#`). Slugs match GitHub heading fragments for each `##` heading. |
| `sections` | Optional map from section slug to per-section `keywords` and `code-refs`. Use `"#":` for the preamble (text before the first `##`). Those lists roll up to the document for ranking and `docs_find_documents_citing_code_symbol`; empty items in a section list fail `KW-DOC-SPEC-002`, and section `code-refs` are checked by `KW-DOC-DRIFT-001` like document-level entries. |
| `code-refs` | Symbols this document formally claims to describe. Resolved against the code graph. |
| `api-endpoints` | Exact route strings, e.g. `GET /api/me/usage`. Resolved against the code graph. |
| `decided-by` | Ids of the ADRs that decided this document's content. |
| `supersedes` | Ids of documents this one replaces. |

## Closed vocabularies

`doc-type` and `status` are **closed sets**. A value outside them is an error, because an
open vocabulary is not a vocabulary — it is a text field that drifts until two documents
of the same kind carry different labels and neither can be found by the other's name.

**Doc types** — `architecture`, `onboarding`, `requirements`, `adr`, `plan`, `spec`, `todo`,
`runbook`, `reference`, `rule`, `governance`, `index`, `coding-standard`, `skill`

**Statuses** — `current`, `draft`, `needs-review`, `superseded`

**Technologies** — whatever `ontology.technologies` declares. Empty until a repository says
which stacks it writes code in. That one list creates each standard's folder, publishes its
property in the [configuration registry](../AGENTS.md), and legalizes the value here, so the
three cannot disagree.

**Roles** — whatever `ontology.roles` declares. Empty until a repository installs a role
folder. A role names the work a folder shapes rather than a stack, and is the second legal
scope for a rules or skills document.

A `coding-standard` is how one technology's code is written *in this repository*; a `rule`
governs every task regardless of language; a `skill` is how to carry out work in one
technology or role. Which statement goes where is [Rules and standards](#rules-and-standards).

Adding a member is a change to the ontology, made in
[`.kyber-weave/kyber-weave.yml`](../.kyber-weave/kyber-weave.yml) — not an authoring
decision made mid-document.

The managed glossary introduced by documentation analysis conforms to this ontology. It
is a `reference` document whose lifecycle uses the existing `needs-review` and `current`
statuses; `proposed`, `approved`, and `rejected` describe sense rows, not document status.
No glossary-specific document type or ontology widening is required.

## Rules and standards

Every instruction a repository gives its agents is either a rule or part of a standard. The two
are read differently, so a statement in the wrong one costs every agent on every task.

| | Rules | Standards |
|---|---|---|
| Applies to | Every task, whatever the technology | Work in one technology (C#, React, SQL, tests) |
| Breaking it | Never acceptable | A review finding, graded against the standard |
| Read | Always: every agent, every dispatch | On demand, by the agent working in that technology, through `docs_get_coding_standard_for_technology` |
| Lives in | The root `AGENTS.md` and the `rules` folder (`<rules-index>`); scoped `AGENTS.md` for a subtree | `<standards-root>/<technology>/<technology>.standards.md` (or a role's or platform's folder), `doc-type: coding-standard` |
| Shape | Few and short; ideally checkable by a gate or the Arbiter, not only by reading | As long as it needs, with examples; has a lifecycle (`status`, `owner`) |

Typical rules cover secrets, what may be committed or pushed, architecture boundaries, scope, and
what needs human approval.

**The placement test.** Does the statement apply to every task, and is breaking it never OK? Yes
means a rule. Anything else goes in a standard.

**One home per statement.** A rule may point to a standard for detail, but the text lives in one
place. The layer boundary is a one-line rule; what goes in which project or folder is in the
language's standard.

## A technology, role or platform folder

A technology, role or platform is one folder under `<standards-root>/`, and the folder holds
everything about it: four files, each named after the folder, so a file opened on its own says
what it is and whose it is.

| File | Doc type | What it is |
|---|---|---|
| `<name>.standards.md` | `coding-standard` | The standard: six headings, in this order — Naming and layout; Coding standards; Testing; Commands; Security and data handling; Done checklist. |
| `<name>.rules.md` | `rule` | Prose rules a model reads. They outrank the standard and are not evaluated by the Arbiter. |
| `<name>.skills.yml` | not governed | The KW skills this technology or role gets: a YAML list of skill names, nothing else (`[]` for none). The skills themselves are in the pool at `<docs-root>/standards/skills/<name>/SKILL.md`, checked by `KW-DOC-SKILL-001` to `-007`, not by the corpus. |
| `<name>.arbiter-rules.yml` | not governed | Machine rules the Arbiter evaluates. YAML, no frontmatter, and a file that declares no rule is valid. |

`shared-rules.md` beside the folders holds the rules that apply to every technology. A standard may
name one parent it `builds-on` (React on TypeScript, Tauri on Rust), and a task in the child then
receives the parent's rules, and the parent's KW skills listed before its own. A folder whose standard is still `README.md` keeps
working for at least two minor releases: every finding the rename would raise is a warning naming
`kyber-weave docs standards migrate`, which clears them in one run, so an un-upgraded host still
runs. A rules file must also carry its `doc-type` and the folder's `technology` (or
`role`) line: the standards lookup matches on both, so a file without them is in no task prompt
even though it is on disk. `KW-DOC-SPEC-015` reports that, and the same migration sets the two
lines while keeping every other line and the body byte for byte. The file names, checks and
migration are in [Coding standards](../standards/README.md) and the
[governance gates](docgraph/governance.md).

**A size budget.** Everything always loaded (the root `AGENTS.md`, the files it tells every agent
to read, and any harness instruction file such as `CLAUDE.md`) should fit in about 3 KB. A rule
set that outgrows it contains standards. The `kw-onboarding` skill's conflict check measures it and
proposes the moves.

## The required-key matrix

Requirements vary by doc-type, because what makes an architecture document complete does
not make a reference document complete.

**Required of every document**: `id`, `title`, `owner`, `last-reviewed`, `doc-type`, `status`

| Doc type | Additionally required |
|---|---|
| `architecture` | `component` |
| `onboarding` | `component`, `source-root` |
| `requirements` | `component` |
| `runbook` | `component` |
| `plan` | `component` |
| `spec` | `component` |
| `todo` | `component` |
| `coding-standard` | `technology` |
| `adr`, `reference`, `rule`, `governance`, `index` | — base keys only |

A standard takes no `component`: one language's standard governs code in every component the
catalog lists, so naming one of them would be a false claim about its reach.

A plan may also carry the optional key `task-file`. `task-file: none` says the plan has no
[task file](ci-pipelines/rule-reference.md#plan-task-files--docs-validate-and-the-docs-mcp-validate-tool),
because the agent that wrote it also implements it. Any other value, or no key, means a task file is
expected once the plan is Ready.

## The pairing invariant

For `architecture` and `runbook` documents, `source-root` and `code-refs` travel together:

- An **architecture** document with a `source-root` must name at least one `code-refs`
  symbol, and one carrying `code-refs` must declare a `source-root`.
- A **runbook** with a `source-root` must name the symbols it operates.

Naming a source root without symbols claims coverage the document does not have. Naming
symbols without a root leaves nothing to check them against. Both halves are what make
drift detection possible at all.

## Identity, not prose

Two rules follow from the ontology being about *declared identity* rather than text:

**Ids are permanent and unique.** Two documents claiming one id is an error naming both
files. Cross-references in `decided-by` and `supersedes` resolve against ids, so a
renamed file breaks nothing and a retired id breaks loudly.

**`code-refs` is a claim of ownership, not a mention.** A document that discusses
`DocumentIndex` in prose has not claimed it. A document listing it in `code-refs` has,
and is answerable for it when the symbol is renamed. That distinction is what makes
[`docs_find_documents_citing_code_symbol`](docgraph/mcp-runbook.md) a reverse lookup rather
than a grep.

## Sections

Retrieval answers at **leaf** granularity, not whole files. Each leaf has a stable id
`{doc-id}#{github-slug}`: the document's permanent `id`, a `#`, and the GitHub slug of its
`##` heading (Markdig auto-identifiers). The preamble — prose before the first `##` — uses
slug `#`, so its leaf id ends with `#` only.

Optional `lead` and `sections` frontmatter attach identity to those slugs without changing
how headings are written in the body. `lead` picks which leaf an exact document-id query
returns; when omitted, the preamble is the lead. `sections` declares `keywords` and
`code-refs` per slug; they merge into the document's keyword and code-ref views so document
ranking and drift checks stay unified.

| Rule | Fires when |
|---|---|
| `KW-DOC-SPEC-008` | `lead` or a `sections` key names a slug that does not exist in the document (hint: nearest slug) |
| `KW-DOC-SPEC-009` | The body of the declared `lead` leaf exceeds the 24,000-character `docs_answer_question_from_repo_documentation` answer ceiling |
| `KW-DOC-SPEC-010` | A section `keywords` entry shares no words with that section's headings or text (warning) |
| `KW-DOC-LINK-001` | A Markdown link `#fragment` does not match any heading slug in the target (hint: nearest slug) |

`KW-DOC-SPEC-002` also applies to empty or whitespace-only entries in section keyword and
code-ref lists. `KW-DOC-DRIFT-001` also applies to symbols listed under `sections`.

See [ADR 0046](adr/0046-docs-explore-section-answer.md) for how
`docs_answer_question_from_repo_documentation` selects one leaf, reports confidence, and caps
returned prose.

## Verifying the shipped content

The ontology is a claim about the content this repository ships, so it is checked. Content tests in
[`tests/KyberWeave.Content.Tests`](../tests/KyberWeave.Content.Tests/AGENTS.md) read the shipped
agents, skills, standards, documents and workflows through the read-only corpus seam
(`ICorpusSource`) and check declared identity, structure and protocol tokens. They write nothing and
start no program, so they run with the unit projects. They do not pin prose wording
([ADR 0073](adr/0073-prose-rules-are-graded-by-meaning-not-pinned-by-phrase.md)).

A test of how *product code* handles a document is not a content test: it uses fixture content in
memory and lives in the unit project of that code.

## Configuring the ontology

Every value above is a default, overridable per host in
[`.kyber-weave/kyber-weave.yml`](../.kyber-weave/kyber-weave.yml). This repository
overrides exactly two of them. See [configuration.md](configuration.md) for the full
surface.

## In a host repository

`kyber-weave docs init` writes a copy of this reference to
`<docs-root>/documentation-ontology.md`, which is the path every `KW-DOC-SPEC-001`
diagnostic names. See [adoption](docgraph/onboarding.md).

## Related

- [Retrieval and ranking](docgraph/retrieval.md) — how identity, keywords, and BM25 combine
- [ADR 0010](adr/0010-keywords-prefix-coverage-and-oov-idf.md) — keywords, prefix coverage, OOV IDF
- [DocGraph architecture](docgraph/architecture.md) — how the corpus becomes a graph
- [Documentation analysis and review](docgraph/analysis.md) — how claims and terminology are compared
- [Documentation governance](docgraph/governance.md) — the gates that enforce this file
- [Component and owner catalog](catalog.md) — the vocabulary this file defers to
