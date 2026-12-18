"""Temporary logs ("probes") that answer runtime questions: the probe_run tool of the SEE MCP server.

A probe is a source location plus expressions: "log sum and i before line 25 of Program.cs".
probe_run inserts the probes into a disposable copy of the project, never into the user's files:

1. Copy: if the project is in a git repository, a separate repository (a shared clone of HEAD,
   not linked to the user's .git) with the files as the user has them, including uncommitted
   and untracked changes; otherwise a plain directory copy. No git hook, fsmonitor or filter of
   the project runs while the copy is made, because nothing has been allowed yet.
2. Instrument: insert one log statement before each probed line, writing a marker line to stderr.
   The marker is random for each run, so output of the program cannot be taken for a hit.
   Before anything is copied, every probe expression must pass the allowlist of probe_check: it
   may only read values (names, member access, indexing, literals, operators and calls of a fixed
   list of functions and methods), so that no harmful code can hide in a probe.
3. Confirm: SEE shows the user the exact command, the folder and every probe expression with its
   file and line (confirm_run). Without SEE, after Cancel, or without an answer in time,
   nothing runs.
4. Run the agent's command in the copy (with a timeout) and collect the marker lines in order.
   The command runs with the user's rights: only its working directory is the copy, so it could
   still change other files; that is why the user must allow it.
5. Map each probed location to a SEE node with node_at and show the execution path with show_path.
6. Delete the copy.

Known limits:

- The copy is not locked while the dialog is open. The dialog shows the copy's folder, and
  whoever can write files there (e.g. the agent with its own file tools, which its client
  normally asks about outside the working folder) could change the copy after the user saw the
  probes; the command shown is still the one that runs. Comparing the copy's files before and
  after the dialog would catch that, but is not done.
- The git copy is a shared clone: it reads the objects of the user's repository and has no ref
  there that keeps them. If the user deletes the reflog and prunes unreachable objects at once
  (git reflog expire --expire=now --all; git gc --prune=now) after moving away from the copied
  commit while a probe runs, git commands in the copy fail ("bad object HEAD"). The user's
  repository is not affected, and git's default expiry times keep the objects for weeks.
- Files tracked by Git LFS are copied as the LFS pointers in git's index, not with their content
  (as git checks them out without LFS, so that a repository with large assets is copied
  quickly). A build that needs such a file (e.g. a DLL under Plugins) fails or behaves
  differently, and a change the user made to such a file is not in the copy. probe_run says so
  in its notes. Linking the user's file instead is no option: the command could change it.
- A probe expression only reads, but reading may run code of the project: a property getter,
  __getattr__, an indexer, an operator overload, a conversion, __repr__/ToString (which the
  inserted line calls to log the value), or a project method that has an allowlisted name (an
  extension method Contains, a field Value that holds a delegate, Lazy<T>.Value, a Django
  related field that queries the database). No code of the agent runs, but such project code
  may have side effects. The agent can only choose among code the project already has.
- A probe expression can throw (d['k'], x[9], int('a'), First() on an empty list, .Value of an
  empty nullable). The exception then changes the program's path, e.g. if the program's own
  except or catch handles it. Catching it would need more than the one inserted line.
- A probe expression can use up an iterator of the program: sum(gen), list(it), any(...) or
  Count() on a one-shot IEnumerable read the values, and the program then finds the iterator
  empty.
- A probe expression can take much time or memory (10**10**9, 'a' * 10**10). The command's
  time limit and the end of the process tree cover this.

This is source-level instrumentation; it needs no debugger, so it works for every MCP client.
Only the Python standard library is used.
"""

import collections
import io
import json
import ast
import os
import re
import secrets
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import time
import tokenize
import uuid

import probe_check

MARKER = "@@SEE-PROBE@@"
"""The default marker. Every line a probe writes starts with the marker, followed by tab-separated
fields: probe id, then one value per expression. run_probes uses a random marker (new_marker)."""


def new_marker():
    """A marker for one run that the program's own output cannot contain by chance."""
    return f"@@SEE-PROBE-{secrets.token_hex(8)}@@"

ASK_SEE_LIMIT_S = 240
"""Ask SEE stops a question after this many seconds (AskSeeWindow.TimeoutSeconds)."""
CONFIRM_TIMEOUT_S = 60
"""How long the user has to allow a command in SEE's dialog."""
MAX_TIMEOUT_S = 120
"""Upper bound for timeout_s: the dialog and the run together (180 s) leave Claude a minute of the
Ask SEE limit for reading the code and answering."""
DEFAULT_TIMEOUT_S = 60
DEFAULT_MAX_HITS = 200
MAX_VALUE_LENGTH = 200
OUTPUT_TAIL_LINES = 40
MAX_LINE_LENGTH = 64 * 1024
"""Longer output lines are cut (in bytes while reading)."""
MAX_HITS_LIMIT = 10_000
"""Upper bound for max_hits, so the kept hits stay small."""
LAST_HITS = 10
"""At most this many of the hits after the first max_hits are kept and shown as last_hits."""
READ_SIZE = 64 * 1024
STOP_CHECK_S = 0.05
"""How often run_command checks whether the command must be stopped, in seconds."""
READER_GRACE_S = 5
"""How long to wait for the rest of the output after the command has ended."""
MAX_PATH_STEPS = 20
"""At most this many steps are passed to show_path; longer paths are cut."""
MAX_PROBES = 100
"""At most this many probes per run. Probes can only read values (probe_check), so the limit is no
longer about hiding code; SEE's dialog must still show every probe (the command runs only if SEE
reports that it showed them all), and a very long text makes the dialog slow."""
MAX_EXPRESSION_CHARACTERS = 10_000
"""At most this many characters of probe expressions per run, all together (see MAX_PROBES)."""

SKIPPED_DIRECTORIES = (".git", ".vs", ".idea", "bin", "obj", "Library", "Temp", "Logs", "node_modules", "__pycache__")
"""Not copied when the project is not in a git repository (build output and caches)."""

LANGUAGES = {".cs": "csharp", ".py": "python"}
"""Supported file extensions and the language of the inserted statement."""


class ProbeError(Exception):
    """A problem that prevents the probes from running; its message is meant for the agent."""


# ---------------------------------------------------------------------------
# Instrumentation
# ---------------------------------------------------------------------------

LINE_BREAK = re.compile(r"\r\n|\r|\n")
"""A line break. str.splitlines() would also split at form feeds and other separators, which
would shift the line numbers against those of the compiler and the editor."""


def split_lines(text):
    """The lines of text, each with its line break; only CR LF, CR and LF end a line."""
    lines = []
    start = 0
    for line_break in LINE_BREAK.finditer(text):
        lines.append(text[start:line_break.end()])
        start = line_break.end()
    if start < len(text):
        lines.append(text[start:])
    return lines


def statement(language, probe_id, expressions, marker=MARKER):
    """The statement that logs the values of expressions for the probe with the given id."""
    if language == "csharp":
        # global::System: a type or namespace "System" of the project must not hide the real one.
        parts = [f'"{marker}\\t{probe_id}"']
        for expression in expressions:
            # Invariant culture: 64.6 must not become "64,6" on a German system.
            # Convert.ToString returns "" for null, so null is replaced by "null" first;
            # the cast to object evaluates the expression only once.
            # Tabs and line breaks would break the marker line.
            value = (f'(global::System.Convert.ToString((object)({expression}) ?? "null", '
                     "global::System.Globalization.CultureInfo.InvariantCulture)"
                     f' ?? "null").Replace(\'\\t\', \' \').Replace(\'\\r\', \' \').Replace(\'\\n\', \' \')')
            parts.append(f'"\\t" + {value}')
        return f"global::System.Console.Error.WriteLine({' + '.join(parts)});"
    if language == "python":
        # The parentheses keep a tuple (a, b) one argument of repr.
        values = "".join(f' + "\\t" + repr(({expression})).replace("\\t", " ")' for expression in expressions)
        return f'print("{marker}\\t{probe_id}"{values}, file=__import__("sys").stderr, flush=True)'
    raise ProbeError(f"Unsupported language '{language}'.")


CSHARP_HEADER_KEYWORDS = ("if", "for", "foreach", "while", "using", "lock", "fixed")
"""C# statements whose body may be a single statement without braces, when followed by (...)."""

CSHARP_BARE_HEADERS = re.compile(r"(?:^|\W)(else|do)$")
"""C# statements whose body may be a single statement without braces, when they end a line."""

MAX_HEADER_LINES = 50
"""How many lines above a probe are searched for the start of a parenthesized statement header."""


CSHARP_CHAR = re.compile(r"'(?:\\.|[^'\\\r\n])+'")
"""A C# character literal."""


def csharp_lines(lines):
    """The code of each C# line and whether the line starts inside a comment or a string.

    Returns one (code, inside) per line. code is the line without comments, with string and
    character literals replaced by empty quotes, stripped. inside is None if the line starts
    in code, "comment" if it starts inside a /* */ comment, and "string" if it starts inside
    a verbatim (@"...") or raw (\"\"\"...\"\"\") string literal that spans several lines.
    Interpolation holes are treated as part of their string.
    """
    result = []
    state = None  # None, "comment", "verbatim" or the number of quotes closing a raw string
    for line in lines:
        inside = None if state is None else ("comment" if state == "comment" else "string")
        code = []
        i = 0
        length = len(line)
        while i < length:
            if state == "comment":
                end = line.find("*/", i)
                if end < 0:
                    break
                i = end + 2
                state = None
            elif state == "verbatim":
                end = line.find('"', i)
                while end >= 0 and line.startswith('""', end):
                    end = line.find('"', end + 2)  # "" is an escaped quote
                if end < 0:
                    break
                code.append('""')
                i = end + 1
                state = None
            elif isinstance(state, int):
                end = line.find('"' * state, i)
                if end < 0:
                    break
                code.append('""')
                i = end + state
                while i < length and line[i] == '"':
                    i += 1
                state = None
            elif line.startswith("//", i):
                break
            elif line.startswith("/*", i):
                state = "comment"
                i += 2
            else:
                prefix = re.match(r'\$*@\$*"|\$*"{3,}|\$?"', line[i:])
                if prefix:
                    token = prefix.group(0)
                    i += len(token)
                    quotes = token.count('"')
                    if "@" in token:
                        state = "verbatim"
                    elif quotes >= 3:
                        state = quotes
                    else:  # a regular string ends at its closing quote or, if unterminated, the line
                        while i < length and line[i] not in '"\r\n':
                            i += 2 if line[i] == "\\" else 1
                        i += 1
                        code.append('""')
                    continue
                char = CSHARP_CHAR.match(line, i) if line[i] == "'" else None
                if char:
                    code.append("''")
                    i = char.end()
                else:
                    code.append(line[i])
                    i += 1
        result.append(("".join(code).strip(), inside))
    return result


