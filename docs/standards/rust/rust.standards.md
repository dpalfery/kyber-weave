---
id: standards/rust
title: Rust coding standard
doc-type: coding-standard
status: current
technology: rust
owner: dpalfery
last-reviewed: 2026-11-22
---

# Rust coding standard

How Rust is written in this repository. Agents and skills resolve this document as
`<rust-coding-standard>` in the repository root [`AGENTS.md`](../../../AGENTS.md), so what it
says here outranks the defaults a portable agent shipped with.

Every first-party Rust file in this repository is in one crate (vendored third-party code
under `dash/tray/vendor/` is not first-party): the KyberDash menu-bar and
notification-area tray at [`dash/tray/src-tauri/`](../../../dash/tray/src-tauri/Cargo.toml)
(package `kyberdash-tray`, library `kyberdash_tray_lib`, binary `kyberdash-tray`). This standard
covers that crate's Rust. Its Tauri-specific rules (commands, IPC, capabilities, the webview
boundary) are in the [Tauri coding standard](../tauri/tauri.standards.md), which defers to this document
for everything below. The shared application and display-layer boundaries are defined by
[KyberDash architecture](../../dash/architecture.md) and the
[display-layer rule](../../rules/kyberdash-display-layer.md).

This is a local decision record, not a summary of the language. Rules that the compiler,
`rustfmt`, or `clippy` already enforce are not restated.

## Naming and layout

### Crate layout and toolchain

- The tray is a standalone crate, not a member of a Cargo workspace. Its manifest declares
  `edition = "2021"` and `rust-version = "1.77"`. Raise either deliberately, in its own change.
- `Cargo.lock` is committed. Keep it committed for this binary crate. Builds and tests run
  with `--locked`, which fails if the lockfile would change.
- There is no `rust-toolchain.toml`. The toolchain is whatever `rustup` resolves for the
  developer, and the gates below run against it.
- The crate's `Cargo.toml` pins a vendored path patch for `glib` under `[patch.crates-io]`,
  with a comment naming the advisory it works around. A patch entry carries that comment, and
  it is removed when the upstream stack no longer needs it.

### Dependencies

- Prefer crates.io releases. A git dependency is pinned by full commit SHA, never by branch
  or tag, and carries a comment saying why it is not from crates.io and when it can move
  back.
- Prefer a pure-Rust crate to one with a C dependency, which is what makes cross-compilation
  hard. Enable only the tokio features the crate uses (it lists `macros`, `time` and
  `rt-multi-thread`); `full` is for prototypes.
- Use the dependency already in the lockfile for an existing capability. The tray's HTTP client
  is `reqwest` with the blocking feature; a second HTTP client is a finding.
- A new dependency needs a reason in the change description. `cargo deny` is not configured:
  there is no `deny.toml` in the crate, so no licence or advisory gate runs today.
- Platform-only dependencies sit under `[target.'cfg(...)'.dependencies]`, as `libc`,
  `objc2`, and `windows-sys` already do. Features are additive: a feature that removes
  behaviour breaks the first crate that enables it alongside another dependent.

### Cross-platform

The bundled targets are `darwin-arm64`, `darwin-x64`, and `win-x64`, as the `Cargo.toml` header
states, and the bundle targets in `tauri.conf.json` are macOS and Windows installers.

- Paths use `Path` and `PathBuf`. Joining with string concatenation is a finding.
- Platform code sits behind `#[cfg(unix)]`, `#[cfg(windows)]`, or `#[cfg(target_os = "macos")]`
  with a counterpart for each other platform the crate builds on. `pid_is_alive` in
  `supervisor.rs` is the model.
- A change that touches a `cfg`-gated item is checked on the platform it names, because clippy
  on one OS does not compile the other OS's branch. Run the gates on each OS you can, and name
  any OS you could not run on, and any `#[cfg(...)]` branch you could not compile, in the
  completion digest.
