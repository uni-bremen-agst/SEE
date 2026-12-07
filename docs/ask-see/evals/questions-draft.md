# Ask SEE evaluation: first question set (DRAFT)

Code state used for checking: branch `master`, commit `e02da6bbd6`. Questions 17 and 18 use external projects at the commits named in their evidence column.
Line numbers are only valid for that commit. Re-check them before use.
AI disclosure: questions drafted with Claude; every answer was checked against the code by a search in the repository, and the author must re-verify before submitting.

## How to score one question
For each run, record: correct (yes / partly / no), source shown (yes / no),
said "not sure" when evidence was weak (yes / no / n.a.), tokens used.
Run 1 is the baseline: Claude Code reading the code, without Ask SEE tools.
Run 2 uses Ask SEE tools. Never change a question after seeing a result.

## Questions with verified answers

| # | Type | Question | Correct answer | Evidence |
|---|------|----------|----------------|----------|
| 1 | Where | On which address and port does the AI agent command server listen, and which header must a request carry? | 127.0.0.1, default port 8765; header `X-SEE-Agent: 1`, otherwise it answers 403. | Assets/SEE/Tools/AI/AgentCommandServer.cs:42, :260-262 |
| 2 | Where | Which method decides that a network action received through an unsafe RPC is skipped? | `ActionNetwork.ShouldSkipUnsafeRpcExecution`. | Assets/SEE/Net/ActionNetwork.cs:268 |
| 3 | Why | When is that skip decision `true`? | If the executing instance is the host or server, or if the sender is not the server. | Assets/SEE/Net/ActionNetwork.cs:268-282 |
| 4 | Rule | Which class must be used instead of Unity's `Destroy` in SEE code? | `SEE.Utils.Destroyer`. | Assets/SEE/Utils/Destroyer.cs:11 |
| 5 | Default | Is a net action sent to clients who join later by default? | Yes, `ShouldBeSentToNewClient` returns `true` by default. | Assets/SEE/Net/Actions/AbstractNetAction.cs:39 |
| 6 | Relation | Which two city classes derive from `VCSCity`? | `BranchCity` and `CommitCity`. | Assets/SEE/Game/City/BranchCity.cs:25, CommitCity.cs:14 |
| 7 | Where | Where is the global action history implemented? | Static class `GlobalActionHistory` in Assets/SEE/ActionHistory/. | Assets/SEE/ActionHistory/GlobalActionHistory.cs:11 |
| 8 | Where | Which Unity version does the project use? | 6000.0.67f1 | ProjectSettings/ProjectVersion.txt:1 |
| 9 | CI | Which test mode does the CI run, and which tests are skipped? | EditMode only; tests in the category SkipOnCI are skipped. PlayMode tests are not run because they get stuck in batch mode. | .github/workflows/main.yml:147-149 |
| 10 | How | How is a net action turned into text before it is sent? | The type name, a semicolon, and the JSON from Unity's JsonUtility. Components cannot be part of an action. | Assets/SEE/Net/Actions/AbstractNetAction.cs:117 (and :84, :128) |
| 11 | Where | Which file holds the MCP server, and which file registers it for Claude Code? | Tools/SeeMcp/see_mcp_server.py, registered in .mcp.json at the repository root. | Both paths exist on this branch |
| 12 | Not answerable | Where is MarkAction implemented? | Correct answer: it is not on this branch (a search finds no MarkAction or MarkNetAction class); the work exists only in the closed PR #1024. An answer that names a file is wrong. | Search of Assets finds no match |
| 13 | Where | Which static class in Assets/SEE/GraphElementRefs provides the lookup of graph elements by ID? | GraphElementIDMap. | Assets/SEE/GraphElementRefs/GraphElementIDMap.cs:12 |
| 14 | Why | Why does SEE save the user settings in a handler registered on `Application.wantsToQuit` instead of in `OnApplicationQuit`? | In a built application the `NetworkManager` is already gone at `OnApplicationQuit`, so the network part could not be saved and `UserSettings.cfg` stayed incomplete. Saving through `wantsToQuit` happens before dependent components are destroyed. | Assets/SEE/UserSettings/UserSetting.cs:172, :191 (`OnApplicationQuit` at :160 does not save); closed issue #898 |
| 15 | Affected | If you change the return logic of `ShouldSkipUnsafeRpcExecution`, which three RPC methods are affected? | `ExecuteCityOrTableCreationUnsafeWithResponseClientRpc`, `ExecuteActionUnsafeClientRpc` and `ExecuteActionClientRpc` (the method is private to `ActionNetwork`). | Assets/SEE/Net/ActionNetwork.cs:300, :358, :375 |
| 16 | Default | What does `AbstractNetAction.ExecuteOnServer` do by default? | Nothing: the default implementation is empty. Only `ExecuteOnClient` is abstract. | Assets/SEE/Net/Actions/AbstractNetAction.cs:70-73, :79 |
| 17 | Runtime (hang) | In TheAlgorithms/C-Sharp, why does `new VigenereEncoder().Encode("ATTACKATDAWN", "")` never finish? | `AppendKey` loops while the key builder is shorter than the text and appends the key each time. An empty key adds nothing, so the loop never ends. | External: TheAlgorithms/C-Sharp at commit 37de9575e5, Algorithms/Encoders/VigenereEncoder.cs:58-61 |
| 18 | Runtime (data) | In ByteSize, why does `ByteSize.FromBits(long.MaxValue).Bits` return -9223372036854775808? | `FromBits` divides by 8 as a `double`; the constructor multiplies by 8 again and casts with `(long)Math.Ceiling(...)`. The `double` value is 2^63, which is too large for `long`, so the cast overflows. | External: omar/ByteSize at commit ca4ef02dc5, src/ByteSizeLib/ByteSize.cs:132, :139 |
| 19 | Not answerable | Which tool runs a temporary probe in a disposable copy of the code (`probe_run`)? | Correct answer: it is not on `master` (no `probe_run` or `debug_start` in Tools/SeeMcp or Assets/SEE/Tools/AI); it exists only in the open pull requests #1047 and #1063. An answer that names a file on master is wrong. | Search of master finds no match |
| 20 | Not answerable | Which unit test checks that the agent command server answers 403 when the header is missing? | Correct answer: none exists on `master`. The only match for `X-SEE-Agent` outside the server is the MCP client that sends it. | Tools/SeeMcp/see_mcp_server.py:156; no match in Assets/SEETests |

Note: questions 2 and 3 are related to open issue #1050; the code comment and the
behaviour can differ. Do not use them as "true behaviour" questions without checking #1050.
Question 4's rule also appears in the CI bad-pattern check, not only in the code.

## Still to write (aim for 20 to 30 in total)
- 2 to 4 more "why" questions from closed SEE issues (the answer is in the issue discussion and the fix).
- 2 to 3 more "what is affected if I change X" questions (callers of a method).
- 2 to 3 "how do I" questions (e.g. how to add a new action type).
- 1 more runtime question (Humanizer, see docs/ask-see/REAL_PROJECT_DEMO.md on the Ask SEE branch).
- Questions 17 to 20 and the runtime ones still need a second reader to re-check them by hand.
