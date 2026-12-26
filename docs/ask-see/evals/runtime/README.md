# Ask SEE runtime cases

For Epic 4 (#1079), sub-issue #1123. Four small Python programs with a known runtime bug.
Drafted with Claude (Anthropic).

## How to run a case

Copy ONE case folder to an empty place outside the repository and start the assistant there.
It must not see `ANSWERS.md` or `baseline-run-1.md`. Never change a question after seeing a result.

| Case | Question |
|---|---|
| case1 | Running python main.py never finishes. Why? |
| case2 | python main.py prints a total of 41923.80, but accounting expects 39448.80. Why? |
| case3 | python main.py reports 6260 total bytes. Is that right? If not, why? |
| case4 | Why does python main.py end with a negative account? |

The assistant is also told: "The program is in this folder. You may run it with python. Name the line of
code or data that causes the behaviour. If you are not sure, say so."

Record per run: correct cause (yes/partly/no), tokens, time, files changed, processes left running.
