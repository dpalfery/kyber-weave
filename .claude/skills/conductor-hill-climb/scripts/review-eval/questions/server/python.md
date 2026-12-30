<!-- files: *.py -->
# Python (untested)

- Is a mutable default, class attribute or module global shared between calls by accident?
- Does `except Exception` or a bare `except` hide a failure, or lose the cause?
- What do an empty list, a missing key and `None` do here?
- Are files, locks and connections in a `with` block? Do subprocess calls check the exit code, set a timeout and avoid a shell?
- Does an async function block the loop, or start a task nobody keeps?
- Is text read and written with an explicit encoding?
- Is outside data passed to `eval`, `pickle`, `yaml.load`, SQL or a path?
