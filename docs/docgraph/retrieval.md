---
id: docgraph/retrieval
title: Retrieval and ranking
doc-type: reference
status: current
component: DocGraph
owner: dpalfery
last-reviewed: 2027-01-01
decided-by:
  - adr/0010-keywords-prefix-coverage-and-oov-idf
  - adr/0046-docs-explore-section-answer
sections:
  the-relevance-floor:
    keywords:
      - retrieval scoring
code-refs:
  - DocumentIndex
  - DocumentCorpus
  - TextVectorizer
---

# Retrieval and ranking

Retrieval is the half of [DocGraph](architecture.md) that agents actually consume. Its
design assumption is that **an agent asking a question is not grepping** — it wants the
passage that answers, plus enough signal to know whether to trust it.

## Scoring

Every document is scored on independent identity, title, and body contributions, then scaled by authority:

```
score = exact-identity + partial-identity + (4.0 x title similarity) + body relevance
score = score x authority
```

**`partial-identity` counts only for a document the question already touches.** It is zero
unless `exact-identity`, title similarity or body relevance is already above zero. A shared
prefix ranks the documents a question touches; it never introduces one.

| Contribution | Weight | Fires when |
|---|---|---|
| Exact `id` or path match | 6.0 | the query names the document outright, or contains its repo-relative path, its path under the docs root, or a multi-segment or hyphenated id as a whole token |
| Exact `code-refs` match | 5.0 | the query is a symbol the document claims |
| Exact `api-endpoints` match | 5.0 | the query is a route the document claims |
| Exact `keywords` match | 4.0 | the query equals a declared keyword or alias |
| Partial `id` coverage | up to 4.5 | the query names part of the id slug, each slug word counting by how rarely the corpus uses it |
| Partial `keywords` coverage | up to 4.5 | keyword coverage × 3.0, capped at a 1.5 multiplier |
| Exact `component` match | 3.0 | the query is a component name |
| Partial `component` coverage | up to 2.5 | the query names part of a component |
| Title similarity | up to 4.0 | cosine overlap with the title, ignoring question scaffolding |
| Body relevance | up to 1.0 | BM25 over the prose, squashed to 0..1 |

Frontmatter identity deliberately outranks prose. A document that *formally claims* the
query term is a better answer than one that merely discusses it — and only the ontology
carries that claim, which is the entire reason retrieval is built on it.

Coverage is **weighted by rarity**. Each word of an id, component or keyword counts by its
inverse document frequency over the document bodies, with a floor of 0.15 so a word every
page uses still counts for something. A question about "the arbiter and its rules" therefore
covers most of `kyber-arbiter/architecture` (the word `arbiter` carries it) and little of
`squad/worker-rule-map` (`rule` is a word the whole corpus uses). Counting every word equally
had the generic word win: the arbiter's own architecture, runbook and README lost to a page
about worker rules. The title weight is 4.0 for the same reason: a title is a curated label
for what the page is about, and it was the one identity signal too small to settle a close
call.

Partial identity exists because ids are structured slugs (`docgraph/architecture`,
`context-hygiene/skills`), which makes them the closest thing the corpus has to a
controlled vocabulary. Without it, "DocGraph architecture" returned every architecture
document in the repository: several files sharing one generic word, ranked above the one
actually asked for.

That purpose is ranking, so partial identity is a **re-ranker and not an introducer**. It
ranks the documents the question already touches, and it never introduces one. "Touches"
means one of three things, all of them the document saying or declaring something the
question asks about:

- an exact match on what the document declares outright — its id, path, component,
  keyword, code-ref or endpoint;
- a term the question shares with the document's title;
- an informative term of the question that the document's prose contains.

When none of the three holds, the partial-identity contribution is zero and the document
cannot clear the relevance floor however much of its slug the question appears to cover.

Optional `keywords` (and the internal `aliases` synonym) sit in that same identity layer:
they are claims, not body mentions, which is why an exact keyword match outranks title and
prose.

### Authority

Term statistics measure wordiness, not standing. Asked what frontmatter keys a document
needs, BM25 correctly preferred a plan that says "frontmatter" twenty-five times over the
standard that says it seven times — and answered from a work artifact instead of the rule.

