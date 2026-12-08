"""Temporary logs ("probes") that answer runtime questions: the probe_run tool of the SEE MCP server.

A probe is a source location plus expressions: "log sum and i before line 25 of Program.cs".
probe_run never touches the user's files. It works in a disposable copy of the project:

1. Copy: a git worktree if the project is in a git repository (plus the uncommitted and
   untracked changes, so the run uses the code the user sees), otherwise a plain directory copy.
2. Instrument: insert one log statement before each probed line, writing a marker line to stderr.
3. Run the user's command in the copy (with a timeout) and collect the marker lines in order.
4. Map each probed location to a SEE node with node_at and show the execution path with show_path.
5. Delete the copy.

This is source-level instrumentation; it needs no debugger, so it works for every MCP client.
Only the Python standard library is used.
"""

import collections
import json
import os
import re
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import time
import uuid

MARKER = "@@SEE-PROBE@@"
"""Starts every line a probe writes; followed by tab-separated fields: probe id, then one value per expression."""

DEFAULT_TIMEOUT_S = 120
DEFAULT_MAX_HITS = 200
MAX_VALUE_LENGTH = 200
OUTPUT_TAIL_LINES = 40
MAX_LINE_LENGTH = 64 * 1024
"""Longer output lines are cut (in bytes while reading)."""
MAX_HITS_LIMIT = 10_000
LAST_HITS = 10
"""At most this many of the hits after the first max_hits are kept and shown as last_hits."""
"""Upper bound for max_hits, so the kept hits stay small."""
READ_SIZE = 64 * 1024
STOP_CHECK_S = 0.05
"""How often run_command checks whether the command must be stopped, in seconds."""
READER_GRACE_S = 5
"""How long to wait for the rest of the output after the command has ended."""
LOGPOINT_POLL_S = 0.25
"""How often probe_run asks SEE for the output of logpoints, in seconds."""
MAX_PATH_STEPS = 20
"""At most this many steps are passed to show_path; longer paths are cut."""

SKIPPED_DIRECTORIES = (".git", ".vs", ".idea", "bin", "obj", "Library", "Temp", "Logs", "node_modules", "__pycache__")
"""Not copied when the project is not in a git repository (build output and caches)."""

LANGUAGES = {".cs": "csharp", ".py": "python"}
"""Supported file extensions and the language of the inserted statement."""


class ProbeError(Exception):
    """A problem that prevents the probes from running; its message is meant for the agent."""


# ---------------------------------------------------------------------------
# Instrumentation
# ---------------------------------------------------------------------------

def statement(language, probe_id, expressions):
    """The statement that logs the values of expressions for the probe with the given id."""
    if language == "csharp":
        parts = [f'"{MARKER}\\t{probe_id}"']
        for expression in expressions:
            # Invariant culture: 64.6 must not become "64,6" on a German system.
            # Tabs and line breaks would break the marker line.
            value = (f"(System.Convert.ToString({expression}, System.Globalization.CultureInfo.InvariantCulture)"
                     f' ?? "null").Replace(\'\\t\', \' \').Replace(\'\\r\', \' \').Replace(\'\\n\', \' \')')
            parts.append(f'"\\t" + {value}')
        return f"System.Console.Error.WriteLine({' + '.join(parts)});"
    if language == "python":
        values = "".join(f' + "\\t" + repr({expression}).replace("\\t", " ")' for expression in expressions)
        return f'print("{MARKER}\\t{probe_id}"{values}, file=__import__("sys").stderr, flush=True)'
    raise ProbeError(f"Unsupported language '{language}'.")


CSHARP_HEADER_KEYWORDS = ("if", "for", "foreach", "while", "using", "lock", "fixed")
"""C# statements whose body may be a single statement without braces, when followed by (...)."""

CSHARP_BARE_HEADERS = re.compile(r"(?:^|\W)(else|do)$")
"""C# statements whose body may be a single statement without braces, when they end a line."""

MAX_HEADER_LINES = 50
"""How many lines above a probe are searched for the start of a parenthesized statement header."""