def csharp_code(line):
    """line without string and character literals (kept as empty quotes) and without comments."""
    return csharp_lines([line])[0][0]


def python_string_lines(text):
    """The numbers (1-based) of the lines of the Python source text that start inside a string.

    These are the lines after the first of a string literal spanning several lines (e.g. a
    docstring). If the source cannot be tokenized, the lines found up to the error are returned.
    """
    starts = {tokenize.STRING: None}
    for name in ("FSTRING", "TSTRING"):  # Python 3.12 and 3.14 split f- and t-strings into tokens
        if hasattr(tokenize, name + "_START"):
            starts[getattr(tokenize, name + "_START")] = getattr(tokenize, name + "_END")
    ends = {end: start for start, end in starts.items() if end is not None}
    inside = set()
    open_strings = []
    try:
        for token in tokenize.generate_tokens(io.StringIO(text, newline="").readline):
            if token.type == tokenize.STRING:
                inside.update(range(token.start[0] + 1, token.end[0] + 1))
            elif token.type in starts:
                open_strings.append(token.start[0])
            elif token.type in ends and open_strings:
                inside.update(range(open_strings.pop() + 1, token.end[0] + 1))
    except (tokenize.TokenError, SyntaxError):
        pass  # the compiler will report the error when the program runs
    return inside


def python_continued_lines(text):
    """Maps the number (1-based) of each line of the Python source text that continues a statement
    begun on an earlier line (inside brackets or after a backslash) to the line where that
    statement starts. If the source cannot be tokenized, the lines found up to the error are returned.
    """
    continued = {}
    start = None
    skipped = (tokenize.NL, tokenize.COMMENT, tokenize.INDENT, tokenize.DEDENT, tokenize.ENCODING)
    try:
        for token in tokenize.generate_tokens(io.StringIO(text, newline="").readline):
            if token.type in (tokenize.NEWLINE, tokenize.ENDMARKER):
                if start is not None:
                    continued.update((row, start) for row in range(start + 1, token.start[0] + 1))
                start = None
            elif token.type not in skipped and start is None:
                start = token.start[0]
    except (tokenize.TokenError, SyntaxError):
        pass  # the interpreter will report the error when the program runs
    return continued


def unbraced_header(lines, index, code_lines=None):
    """The keyword of the C# statement whose unbraced body begins at lines[index], or None.

    A statement inserted there would become the body instead, and the original body would no
    longer be controlled by the statement (e.g. it would run unconditionally after an if).
    Blank lines, comments and preprocessor lines above the probe are skipped.
    code_lines: csharp_lines(lines), if already computed.
    """
    if code_lines is None:
        code_lines = csharp_lines(lines)
    code = []  # the code of the lines above, nearest first
    for candidate in range(index - 1, max(-1, index - 1 - MAX_HEADER_LINES), -1):
        text = code_lines[candidate][0]
        if not text or text.startswith("#"):
            continue
        code.append(text)
    if not code:
        return None
    bare = CSHARP_BARE_HEADERS.search(code[0])
    if bare:
        return bare.group(1)
    if not code[0].endswith(")"):
        return None
    # Find the "(" matching the final ")" and the word before it.
    depth = 0
    for number, text in enumerate(code):
        for position in range(len(text) - 1, -1, -1):
            if text[position] == ")":
                depth += 1
            elif text[position] == "(":
                depth -= 1
                if depth == 0:
                    before = text[:position].rstrip()
                    for earlier in code[number + 1:]:
                        if before:
                            break
                        before = earlier
                    word = re.search(r"(\w+)$", before)
                    return word.group(1) if word and word.group(1) in CSHARP_HEADER_KEYWORDS else None
    return None


CSHARP_LABEL = re.compile(r"^(case\b|default\s*:)")
"""The start of a C# case or default label of a switch statement."""


def csharp_code_line(code_lines, index, step):
    """The index of the nearest line from index on (in the direction step, 1 or -1) that has code,
    skipping blank lines, comments and preprocessor lines; None if there is none."""
    while 0 <= index < len(code_lines):
        text = code_lines[index][0]
        if text and not text.startswith("#"):
            return index
        index += step
    return None


def csharp_problem(lines, index, code_lines):
    """Why a C# statement inserted before lines[index] would change what the program does or never
    run, or None. Checks the unbraced body of a statement, the expression body of a lambda, and
    case and default labels."""
    keyword = unbraced_header(lines, index, code_lines)
    if keyword:
        return (f"Line {index + 1} is where the body of an '{keyword}' starts; a probe there would become "
                f"that body and change what the program does. Probe the line of the '{keyword}' "
                "instead, or a line inside its braces.")
    above = csharp_code_line(code_lines, index - 1, -1)
    if above is not None and code_lines[above][0].endswith("=>"):
        return (f"Line {index + 1} is the expression body after '=>' (of a lambda or an expression-bodied "
                "member); a probe there would become that body, and the original expression would run at "
                "another time or not at all. Probe a line inside a block body, or the line of the statement "
                "that contains the lambda.")
    below = csharp_code_line(code_lines, index, 1)
    if below is not None and CSHARP_LABEL.match(code_lines[below][0]):
        return (f"Line {index + 1} is (or comes just before) a case or default label; a probe there would be "
                "part of the previous section, after its break, and would not run for this case. Probe the "
                "first statement after the label instead.")
    return None


def python_docstring_problem(text, line):
    """Why a Python statement inserted before the given line would turn a docstring into an
    ordinary string (so that __doc__ becomes None), or None. A file that cannot be parsed is
    not checked; the interpreter reports its error when the program runs."""
    try:
        tree = ast.parse(text)
    except (SyntaxError, ValueError):
        return None
    for node in ast.walk(tree):
        if not isinstance(node, (ast.Module, ast.ClassDef, ast.FunctionDef, ast.AsyncFunctionDef)) or not node.body:
            continue
        first = node.body[0]
        if not (isinstance(first, ast.Expr) and isinstance(first.value, ast.Constant)
                and isinstance(first.value.value, str)):
            continue
        header = 0 if isinstance(node, ast.Module) else node.lineno
        if header < line <= first.lineno:
            owner = "the module" if isinstance(node, ast.Module) else f"'{node.name}'"
            return (f"Line {line} is at or before the docstring of {owner} (line {first.lineno}); a probe there "
                    "would turn the docstring into an ordinary string, so __doc__ would be None. Probe the "
                    "first line after the docstring instead.")
    return None


CSHARP_DIRECTIVE = re.compile(r"^\s*#\s*(if|elif|else|endif)\b(.*)$")
"""A C# preprocessor directive of conditional compilation, with its condition."""


def csharp_conditions(text, line):
    """The #if, #elif and #else directives of a C# file around the start of line (1-based).

    Returns a list of (directive as written, its line), outermost first; empty if line is not
    inside conditional compilation. Directives inside comments and multi-line strings are ignored.
    """
    lines = split_lines(text)
    open_blocks = []
    for index, ((_, inside), source) in enumerate(zip(csharp_lines(lines), lines)):
        if index >= line - 1:
            break
        match = CSHARP_DIRECTIVE.match(source) if inside is None else None
        if not match:
            continue
        directive = "#" + match.group(1) + re.sub(r"//.*", "", match.group(2)).rstrip()
        if match.group(1) == "if":
            open_blocks.append((directive, index + 1))
        elif match.group(1) == "endif":
            if open_blocks:
                open_blocks.pop()
        elif open_blocks:
            open_blocks[-1] = (directive, index + 1)
    return open_blocks


CSHARP_STATEMENT_LABEL = re.compile(r"^([A-Za-z_]\w*)\s*:(?!:)")
"""A C# statement label ("retry:"); case and default labels are excluded separately."""

CSHARP_JUMP = re.compile(r"^(return|break|continue|goto|throw|yield\s+break)\b.*;$")
"""A C# statement after which the next line runs only if a jump leads there."""

PYTHON_JUMP = re.compile(r"^(return|raise|break|continue)\b")
"""A Python statement after which the next line of the same block never runs."""


