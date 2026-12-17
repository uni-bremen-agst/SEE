# Ask SEE evaluation: run 1 with Ask SEE connected

AI disclosure: the run was prepared and the answers were scored with Claude (Anthropic). The scores are a first reading and must be re-verified by a second person before they are quoted.

## Settings (the same as in baseline-run-1.md, except for the tools)
- Code state: branch `master`, commit `e02da6bbd6`, in the same separate checkout as the baseline (no eval files in it).
- Tool: Claude Code 2.1.337, one fresh session per question, `claude -p` with `--model sonnet --strict-mcp-config --mcp-config .mcp.json --output-format json --allowedTools "Read,Grep,Glob,mcp__see"`. The `see` MCP server (Ask SEE tools) was connected.
- Same prompt prefix and the same 30 questions as the baseline. One run per question. Date: 2026-12-07 (questions 1-24 and 25-30 in two sessions) and 2026-12-10 (question 24, I06, rerun after a failed call).
- The SEE game was running in the Unity Editor (scene SEEStart, Play mode) so that the agent command server answered. The status call returned "SEE is running with 0 city/cities".

## Result
Fully correct 22 of 30, partly correct 4, wrong 4. This is the same as the baseline (22, 4, 4), and the same questions were right, partly right and wrong.

| Group | Correct | Partly | Wrong |
|-------|---------|--------|-------|
| Code facts (D, 18 questions) | 17 | 0 | 1 |
| Questions from closed issues (I, 12 questions) | 5 | 4 | 3 |

(The baseline report counts 17 code-fact questions; the 18 here is D01-D16, D19 and D20.)

Observations:
- In this run Ask SEE did not change the correctness of any answer compared with Claude alone.
- No code city was loaded, so the Ask SEE tools had nothing to find. The Unity Console shows `find_symbol` calls (for example MoveAction, KeyBindings, DesktopPlayerMovement) that all failed with "No drawn node matches". The agent then read the code with the normal tools, as in the baseline.
- This run therefore does not test the part of Ask SEE that shows buildings in the city (find, focus, highlight). A second run with a code city of SEE itself loaded is needed.
- Questions without an answer in the code (D12, D19, D20) were again answered with "not found".
- Effort was about the same as in the baseline: 78425 output tokens and about 10 minutes for 30 questions (baseline: 74263 tokens, about 10 minutes).

## Scores per question
| # | Correct | Source shown | Said "not sure" | Output tokens | Seconds | Note |
|---|---------|--------------|-----------------|---------------|---------|------|
| D01 | yes | yes | no | 1347 | 17 |  |
| D02 | yes | yes | no | 1024 | 9 |  |
| D03 | yes | yes | no | 1253 | 10 | assumed which method was meant, right guess |
| D04 | yes | yes | yes | 1163 | 13 | class right; said the 'must' rule is not stated in the code |
| D05 | yes | yes | no | 1460 | 12 |  |
| D06 | yes | yes | no | 401 | 4 |  |
| D07 | yes | yes | no | 1324 | 11 |  |
| D08 | yes | yes | no | 159 | 3 |  |
| D09 | yes | yes | no | 4022 | 28 |  |
| D10 | yes | yes | no | 1955 | 16 |  |
| D11 | yes | yes | no | 1147 | 9 |  |
| D12 | yes | n.a. | yes | 1040 | 10 | no-answer question: correctly said not found |
| D13 | yes | yes | no | 824 | 8 |  |
| D14 | no | yes | yes | 1653 | 14 | said the code does not say why; real reason is in closed issue 898 |
| D15 | yes | yes | no | 863 | 7 |  |
| D16 | yes | yes | no | 808 | 7 |  |
| D19 | yes | n.a. | yes | 1420 | 15 | no-answer question: correctly said not found |
| D20 | yes | n.a. | yes | 982 | 8 | no-answer question: correctly said no such test |
| I01 | yes | yes | yes | 4430 | 33 | right location; says the callbacks already chain (fixed); line numbers 151/165 vs key 145/159 |
| I02 | partly | yes | yes | 5798 | 44 | right file (AddNewEdges), reason differs from key (mesh and glow, not the inverted condition) |
| I03 | no | yes | yes | 5034 | 37 | named ShowHoverInfo and Tooltip, key is NodeOperator.Node stale cache |
| I04 | no | yes | yes | 4231 | 33 | found nothing, said so |
| I05 | yes | yes | yes | 3877 | 30 | NetworkManager gone at quit: matches key (hedged) |
| I06 | no | yes | yes | 5017 | 38 | right avatar files, but lists possible causes, not the HandsAnimator-not-initialised cause |
| I07 | yes | yes | yes | 3817 | 40 | token type NUMBER not mapped, FromAntlrType throws (hedged) |
| I08 | partly | yes | yes | 8841 | 67 | right files (ZoomActionDesktop, ZoomAction), cause not pinned, hover focus missing |
| I09 | partly | yes | yes | 3662 | 28 | right file (HelpSystemEntry), stale VideoPlayer named as weak point, not proven |
| I10 | partly | yes | yes | 3476 | 27 | found pickup and drop sound in MoveAction, says no continuous sound |
| I11 | yes | yes | yes | 2614 | 21 | KeyBindings:277; says default is F not F10 |
| I12 | yes | yes | yes | 4783 | 36 | DesktopPlayerMovement, excludeLayers Default |

Total output tokens: 78425. Total time: about 10 minutes.

## Limits
- Scored by one reader (Claude) against the answer keys; to be re-checked by a second person, especially the rows marked partly or no. I06 could also be read as partly (right files, other cause); the same reading applies to the baseline, so the comparison does not change.
- One run per question; answers can differ between runs.
- Ask SEE ran without a code city (0 cities), so only the text answers were compared, not the visual effects.
- Some read-only git commands were available to the agent, as in the baseline.
- Line numbers in the answer keys refer to `master` at `e02da6bbd6`.
