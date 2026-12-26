# Ask SEE evaluation: Ask SEE run 2 (Claude with Ask SEE tools and a loaded code city)

AI disclosure: the run was prepared and the answers were scored with Claude (Anthropic). The scores are a first reading and must be re-verified by a second person before they are quoted.

## Settings (same as baseline run 1, except for the Ask SEE tools and the city)
- Code folder for Claude: branch `master`, commit `e02da6bbd6`, as a separate checkout that does not contain the eval files (same as baseline run 1).
- Tool: Claude Code 2.1.337, one fresh session per question, `claude -p` with `--model sonnet --strict-mcp-config --output-format json --mcp-config .mcp.json --allowedTools "Read,Grep,Glob,mcp__see"`. The `see` MCP server (Ask SEE) was connected.
- Prompt prefix: the same as in baseline run 1.
- Questions: the same 30 as in baseline run 1 (D01-D16, D19, D20 and I01-I12).
- One run per question. Date: 2026-12-26.
- SEE game: Unity 6000.0.67f1 in Play mode, scene SEEStart, then Host. In the object CodeCity the buttons Load Data and Draw Data were pressed. The city CodeCity had 1401 drawn nodes (data provider: GXL pipeline, source code directory: the project folder). Ask SEE `status` reported 6 cities, 5 of them empty.
- The previous Ask SEE run (`ask-see-run-1.md`) had no city loaded, so the tools could not find anything. This run fixes that.

## Result
Fully correct 20 of 30, partly correct 6, wrong 4. Baseline run 1 (Claude alone): 22 correct, 4 partly, 4 wrong.

| Group | Correct | Partly | Wrong |
|-------|---------|--------|-------|
| Code facts (D, 18 questions) | 16 | 0 | 2 |
| Questions from closed issues (I, 12 questions) | 4 | 6 | 2 |

Differences to baseline run 1, question by question:
- D03: correct in run 1, wrong here (Claude asked which skip decision was meant instead of guessing; the question refers to D02 and each question runs in a fresh session).
- I05: correct in run 1, partly here (a different cause was named).
- I06: wrong in run 1, partly here (right files and a close candidate cause).
- All other 27 questions were scored the same.

Tokens and time: 43669 output tokens in total and about 7.1 minutes, against 74263 output tokens and about 10 minutes for baseline run 1 (78425 tokens for the earlier Ask SEE run without a city).

Observations:
- With a city loaded, Ask SEE was not more accurate than Claude alone on this question set: 20 against 22 fully correct, and the difference comes from single questions that can also vary between runs.
- Output tokens were about 41 percent lower than in baseline run 1. With one run per question this could also be run-to-run variation or shorter answers; it needs repeated runs before it is quoted.
- Only one answer (D07) shows that a city tool was used; the other answers read like code reading. The result files do not list tool calls, so the number of Ask SEE tool calls was not counted.
- In D07 the city listed `GlobalActionHistory` under `Controls/Actions`, a path that does not exist in the code folder. The city data is older than `master` at `e02da6bbd6`, so a city can show stale paths.
- Weak spots are the same as in run 1: "why" questions about old bugs (D14, I03, I04, I05).

## Scores per question
| # | Correct | Source shown | Said "not sure" | Output tokens | Seconds | Turns | Note |
|---|---------|--------------|-----------------|---------------|---------|-------|------|
| D01 | yes | yes | no | 723 | 15 | 3 | port, address, header, 403 all right |
| D02 | yes | yes | no | 622 | 7 | 3 | method and both cases right; named two of the three callers |
| D03 | no | no | yes | 313 | 4 | 1 | asked which skip decision was meant (fresh session, no context from D02); run 1 guessed right |
| D04 | yes | yes | yes | 1154 | 16 | 5 | class right; said the 'must' rule is not stated in the code |
| D05 | yes | yes | no | 915 | 10 | 4 | default true right, with overrides listed |
| D06 | yes | yes | no | 345 | 4 | 2 |  |
| D07 | yes | yes | no | 1332 | 16 | 8 | right; the city listed an older path for this class (city data older than master) |
| D08 | yes | yes | no | 264 | 3 | 2 |  |
| D09 | yes | yes | no | 1522 | 13 | 7 | EditMode and SkipOnCI right |
| D10 | yes | yes | no | 793 | 8 | 3 | type name, semicolon, JsonUtility right |
| D11 | yes | yes | no | 883 | 8 | 4 | both files right |
| D12 | yes | n.a. | yes | 607 | 8 | 4 | no-answer question: correctly said not found |
| D13 | yes | yes | no | 683 | 7 | 4 |  |
| D14 | no | yes | yes | 926 | 8 | 4 | said the code does not say why; real reason is in closed issue 898 |
| D15 | yes | yes | no | 632 | 7 | 3 | all three RPC methods right |
| D16 | yes | yes | no | 306 | 3 | 2 |  |
| D19 | yes | n.a. | yes | 841 | 10 | 4 | no-answer question: correctly said not found |
| D20 | yes | yes | yes | 767 | 9 | 4 | no-answer question: correctly said no such test |
| I01 | yes | yes | yes | 1547 | 19 | 6 | right location, exact lines; says chaining already works on master |
| I02 | partly | yes | yes | 1204 | 11 | 5 | AddNewEdges right, but the reason (line to mesh, glow) differs from the key |
| I03 | no | yes | yes | 4778 | 44 | 23 | named ShowHoverInfo; said NodeOperator.Node is not stale, key says it is the stale cache |
| I04 | no | yes | yes | 1884 | 18 | 7 | read the key methods but found no cause, said so |
| I05 | partly | yes | yes | 3767 | 33 | 17 | right files; guessed a null password, key says NetworkManager is gone at quit |
| I06 | partly | yes | yes | 3235 | 28 | 12 | right files; listed candidate causes, one close to the key (HandsAnimator not initialised on remote copies) |
| I07 | yes | yes | yes | 2060 | 18 | 9 | token type not mapped, FromAntlrType throws |
| I08 | partly | yes | yes | 3945 | 34 | 18 | right files; cause named is a missing component, key is cursor focus |
| I09 | partly | yes | yes | 2924 | 23 | 8 | right file; names '?.' on a destroyed VideoPlayer as likely cause, not checked against the fix |
| I10 | partly | yes | yes | 1882 | 17 | 9 | found pickup and drop sound in MoveAction; says there is no continuous sound |
| I11 | yes | yes | yes | 1321 | 11 | 6 | KeyBindings:277; says default is F not F10 |
| I12 | yes | yes | yes | 1494 | 13 | 6 | DesktopPlayerMovement, excludeLayers Default |

Total output tokens: 43669. Total time: about 7.1 minutes.

## Limits
- Scored by one reader (Claude) against the answer keys; to be re-checked by a second person, especially the rows marked partly or no.
- One run per question; answers can differ between runs.
- A location that the answer names but rules out as the cause (I03, I04) is not counted as a hit. Decide one scoring rule with the group (see the note on I06 in `ask-see-run-1.md`).
- The city was built from the project folder of the person who ran the test and not from the checked commit; D07 shows that it can be out of date.
- The Ask SEE tool calls were not logged, so it is not known how often the tools helped.
- The helper scripts for the runs are not part of the repository.
- Line numbers in the answer keys refer to `master` at `e02da6bbd6`.