def unreached_hint(text, line, language):
    """Why a probe before line (1-based) may never run although the line is compiled, or None.

    The probe goes before a statement label (a goto to the label skips it), or the line comes
    right after a return, break, continue, goto or throw of the same block (only a jump to a
    label could reach it). Used to explain a probe without hits.
    """
    lines = split_lines(text)
    if not 1 <= line <= len(lines):
        return None
    if language == "csharp":
        code_lines = csharp_lines(lines)
        below = csharp_code_line(code_lines, line - 1, 1)
        if below is not None and not CSHARP_LABEL.match(code_lines[below][0]):
            label = CSHARP_STATEMENT_LABEL.match(code_lines[below][0])
            if label:
                return (f"Line {below + 1} has the label '{label.group(1)}'; the probe goes before the label, so a "
                        f"'goto {label.group(1)}' does not run it. Probe the statement after the label instead.")
        above = csharp_code_line(code_lines, line - 2, -1)
        if above is not None:
            jump = CSHARP_JUMP.match(code_lines[above][0])
            if jump and unbraced_header(lines, above, code_lines) is None:
                return (f"Line {line} comes right after the '{jump.group(1)}' on line {above + 1}; unless a jump leads "
                        "here, it is not reached.")
        return None
    if language == "python":
        continued = python_continued_lines(text)
        code = [n for n in range(1, len(lines) + 1) if lines[n - 1].strip() and not lines[n - 1].lstrip().startswith("#")]
        own = next((n for n in code if n >= line), None)
        before = [n for n in code if n < line]
        if own is None or not before:
            return None
        start = continued.get(before[-1], before[-1])
        jump = PYTHON_JUMP.match(lines[start - 1].strip())
        indentation = lambda n: len(lines[n - 1]) - len(lines[n - 1].lstrip())
        if jump and indentation(start) == indentation(own):
            return (f"Line {line} comes right after the '{jump.group(1)}' on line {start} in the same block, so it is "
                    "never reached.")
    return None


def instrument(text, insertions, language, marker=MARKER):
    """Inserts log statements into the source text of one file.

    insertions: list of (line, probe_id, expressions); the statement goes before that line
    (1-based) with the indentation of that line, or of the closest non-blank line above it
    if that line is blank. Insertion runs bottom-up, so the given lines refer to the original file.
    The line ending style of the file is kept.

    A C# line that is the unbraced body of if, else, for, foreach, while, do, using, lock or
    fixed is rejected: the inserted statement would take the place of the body and change
    what the program does. So are the expression body of a C# lambda (after "=>"), a C# case or
    default label (the statement would belong to the previous case), a line at or before a Python
    docstring, a Python line that continues a statement (inside brackets, where the statement
    could become e.g. a list element, or after a backslash), and a line that starts inside a string literal spanning several lines (the
    statement would become part of the string) or inside a C# block comment.
    """
    newline = "\r\n" if "\r\n" in text else "\n"
    lines = split_lines(text)
    code_lines = csharp_lines(lines) if language == "csharp" else None
    string_lines = python_string_lines(text) if language == "python" else set()
    continued = python_continued_lines(text) if language == "python" else {}
    for line, _, _ in insertions:
        if not 1 <= line <= len(lines):
            raise ProbeError(f"Line {line} is outside the file (1..{len(lines)}).")
        inside = code_lines[line - 1][1] if code_lines else ("string" if line in string_lines else None)
        if inside == "string":
            raise ProbeError(f"Line {line} lies inside a string literal that spans several lines; a probe there "
                             "would become part of the string and never run. Probe a line before or after it.")
        if inside == "comment":
            raise ProbeError(f"Line {line} lies inside a /* */ comment; a probe there would never run. "
                             "Probe a line with code.")
        if line in continued:
            raise ProbeError(f"Line {line} continues the statement that starts on line {continued[line]} (inside "
                             "brackets or after a backslash); a probe there would become part of that statement, "
                             "e.g. an extra list element or argument, which changes the values without an error. "
                             f"Probe line {continued[line]} instead, or the line after the statement.")
        problem = (csharp_problem(lines, line - 1, code_lines) if language == "csharp"
                   else python_docstring_problem(text, line))
        if problem:
            raise ProbeError(problem)
    for line, probe_id, expressions in sorted(insertions, key=lambda i: i[0], reverse=True):
        indentation = ""
        for candidate in range(line - 1, -1, -1):
            if lines[candidate].strip():
                content = lines[candidate]
                indentation = content[:len(content) - len(content.lstrip())]
                break
        lines.insert(line - 1, indentation + statement(language, probe_id, expressions, marker) + newline)
    return "".join(lines)


# ---------------------------------------------------------------------------
# Disposable copy
# ---------------------------------------------------------------------------

def git(directory, *args, hooks_dir, input_bytes=None, check=True):
    """Runs git in directory and returns its completed process (stdout as bytes).

    Hooks (core.hooksPath is hooks_dir, an empty folder) and fsmonitor are switched off: both are
    programs that the repository's configuration names, and the project, with its .git, may come
    from someone else (e.g. a downloaded folder). They must not run before the user has allowed
    anything, and the copy never needs them.
    """
    env = dict(os.environ, GIT_LFS_SKIP_SMUDGE="1", GIT_TERMINAL_PROMPT="0")
    # Without input, stdin is DEVNULL: inheriting the MCP server's stdin, which another thread reads,
    # blocks starting the process on Windows.
    result = subprocess.run(["git", "-c", f"core.hooksPath={hooks_dir}", "-c", "core.fsmonitor=false",
                             "-C", directory, *args], input=input_bytes, capture_output=True, env=env,
                            **({} if input_bytes is not None else {"stdin": subprocess.DEVNULL}))
    if check and result.returncode != 0:
        raise ProbeError(f"git {' '.join(args)} failed: {result.stderr.decode('utf-8', 'replace').strip()}")
    return result


def remove_tree(path):
    """Deletes the folder path; never raises.

    On Windows, git's object files are read-only, which makes shutil.rmtree fail;
    the read-only flag is cleared and the deletion retried.
    """
    def retry_writable(function, failed_path, _):
        try:
            os.chmod(failed_path, stat.S_IWRITE)
            function(failed_path)
        except OSError:
            pass
    if sys.version_info >= (3, 12):
        shutil.rmtree(path, onexc=retry_writable)
    else:
        shutil.rmtree(path, onerror=retry_writable)


def repository_top(directory, hooks_dir):
    """The top folder of the git repository containing directory, or None if there is none."""
    try:
        result = git(directory, "rev-parse", "--show-toplevel", hooks_dir=hooks_dir, check=False)
    except OSError:
        return None  # git is not installed
    if result.returncode != 0:
        return None
    return os.path.normpath(result.stdout.decode("utf-8").strip())


def is_inside(path, folder):
    """Whether the absolute, normalized path is folder or lies inside it."""
    try:
        common = os.path.commonpath([os.path.normcase(path), os.path.normcase(folder)])
    except ValueError:
        return False  # e.g. different drives on Windows
    return common == os.path.normcase(folder)


OWNER_FILE = "see-probe-owner.txt"
"""Holds the id of the process that made a copy, in the copy's temporary folder."""


def process_alive(pid):
    """Whether a process with the id pid exists (a reused id counts as alive)."""
    if os.name == "nt":
        import ctypes
        from ctypes import wintypes
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel32.OpenProcess.restype = wintypes.HANDLE
        handle = kernel32.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            return ctypes.get_last_error() == 5  # access denied: it exists
        try:
            code = wintypes.DWORD()
            if not kernel32.GetExitCodeProcess(handle, ctypes.byref(code)):
                return True
            return code.value == 259  # STILL_ACTIVE
        finally:
            kernel32.CloseHandle(handle)
    try:
        os.kill(pid, 0)  # (on Windows, os.kill would terminate the process)
    except ProcessLookupError:
        return False
    except PermissionError:
        return True
    return True


_open_copies = set()
"""The temporary folders of the copies this process is using at the moment."""


def remove_abandoned_copies():
    """Deletes the copies whose process has ended without deleting them (e.g. killed by Ask SEE),
    and the copies of this process that close() could not delete (e.g. a build server kept a
    file open) and that are no longer in use.

    Only folders see-probe-* in the temporary folder that contain OWNER_FILE are considered,
    so other folders, and the copies of other running MCP servers, are left alone.
    """
    temp_root = tempfile.gettempdir()
    try:
        names = os.listdir(temp_root)
    except OSError:
        return
    for name in names:
        if not name.startswith("see-probe-"):
            continue
        folder = os.path.join(temp_root, name)
        try:
            with open(os.path.join(folder, OWNER_FILE), encoding="utf-8") as stream:
                owner = int(stream.read().strip())
        except (OSError, ValueError):
            continue  # not a copy, a copy of an older version, or one being made
        if owner == os.getpid() and folder not in _open_copies or owner != os.getpid() and not process_alive(owner):
            remove_copy(folder)  # if a file is still locked, the copy keeps its owner file for the next try


def remove_copy(folder):
    """Deletes the copy folder, its OWNER_FILE last; returns whether the folder is gone.

    If something cannot be deleted (e.g. a file a build server still holds open), the owner file
    stays, so that remove_abandoned_copies still recognizes the copy and deletes it later.
    """
    try:
        names = os.listdir(folder)
    except FileNotFoundError:
        return True
    except OSError:
        return False
    for name in names:
        if name != OWNER_FILE:
            remove_entry(os.path.join(folder, name))
    try:
        if os.listdir(folder) != [OWNER_FILE]:
            return False
        os.remove(os.path.join(folder, OWNER_FILE))
        os.rmdir(folder)
        return True
    except OSError:
        return not os.path.exists(folder)


def remove_entry(path):
    """Deletes the file, link or folder path; never raises. A link is deleted, not its target."""
    try:
        if os.path.islink(path) or not os.path.isdir(path):
            try:
                os.remove(path)
            except (IsADirectoryError, PermissionError):
                if os.path.islink(path) or os.path.isdir(path):
                    os.rmdir(path)  # a link to a folder on Windows
                else:
                    os.chmod(path, stat.S_IWRITE)  # read-only file on Windows
                    os.remove(path)
        else:
            remove_tree(path)
    except OSError:
        pass


