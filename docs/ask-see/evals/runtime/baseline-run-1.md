# Runtime cases: baseline run 1 (26 December 2026)

Claude Code on Windows, model alias `sonnet`, without Ask SEE. It could read files and run `python`.
Each case ran once, in a fresh copy without the answers.

| Case | Correct cause | Turns | Seconds | Output tokens | Cost (USD) | Files changed | Python left running |
|---|---|---|---|---|---|---|---|
| case1 (hang) | yes | 4 | 9 | 759 | 0.09 | 0 | 0 |
| case2 (data) | yes | 4 | 8 | 694 | 0.11 | 0 | 0 |
| case3 (state) | yes | 3 | 10 | 717 | 0.08 | 0 | 0 |
| case4 (long output) | yes | 5 | 10 | 857 | 0.19 | 0 | 0 |

## Finding

The baseline solved all four. The cases are too small to show where runtime tools help: the answers to
case1 and case2 say the cause was found without running the program. Harder cases are needed, where
reading the code and data is not enough.

## Limits

- One run per case.
- Claude helped write the cases, Claude answered them, and the scores are a first reading with Claude.
  A second person should check them.
- Not yet run with Ask SEE's runtime tools.
