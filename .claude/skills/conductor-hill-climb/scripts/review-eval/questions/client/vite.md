<!-- files: vite.config.*, vitest.config.*, *.env* | needs: vite -->
# Vite (untested)

- Does a `VITE_` variable, `define` or a widened `envPrefix` put a secret in the bundle?
- Does it behave the same in the production build as in the dev server: base path, asset URLs, proxy, environment, dependencies used only in dev?
- Does the dev server listen beyond this machine, or allow files or hosts it should not?
- Do aliases, build target and test configuration agree with `tsconfig` and the supported browsers?