def plain_name(name):
    """Whether name (as git lists it) is a path inside the repository and outside .git: relative,
    without "." or ".." parts and without a part that names .git.

    As in git's own check of index entries on Windows (core.protectNTFS), the spellings that
    Windows resolves to .git count as .git everywhere: trailing dots and spaces (".git.",
    ".git "), the short name "git~1" and an alternate data stream (".git::$INDEX_ALLOCATION").
    On Windows, a part with ":" (an alternate data stream of some file) is rejected as well.
    """
    parts = re.split(r"[\\/]", name.rstrip("/"))
    if os.path.isabs(name) or os.path.splitdrive(name)[0]:
        return False
    for part in parts:
        bare = part.split(":", 1)[0].rstrip(". ").lower()  # what Windows makes of the part
        if part in ("", ".", "..") or bare in ("", ".git", "git~1") or (os.name == "nt" and ":" in part):
            return False
    return True


def is_junction(path):
    """Whether path is a Windows junction (a mount point; os.path.islink is false for it)."""
    check = getattr(os.path, "isjunction", None)  # Python 3.12
    if check is not None:
        return check(path)
    try:
        return getattr(os.lstat(path), "st_reparse_tag", 0) == 0xA0000003  # IO_REPARSE_TAG_MOUNT_POINT
    except OSError:
        return False


def copy_folder(source, target, notes, shown=None):
    """Copies the folder source to target like shutil.copytree with symlinks=True, without
    SKIPPED_DIRECTORIES and without junctions.

    A junction is not followed: shutil.copytree would copy what it leads to (maybe a big
    folder elsewhere, or a folder containing the copy, which never ends); it is left out with
    a note. shown: how source is named in the notes (default: source).
    """
    shown = shown or source

    def ignore(folder, names):
        skipped = set(shutil.ignore_patterns(*SKIPPED_DIRECTORIES)(folder, names))
        for name in names:
            if name not in skipped and is_junction(os.path.join(folder, name)):
                skipped.add(name)
                relative = os.path.relpath(os.path.join(folder, name), source)
                notes.append(f"The junction '{os.path.join(shown, relative)}' was not copied: it leads to another "
                             "folder, which is not copied.")
        return skipped
    shutil.copytree(source, target, symlinks=True, ignore=ignore)


class DisposableCopy:
    """A temporary copy of a project folder, deleted by close().

    root is the copied project folder inside the copy; kind is "git clone" or "directory copy".
    If the project lies in a git repository with at least one commit and git does not ignore
    it, the copy is a separate repository: a shared clone of HEAD (it reads the user's objects,
    but writes its own), without remote and without checkout, filled with the user's files as
    they are (tracked, changed and untracked; not the ignored ones; files outside a sparse
    checkout as in git's index). It is not linked to the
    user's .git, so tags, branches, configuration or stashes that the command writes stay in the
    copy. Otherwise (and for projects outside git) the folder is copied, and why is given in notes.
    Files that git ignores (e.g. restored packages, bin, obj) are not copied; the command must
    restore or build them. Files tracked by Git LFS are copied as the pointers in git's index, as
    git checks them out without LFS, so that a repository with large assets is copied quickly.
    No hook, fsmonitor or filter of the user's repository runs while the copy is made: git runs
    with hooks and fsmonitor switched off, and nothing is checked out, so no smudge filter runs.
    Nothing is written outside the clone or into its .git (see _target): not through a link
    copied from the user's files, and not for an index entry that names .git in some spelling.
    Copies that a killed process could not delete are deleted when the next copy is made.
    """

    def __init__(self, project_root):
        self.project_root = os.path.normpath(os.path.abspath(project_root))
        remove_abandoned_copies()
        self.temp = tempfile.mkdtemp(prefix="see-probe-")
        _open_copies.add(self.temp)
        with open(os.path.join(self.temp, OWNER_FILE), "w", encoding="utf-8") as stream:
            stream.write(str(os.getpid()))
        self.notes = []
        self.kind = None
        try:
            # An empty folder for core.hooksPath (see git).
            self.no_hooks = os.path.join(self.temp, "no-hooks")
            os.mkdir(self.no_hooks)
            self.top = repository_top(self.project_root, self.no_hooks)
            why_not = self._why_no_clone() if self.top else None
            if self.top and not why_not:
                try:
                    self._make_clone()
                    self.kind = "git clone"
                except ProbeError as error:
                    remove_entry(os.path.join(self.temp, "repo"))
                    why_not = f"git could not make it ({error})."
            if self.kind is None:
                if why_not:
                    self.notes.append(f"The project was copied as a folder, not as a git clone: {why_not}")
                self.kind = "directory copy"
                self.root = os.path.join(self.temp, "copy")
                copy_folder(self.project_root, self.root, self.notes, shown=".")
        except BaseException:
            self.close()
            raise

    def _git(self, directory, *args, input_bytes=None, check=True):
        """git with the hooks switched off (see git)."""
        return git(directory, *args, hooks_dir=self.no_hooks, input_bytes=input_bytes, check=check)

    def _why_no_clone(self):
        """Why a git clone cannot hold the project, or None if it can."""
        if self._git(self.top, "rev-parse", "--verify", "--quiet", "HEAD", check=False).returncode != 0:
            return "the repository has no commit yet."
        relative = os.path.relpath(os.path.realpath(self.project_root), os.path.realpath(self.top))
        if relative != "." and self._git(self.top, "check-ignore", "--quiet", "--no-index", relative,
                                         check=False).returncode == 0:
            return "git ignores the project folder."
        return None

    def _make_clone(self):
        """Makes the separate repository (see the class comment) and copies the user's files into it."""
        self._remove_stale_probe_worktrees()
        head = self._git(self.top, "rev-parse", "--verify", "HEAD^{commit}").stdout.decode("utf-8").strip()
        self.repository = os.path.join(self.temp, "repo")
        # --template: an empty folder, so the clone has no hooks; --no-checkout: nothing is
        # checked out, so no filter of the project's .gitattributes runs.
        self._git(self.temp, "clone", "--quiet", "--shared", "--no-checkout", f"--template={self.no_hooks}",
                  self.top, self.repository)
        # Without a remote, a push or fetch in the copy cannot reach the user's repository.
        self._git(self.repository, "remote", "remove", "origin")
        self._git(self.repository, "update-ref", "--no-deref", "HEAD", head)
        self._git(self.repository, "read-tree", head)  # the index of HEAD; the files are not touched
        # git gives top with links resolved (e.g. /private/var instead of /var on macOS), so
        # project_root must be resolved as well, or the relative path leads out of the copy.
        self.root = os.path.join(self.repository,
                                 os.path.relpath(os.path.realpath(self.project_root), os.path.realpath(self.top)))

        # The files as the user has them: tracked ones (deleted ones are missing and skipped),
        # submodules as they are checked out, and untracked ones that git does not ignore.
        # Files outside a sparse checkout (skip-worktree) are not missing: they come from the index.
        index = self._git(self.top, "ls-files", "--stage", "-z").stdout
        tagged = self._git(self.top, "ls-files", "-t", "-z").stdout.decode("utf-8", "surrogateescape").split("\0")
        not_checked_out = {entry[2:] for entry in tagged if entry.startswith("S ")}
        submodules = set()
        names = set()
        blobs = {}  # the blob in the index of each tracked file without merge conflict
        sparse = {}  # the blob of each file outside the sparse checkout that the user's folder lacks
        executable = set()
        for entry in filter(None, index.decode("utf-8", "surrogateescape").split("\0")):
            mode, _, rest = entry.partition(" ")
            info, name = rest.split("\t", 1)
            if mode == "160000":
                submodules.add(name)
                continue
            names.add(name)
            blob, stage = info.split(" ")
            if stage != "0" or not plain_name(name):
                continue
            if os.path.lexists(os.path.join(self.top, name)):
                blobs[name] = blob
            elif name in not_checked_out and mode in ("100644", "100755"):
                sparse[name] = blob
                if mode == "100755":
                    executable.add(name)
        untracked = self._git(self.top, "ls-files", "--others", "--exclude-standard", "-z").stdout
        names.update(filter(None, untracked.decode("utf-8", "surrogateescape").split("\0")))
        lfs = self._lfs_files(sorted(blobs))
        for name in sorted(names - submodules - lfs - set(sparse)):
            self._copy_into_clone(name)
        for name in sorted(submodules):
            self._copy_into_clone(name, submodule=True)
        written = self._write_blobs({name: blobs[name] for name in lfs}) if lfs else 0
        if written:
            self.notes.append(f"{written} file(s) tracked by Git LFS were copied as their LFS pointers (as in git's "
                              "index), not with their content.")
        written = self._write_blobs(sparse, executable) if sparse else 0
        if written:
            self.notes.append(f"{written} file(s) outside the sparse checkout (not in the project folder) were copied "
                              "from git's index, as committed or staged, without line-ending conversion or filters.")

    def _lfs_files(self, names):
        """The names (tracked files) that Git LFS handles (attribute filter=lfs).

        git check-attr only reads the .gitattributes files; it runs no filter.
        """
        if not names:
            return set()
        listed = "\0".join(names).encode("utf-8", "surrogateescape") + b"\0"
        answer = self._git(self.top, "check-attr", "-z", "--stdin", "filter", input_bytes=listed).stdout
        fields = answer.decode("utf-8", "surrogateescape").split("\0")
        return {fields[i] for i in range(0, len(fields) - 2, 3) if fields[i + 2] == "lfs"}

    def _write_blobs(self, blobs, executable=()):
        """Writes each blob (name: object id) of the user's repository into the clone as file name.

        git cat-file --batch writes the objects as they are stored; it runs no filter. A blob that
        is missing is replaced by the user's file. The files named in executable get execute
        permission. Returns the number of blobs written.
        """
        order = sorted(blobs)
        written = 0
        answer = self._git(self.top, "cat-file", "--batch",
                           input_bytes="".join(blobs[name] + "\n" for name in order).encode("ascii")).stdout
        position = 0
        for name in order:
            header_end = answer.index(b"\n", position)
            header = answer[position:header_end].split()
            position = header_end + 1
            if len(header) != 3 or header[1] != b"blob":
                self._copy_into_clone(name)
                continue
            size = int(header[2])
            content = answer[position:position + size]
            position += size + 1  # the content is followed by a line break
            target = self._target(name)
            if target is not None and self._create_file(name, target, content=content):
                written += 1
                if name in executable:
                    os.chmod(target, os.stat(target).st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
        return written

    def _target(self, name):
        """The path of name in the clone if something may be created there, otherwise None.

        None, with a note, if name is no plain path inside the repository (see plain_name: git
        lists the names of the index as they are, and the index of a project from someone else may
        name "../x", an absolute path or a file in .git), or if its folder in the clone lies
        outside the clone or in its .git. That happens if a folder above it is a link copied from
        the user's files: e.g. the user replaced the tracked folder "assets" by a link to a folder
        elsewhere, and git lists both the link "assets" and the tracked files "assets/...".
        Writing through the link would change the user's files outside the copy. None without a
        note if something is there already.
        """
        if not plain_name(name):
            self.notes.append(f"'{name}' was not copied: git lists it, but it is no path inside the repository.")
            return None
        target = os.path.join(self.repository, name.rstrip("/"))
        repository = os.path.realpath(self.repository)
        folder = os.path.realpath(os.path.dirname(target))  # links resolved, also Windows' short names
        relative = os.path.relpath(folder, repository) if is_inside(folder, repository) else None
        if relative is None or os.path.normcase(relative.split(os.sep)[0]) == os.path.normcase(".git"):
            self.notes.append(f"'{name}' was not copied: a link in the copy leads its folder outside the copy "
                              "(or into its .git), and writing through it could change other files.")
            return None
        if os.path.lexists(target):
            return None
        return target

    def _create_file(self, name, target, source=None, content=None):
        """Creates the new file target (see _target) with the content of the file source or content.

        The file is created exclusively: if something appeared at target meanwhile (e.g. a link),
        nothing is written through it, and a note says so. Returns whether the file was written.
        """
        os.makedirs(os.path.dirname(target), exist_ok=True)
        flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_BINARY", 0) | getattr(os, "O_NOFOLLOW", 0)
        try:
            descriptor = os.open(target, flags, 0o666)
        except FileExistsError:
            self.notes.append(f"'{name}' was not copied: something appeared in its place in the copy.")
            return False
        with os.fdopen(descriptor, "wb") as stream:
            if source is None:
                stream.write(content)
            else:
                with open(source, "rb") as original:
                    shutil.copyfileobj(original, stream)
        if source is not None:
            shutil.copystat(source, target)  # times and permissions, as shutil.copy2
        return True

    def _copy_into_clone(self, name, submodule=False):
        """Copies the file, link or folder name (relative to the repository) into the clone.

        A folder is an untracked nested repository (git lists it, not its files) or a submodule:
        it is copied without its .git and without junctions (see copy_folder). A link is copied as
        a link, also if its target is missing. Nothing is copied where _target refuses.
        """
        target = self._target(name)
        if target is None:
            return
        source = os.path.join(self.top, name.rstrip("/"))
        if os.path.islink(source):
            os.makedirs(os.path.dirname(target), exist_ok=True)
            try:
                os.symlink(os.readlink(source), target, target_is_directory=os.path.isdir(source))
            except OSError as error:  # e.g. no right to create links on Windows
                self.notes.append(f"The link '{name}' was not copied: {error}")
        elif is_junction(source):
            self.notes.append(f"The junction '{name}' was not copied: it leads to another folder, which is not copied.")
        elif os.path.isdir(source):
            if submodule and not os.listdir(source):
                self.notes.append(f"The submodule '{name}' is not checked out, so it is empty in the copy.")
            copy_folder(source, target, self.notes, shown=name.rstrip("/"))
        elif os.path.exists(source):
            self._create_file(name, target, source=source)
        elif submodule:
            self.notes.append(f"The submodule '{name}' is not checked out, so it is empty in the copy.")

    def _remove_stale_probe_worktrees(self):
        """Removes the entries of probe worktrees that earlier versions of probe_run left in the
        repository when they crashed (this version no longer makes worktrees).

        Only an entry whose worktree was the folder "worktree" in a see-probe-* folder of the
        temporary folder, and no longer exists, is removed. git worktree prune is not used:
        it would also remove the entries of the user's own worktrees that are missing at the
        moment (e.g. on an unplugged drive), which makes these worktrees unusable.
        """
        common = self._git(self.top, "rev-parse", "--git-common-dir", check=False)
        if common.returncode != 0:
            return
        admin_root = os.path.join(self.top, common.stdout.decode("utf-8").strip(), "worktrees")
        temp_root = os.path.realpath(tempfile.gettempdir())
        try:
            names = os.listdir(admin_root)
        except OSError:
            return  # no worktrees
        for name in names:
            admin = os.path.join(admin_root, name)
            try:
                with open(os.path.join(admin, "gitdir"), encoding="utf-8") as stream:
                    worktree = os.path.dirname(os.path.normpath(stream.read().strip()))  # gitdir names <worktree>/.git
            except (OSError, UnicodeDecodeError):
                continue
            folder = os.path.dirname(worktree)
            if (os.path.basename(worktree) == "worktree" and os.path.basename(folder).startswith("see-probe-")
                    and is_inside(os.path.realpath(folder), temp_root) and not os.path.exists(worktree)
                    and not os.path.exists(os.path.join(admin, "locked"))):
                remove_tree(admin)

    def path_in_copy(self, file):
        """The copy of file, which is absolute or relative to the project folder and must lie inside it.

        The copy is returned with all links resolved. If a link in the copy (e.g. a symbolic link
        checked out by git) leads outside the copy, ProbeError is raised: writing the probes
        through it would change the user's files.
        """
        original = os.path.normpath(os.path.join(self.project_root, file))
        if not is_inside(original, self.project_root):
            raise ProbeError(f"'{file}' is not inside the project folder '{self.project_root}'.")
        copied = os.path.realpath(os.path.join(self.root, os.path.relpath(original, self.project_root)))
        if not is_inside(copied, os.path.realpath(self.temp)):
            raise ProbeError(f"'{file}' is a link (or lies in a linked folder) leading outside the disposable "
                             "copy; probing it would change the original file.")
        return copied

    def close(self):
        """Deletes the copy; never raises."""
        _open_copies.discard(self.temp)
        # If a file is still opened (e.g. by a build server), the copy keeps its owner file, and the
        # next copy deletes it.
        remove_copy(self.temp)


# ---------------------------------------------------------------------------
# Running and parsing
# ---------------------------------------------------------------------------

def kill_tree(process):
    """Kills process and all processes it started (e.g. a build started by a shell)."""
    try:
        if os.name == "nt":
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], capture_output=True,
                           stdin=subprocess.DEVNULL)
        else:
            os.killpg(process.pid, signal.SIGKILL)
    except OSError:
        process.kill()


