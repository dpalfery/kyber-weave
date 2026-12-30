# Azure DevOps

**Not tested live.** The maintainers' repositories are on GitHub. Say so in the report.

Use the Azure DevOps MCP server (`microsoft/azure-devops-mcp`). A harness may put a prefix before
these names; match on the bare name. If the server is not connected, say so and stop: do not write
REST calls or scripts to replace it.

| Step | Tool |
|---|---|
| Find the project or repository | `core_list_projects`, `repo_repository` |
| Read the pull request | `repo_pull_request` |
| List threads, or read one | `repo_pull_request_thread` |
| Reply, or set a thread's status | `repo_pull_request_thread_write` |
| Set or clear draft | `repo_pull_request_write` |

## What differs from GitHub

- `scripts/pr_threads.py` is for GitHub only. Work from the thread list the server returns.
- The thread id is the number Azure DevOps gives the thread.
- Skip threads the system wrote, such as "The reference refs/heads/... was updated".
- An open thread has status `active` or `pending`.
- After replying, set `fixed` for a fix and `closed` for an answered bot finding. Leave a person's
  thread, and anything that needs the user, as it is.
- End every reply with `_🤖 Addressed by an automated coding agent_`.
- Commit link: `https://dev.azure.com/<org>/<project>/_git/<repo>/commit/<sha>`.
- If the server cannot change draft state, leave it and say so.
- Do one round. Do not wait for another review; report what is still open.
