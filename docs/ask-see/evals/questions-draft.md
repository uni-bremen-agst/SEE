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

Note: questions 2 and 3 are related to open issue #1050; the code comment and the
behaviour can differ. Do not use them as "true behaviour" questions without checking #1050.
Question 4's rule also appears in the CI bad-pattern check, not only in the code.

## Still to write (aim for 20 to 30 in total)
- 4 to 6 "why" questions from closed SEE issues (the answer is in the issue discussion and the fix).
- 3 to 4 "what is affected if I change X" questions (callers of a method).
- 3 to 4 "how do I" questions (e.g. how to add a new action type).
- 2 to 3 "not answerable" questions, where the right answer is "not sure" or "not in the code".