def csharp_code(line):
    """line without string and character literals (kept as empty quotes) and without a // comment."""
    line = re.sub(r'@"(?:""|[^"])*"', '""', line)
    line = re.sub(r'"(?:\\.|[^"\\])*"', '""', line)
    line = re.sub(r"'(?:\\.|[^'\\])+'", "''", line)
    comment = line.find("//")
    return (line if comment < 0 else line[:comment]).strip()


def unbraced_header(lines, index):
    """The keyword of the C# statement whose unbraced body begins at lines[index], or None.

    A statement inserted there would become the body instead, and the original body would no
    longer be controlled by the statement (e.g. it would run unconditionally after an if).
    Blank lines, comment lines and preprocessor lines above the probe are skipped.
    """
    code = []  # the code of the lines above, nearest first
    for candidate in range(index - 1, max(-1, index - 1 - MAX_HEADER_LINES), -1):
        text = csharp_code(lines[candidate])
        if not text or text.startswith(("/*", "*", "#")):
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


def instrument(text, insertions, language):
    """Inserts log statements into the source text of one file.

    insertions: list of (line, probe_id, expressions); the statement goes before that line
    (1-based) with the indentation of that line, or of the closest non-blank line above it
    if that line is blank. Insertion runs bottom-up, so the given lines refer to the original file.
    The line ending style of the file is kept.

    A C# line that is the unbraced body of if, else, for, foreach, while, do, using, lock or
    fixed is rejected: the inserted statement would take the place of the body and change
    what the program does.
    """
    newline = "\r\n" if "\r\n" in text else "\n"
    lines = text.splitlines(keepends=True)
    for line, _, _ in insertions:
        if not 1 <= line <= len(lines):
            raise ProbeError(f"Line {line} is outside the file (1..{len(lines)}).")
        keyword = unbraced_header(lines, line - 1) if language == "csharp" else None
        if keyword:
            raise ProbeError(f"Line {line} is where the body of an '{keyword}' starts; a probe there would become "
                             f"that body and change what the program does. Probe the line of the '{keyword}' "
                             "instead, or a line inside its braces.")
    for line, probe_id, expressions in sorted(insertions, key=lambda i: i[0], reverse=True):
        indentation = ""
        for candidate in range(line - 1, -1, -1):
            if lines[candidate].strip():
                content = lines[candidate]
                indentation = content[:len(content) - len(content.lstrip())]
                break
        lines.insert(line - 1, indentation + statement(language, probe_id, expressions) + newline)
    return "".join(lines)


# ---------------------------------------------------------------------------
# Disposable copy
# ---------------------------------------------------------------------------

def git(directory, *args, input_bytes=None, check=True):
    """Runs git in directory and returns its completed process (stdout as bytes)."""
    env = dict(os.environ, GIT_LFS_SKIP_SMUDGE="1")
    result = subprocess.run(["git", "-C", directory, *args], input=input_bytes, capture_output=True, env=env)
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


def repository_top(directory):
    """The top folder of the git repository containing directory, or None if there is none."""
    try:
        result = git(directory, "rev-parse", "--show-toplevel", check=False)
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


class DisposableCopy:
    """A temporary copy of a project folder, deleted by close().

    root is the copied project folder inside the copy; kind is "git worktree" or "directory copy".
    """

    def __init__(self, project_root):
        self.project_root = os.path.normpath(os.path.abspath(project_root))
        self.temp = tempfile.mkdtemp(prefix="see-probe-")
        self.top = repository_top(self.project_root)
        try:
            if self.top:
                self.kind = "git worktree"
                self._make_worktree()
            else:
                self.kind = "directory copy"
                self.root = os.path.join(self.temp, "copy")
                shutil.copytree(self.project_root, self.root, ignore=shutil.ignore_patterns(*SKIPPED_DIRECTORIES))
        except BaseException:
            self.close()
            raise

    def _make_worktree(self):
        """Creates a detached worktree of HEAD and copies the uncommitted and untracked changes into it."""
        git(self.top, "worktree", "prune", check=False)  # left over from runs that crashed
        self.worktree = os.path.join(self.temp, "worktree")
        git(self.top, "worktree", "add", "--detach", self.worktree, "HEAD")
        # git gives top with links resolved (e.g. /private/var instead of /var on macOS), so
        # project_root must be resolved as well, or the relative path leads out of the worktree.
        self.root = os.path.join(self.worktree,
                                 os.path.relpath(os.path.realpath(self.project_root), os.path.realpath(self.top)))

        changes = git(self.top, "diff", "HEAD", "--binary").stdout
        if changes.strip():
            git(self.worktree, "apply", "--whitespace=nowarn", input_bytes=changes)
        untracked = git(self.top, "ls-files", "--others", "--exclude-standard", "-z").stdout
        for name in filter(None, untracked.decode("utf-8").split("\0")):
            target = os.path.join(self.worktree, name)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            shutil.copy2(os.path.join(self.top, name), target)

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
        if getattr(self, "worktree", None) and self.top:
            try:
                git(self.top, "worktree", "remove", "--force", self.worktree, check=False)
            except OSError:
                pass
        try:
            remove_tree(self.temp)
        except OSError:
            pass  # e.g. a file still opened by a process that outlived the timeout