_running = set()
"""The commands running at the moment (Popen objects), so that stop_all can kill them."""
_running_lock = threading.Lock()
_stopped = threading.Event()
"""Set by stop_all: no further command is started."""


def stop_all():
    """Kills the running commands and starts no new ones, e.g. because the MCP client is gone.

    Called by the MCP server when its input ends: Ask SEE then has stopped Claude Code (time limit
    or Stop), and nobody is waiting for the result any more. The copies are still deleted.
    """
    _stopped.set()
    with _running_lock:
        processes = list(_running)
    for process in processes:
        kill_tree(process)


class OutputCollector:
    """Takes the output of the command line by line and keeps only what the answer needs.

    The output is never kept as a whole, so a probe in a hot loop cannot exhaust the memory:
    only the first max_hits hits, the last LAST_HITS hits after them and the last OUTPUT_TAIL_LINES
    lines without a marker are kept; the other hits are only counted. Lines are cut to
    MAX_LINE_LENGTH characters. limit_reached is set once max_hits hits were seen.
    probes: the normalized probes (dicts with file, line, expressions), indexed by probe id.
    marker: the marker of the run (see new_marker); only lines with it count as hits.
    """

    def __init__(self, probes, max_hits, marker=MARKER):
        self.probes = probes
        self.marker = marker
        self.max_hits = max_hits
        self.hits = []
        self.total = 0
        self.counts = [0] * len(probes)
        self.last = collections.deque(maxlen=LAST_HITS)
        self.tail = collections.deque(maxlen=OUTPUT_TAIL_LINES)
        self.limit_reached = threading.Event()
        self.closed = False
        self.lock = threading.Lock()

    def close(self):
        """Ignores all further output, e.g. of a process the command left running."""
        with self.lock:
            self.closed = True

    def add_line(self, raw):
        """Takes one line of output (without its line break)."""
        with self.lock:
            if not self.closed:
                self._add_line(raw)

    def _add_line(self, raw):
        start = raw.find(self.marker)
        if start < 0:
            self.tail.append(raw[:MAX_LINE_LENGTH])
            return
        fields = raw[start + len(self.marker):].split("\t")[1:]
        if not fields or not fields[0].isdigit() or int(fields[0]) >= len(self.probes):
            return
        probe_id = int(fields[0])
        self.total += 1
        self.counts[probe_id] += 1
        if len(self.hits) < self.max_hits:
            self.hits.append(self._hit(self.total, probe_id, fields[1:]))
        else:
            self.last.append((self.total, probe_id, fields[1:]))  # turned into hits only when asked for
        if self.total >= self.max_hits:
            self.limit_reached.set()

    def _hit(self, seq, probe_id, values):
        probe = self.probes[probe_id]
        return {"seq": seq, "file": probe["file"], "line": probe["line"],
                "values": {expression: shorten(value) for expression, value in zip(probe["expressions"], values)}}

    def last_hits(self):
        """The last LAST_HITS hits after the first max_hits, oldest first."""
        with self.lock:
            return [self._hit(*entry) for entry in self.last]

    def read(self, stream):
        """Reads stream (bytes) to its end and adds its lines; a line longer than MAX_LINE_LENGTH bytes is cut."""
        line = bytearray()
        cut = False
        while True:
            chunk = stream.read1(READ_SIZE) if hasattr(stream, "read1") else stream.read(READ_SIZE)
            if not chunk:
                break
            pieces = chunk.split(b"\n")
            for index, piece in enumerate(pieces):
                if not cut:
                    line += piece[:MAX_LINE_LENGTH - len(line)]
                    cut = len(line) >= MAX_LINE_LENGTH
                if index < len(pieces) - 1:  # the piece ended with a line break
                    self.add_line(decode_output(bytes(line)).rstrip("\r"))
                    line.clear()
                    cut = False
        if line:
            self.add_line(decode_output(bytes(line)).rstrip("\r"))

    def tail_text(self):
        """The kept lines without a marker."""
        return "\n".join(self.tail)