- macOS needs the Xcode command-line tools for the linker; Windows needs the MSVC toolchain
  (Visual Studio Build Tools, "Desktop development with C++") and runs the gates from
  PowerShell or a Developer prompt; Linux needs a C toolchain for crates whose `build.rs`
  compiles C, plus the Tauri packages named under Completion.
- Release automation belongs to `devops`; hand it the list of triples and the build command.

## Coding standards

### Errors

Parsers fail closed (KW-STD-INPUT-001). Code that parses or converts a value from outside the process refuses any input it does not recognise, with an error or diagnostic that names the input; it never silently drops, defaults or coerces it. The one exception is an unknown field in a format whose specification says to ignore unknown fields, and the code names that specification where it skips the field.

- **Typed errors at command boundaries.** A Tauri command returns a crate-local error enum
  derived with `thiserror`, serialized as a tagged `{ kind, message }` payload. `CommandError`
  in [`lib.rs`](../../../dash/tray/src-tauri/src/lib.rs) is the model.
- **`anyhow` in the binary path.** Startup, supervision, and filesystem code returns
  `anyhow::Result` and adds `.context(...)` naming the operation and its input as an error
  propagates. Settings and login-item code are examples.
- **No `unwrap()` or `expect()` in new or changed non-test code.** Propagate with `?`, or
  restructure so the type proves the value exists. An `expect` on a stated invariant (a value
  compiled into the binary, a window declared in `tauri.conf.json`) is allowed when its message
  states the invariant. The existing exceptions are listed in [Existing exceptions](#existing-exceptions).
- **Wrap, do not flatten.** Keep `#[source]` (or `#[from]`) on a wrapped error; never turn an
  error into a `String`. An error message is lowercase, has no trailing period, and names the
  thing that failed. Where a value is provably present, restructure so the type says so
  (`let Some(x) = … else { return Err(…) };`) rather than asserting it.
- **Public API.** Items are `pub` only when another crate needs them, `pub(crate)` otherwise.
  Functions take borrowed inputs (`&str`, `&Path`, `impl AsRef<Path>`) and return owned
  outputs. An enum other crates match on is `#[non_exhaustive]` when variants are expected to
  grow.
- **No silent failure.** `let _ = fallible();` discards an error. When that is intended, the
  comment on the line says so. Status-item and tray updates that cannot fail the caller are the
  usual case.
- **Callers see a failure as a state, not a panic.** A supervision or polling failure becomes
  a phase the popover shows, as `supervisor.rs` does. It does not abort the process.

### Process and async work

- The tray runs blocking work off the async runtime. Filesystem, process, and blocking HTTP
  work reached from a Tauri command goes through `tauri::async_runtime::spawn_blocking`, as
  `lib.rs` does. `std::thread::sleep` does not appear in async code; `tokio::time::sleep`
  replaces it, and `tokio::fs` replaces blocking file I/O where the code is async.
- A process the tray starts is owned by a `Supervisor` and killed by it. Quitting stops every
  process the tray launched. A server the tray merely attached to is never stopped by the tray
  (see `supervisor.rs`).
- A `std::sync::Mutex` guard is not held across an `.await`: scope it so it drops first. State
  that must live across an await point uses `tokio::sync::Mutex` with a comment, as a design
  smell. Prefer message passing (`mpsc`, `watch`) to shared mutable state for long-lived
  tasks.
- A detached task's panic and error are lost, so a spawned task reports its outcome through a
  join handle or a channel. `select!` drops the losing branches, so race only cancel-safe
  futures; the tokio docs mark which methods are.

### Existing exceptions

These places in the tray predate this standard. They are not exempt from it for new or changed
code, and a change that touches one brings it to the rule where that is reasonable.

- `anyhow::Result` is returned from public functions of the library crate (for example
  `api::report_url` and `ipc::open_view_url`), where the rule says a library returns a typed
  error. The library and binary share one crate, so the public surface is the crate's.
- `expect` in production code: `ipc.rs` (`view_path_patterns`, a compiled-in JSON list),
  `lib.rs` (the `popover` window lookup, and the `tauri::generate_context!` build call).
- `unsafe` in `tray_badge.rs` (Windows small-icon metric) has no `// SAFETY:` comment, and the
  crate root does not carry `#![deny(unsafe_op_in_unsafe_fn)]`.
- `clippy::unwrap_used`, `clippy::expect_used`, and `clippy::undocumented_unsafe_blocks` are not
  set to `deny`; the gate is `-D warnings` only.

## Testing

### Tests

- Unit tests live in a `#[cfg(test)] mod tests` beside the code they exercise. Contract tests
  that pin a file or manifest live in `dash/tray/src-tauri/tests/`.
- Code is testable by construction: collaborators (spawner, clock, fetcher, sink, opener)
  are passed in, and the tray's runtime takes them as trait objects, so a test substitutes a
  fake for every system effect.
- Test authorship follows the [test coding standard](../test/test.standards.md) and belongs to the
  developer tier that owns the task.

## Commands

### Formatting and lints

`rustfmt` and `clippy` are the first reviewers. Do not restate their rules here, and do not
merge code that fails them.

- Formatting uses default `rustfmt` settings; the crate has no `rustfmt.toml`.
- Clippy runs with every warning denied. An `#[allow(...)]` is scoped to the smallest item
  that needs it and carries a comment saying why. A crate-level `allow` is not used.
- Naming follows the Rust API guidelines: `snake_case` for functions, modules, and variables;
  `UpperCamelCase` for types and traits; `SCREAMING_SNAKE_CASE` for constants and statics.

## Security and data handling

### `unsafe`

- `unsafe` is not added to the tray. When one is unavoidable (a platform call with no safe
  binding), it is confined to a small function behind a safe signature.
- Every `unsafe` block has a `// SAFETY:` comment stating the invariant that makes it sound.
  See `supervisor.rs` for the form.
- The existing `unsafe` blocks in `tray_badge.rs` are listed in [Existing exceptions](#existing-exceptions).

## Done checklist

### Completion

The gates a Rust change must pass, run from the repository root:

```bash
cargo fmt --manifest-path dash/tray/src-tauri/Cargo.toml --check
cargo clippy --manifest-path dash/tray/src-tauri/Cargo.toml -- -D warnings
cargo test --manifest-path dash/tray/src-tauri/Cargo.toml '<name>'
```

`cargo fmt --check` is the format check: it reports the files it would rewrite and writes nothing.
There is no separate build command here, because `cargo clippy ... -D warnings` is the build — it
compiles every crate and target in the workspace and denies a warning, so a build failure surfaces
in the clippy line. The test line names the tests covering your change; a dev agent runs `cargo
test` with a name filter, as above. The whole crate's run is the `cargo-test` council gate. That
gate is marked `full-suite: true`, so `kyber-weave review
gates` refuses it unless `--council` is passed. The council and CI are the only callers that run it.

The same three commands are declared in [`.kyber-weave/kyber-weave.yml`](../../../.kyber-weave/kyber-weave.yml)
as council gates `cargo-fmt`, `cargo-clippy` and `cargo-test` under `review.gates`, run from the
repository root with `--manifest-path dash/tray/src-tauri/Cargo.toml`. The council runs them on every
review. `cargo-test` runs in the council only: no task gate runs `cargo test`.

Developer agents run `cargo-fmt` and `cargo-clippy` as task gates for changes under
`dash/tray/src-tauri/`: the `rust` and `tauri` technology entries declare both.

Prerequisites: `cargo` must be on the `PATH` (installed through `rustup`). On Linux, the Tauri
system packages listed in `TAURI_APT_PACKAGES` in [`.github/workflows/ci.yml`](../../../.github/workflows/ci.yml)
must be installed, or clippy and the tests cannot build the Tauri dependency tree.

The popover UI that the same tray ships has its own gates, listed in the root
[`AGENTS.md`](../../../AGENTS.md) and in [`dash/tray/AGENTS.md`](../../../dash/tray/AGENTS.md).
