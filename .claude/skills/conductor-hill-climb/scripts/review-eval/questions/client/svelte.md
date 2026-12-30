<!-- files: *.svelte, *.svelte.ts, *.svelte.js, +page*.ts, +page*.js, +layout*.ts, +layout*.js, +server.ts, +server.js | needs: svelte -->
# Svelte (untested)

- Does an effect update state it also reads, or do work that `$derived` should do?
- Is every store subscription, listener and timer undone?
- Is `{@html}` used with outside data? Do `{#each}` blocks have a stable key?
- In SvelteKit, does a `load` function or shared module leak one user's data or a secret to another?