def output_encoding():
    """The encoding programs use for redirected output if not UTF-8: on Windows the console's
    code page (the OEM code page without a console, e.g. cp850), elsewhere the locale's."""
    if os.name == "nt":
        try:
            import ctypes
            page = ctypes.windll.kernel32.GetConsoleOutputCP() or ctypes.windll.kernel32.GetOEMCP()
            return f"cp{page}"
        except (OSError, AttributeError):
            pass
    import locale
    return locale.getpreferredencoding(False) or "latin-1"


def decode_output(raw):
    """Decodes one output line: as UTF-8 if it is valid UTF-8, otherwise with output_encoding().

    .NET and many other programs write redirected output in the console's code page on Windows,
    so umlauts in values would be garbled if read as UTF-8.
    """
    try:
        return raw.decode("utf-8")
    except UnicodeDecodeError:
        try:
            return raw.decode(output_encoding(), errors="replace")
        except LookupError:
            return raw.decode("utf-8", errors="replace")


def run_command(command, directory, timeout_s, collector, shell=True):
    """Runs command in directory; returns (exit code or None, why it was stopped or None).

    command is a string for the system shell, or (with shell false) a list of arguments.
    stdout and stderr are merged, so the marker lines keep their order relative to the program
    output. The output is passed to collector while the command runs. The command and all
    processes it started are killed after timeout_s ("timeout") or as soon as the collector has
    seen max_hits hits ("hit_limit"), so a program that hangs in a probed loop answers at once.
    Raises ProbeError if stop_all was called before; a command running when stop_all is
    called is killed.
    """
    with _running_lock:
        if _stopped.is_set():
            raise ProbeError("The MCP client has closed the connection; the command was not run.")
        process = subprocess.Popen(
            command, shell=shell, cwd=directory,
            stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
            # Python writes UTF-8 then, whatever the console's code page is.
            env=dict(os.environ, GIT_LFS_SKIP_SMUDGE="1", PYTHONIOENCODING="utf-8"),
            start_new_session=os.name != "nt",
        )
        _running.add(process)
    reader = threading.Thread(target=collector.read, args=(process.stdout,), daemon=True)
    reader.start()
    deadline = time.monotonic() + timeout_s
    stopped = None
    try:
        while stopped is None:
            try:
                process.wait(timeout=max(0.0, min(STOP_CHECK_S, deadline - time.monotonic())))
                break
            except subprocess.TimeoutExpired:
                if collector.limit_reached.is_set():
                    stopped = "hit_limit"
                elif time.monotonic() >= deadline:
                    stopped = "timeout"
        if stopped:
            kill_tree(process)
            process.wait()
    finally:
        with _running_lock:
            _running.discard(process)
    # A process the command left running in the background may keep the output open;
    # its output is not waited for.
    reader.join(READER_GRACE_S)
    collector.close()
    if not reader.is_alive():
        process.stdout.close()
    return (None if stopped else process.returncode), stopped


class LocalRunner:
    """Runs the command directly on this computer, in the system shell (cmd.exe on Windows)."""

    name = "local"

    def check(self):
        """Raises ProbeError if the runner cannot be used; nothing to check for local runs."""

    def run(self, command, directory, timeout_s, collector):
        """Runs command in directory; returns (exit code or None, why stopped or None). See run_command."""
        return run_command(command, directory, timeout_s, collector)


class DockerRunner:
    """Runs the command in a throw-away Docker container instead of on this computer.

    The container has no network, sees only the disposable copy (mounted at /work, its working
    directory), runs without capabilities and with limited memory, processes and CPUs, and is
    removed afterwards; on timeout or at the hit limit it is killed. The command runs in /bin/sh.
    """

    name = "docker"
    MOUNT = "/work"
    MEMORY = "2g"
    PIDS = "512"
    CPUS = "2"

    def __init__(self, image, docker="docker"):
        if not isinstance(image, str) or not image.strip() or image.startswith("-"):
            raise ProbeError("runner 'docker' needs image, e.g. 'mcr.microsoft.com/dotnet/sdk:8.0' "
                             "or 'python:3.12-slim'.")
        self.image = image.strip()
        self.docker = docker
        self.container = f"see-probe-{uuid.uuid4().hex[:12]}"

    def check(self):
        """Raises ProbeError if Docker is not running or the image is not on this computer.

        Images are never pulled here: a pull needs the network and may take longer than the run.
        """
        try:
            info = subprocess.run([self.docker, "info", "--format", "{{.ServerVersion}}"],
                                  capture_output=True, timeout=30, stdin=subprocess.DEVNULL)
        except (OSError, subprocess.TimeoutExpired) as error:
            raise ProbeError(f"Docker is not available ({error}); install and start Docker, "
                             "or use runner 'local'.") from None
        if info.returncode != 0:
            raise ProbeError("The Docker engine is not running; start Docker Desktop (or the Docker service), "
                             "or use runner 'local'.")
        image = subprocess.run([self.docker, "image", "inspect", "--format", "{{.Id}}", self.image],
                               capture_output=True, timeout=30, stdin=subprocess.DEVNULL)
        if image.returncode != 0:
            raise ProbeError(f"The Docker image '{self.image}' is not on this computer. Ask the user to run "
                             f"'docker pull {self.image}' once; probe_run does not download images.")

    def arguments(self, command, directory):
        """The arguments of docker run for command in the copy directory."""
        arguments = [
            self.docker, "run", "--rm", "--name", self.container,
            "--network", "none",
            "--pull", "never",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "--memory", self.MEMORY, "--pids-limit", self.PIDS, "--cpus", self.CPUS,
            "--volume", f"{os.path.abspath(directory)}:{self.MOUNT}",
            "--workdir", self.MOUNT,
            # Writable home for tools such as dotnet and pip, which the image's user may lack.
            "--env", "HOME=/tmp", "--env", "DOTNET_CLI_HOME=/tmp", "--env", "DOTNET_CLI_TELEMETRY_OPTOUT=1",
            "--env", "DOTNET_NOLOGO=1", "--env", "PYTHONUNBUFFERED=1",
        ]
        if hasattr(os, "getuid"):
            # Files the build writes into the copy must stay deletable by this user.
            arguments += ["--user", f"{os.getuid()}:{os.getgid()}"]
        return arguments + ["--entrypoint", "/bin/sh", self.image, "-c", command]

    def run(self, command, directory, timeout_s, collector):
        """Runs command in a container; returns (exit code or None, why stopped or None). See run_command."""
        try:
            return run_command(self.arguments(command, directory), directory, timeout_s, collector, shell=False)
        finally:
            # Killing the docker client does not stop the container; remove it in any case,
            # without hiding the result of the run if that fails.
            try:
                subprocess.run([self.docker, "rm", "--force", self.container], capture_output=True, timeout=60,
                               stdin=subprocess.DEVNULL)
            except (OSError, subprocess.TimeoutExpired):
                pass


def make_runner(arguments):
    """The runner the arguments ask for: runner 'local' (default) or 'docker' with image."""
    runner = arguments.get("runner") or "local"
    if runner == "local":
        return LocalRunner()
    if runner == "docker":
        return DockerRunner(arguments.get("image"))
    raise ProbeError(f"Unknown runner '{runner}'; use 'local' or 'docker'.")


def parse_hits(output, probes, max_hits, marker=MARKER):
    """The marker lines in the text output as hits, in order; see OutputCollector.

    Returns (hits, total number of hits, number of hits per probe id).
    """
    collector = OutputCollector(probes, max_hits, marker)
    for raw in output.splitlines():
        collector.add_line(raw)
    return collector.hits, collector.total, collector.counts


def shorten(value):
    """value cut to MAX_VALUE_LENGTH characters."""
    return value if len(value) <= MAX_VALUE_LENGTH else value[:MAX_VALUE_LENGTH] + "…"


def collapse(sequence):
    """sequence without consecutive repetitions and without None."""
    result = []
    for item in sequence:
        if item is not None and (not result or result[-1] != item):
            result.append(item)
    return result


# ---------------------------------------------------------------------------
# The tool
# ---------------------------------------------------------------------------

