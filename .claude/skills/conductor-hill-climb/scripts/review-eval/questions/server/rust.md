<!-- files: *.rs -->
# Rust (untested)

- Can `unwrap`, `expect`, an index or a slice at a non-character boundary panic on input from outside?
- Is a `Result` dropped with `let _ =` or `.ok()`, or its cause lost in a string?
- Is a synchronous lock held across `.await`? Is blocking work run on the async runtime?
- What is left behind if the future is dropped at an `.await`? Is a spawned task's failure seen?
- Does each `unsafe` block have a stated invariant that its callers keep?
- Can arithmetic or an `as` cast wrap or truncate?
- For Tauri: does a command check its arguments and path scope, and does the capability grant only what the window needs?