# ---------------------------------------------------------------------------
# Running and parsing
# ---------------------------------------------------------------------------

def kill_tree(process):
    """Kills process and all processes it started (e.g. a build started by a shell)."""
    try:
        if os.name == "nt":
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], capture_output=True)
        else:
            os.killpg(process.pid, signal.SIGKILL)
    except OSError:
        process.kill()


class OutputCollector:
    """Takes the output of the command line by line and keeps only what the answer needs.

    The output is never kept as a whole, so a probe in a hot loop cannot exhaust the memory:
    only the first max_hits hits, the last LAST_HITS hits after them and the last OUTPUT_TAIL_LINES
    lines without a marker are kept; the other hits are only counted. Lines are cut to
    MAX_LINE_LENGTH characters. limit_reached is set once max_hits hits were seen.
    probes: the normalized probes (dicts with file, line, expressions), indexed by probe id.
    """

    def __init__(self, probes, max_hits):
        self.probes = probes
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
        start = raw.find(MARKER)
        if start < 0:
            self.tail.append(raw[:MAX_LINE_LENGTH])
            return
        fields = raw[start + len(MARKER):].split("\t")[1:]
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
                    self.add_line(line.decode("utf-8", errors="replace").rstrip("\r"))
                    line.clear()
                    cut = False
        if line:
            self.add_line(line.decode("utf-8", errors="replace").rstrip("\r"))

    def tail_text(self):
        """The kept lines without a marker."""
        return "\n".join(self.tail)


def run_command(command, directory, timeout_s, collector, shell=True):
    """Runs command in directory; returns (exit code or None, why it was stopped or None).

    command is a string for the system shell, or (with shell false) a list of arguments.
    stdout and stderr are merged, so the marker lines keep their order relative to the program
    output. The output is passed to collector while the command runs. The command and all
    processes it started are killed after timeout_s ("timeout") or as soon as the collector has
    seen max_hits hits ("hit_limit"), so a program that hangs in a probed loop answers at once.
    """
    process = subprocess.Popen(
        command, shell=shell, cwd=directory,
        stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        env=dict(os.environ, GIT_LFS_SKIP_SMUDGE="1"),
        start_new_session=os.name != "nt",
    )
    reader = threading.Thread(target=collector.read, args=(process.stdout,), daemon=True)
    reader.start()
    deadline = time.monotonic() + timeout_s
    stopped = None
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
                                  capture_output=True, timeout=30)
        except (OSError, subprocess.TimeoutExpired) as error:
            raise ProbeError(f"Docker is not available ({error}); install and start Docker, "
                             "or use runner 'local'.") from None
        if info.returncode != 0:
            raise ProbeError("The Docker engine is not running; start Docker Desktop (or the Docker service), "
                             "or use runner 'local'.")
        image = subprocess.run([self.docker, "image", "inspect", "--format", "{{.Id}}", self.image],
                               capture_output=True, timeout=30)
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
                subprocess.run([self.docker, "rm", "--force", self.container], capture_output=True, timeout=60)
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


def parse_hits(output, probes, max_hits):
    """The marker lines in the text output as hits, in order; see OutputCollector.

    Returns (hits, total number of hits, number of hits per probe id).
    """
    collector = OutputCollector(probes, max_hits)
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
        probes.append({"file": raw["file"], "line": raw["line"], "expressions": expressions, "language": language})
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