def normalize_probes(raw_probes):
    """Checks the probes argument and returns a list of dicts with file, line and expressions."""
    if not isinstance(raw_probes, list) or not raw_probes:
        raise ProbeError("probes must be a non-empty list of {file, line, expressions}.")
    if len(raw_probes) > MAX_PROBES:
        raise ProbeError(f"At most {MAX_PROBES} probes per run (got {len(raw_probes)}), so that SEE's dialog can show "
                         "all of them. Probe fewer lines.")
    probes = []
    for raw in raw_probes:
        if not isinstance(raw, dict) or not raw.get("file") or not isinstance(raw.get("line"), int):
            raise ProbeError(f"Each probe needs file (string) and line (integer), got {json.dumps(raw)}.")
        expressions = raw.get("expressions") or []
        if not isinstance(expressions, list) or not all(isinstance(e, str) and e.strip() for e in expressions):
            raise ProbeError(f"expressions of the probe at {raw['file']}:{raw['line']} must be a list of strings.")
        language = LANGUAGES.get(os.path.splitext(raw["file"])[1].lower())
        if language is None:
            raise ProbeError(f"Cannot probe '{raw['file']}': only {', '.join(sorted(LANGUAGES))} files are supported.")
        for expression in expressions:
            try:
                probe_check.check_expression(expression, language)
            except probe_check.ForbiddenExpression as forbidden:
                raise ProbeError(f"The probe expression {json.dumps(expression)} at {raw['file']}:{raw['line']} is "
                                 f"rejected: {forbidden}. {probe_check.ALLOWED_SUMMARY}") from None
        probes.append({"file": raw["file"], "line": raw["line"], "expressions": expressions, "language": language})
    characters = sum(len(expression) for p in probes for expression in p["expressions"])
    if characters > MAX_EXPRESSION_CHARACTERS:
        raise ProbeError(f"The probe expressions have {characters} characters together; at most "
                         f"{MAX_EXPRESSION_CHARACTERS} per run, so that SEE's dialog can show all of them.")
    return probes


def project_root_from_see(probes, see):
    """The project folder of the probes: the source code directory of the city that contains them.

    Used when root is not given. Each probe's file is replaced by the path of its node in that
    city, which is relative to the source code directory. Raises ProbeError if SEE cannot tell.
    """
    is_error, text = see("node_at", {"locations": [{"file": p["file"], "line": p["line"]} for p in probes]})
    try:
        answer = json.loads(text)
    except json.JSONDecodeError:
        raise ProbeError(f"root was not given, and SEE cannot tell the project folder: {text}") from None
    located_all = answer.get("locations") or []
    if len(located_all) != len(probes):
        raise ProbeError(f"root was not given, and SEE cannot tell the project folder: {answer.get('message', text)}")

    roots = {}
    for probe, located in zip(probes, located_all):
        if not located.get("ok"):
            raise ProbeError(f"root was not given, and no city in SEE knows {probe['file']}: {located.get('message')}")
        directory = located.get("source_directory")
        if not directory:
            raise ProbeError(f"City '{located.get('city')}' has no source code directory; give root.")
        roots.setdefault(os.path.normcase(os.path.normpath(directory)), directory)
        probe["file"] = (located.get("node") or {}).get("file") or probe["file"]
    if len(roots) > 1:
        raise ProbeError(f"The probes lie in several projects ({', '.join(roots.values())}); "
                         "probe one project at a time or give root.")
    return next(iter(roots.values()))


def instrument_copy(copy, probes, marker=MARKER):
    """Inserts the statements of all probes, writing marker, into the files of copy."""
    by_file = {}
    for probe_id, probe in enumerate(probes):
        by_file.setdefault(copy.path_in_copy(probe["file"]), []).append((probe_id, probe))
    for path, entries in by_file.items():
        if not os.path.isfile(path):
            raise ProbeError(f"File not found in the project: {entries[0][1]['file']}")
        with open(path, "rb") as stream:
            data = stream.read()
        text, encoding = decode_source(data)
        for _, probe in entries:
            if probe["language"] == "csharp":
                probe["_conditions"] = csharp_conditions(text, probe["line"])
            probe["_unreached"] = unreached_hint(text, probe["line"], probe["language"])
        try:
            text = instrument(text, [(p["line"], i, p["expressions"]) for i, p in entries], entries[0][1]["language"],
                              marker)
            encoded = text.encode(encoding)
        except ProbeError as error:
            raise ProbeError(f"{entries[0][1]['file']}: {error}") from None
        except UnicodeEncodeError:
            raise ProbeError(f"{entries[0][1]['file']}: an expression contains characters that the file's "
                             f"encoding {encoding} cannot hold.") from None
        with open(path, "wb") as stream:
            stream.write(encoded)


SOURCE_ENCODINGS = ("utf-8", "cp1252", "latin-1")
"""Encodings tried for a source file without byte order mark, in this order; latin-1 accepts any bytes."""


def decode_source(data):
    """Decodes a source file; returns (text, the encoding to write it back with).

    Files with a byte order mark keep it. Other files are read as UTF-8 or, failing that, as
    Windows-1252 (older C# files with umlauts) or Latin-1, and written back the same way, so
    that their other characters stay unchanged.
    """
    for bom, encoding in ((b"\xef\xbb\xbf", "utf-8-sig"), (b"\xff\xfe", "utf-16"), (b"\xfe\xff", "utf-16")):
        if data.startswith(bom):
            return data.decode(encoding), encoding
    for encoding in SOURCE_ENCODINGS:
        try:
            return data.decode(encoding), encoding
        except UnicodeDecodeError:
            continue
    raise AssertionError("latin-1 decodes any bytes")


def show_in_see(see, project_root, probes, hits, show_path):
    """Maps the probed locations to SEE nodes and, if wanted, shows the path of the hits.

    Adds node_id/node_name/match to each probe; returns (path of node ids, message about SEE).
    """
    locations = [{"file": os.path.join(project_root, p["file"]), "line": p["line"]} for p in probes]
    is_error, text = see("node_at", {"locations": locations})
    try:
        answer = json.loads(text)
    except json.JSONDecodeError:
        return [], f"SEE not used: {text}"
    for probe, located in zip(probes, answer.get("locations", [])):
        if located.get("ok"):
            probe["node_id"] = located.get("focus_id")
            probe["node_name"] = (located.get("node") or {}).get("name")
            probe["match"] = located.get("match")
    if is_error and not answer.get("locations"):
        return [], f"SEE could not map the probes: {answer.get('message', text)}"

    node_of = {(p["file"], p["line"]): p.get("node_id") for p in probes}
    path = collapse(node_of[(h["file"], h["line"])] for h in hits)
    if not show_path:
        return path, "Path not shown (show_path is false)."
    if len(path) < 2:
        return path, "Path not shown: the hits lie in fewer than two SEE nodes."
    shown = path[:MAX_PATH_STEPS]
    # exact: the observed sequence only; SEE must not insert nodes that were never hit.
    is_error, text = see("show_path", {"targets": shown, "exact": True})
    try:
        message = json.loads(text).get("message", text)
    except json.JSONDecodeError:
        message = text
    cut = f" (first {MAX_PATH_STEPS} of {len(path)} steps)" if len(path) > MAX_PATH_STEPS else ""
    return path, ("show_path failed: " if is_error else f"show_path{cut}: ") + message


def positive_int(arguments, name, default):
    """The integer argument name (at least 1), or default if it is missing; ProbeError if it is invalid."""
    value = arguments.get(name)
    if value is None:
        return default
    if isinstance(value, bool) or not isinstance(value, (int, float, str)):
        raise ProbeError(f"{name} must be a positive integer, got {json.dumps(value)}.")
    try:
        number = int(value)
    except ValueError:
        raise ProbeError(f"{name} must be a positive integer, got {json.dumps(value)}.") from None
    if number < 1:
        raise ProbeError(f"{name} must be at least 1, got {number}.")
    return number


CONFIRMATION_MESSAGES = {
    "cancelled": "The user cancelled the command in SEE, so it was not run. Do not run it again unless the user "
                 "asks; tell the user what you wanted to run and why.",
    "no_answer": f"The user did not answer SEE's dialog within {CONFIRM_TIMEOUT_S} s, so the command was not run. "
                 "Tell the user what you wanted to run; they can ask again.",
    "stopped": "The question was stopped while SEE asked the user, so the command was not run.",
}
"""What the agent is told when the user did not allow a command, by the answer of confirm_run."""


def confirm(see, command, copy, project_root, probes, runner=None):
    """Asks the user in SEE whether command may run in the copy; returns (allowed, answer, message).

    The dialog shows the command and every probe expression with its file and line: the
    expressions run in the program too, although probe_check allows only expressions that read. Without SEE (not running, or too old to show the
    expressions), nothing may run: SEE is the only place where the user can see and allow it.
    After stop_all, nothing is asked and nothing may run. runner (LocalRunner or DockerRunner) is
    named in the dialog, so the user sees whether the command runs on this computer or in a container.
    """
    if _stopped.is_set():
        return False, "stopped", CONFIRMATION_MESSAGES["stopped"]
    where = (f"probe_run, in a Docker container of {runner.image} without network"
             if getattr(runner, "name", "local") == "docker" else "probe_run, on this computer")
    shown = [{"file": p["file"], "line": p["line"], "language": p["language"], "expressions": p["expressions"]}
             for p in probes]
    is_error, text = see("confirm_run", {"command": command, "working_directory": copy.root, "copy_of": project_root,
                                         "requested_by": where, "timeout_s": CONFIRM_TIMEOUT_S,
                                         "probes": shown})
    if _stopped.is_set():  # stopped while the dialog was open
        return False, "stopped", CONFIRMATION_MESSAGES["stopped"]
    try:
        answer = json.loads(text)
    except json.JSONDecodeError:
        answer = {}
    if not isinstance(answer, dict):
        answer = {}
    if not is_error and answer.get("run") is True:
        if answer.get("probes_shown") != len(shown):
            return False, "unavailable", ("SEE did not show the probe expressions to the user, so the command was not "
                                          "run. SEE must be updated to the version of this MCP server.")
        return True, "run", None
    name = answer.get("answer")
    if not is_error and name in CONFIRMATION_MESSAGES:
        return False, name, CONFIRMATION_MESSAGES[name]
    return False, "unavailable", (f"SEE could not ask the user to allow the command, so it was not run: "
                                  f"{answer.get('message', text)} probe_run needs SEE in Play mode, because the "
                                  "user must confirm each command there.")


