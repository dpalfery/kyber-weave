<!-- files: *.ts, *.tsx, *.js, *.jsx, *.mjs | needs: next -->
# Next.js (little tested)

- Does server-only code or a secret reach the browser through a client component or a `NEXT_PUBLIC_` name?
- Is personal data cached or rendered ahead for everybody? Is the cache refreshed after a write?
- Does every route handler and server action check who is calling, and not rely on the proxy or middleware alone?
- Does the first render in the browser match the server's (time, random values, `window`)?
- When headers, redirects or a content security policy change, what else did the old value protect, and was the change asked for?