So relevance is scaled by how far a document counts as current guidance:

| | Multiplier |
|---|---|
| `plan`, `spec` | 0.55 |
| `adr` | 0.9 |
| `coding-standard`, `skill` | 0.55 |
| `rule` that names a technology or role | 0.55 |
| `rule` that names no scope (the shared rules file) | 1.0 |
| every other doc type | 1.0 |
| `superseded` | 0.4 |
| `draft`, `needs-review` | 0.85 |
| `current` | 1.0 |

A standard, skills document and scoped rules document rank at 0.55 because a worker
already holds them in its task prompt; letting them outrank the architecture or runbook
that explains the same subject answers from the copy instead of the source. The shared
rules file keeps full weight: it is small, applies everywhere, and is what remains when a
prompt budget cut drops a section.

The two multiply. A superseded plan lands at 0.22 of its raw relevance — present, but
never the first thing an agent reads. A demoted document still wins when it is named
outright, because an exact id match scores far above the discount.

### Compound names and prefix coverage

Both queries and bodies are vectorised with **adjacent token pairs fused**, at half
weight. Text writing "Web UI" therefore remains reachable from a query writing "WebUI",
which is how people type it. Fusion also gives a query a weak phrase signal: "logged out"
yields the term `loggedout`, which a troubleshooting runbook has and a spec that merely
"logged an error" does not.

Half weight is deliberate — a fused pair is a bridge for compound names, not evidence in
its own right, and counting it fully would let an incidental adjacency outweigh a real
term match.

Identity coverage goes further than fusion. CamelCase identities are split on letter-case
boundaries before they are vectorised, so `KyberDash` is tokens `kyber` and `dash`, not one
opaque `kyberdash`. Coverage then counts a hit when a query token and an identity token
share a prefix of at least three characters either way — `dashboard` covers `dash`. Shorter
stems are ignored so `it` cannot match `iteration`.

The prefix rule and that floor are unchanged, and so is `Coverage` itself. What changed is
its **consequence for qualification**. A shared prefix no longer admits a document on its
own: `dashboard` still covers `dash`, but that coverage now only moves a document's rank
among the documents the question already touches. If no exact match, no title term and no
prose term ties the question to the document, the coverage multiplies nothing, because
there is nothing for it to add to.

These ranking weights and the prefix floor are the contract in
[ADR 0010](../adr/0010-keywords-prefix-coverage-and-oov-idf.md).

### The relevance floor

A document scoring below **0.25** is not returned at all, and a query where nothing clears
the floor returns an explicit miss rather than a best-effort list.

The floor is only reached by a document the question can touch in the first place. An exact
identity match, a shared title term, or an informative query term in the prose is what puts
a document in contention; partial identity then orders the contenders. A document with no
such tie scores zero on every contribution except the partial one, and the partial one is
withheld — so slug similarity can no longer lift an untouched document over 0.25.

That was a real defect, not a hypothetical. A question on a subject the corpus does not
cover was answered from a task item whose id carried a token that was a prefix of one of
the question's words: the shared prefix scored partial identity at 0.5625, title and body
contributed zero, the authority discount for a draft document scaled the total to 0.478,
and 0.478 is above the floor, so the item qualified and won. Nothing in that document —
prose, title or keywords — mentioned the question's subject. A document the question does
not touch is now unreachable by slug coverage alone.

This matters more than it looks. Callers are told to try retrieval before grepping; if a
miss comes back as three weak results, the caller has no signal to fall back and will
answer from whatever was nearest. Saying "nothing cleared the threshold" is the whole
point of having one.

Terms appearing in more than half the corpus are dropped outright before scoring, so a
question made entirely of them scores zero and is honestly reported as a miss instead of
returning three confident results about nothing.

Title cosine drops the scaffolding half of that filter but not the ubiquity half. Sharing
only a scaffolding word with a title is no longer a hit — an off-topic question whose one
scaffolding word appeared in a task plan's title used to clear the floor at 0.30 on that
alone. Corpus-ubiquitous terms are kept, because the two filters are not the same
judgement: a term in every *body* cannot say which body is the answer, but a title is a
curated six-word label, and the document titled "Skills" is the one about skills however
often this corpus says "skill". Filtering titles by ubiquity too cost that document a
third of its score for the query "skill authoring".