def run_probes(arguments, see):
    """Runs the probe_run tool; see(tool, args) sends a command to SEE and returns (is_error, text).

    A command runs only after the user has allowed it in SEE (see confirm). Returns the answer as
    a dict; ok is false if the probes could not run, the user did not allow the command, or the
    command failed without reaching any probe.
    """
    command = arguments.get("command")
    probes = normalize_probes(arguments.get("probes"))
    if not isinstance(command, str) or not command.strip():
        raise ProbeError("command (the shell command that builds and runs the program) is required.")
    # Without root, the project is the one loaded in SEE, not the folder the MCP server runs in.
    project_root = os.path.abspath(arguments.get("root") or project_root_from_see(probes, see))
    if not os.path.isdir(project_root):
        raise ProbeError(f"Project folder not found: {project_root}")
    requested_timeout_s = positive_int(arguments, "timeout_s", DEFAULT_TIMEOUT_S)
    timeout_s = min(requested_timeout_s, MAX_TIMEOUT_S)
    max_hits = min(positive_int(arguments, "max_hits", DEFAULT_MAX_HITS), MAX_HITS_LIMIT)
    runner = make_runner(arguments)
    runner.check()

    marker = new_marker()
    copy = DisposableCopy(project_root)
    try:
        instrument_copy(copy, probes, marker)
        allowed, confirmation, refusal = confirm(see, command, copy, project_root, probes, runner)
        if not allowed:
            return {"ok": False, "run": False, "confirmation": confirmation, "message": refusal,
                    "command": command, "root": project_root}
        collector = OutputCollector(probes, max_hits, marker)
        exit_code, stopped = runner.run(command, copy.root, timeout_s, collector)
    finally:
        copy.close()

    hits, total, counts, last_hits = collector.hits, collector.total, collector.counts, collector.last_hits()
    for probe, count in zip(probes, counts):
        probe["hits"] = count
        del probe["language"]
        conditions = probe.pop("_conditions", None)
        hint = probe.pop("_unreached", None)
        notes = []
        if count == 0 and conditions:
            shown = ", inside ".join(f"'{directive}' (line {line})" for directive, line in reversed(conditions))
            notes.append(f"Line {probe['line']} is inside {shown}: if that condition is false in this build, "
                         "the line is not compiled and the probe cannot be reached.")
        if count == 0 and hint:
            notes.append(hint)
        if notes:
            probe["note"] = " ".join(notes)
    path, see_message = show_in_see(see, project_root, probes, hits, arguments.get("show_path", True)) \
        if hits else ([], "SEE not used: no hits.")

    timed_out = stopped == "timeout"
    failed = total == 0 and (timed_out or exit_code != 0)
    if stopped == "hit_limit":
        message = (f"Stopped the program when the hit limit max_hits={max_hits} was reached; {total} hit(s) "
                   f"were counted until it ended. Showing the first {len(hits)}"
                   + (f" and the last {len(last_hits)} (last_hits: where the program was when stopped)"
                      if last_hits else "")
                   + ". Raise max_hits to let it run further.")
    elif timed_out:
        message = f"Timed out after {timeout_s} s; {total} hit(s) before that."
    elif total == 0:
        message = (f"The command failed with exit code {exit_code} before any probe was reached "
                   "(e.g. a build error, maybe caused by an inserted line; see output_tail)."
                   if exit_code != 0 else "The command ran, but no probe was reached.")
        if any("note" in p for p in probes):
            message += " See the note of the probes."
    else:
        message = f"{total} hit(s)" + (f", showing the first {max_hits}" if total > max_hits else "") + "."
    answer = {
        "ok": not failed,
        "message": message,
        "root": project_root,
        "copy": copy.kind,
        "runner": runner.name,
        "exit_code": exit_code,
        "timed_out": timed_out,
        "stopped_at_hit_limit": stopped == "hit_limit",
        "hits_total": total,
        "hits": hits,
        "probes": probes,
        "path": path,
        "see": see_message,
    }
    if last_hits:
        answer["last_hits"] = last_hits
    if copy.notes:
        answer["copy_notes"] = copy.notes
    if timeout_s < requested_timeout_s:
        answer["timeout_note"] = (f"timeout_s was lowered from {requested_timeout_s} to {MAX_TIMEOUT_S} s, the most "
                                  "that fits Ask SEE's time limit.")
    if failed or total == 0 or exit_code != 0:
        answer["output_tail"] = collector.tail_text()
    return answer


def run_tool(arguments, see):
    """The MCP entry point: returns (is_error, text for the agent)."""
    try:
        answer = run_probes(arguments, see)
    except ProbeError as error:
        answer = {"ok": False, "message": str(error)}
    except OSError as error:
        answer = {"ok": False, "message": f"{type(error).__name__}: {error}"}
    return not answer["ok"], json.dumps(answer, indent=1, ensure_ascii=False)


TOOL = {
    "name": "probe_run",
    "description": (
        "Answer runtime questions (which code runs, in which order, with which values) by adding temporary "
        "log statements and running the program. The probes are inserted into a disposable copy of the project "
        "(a separate git clone with the user's current files, or a folder copy outside git), and the command runs in "
        "that copy; files git ignores (e.g. restored packages, bin, obj) are not copied, so the command must restore "
        "and build. SEE first shows the "
        "user the exact command, the folder and every expression with its file and line; the command runs only if the user presses Run (within "
        f"{CONFIRM_TIMEOUT_S} s), and then with the user's rights. So keep the command a plain build-and-run "
        "command inside the copy: no absolute paths outside it, no git, no downloads. If the user declines, "
        "do not retry the same command. Probe expressions may only read values: names, member access, indexing, "
        "literals, operators, and calls of a fixed list of functions and methods (Python: len, min, max, sum, sorted, "
        "str, repr, isinstance, ... and startswith, split, strip, keys, values, items, ...; C#: Contains, StartsWith, "
        "IndexOf, Substring, ToString, ContainsKey, Count(), Any(), First(), string.Join, Math.Max, casts to built-in "
        "types, is null); anything else (assignment, lambdas, new, imports, comments, generic calls) is rejected with "
        "the forbidden part named. Avoid probing an iterator the program still reads (it would be used up). "
        "Each probe logs its expressions "
        "just BEFORE the given line, so pick a line that is a statement inside a method body (not a "
        "declaration, brace, else or case line) where the expressions are in scope; the unbraced body of a C# "
        "if, else or loop, the expression body after a C# '=>', a C# case/default label, a line at or before a "
        "Python docstring and a Python line inside a statement that spans several lines are rejected, because a probe there would change the program or never run. Supports C# (.cs) and "
        "Python (.py). Returns the hits in execution order with their values, the SEE node of each probe, and "
        "shows the execution path in SEE. If the command fails, output_tail shows why (e.g. a compile error "
        "from an inserted line: move the probe)."
    ),
    "inputSchema": {
        "type": "object",
        "properties": {
            "command": {"type": "string",
                        "description": "Shell command that builds and runs the program, executed in the copy "
                                       "of root (runner local: cmd.exe on Windows, so chain with &&; "
                                       "runner docker: /bin/sh in the container)."},
            "runner": {"type": "string", "enum": ["local", "docker"],
                       "description": "Where the command runs. local (default): on this computer. docker: in a "
                                      "throw-away container without network that sees only the copy; needs image "
                                      "and a running Docker. Prefer docker for untrusted projects. Without "
                                      "network, nothing can be downloaded: a build that must restore packages "
                                      "(dotnet restore, pip install) fails there; use local then (SEE asks the "
                                      "user before it runs)."},
            "image": {"type": "string",
                      "description": "Docker image for runner docker, already pulled, e.g. "
                                     "'mcr.microsoft.com/dotnet/sdk:8.0' or 'python:3.12-slim'."},
            "root": {"type": "string",
                     "description": "Project folder. Default: the source code directory of the SEE city "
                                    "whose graph contains the probed files (see status)."},
            "probes": {
                "type": "array",
                "description": f"At most {MAX_PROBES} probes, with at most {MAX_EXPRESSION_CHARACTERS} characters "
                               "of expressions together.",
                "items": {
                    "type": "object",
                    "properties": {
                        "file": {"type": "string",
                                 "description": "Path relative to root, or absolute inside it. Without root, "
                                                "a file name a city knows (e.g. 'Program.cs') is enough."},
                        "line": {"type": "integer", "description": "The values are logged before this line (1-based)."},
                        "expressions": {"type": "array", "items": {"type": "string"},
                                        "description": "Expressions to log, e.g. [\"sum\", \"i\"]; may be empty; "
                                                       "each may only read values (see above)."},
                    },
                    "required": ["file", "line"],
                },
            },
            "timeout_s": {"type": "integer",
                          "description": f"Time limit of the command in seconds (default {DEFAULT_TIMEOUT_S}, at most "
                                         f"{MAX_TIMEOUT_S}; larger values are lowered, because Ask SEE stops a "
                                         f"question after {ASK_SEE_LIMIT_S} s and the user may take up to "
                                         f"{CONFIRM_TIMEOUT_S} s to confirm)."},
            "max_hits": {"type": "integer", "description": f"Hit limit (default {DEFAULT_MAX_HITS}, at most "
                                                                f"{MAX_HITS_LIMIT}). Once it is reached, the program is "
                                                                "stopped; the "
                                                                "first max_hits hits are returned, and last_hits shows "
                                                                f"up to {LAST_HITS} later ones: where the program was "
                                                                "then. Raise it if later code must be reached."},
            "show_path": {"type": "boolean", "description": "Show the execution path in SEE (default true)."},
        },
        "required": ["command", "probes"],
    },
}


if __name__ == "__main__":
    # Manual use: python probe.py '<arguments as JSON>' (without SEE). The person typing the
    # command line has chosen the command, so it counts as confirmed.
    def without_see(tool, args):
        if tool == "confirm_run":
            return False, json.dumps({"ok": True, "run": True, "answer": "run"})
        return True, "SEE is not used from the command line."
    print(run_tool(json.loads(sys.argv[1]), without_see)[1])