def instrument_copy(copy, probes):
    """Inserts the statements of all probes into the files of copy."""
    by_file = {}
    for probe_id, probe in enumerate(probes):
        by_file.setdefault(copy.path_in_copy(probe["file"]), []).append((probe_id, probe))
    for path, entries in by_file.items():
        if not os.path.isfile(path):
            raise ProbeError(f"File not found in the project: {entries[0][1]['file']}")
        with open(path, "rb") as stream:
            data = stream.read()
        bom = data.startswith(b"\xef\xbb\xbf")
        text = data.decode("utf-8-sig")
        try:
            text = instrument(text, [(p["line"], i, p["expressions"]) for i, p in entries], entries[0][1]["language"])
        except ProbeError as error:
            raise ProbeError(f"{entries[0][1]['file']}: {error}") from None
        with open(path, "wb") as stream:
            stream.write((b"\xef\xbb\xbf" if bom else b"") + text.encode("utf-8"))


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


def logpoint_message(probe_id, expressions):
    """The DAP log message of a logpoint: the marker line of an inserted statement, with each
    expression in braces, which the debug adapter replaces by its value."""
    return f"{MARKER}\t{probe_id}" + "".join("\t{" + expression + "}" for expression in expressions)


def see_json(see, tool, args):
    """Sends a command to SEE; returns its answer as a dict, or None if SEE sent no JSON (e.g. not reachable)."""
    _, text = see(tool, args)
    try:
        answer = json.loads(text)
    except json.JSONDecodeError:
        return None
    return answer if isinstance(answer, dict) else None


def run_logpoints(arguments, probes, see, timeout_s, max_hits, sleep=None, clock=None, only_session_program=False):
    """Runs the probes as logpoints in SEE's running debug session instead of inserting statements.

    The debug adapter logs each probe's expressions without stopping and without changing any
    file; no command runs. If the debuggee is paused, it is continued. Waits until it ends, pauses
    (e.g. at a breakpoint of the user) or timeout_s passes, then removes the logpoints.
    With only_session_program, SEE refuses the logpoints unless every probed file belongs to the
    debugged program (lies in its project folder), so that an unrelated program is not continued.
    Returns (answer, None), or (None, reason) if logpoints cannot be used.
    sleep and clock replace time.sleep and time.monotonic in tests.
    """
    sleep = sleep or time.sleep
    clock = clock or time.monotonic
    # The debug adapter evaluates {...} in a log message, so an expression must not contain braces.
    braced = [e for p in probes for e in p["expressions"] if "{" in e or "}" in e]
    if braced:
        return None, f"The expression {braced[0]!r} contains a brace, which a logpoint message cannot hold."
    root = arguments.get("root")
    wanted = [{"file": os.path.join(root, p["file"]) if root else p["file"], "line": p["line"],
               "message": logpoint_message(i, p["expressions"])} for i, p in enumerate(probes)]
    request = {"probes": wanted}
    if only_session_program:
        request["only_session_program"] = True
    answer = see_json(see, "logpoints_set", request)
    if answer is None:
        return None, "SEE is not reachable."
    if not answer.get("ok"):
        problems = [f"{p.get('file')}:{p.get('line')}: {p.get('message')}"
                    for p in answer.get("probes", []) if not p.get("ok")]
        return None, answer.get("message", "Logpoints are not available.") + (f" ({'; '.join(problems)})" if problems else "")

    try:
        notes = []
        for probe, located in zip(probes, answer.get("probes", [])):
            probe["file"] = located.get("path") or probe["file"]
            if not located.get("ok"):
                notes.append(f"{probe['file']}:{probe['line']}: {located.get('message')}")
        if not answer.get("running") and not answer.get("request_pending"):
            continued = see_json(see, "debug_continue", {})
            if not (continued or {}).get("ok"):
                notes.append(f"Could not continue the paused debuggee: {(continued or {}).get('message')}")

        collector = OutputCollector(probes, max_hits)
        dropped = 0
        stopped_by = "timeout"
        deadline = clock() + timeout_s
        while True:
            sleep(LOGPOINT_POLL_S)
            poll = see_json(see, "logpoints_poll", {})
            if poll is None:
                stopped_by = "SEE not reachable"
                break
            for line in poll.get("lines", []):
                collector.add_line(line)
            dropped += poll.get("dropped", 0) or 0
            if poll.get("ended"):
                stopped_by = "the debug session ended"
                break
            if collector.limit_reached.is_set():
                stopped_by = (f"the hit limit max_hits={max_hits} was reached (the debuggee keeps running "
                              "without the logpoints)")
                break
            if not poll.get("running") and not poll.get("request_pending"):
                stopped_by = f"the debuggee paused ({poll.get('stop_reason') or 'stopped'})"
                break
            if clock() >= deadline:
                break
    finally:
        see_json(see, "logpoints_clear", {})

    hits, total, last_hits = collector.hits, collector.total, collector.last_hits()
    for probe, count in zip(probes, collector.counts):
        probe["hits"] = count
        del probe["language"]
    path, see_message = show_in_see(see, "", probes, hits, arguments.get("show_path", True)) \
        if hits else ([], "SEE not used: no hits.")
    timed_out = stopped_by == "timeout"
    message = (f"{total} hit(s) from logpoints in SEE's debug session"
               + (f", showing the first {max_hits}" if total > max_hits else "")
               + (f"; {dropped} more were dropped because SEE could not keep them" if dropped else "")
               + f". Stopped waiting: {stopped_by if not timed_out else f'after {timeout_s} s'}.")
    result = {
        "ok": total > 0 or not timed_out,
        "message": message,
        "mode": "logpoints",
        "timed_out": timed_out,
        "stopped_by": stopped_by,
        "hits_total": total,
        "hits": hits,
        "probes": probes,
        "path": path,
        "see": see_message,
    }
    if last_hits:
        result["last_hits"] = last_hits
    if notes:
        result["notes"] = notes
    return result, None