Note for anyone editing this page: the retrieval regression suite searches the real
corpus, including this file. Spelling out an off-topic test query here makes that query
answerable and fails the suite.

Body BM25 still uses Robertson–Sparck Jones IDF, with one calibration: a query term that
appears in **no** document body is not given the theoretical maximum IDF. It is treated as
if it occurred in 20 percent of the corpus. One novel technical term therefore penalises
coverage without dragging an otherwise matching document under the 0.25 floor. Several
such terms still accumulate in `askedFor`, so an off-topic question remains an explicit
miss.

## One leaf answer (`docs_answer_question_from_repo_documentation`)

After documents clear the relevance floor,
[`docs_answer_question_from_repo_documentation`](mcp-runbook.md) scores **leaves** inside them and
returns one answer blob. A leaf is the preamble, the prose before a `##`
section's first `###`, or a `###` subsection. Deeper headings stay inside their parent
`###`. Sibling leaves under one `##` compete for that topic's score. Confidence compares
**documents**, not the answer's siblings: the answer document is measured by its best topic,
so a section beside the answer can neither raise nor lower its confidence.

The qualification rule above applies at **document** level only. Inside a document that has
already cleared the floor, leaf selection adds partial document identity unguarded, which is
safe: it can only reorder documents that have already qualified.

The winning leaf answers with a **window** of about **3,000 characters** (this refines the
"returned whole" wording of [ADR 0046](../adr/0046-docs-explore-section-answer.md)). A leaf that
fits comes back whole. A longer one is split into blocks at blank lines, never inside a code
fence, with consecutive list items joined; the block that matches the question best is taken
and neighbouring blocks are added, those matching the question first, while they fit. A table,
list or code block larger than the window is not cut, so it comes back whole.

A window that answers is a **complete** answer: it is not marked incomplete and its confidence
is not halved because the section is longer. When the leaf has more, a line offers a
**stateless cursor** for the rest, and following it costs the caller nothing in confidence.
A continuation returns up to **24,000 characters**, the hard ceiling, and only a leaf that runs
past it is marked incomplete. The same question without a cursor starts again at the window.

The tool accepts **`query`** and an optional **`cursor`** only. `maxDocs` and `charBudget`
are not parameters on it.

**Confidence** compares the answer document, D, with every other document. Its own score is the
higher of the winning leaf's topic score and D's best topic score; its rival is the best topic
score among documents other than D, or zero when D is the only candidate. A query that names D —
by its repo-relative path, its path under the docs root, or a multi-segment or hyphenated
frontmatter id, as a whole token — adds the 6.0 identity weight to D's own score. Confidence is
`tanh(max(0, own − other) / 2)`, clamped to `0.00`–`1.00` so it is never negative, and halved
only when a continuation runs past the ceiling. The raw relevance score is not returned. A
caller should stop at **0.60 or higher** when the answer is not incomplete.

Comparing documents rather than topic keys is what keeps an answer from cancelling itself out:
every leaf carries its document's identity score, so a sibling section scored almost exactly like
the answer and, treated as the runner-up, drove the margin to zero. A winner leaf that trailed
that sibling could drive it below zero.

The source line is `source: {path} — {## heading} › {### heading}`, or the path alone for
the preamble.

Optional frontmatter **`lead`** and **`sections`** declare which leaf an exact document-id
query returns and attach keywords and code-refs to slugs; those claims roll up to the
document for ranking and for `docs_find_documents_citing_code_symbol`. **Index sections** —
plan inventories, the
ADR inventory, the todo inventory, the policy-line ledger, the reference inventory — are
not answer text: a query that matches an inventory row is answered from the linked
document's leaf instead.

The public contract is recorded in [ADR 0046](../adr/0046-docs-explore-section-answer.md) and
the [MCP runbook](mcp-runbook.md) tool section. ADR 0046 is titled for the tool's former name; the
decision it records is unchanged and the tool is now
`docs_answer_question_from_repo_documentation`.

