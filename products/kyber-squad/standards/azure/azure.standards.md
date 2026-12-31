---
id: standards/azure
title: azure coding standard
doc-type: coding-standard
status: draft
technology: azure
owner: unassigned
last-reviewed: 2026-08-16
---

# azure coding standard

How code that talks to Azure is written in this repository. Agents and skills resolve this
document as `<azure-coding-standard>`.


When this standard is in `status: current`, it is the rule for this technology in this
repository. Portable agents ship no built-in default to fall back on. While it is in
`status: draft` it is a proposal, but a worker never stops for it: it uses the draft as the
best available guidance and names the draft standard it relied on in one line of its report.

> Template. Set `owner` to a row in `catalog.md`, review the decisions below, and promote
> `status` to `current`.

## Naming and layout

### Resource names

Azure resource names follow the document the root `AGENTS.md` registry declares as
**Azure Naming Standard**: its general pattern, environment and region codes, resource-type
slugs, and each resource's length, character and truncation rules. Do not restate, fork or
improvise a different convention.

Before creating a resource, build its name from that pattern and validate it against the
limits for that resource type. For a type the document does not list, use the Cloud Adoption
Framework resource-abbreviations guide it links to.

## Coding standards

### Use the SDK

The official SDK handles retries, throttling, paging and API versions. Raw REST calls are for
the case the SDK does not cover, and then they handle 429 responses with the `Retry-After`
header, follow continuation tokens, and pin an API version.

### Failure is normal

A network call to a cloud service fails routinely, so:

- Every call has a timeout. An operation with no deadline is one that can hang forever.
- Retries are bounded, exponential, and jittered — the SDK's own policy unless you can say why
  it is wrong.
- A retry on a non-idempotent operation needs an idempotency key or it is a duplicate.
- What is not retryable — a 403, a 404, a validation error — fails fast rather than burning
  the budget.

### Async and batching

I/O is async all the way down; a `.Result` or `.Wait()` on a cloud call is a deadlock waiting
for load. Prefer one batched operation to many small ones — for Storage and Cosmos DB this is
the difference between a request and a bill.

A cache in front of a service (Azure Cache for Redis, for example) states its expiry and what
invalidates it.

### Observability

Log the operation, the resource, the outcome and the correlation id, through the platform's
logging abstraction rather than console output. Never log the credential, the token, the
connection string, or the customer's data.

Failures carry enough context to identify which resource and which request, because the same
error message from three services is not diagnosable.

Telemetry reaches Application Insights through the platform logger, not a side channel.

### Cost

An approach that scales in cost with something other than usage — a poll loop, a per-row
query, a container that idles hot — gets called out at design time. Cloud cost is a design
property, not an operations problem discovered later.

## Testing

_Nothing specific yet._

## Commands

### Inspecting resources

- Inspect resources, configuration, topology, health and runtime state with the Azure MCP
  Server, the Azure Resources tools and the Microsoft Docs tools.
- Cross-check an observation against Microsoft documentation when it informs a decision.
- Report concisely: the fact observed, the resource it belongs to, and any uncertainty.

## Security and data handling

### Identity before secrets

- **Managed identity or workload identity federation** is the default for service-to-service
  authentication. A connection string or account key is a fallback that needs a reason.
- Where a secret is unavoidable, it lives in Key Vault and is read at runtime. Never a
  literal, never a committed config file, never a log line.
- Credentials are acquired through the SDK's credential chain (`DefaultAzureCredential` or a
  narrower type), so local development and production differ by configuration rather than by
  code path.
- Every service endpoint is reached over HTTPS.

### Configuration

Everything environment-specific is configuration: endpoints, resource names, tenant ids. A
resource name compiled into the binary is a promise about someone else's subscription.

## Done checklist

### Completion

Azure work is written in a language with its own standard, so the build, test and format commands
are that standard's and are not repeated here. What this standard adds is what must be true of the
run before the change is reported done:

- **The build is green, with warnings denied.** `dotnet build -c Release` for C#, `npm run build`
  for TypeScript, or the language standard's own build. An Azure SDK call that no longer compiles
  is not a network problem and does not need a retry.
- **The tests are the ones covering your change, and they exercise the failure paths.** A timeout,
  a 429 that honours `Retry-After`, a 403 that fails fast rather than retrying — those are the
  behaviours that break in production, and a test that only proves the happy path proves the
  least interesting thing about cloud code. The unfiltered suite belongs to the review council
  and CI.
- **The format check passes:** `dotnet format --verify-no-changes`, `npx prettier --check .`, or
  the language standard's formatter. It is a separate check from the build.
- **The diff carries no credential.** Search it for a key, a connection string, a SAS token or a
  tenant secret before you report: a secret in a commit is not undone by deleting it in the next
  one, it is undone by rotating it.
