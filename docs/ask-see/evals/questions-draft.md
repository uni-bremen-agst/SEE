# Ask SEE evaluation: first question set (DRAFT)

Code state used for checking: branch `KI-Agent-Projekt-SEE`, commit `4c2faddc13`.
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
| 1 | Where | On which address and port does the AI agent command server listen, and which header must a request carry? | 127.0.0.1, default port 8765; header `X-SEE-Agent: 1`, otherwise it answers 403. | Assets/SEE/Tools/AI/AgentCommandServer.cs:40, :258-260 |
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

Note: questions 2 and 3 are related to open issue #1050; the code comment and the
behaviour can differ. Do not use them as "true behaviour" questions without checking #1050.
Question 4's rule also appears in the CI bad-pattern check, not only in the code.

## Still to write (aim for 20 to 30 in total)
- 4 to 6 "why" questions from closed SEE issues (the answer is in the issue discussion and the fix).
- 3 to 4 "what is affected if I change X" questions (callers of a method).
- 3 to 4 "how do I" questions (e.g. how to add a new action type).
- 2 to 3 "not answerable" questions, where the right answer is "not sure" or "not in the code".