## Excerpt budgeting (`docs_get_coding_standard_for_technology`)

`charBudget` (default 12000, floor 1000, ceiling 120000) still governs
**`docs_get_coding_standard_for_technology`**, not the explore tool. It bounds the **whole
response**, provenance header included, and is a total across every standard returned for the
technology, split with a 1500-character floor each. The rule-id list and the KW skill names
are kept before any prose. When the caller names a topic, the matching sections of the
standard are kept before the shared and technology rules, so a cut spends the general part
first. With no topic the rules still come before the standard's sections. The remaining
prose is shortened or dropped to fit, and one closing line names what was left out so a
larger budget is worth asking for.

Within a standard, the scoring unit is the `##` section, except that a `##` section holding
`###` headings is scored as its lead (when the lead has prose) plus one unit per `###` heading.
A parent heading is not scored on its own, so a sibling that shares one word of the topic cannot
beat the subsection that discusses it. `DocumentMarkdown.SplitTopicSections` performs the split
with Markdig, the same parse `Explore` uses, so an indented heading, a closing run of hashes and a
`#` line inside a `~~~` fence are read the same way by both. Units are ranked by rarity-weighted
similarity, selected
until the budget runs out, then **emitted in document order** so the prose still reads. Short
sections are damped, because a three-word stub can overlap a query almost perfectly while
saying nothing. A section is selected only when its score clears the 0.02 section floor, with
the top-ranked clearing section always included even if it alone exceeds the budget so the
answer is never a path and a list of headings.

**A topic is scored on its words, not its phrase.** Vectorising the topic yields its
individual words plus one fused compound per adjacent pair — `error handling` also produces
`errorhandling` — and rarity weighting multiplies each term by its inverse document
frequency, so a fused pair that almost no document states outweighs the words the caller
actually wrote. `TopicVector` therefore drops a synthesised compound that no candidate section
states, while question scaffolding and corpus-ubiquitous terms are already removed by rarity
weighting; informative words the caller wrote stay in the query whether or not a section
states them. Both the refused and the accepted variant of this rule were measured on this
corpus: dropping *every* term no section states was rejected because removing that mass
rescales the remaining scores, and a topic nothing answers (`csharp` with `mocking time`)
came back a confident wrong answer instead of a miss.

**A section dropped for irrelevance and a section dropped for lack of budget are reported
differently.** Anything that did not fit is named in the response by heading, so the caller
learns what else the document holds without opening it and can ask again deliberately. The
budget marker is followed by a statement that the cut is expected — the document is longer
than the `charBudget`, so what did not fit is left out rather than missing — while the
relevance marker never suggests a larger budget, because no larger budget brings back a
section the topic did not select.

**The index and the tool part company on an unanswerable topic.** `DocumentIndex.CodingStandards`
returns no prose when a topic selects no section, and a test pins that. The fallback is the
tool's decision: `docs_get_coding_standard_for_technology` says the topic matched nothing in
one line and then returns the standard in document order inside the same budget, because a
caller that receives prose-lessness opens the file — the cost the budget exists to prevent.

## Retrieval is not analysis

Retrieval ranks documents for a caller's question; documentation analysis compares
line-addressable claims to find duplication, conflicts, and divergent terminology. They
reuse the same parsed documents, declared identity, and DocGraph relationships, but their
candidate algorithms and budgets are separate.

Analysis starts with graph neighbors and exact content hashes, then optionally adds a
sparse lexical top-k fallback or cached semantic reranking. The default never performs an
all-pairs scan and never calls an embedding endpoint. See
[Documentation analysis and review](analysis.md) for search modes and their cost bounds.

## Related

- [DocGraph architecture](architecture.md) — how the index is built and kept fresh
- [MCP server runbook](mcp-runbook.md) — the tools that expose this
- [Documentation analysis and review](analysis.md) — claim comparison and review workflow
- [The documentation ontology](../documentation-ontology.md) — the identity ranking reads
- [ADR 0010](../adr/0010-keywords-prefix-coverage-and-oov-idf.md) — keywords, prefix coverage, OOV IDF