def run_probes(arguments, see):
    """Runs the probe_run tool; see(tool, args) sends a command to SEE and returns (is_error, text).

    mode auto (default) inserts log statements (which need command), unless SEE's debug session
    supports logpoints and debugs the program the probed files belong to; then it uses logpoints.
    mode logpoints uses logpoints in any debug session; mode source never does.
    Returns the answer as a dict; ok is false if the probes could not run or the command failed
    without reaching any probe.
    """
    command = arguments.get("command")
    has_command = isinstance(command, str) and bool(command.strip())
    mode = arguments.get("mode") or "auto"
    if mode not in ("auto", "source", "logpoints"):
        raise ProbeError(f"Unknown mode '{mode}'; use auto, source or logpoints.")
    probes = normalize_probes(arguments.get("probes"))
    fallback = None
    if mode in ("auto", "logpoints"):
        timeout_s = positive_int(arguments, "timeout_s", DEFAULT_TIMEOUT_S)
        max_hits = min(positive_int(arguments, "max_hits", DEFAULT_MAX_HITS), MAX_HITS_LIMIT)
        answer, fallback = run_logpoints(arguments, probes, see, timeout_s, max_hits,
                                         only_session_program=mode == "auto")
        if answer is not None:
            return answer
        if mode == "logpoints" or not has_command:
            raise ProbeError(f"Logpoints cannot be used: {fallback} Give command to insert log statements "
                             "into a copy of the project instead.")
    if not has_command:
        raise ProbeError("command (the shell command that builds and runs the program) is required.")
    # Without root, the project is the one loaded in SEE, not the folder the MCP server runs in.
    project_root = os.path.abspath(arguments.get("root") or project_root_from_see(probes, see))
    if not os.path.isdir(project_root):
        raise ProbeError(f"Project folder not found: {project_root}")
    timeout_s = positive_int(arguments, "timeout_s", DEFAULT_TIMEOUT_S)
    max_hits = min(positive_int(arguments, "max_hits", DEFAULT_MAX_HITS), MAX_HITS_LIMIT)
    runner = make_runner(arguments)
    runner.check()

    copy = DisposableCopy(project_root)
    try:
        instrument_copy(copy, probes)
        collector = OutputCollector(probes, max_hits)
        exit_code, stopped = runner.run(command, copy.root, timeout_s, collector)
    finally:
        copy.close()

    hits, total, counts, last_hits = collector.hits, collector.total, collector.counts, collector.last_hits()
    for probe, count in zip(probes, counts):
        probe["hits"] = count
        del probe["language"]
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
    else:
        message = f"{total} hit(s)" + (f", showing the first {max_hits}" if total > max_hits else "") + "."
    answer = {
        "ok": not failed,
        "message": message,
        "mode": "source",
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
    if fallback:
        answer["logpoints_not_used"] = fallback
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
        "log statements and running the program. Works in a disposable copy of the project (git worktree, "
        "or a folder copy outside git); the user's files are never changed. Each probe logs its expressions "
        "just BEFORE the given line, so pick a line that is a statement inside a method body (not a "
        "declaration, brace, else or case line) where the expressions are in scope; the unbraced body of a C# "
        "if, else or loop is rejected, because a probe there would change the program. Supports C# (.cs) and "
        "Python (.py). Returns the hits in execution order with their values, the SEE node of each probe, and "
        "shows the execution path in SEE. If the command fails, output_tail shows why (e.g. a compile error "
        "from an inserted line: move the probe). If SEE's debug session supports logpoints and the probed "
        "files belong to the debugged program (mode auto), or with mode logpoints, the probes become "
        "logpoints in that program instead: no file is changed, command is not run, a paused debuggee is "
        "continued, and probe_run waits until it ends or pauses (at most timeout_s). Otherwise it inserts "
        "log statements and runs command."
    ),
    "inputSchema": {
        "type": "object",
        "properties": {
            "command": {"type": "string",
                        "description": "Needed unless logpoints are used. Shell command that builds and runs "
                                       "the program, executed in the copy "
                                       "of root (runner local: cmd.exe on Windows, so chain with &&; "
                                       "runner docker: /bin/sh in the container)."},
            "mode": {"type": "string", "enum": ["auto", "logpoints", "source"],
                     "description": "auto (default): inserted log statements (needs command), or logpoints "
                                    "if SEE's debug session supports them and debugs the program the probed "
                                    "files belong to. logpoints: logpoints in SEE's debug session whatever it "
                                    "debugs. source: always inserted log statements."},
            "runner": {"type": "string", "enum": ["local", "docker"],
                       "description": "Where the command runs. local (default): on this computer. docker: in a "
                                      "throw-away container without network that sees only the copy; needs image "
                                      "and a running Docker. Prefer docker for untrusted projects."},
            "image": {"type": "string",
                      "description": "Docker image for runner docker, already pulled, e.g. "
                                     "'mcr.microsoft.com/dotnet/sdk:8.0' or 'python:3.12-slim'."},
            "root": {"type": "string",
                     "description": "Project folder. Default: the source code directory of the SEE city "
                                    "whose graph contains the probed files (see status)."},
            "probes": {
                "type": "array",
                "items": {
                    "type": "object",
                    "properties": {
                        "file": {"type": "string",
                                 "description": "Path relative to root, or absolute inside it. Without root, "
                                                "a file name a city knows (e.g. 'Program.cs') is enough."},
                        "line": {"type": "integer", "description": "The values are logged before this line (1-based)."},
                        "expressions": {"type": "array", "items": {"type": "string"},
                                        "description": "Expressions to log, e.g. [\"sum\", \"i\"]; may be empty."},
                    },
                    "required": ["file", "line"],
                },
            },
            "timeout_s": {"type": "integer", "description": f"Time limit in seconds (default {DEFAULT_TIMEOUT_S})."},
            "max_hits": {"type": "integer", "description": f"Hit limit (default {DEFAULT_MAX_HITS}, at most "
                                                                f"{MAX_HITS_LIMIT}). Once it is reached, the program is "
                                                                "stopped (with logpoints: probe_run stops waiting); the "
                                                                "first max_hits hits are returned, and last_hits shows "
                                                                f"up to {LAST_HITS} later ones: where the program was "
                                                                "then. Raise it if later code must be reached."},
            "show_path": {"type": "boolean", "description": "Show the execution path in SEE (default true)."},
        },
        "required": ["probes"],
    },
}


if __name__ == "__main__":
    # Manual use: python probe.py '<arguments as JSON>' (without SEE).
    print(run_tool(json.loads(sys.argv[1]), lambda tool, args: (True, "SEE is not used from the command line."))[1])
