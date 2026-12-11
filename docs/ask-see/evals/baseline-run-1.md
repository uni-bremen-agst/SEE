# Ask SEE evaluation: baseline run 1 (Claude alone, without Ask SEE)

AI disclosure: the run was prepared and the answers were scored with Claude (Anthropic). The scores are a first reading and must be re-verified by a second person before they are quoted.

## Settings (a later Ask SEE run must use the same ones)
- Code state: branch `master`, commit `e02da6bbd6`, as a separate checkout that does not contain the eval files. Sparse checkout of `Assets/SEE`, `Assets/SEETests`, `ProjectSettings`, `.github`, `Tools` and the root files (the root `CLAUDE.md` is included).
- Tool: Claude Code 2.1.337, one fresh session per question, `claude -p` with `--model sonnet --strict-mcp-config --output-format json --allowedTools "Read,Grep,Glob"`. No MCP servers, so no Ask SEE tools.
- Prompt prefix: "Answer using only the code in this folder. Give the file and line number as your source. If you are not sure, or the answer is not in the code, say so. Question: ..."
- Questions: 30 of the 32 in `questions-draft.md` and `questions-from-issues.md` (D01-D16, D19, D20 and I01-I12). Questions 17 and 18 are left out because they need outside projects.
- One run per question. Date: 2026-12-07.
- Some read-only git commands were available to the agent (for example one answer used the git history); other git commands were denied.

## Result
Fully correct 22 of 30, partly correct 4, wrong 4.

| Group | Correct | Partly | Wrong |
|-------|---------|--------|-------|
| Code facts (D, 17 questions) | 16 | 0 | 1 |
| Questions from closed issues (I, 12 questions) | 5 | 4 | 3 |

Observations:
- Claude alone answers "where is it" questions almost always correctly, with file and line.
- All three questions without an answer in the code (D12, D19, D20) were answered with "not found".
- The weak spot is "why" questions about old bugs. Several answers said the code does not show the reason (D14, I04, I06).

## Scores per question
| # | Correct | Source shown | Said "not sure" | Output tokens | Seconds | Note |
|---|---------|--------------|-----------------|---------------|---------|------|
| D01 | yes | yes | no | 1006 | 15 | port, address, header, 403 all right |
| D02 | yes | yes | no | 737 | 6 |  |
| D03 | yes | yes | no | 1041 | 9 | assumed which method was meant, right guess |
| D04 | yes | yes | yes | 1173 | 11 | class right; said the 'must' rule is not stated in the code |
| D05 | yes | yes | no | 1435 | 12 |  |
| D06 | yes | yes | no | 370 | 4 |  |
| D07 | yes | yes | no | 1143 | 9 |  |
| D08 | yes | yes | no | 236 | 3 |  |
| D09 | yes | yes | no | 4376 | 31 |  |
| D10 | yes | yes | no | 1248 | 10 |  |
| D11 | yes | yes | no | 1136 | 8 |  |
| D12 | yes | n.a. | yes | 978 | 9 | no-answer question: correctly said not found |
| D13 | yes | yes | no | 641 | 6 |  |
| D14 | no | yes | yes | 1257 | 11 | said the code does not say why; real reason is in closed issue 898 |
| D15 | yes | yes | no | 997 | 8 |  |
| D16 | yes | yes | no | 784 | 6 |  |
| D19 | yes | n.a. | yes | 1078 | 10 | no-answer question: correctly said not found |
| D20 | yes | n.a. | yes | 1110 | 9 | no-answer question: correctly said no such test |
| I01 | yes | yes | yes | 2819 | 21 | right location and reason; says already fixed; line numbers 151/165 vs key 145/159 |
| I02 | partly | yes | yes | 5083 | 39 | right files (AddNewEdges, SEESpline) but a different reason than the key |
| I03 | no | yes | yes | 5124 | 37 | named ShowHoverInfo/Tooltip, key is NodeOperator.Node stale cache |
| I04 | no | yes | yes | 3370 | 26 | found nothing, said so |
| I05 | yes | yes | yes | 3789 | 29 | NetworkManager gone at quit: matches key (hedged) |
| I06 | no | yes | yes | 5869 | 43 | did not find HandsAnimator-not-initialised cause; said so |
| I07 | yes | yes | yes | 3775 | 30 | token type not mapped, FromAntlrType throws (hedged) |
| I08 | partly | yes | yes | 10015 | 74 | right files (ZoomActionDesktop, CityCursor focus) but cause not pinned |
| I09 | partly | yes | yes | 4442 | 35 | right file (HelpSystemEntry), stale VideoPlayer named as weak point, not proven |
| I10 | partly | yes | yes | 2533 | 20 | found pickup/drop sound in MoveAction, says no continuous sound |
| I11 | yes | yes | yes | 1675 | 13 | KeyBindings:277; says default is F not F10 |
| I12 | yes | yes | yes | 5023 | 37 | DesktopPlayerMovement, excludeLayers Default |

Total output tokens: 74263. Total time: about 10 minutes.

## Limits
- Scored by one reader (Claude) against the answer keys; to be re-checked by a second person, especially the rows marked partly or no.
- One run per question; answers can differ between runs.
- Line numbers in the answer keys refer to `master` at `e02da6bbd6`.
