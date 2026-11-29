# BlazorBuddy agent workflow

At each logical implementation step, review the pending changes, group the completed work by behavior, and verify that the group builds or passes the relevant checks before starting a dependent step. Keep related migrations, tests, and documentation with the implementation. Inspect the staged diff and verify the resulting commit when local commit authority is present. Follow the chunk-git-changes skill when available.

Preserve existing staging and concurrent work. A request to chunk changes grants local commit authority on the current branch under the governing Git policy. For other work, follow the applicable authorization rules before committing. Keep unfinished changes and verification gaps visible. Keep generated packages, isolated browser profiles, test databases, and chunk receipts outside commits.

After verifying each feature change that affects the standalone extension, run `Tools/Publish-Extension.ps1` and confirm that `Extension/bin/published` contains the updated package. Report publish failures separately from source verification. Reloading the installed browser extension is a separate action.

Run Chromium smoke tests through `withBrowser` from `Tools/BrowserTest.cjs` using Node.js 22 or newer. Pass an existing task artifact directory, the browser executable, and any test flags. Keep startup checks and assertions inside the async callback and await the entire call. The helper supplies a fresh profile and DevTools port file, requests browser shutdown, and waits for the process to close even if startup or an assertion fails. Leave browser ownership flags to the helper.
