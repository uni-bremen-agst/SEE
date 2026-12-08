"""Unit tests for probe.py; they need neither SEE nor .NET.

Run from the repository root: python -m unittest discover -s Tools/SeeMcp
"""

import io
import json
import os
import subprocess
import sys
import tempfile
import textwrap
import time
import unittest
import unittest.mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import probe  # noqa: E402  (needs the path above)

PROGRAM = textwrap.dedent("""\
    def average(values):
        total = 0
        for i in range(1, len(values)):
            total += values[i]
        return total / len(values)


    print("Average:", average([72, 95, 88]))
""")
"""A small Python program with the off-by-one bug of the debug demo; line 4 is the loop body."""


def no_see(tool, args):
    """Stands in for SEE when it is not running."""
    return True, "SEE is not reachable."


class FakeSee:
    """Records the commands sent to SEE and maps every location to the node 'n<line>'.

    directories maps a file name to the source directory of the city that knows it;
    files not in it are unknown. Without directories, every file is known (directory None).
    """

    def __init__(self, directories=None):
        self.calls = []
        self.directories = directories

    def __call__(self, tool, args):
        self.calls.append((tool, args))
        if tool == "logpoints_set":
            return True, json.dumps({"ok": False, "supported": False, "message": "No debug session runs."})
        if tool == "node_at":
            located = [self.locate(loc) for loc in args["locations"]]
            return False, json.dumps({"ok": any(l["ok"] for l in located), "locations": located})
        return False, json.dumps({"ok": True, "message": "Path shown."})

    def locate(self, location):
        """The node_at answer for one location."""
        name = os.path.basename(location["file"])
        if self.directories is not None and name not in self.directories:
            return {"ok": False, "message": f"No node of any city is declared in '{location['file']}'."}
        return {"ok": True, "match": "range", "focus_id": f"n{location['line']}", "city": "CodeCity",
                "source_directory": (self.directories or {}).get(name),
                "node": {"name": f"N{location['line']}", "file": name}}


class InstrumentTest(unittest.TestCase):
    """Inserting the log statements."""

    def test_python_statement_goes_before_line_with_its_indentation(self):
        result = probe.instrument(PROGRAM, [(4, 0, ["i", "total"])], "python").splitlines()
        self.assertTrue(result[3].startswith("        print(\"@@SEE-PROBE@@\\t0\""))
        self.assertEqual(result[4], "        total += values[i]")

    def test_lines_refer_to_the_original_file(self):
        result = probe.instrument(PROGRAM, [(2, 0, []), (4, 1, [])], "python").splitlines()
        self.assertIn("\\t0", result[1])
        self.assertEqual(result[2], "    total = 0")
        self.assertIn("\\t1", result[4])
        self.assertEqual(result[5], "        total += values[i]")

    def test_blank_line_takes_indentation_from_above(self):
        result = probe.instrument("class A\n{\n    void M()\n    {\n\n    }\n}\n", [(5, 0, [])], "csharp").splitlines()
        self.assertTrue(result[4].startswith("    System.Console.Error.WriteLine("))

    def test_crlf_is_kept(self):
        result = probe.instrument("a = 1\r\nb = 2\r\n", [(2, 0, ["a"])], "python")
        self.assertNotIn("\n", result.replace("\r\n", ""))

    def test_csharp_statement_uses_invariant_culture(self):
        text = probe.statement("csharp", 3, ["sum", "values[i]"])
        self.assertTrue(text.startswith('System.Console.Error.WriteLine("@@SEE-PROBE@@\\t3"'))
        self.assertIn("System.Convert.ToString(values[i], System.Globalization.CultureInfo.InvariantCulture)", text)
        self.assertTrue(text.endswith(");"))

    UNBRACED = textwrap.dedent("""\
        void M(bool enabled, int[] values)
        {
            if (enabled)
                DoWork();
            if (enabled &&
                values.Length > 0) // a comment
                // another comment

                DoWork();
            foreach (int v in values)
                DoWork(v);
            if (enabled) { DoWork(); }
            else
                DoWork();
            do
                DoWork();
            while (enabled);
            if (enabled)
            {
                DoWork(")(");
            }
            Log(values.Length);
            DoWork();
        }
    """)
    """C# whose bodies start at lines 4, 9, 11, 14, 16 and 19 (a brace after an if); lines 3, 20, 22, 23 are safe."""

    def test_unbraced_csharp_bodies_are_rejected(self):
        for line, keyword in [(4, "if"), (9, "if"), (11, "foreach"), (14, "else"), (16, "do"), (19, "if")]:
            with self.subTest(line=line):
                with self.assertRaises(probe.ProbeError) as raised:
                    probe.instrument(self.UNBRACED, [(line, 0, [])], "csharp")
                self.assertIn(f"body of an '{keyword}'", str(raised.exception))

    def test_braced_csharp_lines_are_accepted(self):
        for line in (3, 20, 22, 23):
            with self.subTest(line=line):
                result = probe.instrument(self.UNBRACED, [(line, 0, [])], "csharp").splitlines()
                self.assertIn("@@SEE-PROBE@@", result[line - 1])

    def test_unbraced_rejection_happens_before_any_insertion(self):
        with self.assertRaises(probe.ProbeError):
            probe.instrument(self.UNBRACED, [(22, 0, []), (4, 1, [])], "csharp")

    def test_line_outside_file_is_rejected(self):
        with self.assertRaises(probe.ProbeError):
            probe.instrument("x = 1\n", [(5, 0, [])], "python")


class ParseTest(unittest.TestCase):
    """Reading the marker lines."""

    PROBES = [{"file": "a.py", "line": 4, "expressions": ["i", "total"]}, {"file": "a.py", "line": 5, "expressions": []}]

    def test_hits_in_order_with_values(self):
        output = "noise\n@@SEE-PROBE@@\t0\t1\t0\nmore noise\n@@SEE-PROBE@@\t0\t2\t95\n@@SEE-PROBE@@\t1\n"
        hits, total, counts = probe.parse_hits(output, self.PROBES, 10)
        self.assertEqual(total, 3)
        self.assertEqual(counts, [2, 1])
        self.assertEqual(hits[1], {"seq": 2, "file": "a.py", "line": 4, "values": {"i": "2", "total": "95"}})
        self.assertEqual(hits[2]["values"], {})

    def test_max_hits_and_long_values(self):
        output = "".join(f"@@SEE-PROBE@@\t0\t{'x' * 500}\t{n}\n" for n in range(5))
        hits, total, counts = probe.parse_hits(output, self.PROBES, 2)
        self.assertEqual((len(hits), total, counts[0]), (2, 5, 5))
        self.assertEqual(len(hits[0]["values"]["i"]), probe.MAX_VALUE_LENGTH + 1)

    def test_unknown_probe_ids_are_ignored(self):
        hits, total, _ = probe.parse_hits("@@SEE-PROBE@@\t7\n@@SEE-PROBE@@\tx\n", self.PROBES, 10)
        self.assertEqual((hits, total), ([], 0))

    def test_streamed_output_keeps_only_requested_hits_and_a_bounded_tail(self):
        long_line = b"y" * (probe.MAX_LINE_LENGTH + 1000)
        data = (b"@@SEE-PROBE@@\t0\t1\t2\r\n" * 1000 + long_line + b"\n"
                + b"".join(b"line %d\r\n" % n for n in range(100)) + b"last without line break")
        collector = probe.OutputCollector(self.PROBES, 3)
        collector.read(io.BufferedReader(io.BytesIO(data), buffer_size=7))  # lines span many chunks
        self.assertEqual((len(collector.hits), collector.total, collector.counts), (3, 1000, [1000, 0]))
        self.assertEqual(collector.hits[0]["values"], {"i": "1", "total": "2"})
        self.assertEqual(len(collector.tail), probe.OUTPUT_TAIL_LINES)
        self.assertEqual(collector.tail[-1], "last without line break")
        self.assertEqual(collector.tail[-2], "line 99")

    def test_long_lines_are_cut(self):
        collector = probe.OutputCollector(self.PROBES, 3)
        collector.read(io.BytesIO(b"y" * (probe.MAX_LINE_LENGTH * 3) + b"\nnext\n"))
        self.assertEqual(list(collector.tail), ["y" * probe.MAX_LINE_LENGTH, "next"])

    def test_output_after_close_is_ignored(self):
        collector = probe.OutputCollector(self.PROBES, 3)
        collector.close()
        collector.add_line("@@SEE-PROBE@@\t1")
        self.assertEqual((collector.total, list(collector.tail)), (0, []))

    def test_last_hits_after_the_first_ones(self):
        collector = probe.OutputCollector(self.PROBES, 3)
        for n in range(1, 21):
            collector.add_line(f"@@SEE-PROBE@@\t0\t{n}\t0")
            self.assertEqual(collector.limit_reached.is_set(), n >= 3)
        self.assertEqual([h["values"]["i"] for h in collector.hits], ["1", "2", "3"])
        last = collector.last_hits()
        self.assertEqual(len(last), probe.LAST_HITS)
        self.assertEqual([h["seq"] for h in last], list(range(21 - probe.LAST_HITS, 21)))
        self.assertEqual(last[-1], {"seq": 20, "file": "a.py", "line": 4, "values": {"i": "20", "total": "0"}})

    def test_no_last_hits_below_the_limit(self):
        hits, total, _ = probe.parse_hits("@@SEE-PROBE@@\t1\n" * 3, self.PROBES, 3)
        collector = probe.OutputCollector(self.PROBES, 3)
        for _ in range(3):
            collector.add_line("@@SEE-PROBE@@\t1")
        self.assertEqual((collector.last_hits(), collector.limit_reached.is_set()), ([], True))

    def test_collapse(self):
        self.assertEqual(probe.collapse(["a", "a", None, "b", "b", "a"]), ["a", "b", "a"])


class RunTest(unittest.TestCase):
    """The whole tool on small temporary projects."""

    def setUp(self):
        self.folder = tempfile.mkdtemp(prefix="see-probe-test-")
        with open(os.path.join(self.folder, "app.py"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write(PROGRAM)
        self.command = f'"{sys.executable}" app.py'

    def python(self, script):
        """The command that runs script with Python on this runner."""
        return f'"{sys.executable}" {script}'

    def tearDown(self):
        probe.remove_tree(self.folder)
        self.assertFalse(os.path.exists(self.folder), "the test folder could not be deleted")

    def arguments(self, **changes):
        arguments = {"command": self.command, "root": self.folder,
                     "probes": [{"file": "app.py", "line": 4, "expressions": ["i", "total"]},
                                {"file": "app.py", "line": 5, "expressions": ["total"]}]}
        arguments.update(changes)
        return arguments

    def test_directory_copy_finds_the_bug_and_leaves_the_project_unchanged(self):
        see = FakeSee()
        answer = probe.run_probes(self.arguments(), see)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "directory copy")
        self.assertEqual([h["values"].get("i") for h in answer["hits"]], ["1", "2", None])
        self.assertEqual(answer["hits"][-1]["values"], {"total": "183"})
        self.assertEqual(answer["path"], ["n4", "n5"])
        self.assertEqual(see.calls[-1], ("show_path", {"targets": ["n4", "n5"], "exact": True}))
        with open(os.path.join(self.folder, "app.py"), encoding="utf-8") as stream:
            self.assertEqual(stream.read(), PROGRAM)

    def test_git_worktree_includes_uncommitted_changes(self):
        def run_git(*args):
            subprocess.run(["git", "-C", self.folder, *args], check=True, capture_output=True)
        run_git("init", "-q")
        run_git("add", "app.py")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "initial")
        with open(os.path.join(self.folder, "app.py"), "a", encoding="utf-8") as stream:
            stream.write('print("changed")\n')  # uncommitted change
        with open(os.path.join(self.folder, "extra.py"), "w", encoding="utf-8") as stream:
            stream.write("X = 1\n")  # untracked file

        answer = probe.run_probes(self.arguments(command=self.command + " && " + f'"{sys.executable}" extra.py'), no_see)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git worktree")
        self.assertEqual(answer["hits_total"], 3)
        self.assertTrue(answer["see"].startswith("SEE not used"), answer["see"])
        worktrees = subprocess.run(["git", "-C", self.folder, "worktree", "list"], capture_output=True, text=True).stdout
        self.assertEqual(len(worktrees.strip().splitlines()), 1)  # the temporary worktree is gone

    def test_failing_command_returns_output_tail(self):
        answer = probe.run_probes(self.arguments(probes=[{"file": "app.py", "line": 3, "expressions": ["undefined_name"]}]),
                                  no_see)
        self.assertFalse(answer["ok"])
        self.assertIn("NameError", answer["output_tail"])

    def test_hot_loop_counts_all_hits_but_keeps_max_hits(self):
        with open(os.path.join(self.folder, "hot.py"), "w", encoding="utf-8") as stream:
            stream.write("for i in range(200000):\n    pass\n")
        answer = probe.run_probes(self.arguments(command=f'"{sys.executable}" hot.py', max_hits=5,
                                                 probes=[{"file": "hot.py", "line": 2, "expressions": ["i"]}]), no_see)
        self.assertTrue(answer["ok"], answer["message"])
        self.assertEqual(len(answer["hits"]), 5)
        self.assertEqual(answer["hits"][-1]["values"], {"i": "4"})
        self.assertGreaterEqual(answer["hits_total"], 5)
        if answer["stopped_at_hit_limit"]:  # unless the loop ended before the kill took effect
            self.assertIn("hit limit", answer["message"])

    def test_hanging_program_is_stopped_at_the_hit_limit(self):
        # Like the Vigenère demo: two calls end, the third loops forever.
        with open(os.path.join(self.folder, "hang.py"), "w", encoding="utf-8") as stream:
            stream.write(textwrap.dedent("""\
                def extend(key, length):
                    built = key
                    while len(built) < length:
                        built += key
                    return built


                for key in ["LEMON", "A", ""]:
                    print(key, extend(key, 12))
                print("done")
                """))
        started = time.monotonic()
        answer = probe.run_probes(self.arguments(command=self.python("hang.py"), timeout_s=60, max_hits=20,
                                                 probes=[{"file": "hang.py", "line": 4,
                                                          "expressions": ["key", "len(built)"]}]), no_see)
        self.assertLess(time.monotonic() - started, 30)  # not the timeout of 60 s
        self.assertTrue(answer["ok"], answer["message"])
        self.assertTrue(answer["stopped_at_hit_limit"])
        self.assertFalse(answer["timed_out"])
        self.assertIsNone(answer["exit_code"])
        self.assertIn("hit limit max_hits=20", answer["message"])
        self.assertEqual(len(answer["hits"]), 20)
        # The first hits are the two calls that end; the last ones show where it hangs.
        self.assertEqual(answer["hits"][0]["values"], {"key": "'LEMON'", "len(built)": "5"})
        self.assertEqual(answer["last_hits"][-1]["values"], {"key": "''", "len(built)": "0"})
        self.assertNotIn("done", answer["output_tail"])

    def test_timeout(self):
        with open(os.path.join(self.folder, "slow.py"), "w", encoding="utf-8") as stream:
            stream.write("import time\nprint('start')\ntime.sleep(30)\n")
        answer = probe.run_probes(self.arguments(command=f'"{sys.executable}" slow.py', timeout_s=2,
                                                 probes=[{"file": "slow.py", "line": 3, "expressions": []}]), no_see)
        self.assertTrue(answer["timed_out"])
        self.assertEqual(answer["hits_total"], 1)

    def test_root_from_see_takes_the_city_source_directory(self):
        arguments = self.arguments(probes=[{"file": os.path.join(self.folder, "app.py"), "line": 4, "expressions": ["i"]}])
        del arguments["root"]
        answer = probe.run_probes(arguments, FakeSee({"app.py": self.folder}))
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["root"], os.path.abspath(self.folder))
        self.assertEqual(answer["probes"][0]["file"], "app.py")  # rewritten to the node's path
        self.assertEqual(answer["hits_total"], 2)

    def test_root_from_see_unknown_file(self):
        arguments = self.arguments()
        del arguments["root"]
        is_error, text = probe.run_tool(arguments, FakeSee({}))
        self.assertTrue(is_error)
        self.assertIn("no city in SEE knows app.py", json.loads(text)["message"])

    def test_root_from_see_without_see(self):
        arguments = self.arguments()
        del arguments["root"]
        is_error, text = probe.run_tool(arguments, no_see)
        self.assertTrue(is_error)
        self.assertIn("SEE cannot tell the project folder", json.loads(text)["message"])

    def test_root_from_see_two_projects(self):
        arguments = self.arguments(probes=[{"file": "app.py", "line": 4}, {"file": "other.py", "line": 1}])
        del arguments["root"]
        is_error, text = probe.run_tool(arguments, FakeSee({"app.py": self.folder, "other.py": tempfile.gettempdir()}))
        self.assertTrue(is_error)
        self.assertIn("several projects", json.loads(text)["message"])

    def test_root_from_see_city_without_source_directory(self):
        arguments = self.arguments()
        del arguments["root"]
        is_error, text = probe.run_tool(arguments, FakeSee())
        self.assertTrue(is_error)
        self.assertIn("has no source code directory", json.loads(text)["message"])

    def test_unsupported_file_type(self):
        is_error, text = probe.run_tool(self.arguments(probes=[{"file": "main.cpp", "line": 1}]), no_see)
        self.assertTrue(is_error)
        self.assertIn("only .cs, .py files are supported", json.loads(text)["message"])

    def test_link_leading_out_of_the_copy_is_rejected(self):
        outside = tempfile.mkdtemp(prefix="see-probe-outside-")
        self.addCleanup(probe.remove_tree, outside)
        with open(os.path.join(outside, "app.py"), "w", encoding="utf-8") as stream:
            stream.write(PROGRAM)
        copy = probe.DisposableCopy(self.folder)
        try:
            link = os.path.join(copy.root, "linked")
            try:
                os.symlink(outside, link, target_is_directory=True)
            except OSError:
                if os.name != "nt":
                    self.skipTest("cannot create a symbolic link")
                import _winapi  # a junction needs no privilege on Windows
                _winapi.CreateJunction(outside, link)
            with self.assertRaises(probe.ProbeError) as raised:
                probe.instrument_copy(copy, [{"file": os.path.join("linked", "app.py"), "line": 4,
                                              "expressions": [], "language": "python"}])
            self.assertIn("leading outside the disposable copy", str(raised.exception))
            if os.path.islink(link):
                os.unlink(link)
            else:
                os.rmdir(link)  # removes the junction, not the folder it leads to
        finally:
            copy.close()
        with open(os.path.join(outside, "app.py"), encoding="utf-8") as stream:
            self.assertEqual(stream.read(), PROGRAM)

    def test_invalid_numbers_are_reported(self):
        for name, value in [("max_hits", "many"), ("timeout_s", 0), ("max_hits", [5]), ("timeout_s", True)]:
            with self.subTest(name=name, value=value):
                is_error, text = probe.run_tool(self.arguments(**{name: value}), no_see)
                self.assertTrue(is_error)
                self.assertIn(name, json.loads(text)["message"])

    def test_file_outside_project(self):
        is_error, text = probe.run_tool(self.arguments(probes=[{"file": "../other.py", "line": 1}]), no_see)
        self.assertTrue(is_error)
        self.assertIn("not inside the project folder", json.loads(text)["message"])


class DebuggingSee(FakeSee):
    """A SEE whose debug session supports logpoints.

    polls: the answers of logpoints_poll in order (the last one repeats); running: whether the
    debuggee runs when the logpoints are set; in_program: whether the probed files belong to the
    debugged program (checked only if probe_run asks with only_session_program). Locations are
    mapped like FakeSee.
    """

    def __init__(self, polls, running=False, supported=True, in_program=True):
        super().__init__()
        self.polls = list(polls)
        self.running = running
        self.supported = supported
        self.in_program = in_program

    def __call__(self, tool, args):
        if tool == "logpoints_set":
            self.calls.append((tool, args))
            if not self.supported:
                return True, json.dumps({"ok": False, "supported": False,
                                         "message": "The debug adapter does not support logpoints."})
            if args.get("only_session_program") and not self.in_program:
                return True, json.dumps({"ok": False, "supported": True, "in_session_program": False,
                                         "message": "/other/app.py is not part of the debugged program."})
            return False, json.dumps({"ok": True, "supported": True, "running": self.running,
                                      "request_pending": False,
                                      "probes": [{"ok": True, "file": p["file"], "line": p["line"],
                                                  "path": "/abs/" + os.path.basename(p["file"])}
                                                 for p in args["probes"]]})
        if tool == "logpoints_poll":
            self.calls.append((tool, args))
            poll = self.polls.pop(0) if len(self.polls) > 1 else self.polls[0]
            return False, json.dumps(dict({"ok": True, "lines": [], "dropped": 0, "ended": False,
                                           "running": True, "request_pending": False}, **poll))
        if tool in ("logpoints_clear", "debug_continue"):
            self.calls.append((tool, args))
            return False, json.dumps({"ok": True, "message": "done"})
        return super().__call__(tool, args)

    def tools(self):
        """The names of the tools called, in order."""
        return [tool for tool, _ in self.calls]


class LogpointTest(unittest.TestCase):
    """probe_run with logpoints in SEE's debug session (mode auto and logpoints)."""

    PROBES = [{"file": "Program.cs", "line": 25, "expressions": ["sum", "i"]},
              {"file": "Program.cs", "line": 30, "expressions": []}]

    def setUp(self):
        patcher = unittest.mock.patch.object(probe, "LOGPOINT_POLL_S", 0)
        patcher.start()
        self.addCleanup(patcher.stop)

    def test_message_uses_braces_for_expressions(self):
        self.assertEqual(probe.logpoint_message(3, ["sum", "values[i]"]), "@@SEE-PROBE@@\t3\t{sum}\t{values[i]}")

    def test_paused_debuggee_is_continued_and_hits_are_collected(self):
        see = DebuggingSee([
            {"running": False, "request_pending": True},
            {"lines": ["@@SEE-PROBE@@\t0\t72\t1", "@@SEE-PROBE@@\t0\t167\t2"]},
            {"lines": ["@@SEE-PROBE@@\t1"], "ended": True},
        ])
        answer = probe.run_probes({"probes": self.PROBES}, see)  # no command needed
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["mode"], "logpoints")
        self.assertEqual(answer["hits_total"], 3)
        self.assertEqual(answer["hits"][1]["values"], {"sum": "167", "i": "2"})
        self.assertEqual(answer["stopped_by"], "the debug session ended")
        self.assertEqual([p["file"] for p in answer["probes"]], ["/abs/Program.cs"] * 2)
        tools = see.tools()
        self.assertLess(tools.index("logpoints_set"), tools.index("debug_continue"))
        self.assertEqual(tools[-2:], ["node_at", "show_path"])
        self.assertIn("logpoints_clear", tools)
        set_args = see.calls[0][1]
        self.assertEqual(set_args["probes"][0]["message"], "@@SEE-PROBE@@\t0\t{sum}\t{i}")
        self.assertTrue(set_args["only_session_program"])  # mode auto

    def test_running_debuggee_is_not_continued_and_a_pause_ends_waiting(self):
        see = DebuggingSee([{"lines": ["@@SEE-PROBE@@\t1"], "running": False, "stop_reason": "Breakpoint"}],
                           running=True)
        answer = probe.run_probes({"probes": self.PROBES, "mode": "logpoints"}, see)
        self.assertNotIn("debug_continue", see.tools())
        self.assertEqual(answer["stopped_by"], "the debuggee paused (Breakpoint)")
        self.assertEqual(answer["hits_total"], 1)

    def test_timeout_removes_the_logpoints(self):
        now = [0.0]
        see = DebuggingSee([{}], running=True)
        probes = probe.normalize_probes(self.PROBES)
        answer, reason = probe.run_logpoints({}, probes, see, timeout_s=5, max_hits=10,
                                             sleep=lambda s: now.__setitem__(0, now[0] + 1), clock=lambda: now[0])
        self.assertIsNone(reason)
        self.assertTrue(answer["timed_out"])
        self.assertFalse(answer["ok"])
        self.assertEqual(see.tools()[-1], "logpoints_clear")

    def test_logpoints_are_removed_when_see_disappears(self):
        see = DebuggingSee([{}], running=True)
        original = see.__call__

        def vanish(tool, args):
            if tool == "logpoints_poll":
                see.calls.append((tool, args))
                return True, "SEE is not reachable."
            return original(tool, args)
        answer = probe.run_probes({"probes": self.PROBES}, vanish)
        self.assertEqual(answer["stopped_by"], "SEE not reachable")
        self.assertIn("logpoints_clear", see.tools())

    def test_falls_back_to_source_insertion_with_command(self):
        folder = tempfile.mkdtemp(prefix="see-probe-test-")
        self.addCleanup(probe.remove_tree, folder)
        with open(os.path.join(folder, "app.py"), "w", encoding="utf-8") as stream:
            stream.write(PROGRAM)
        see = DebuggingSee([{}], supported=False)
        answer = probe.run_probes({"command": f'"{sys.executable}" app.py', "root": folder,
                                   "probes": [{"file": "app.py", "line": 4, "expressions": ["i"]}]}, see)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["mode"], "source")
        self.assertIn("does not support logpoints", answer["logpoints_not_used"])
        self.assertEqual(answer["hits_total"], 2)

    def test_without_logpoints_and_command_the_error_says_what_to_do(self):
        is_error, text = probe.run_tool({"probes": self.PROBES}, DebuggingSee([{}], supported=False))
        self.assertTrue(is_error)
        self.assertIn("Give command", json.loads(text)["message"])

    def test_mode_source_does_not_use_logpoints(self):
        folder = tempfile.mkdtemp(prefix="see-probe-test-")
        self.addCleanup(probe.remove_tree, folder)
        with open(os.path.join(folder, "app.py"), "w", encoding="utf-8") as stream:
            stream.write(PROGRAM)
        see = DebuggingSee([{}])
        answer = probe.run_probes({"probes": [{"file": "app.py", "line": 4}], "mode": "source",
                                   "command": f'"{sys.executable}" app.py', "root": folder}, see)
        self.assertEqual(answer["mode"], "source")
        self.assertNotIn("logpoints_set", see.tools())

    def test_auto_uses_source_for_files_outside_the_debugged_program(self):
        folder = tempfile.mkdtemp(prefix="see-probe-test-")
        self.addCleanup(probe.remove_tree, folder)
        with open(os.path.join(folder, "app.py"), "w", encoding="utf-8") as stream:
            stream.write(PROGRAM)
        see = DebuggingSee([{}], in_program=False)
        answer = probe.run_probes({"command": f'"{sys.executable}" app.py', "root": folder,
                                   "probes": [{"file": "app.py", "line": 4, "expressions": ["i"]}]}, see)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["mode"], "source")
        self.assertIn("not part of the debugged program", answer["logpoints_not_used"])
        self.assertEqual(answer["hits_total"], 2)
        # The user's paused program was neither continued nor given logpoints.
        self.assertNotIn("debug_continue", see.tools())
        self.assertNotIn("logpoints_poll", see.tools())

    def test_auto_without_command_outside_the_debugged_program_is_an_error(self):
        is_error, text = probe.run_tool({"probes": self.PROBES}, DebuggingSee([{}], in_program=False))
        self.assertTrue(is_error)
        message = json.loads(text)["message"]
        self.assertIn("not part of the debugged program", message)
        self.assertIn("Give command", message)

    def test_mode_logpoints_does_not_require_the_debugged_program(self):
        see = DebuggingSee([{"ended": True}], running=True, in_program=False)
        answer = probe.run_probes({"probes": self.PROBES, "mode": "logpoints"}, see)
        self.assertEqual(answer["mode"], "logpoints")
        self.assertNotIn("only_session_program", see.calls[0][1])

    def test_hit_limit_ends_waiting_for_logpoints(self):
        lines = [f"@@SEE-PROBE@@\t0\t{n}\t{n}" for n in range(30)]
        see = DebuggingSee([{"lines": lines}], running=True)
        answer = probe.run_probes({"probes": self.PROBES, "max_hits": 10}, see)
        self.assertIn("hit limit max_hits=10", answer["stopped_by"])
        self.assertEqual(see.tools().count("logpoints_poll"), 1)
        self.assertEqual((len(answer["hits"]), answer["hits_total"]), (10, 30))
        self.assertEqual(answer["last_hits"][-1]["values"], {"sum": "29", "i": "29"})
        self.assertIn("logpoints_clear", see.tools())

    def test_expression_with_braces_is_not_used_as_logpoint(self):
        see = DebuggingSee([{}])
        probes = probe.normalize_probes([{"file": "Program.cs", "line": 25,
                                          "expressions": ["values.Select(v => new { v }).Count()"]}])
        answer, reason = probe.run_logpoints({}, probes, see, timeout_s=5, max_hits=10)
        self.assertIsNone(answer)
        self.assertIn("brace", reason)
        self.assertEqual(see.tools(), [])

    def test_unknown_mode(self):
        is_error, text = probe.run_tool({"probes": self.PROBES, "mode": "magic"}, no_see)
        self.assertTrue(is_error)
        self.assertIn("Unknown mode", json.loads(text)["message"])


DOCKER_IMAGE = "python:3.12-alpine"
"""Image for the Docker tests; they are skipped unless Docker runs and the image is pulled."""


def docker_ready():
    """Whether Docker runs and DOCKER_IMAGE is on this computer."""
    try:
        probe.DockerRunner(DOCKER_IMAGE).check()
        return True
    except (probe.ProbeError, OSError, subprocess.TimeoutExpired):
        return False


class DockerRunnerTest(unittest.TestCase):
    """The arguments of docker run; needs no Docker."""

    def test_container_is_isolated(self):
        runner = probe.DockerRunner("python:3.12-alpine")
        arguments = runner.arguments("python app.py", "copy-folder")
        self.assertEqual(arguments[:3], ["docker", "run", "--rm"])
        self.assertEqual(arguments[arguments.index("--network") + 1], "none")
        self.assertEqual(arguments[arguments.index("--pull") + 1], "never")
        self.assertEqual(arguments[arguments.index("--cap-drop") + 1], "ALL")
        volumes = [arguments[i + 1] for i, a in enumerate(arguments) if a in ("--volume", "-v", "--mount")]
        self.assertEqual(volumes, [os.path.abspath("copy-folder") + ":/work"])  # only the copy
        self.assertEqual(arguments[-5:], ["--entrypoint", "/bin/sh", "python:3.12-alpine", "-c", "python app.py"])

    def test_image_is_required_and_not_an_option(self):
        for image in (None, "", "--privileged"):
            with self.subTest(image=image), self.assertRaises(probe.ProbeError):
                probe.DockerRunner(image)

    def test_unknown_runner(self):
        with self.assertRaises(probe.ProbeError):
            probe.make_runner({"runner": "vm"})

    def test_missing_docker_is_reported(self):
        with self.assertRaises(probe.ProbeError) as raised:
            probe.DockerRunner("python:3.12-alpine", docker="no-such-docker-binary").check()
        self.assertIn("Docker is not available", str(raised.exception))


@unittest.skipUnless(docker_ready(), f"Docker is not running or {DOCKER_IMAGE} is not pulled")
class DockerRunTest(RunTest):
    """probe_run with runner docker on real containers."""

    def arguments(self, **changes):
        arguments = super().arguments(command="python app.py", runner="docker", image=DOCKER_IMAGE)
        arguments.update(changes)
        return arguments

    def test_directory_copy_finds_the_bug_and_leaves_the_project_unchanged(self):
        answer = probe.run_probes(self.arguments(), FakeSee())
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["runner"], "docker")
        self.assertEqual([h["values"].get("i") for h in answer["hits"]], ["1", "2", None])
        with open(os.path.join(self.folder, "app.py"), encoding="utf-8") as stream:
            self.assertEqual(stream.read(), PROGRAM)

    def test_container_has_no_network(self):
        with open(os.path.join(self.folder, "net.py"), "w", encoding="utf-8") as stream:
            stream.write("import socket\ntry:\n    socket.create_connection(('1.1.1.1', 53), timeout=3)\n"
                         "    reached = True\nexcept OSError:\n    reached = False\nprint(reached)\n")
        answer = probe.run_probes(self.arguments(command="python net.py",
                                                 probes=[{"file": "net.py", "line": 7, "expressions": ["reached"]}]),
                                  no_see)
        self.assertEqual([h["values"] for h in answer["hits"]], [{"reached": "False"}])

    def test_container_sees_only_the_copy(self):
        with open(os.path.join(self.folder, "look.py"), "w", encoding="utf-8") as stream:
            stream.write("import os\nfound = sorted(os.listdir('.'))\nprint(found)\n")
        answer = probe.run_probes(self.arguments(command="python look.py",
                                                 probes=[{"file": "look.py", "line": 3, "expressions": ["os.getcwd()"]}]),
                                  no_see)
        self.assertEqual(answer["hits"][0]["values"], {"os.getcwd()": "'/work'"})

    def test_timeout(self):
        with open(os.path.join(self.folder, "slow.py"), "w", encoding="utf-8") as stream:
            stream.write("import time\nprint('start')\ntime.sleep(60)\n")
        runner_arguments = self.arguments(command="python slow.py", timeout_s=5,
                                          probes=[{"file": "slow.py", "line": 3, "expressions": []}])
        answer = probe.run_probes(runner_arguments, no_see)
        self.assertTrue(answer["timed_out"])
        self.assertEqual(answer["hits_total"], 1)
        running = subprocess.run(["docker", "ps", "--all", "--filter", "name=see-probe-", "--format", "{{.Names}}"],
                                 capture_output=True, text=True).stdout
        self.assertEqual(running.strip(), "")  # the container was removed

    def test_missing_image(self):
        is_error, text = probe.run_tool(self.arguments(image="see-probe-test/no-such-image:1"), no_see)
        self.assertTrue(is_error)
        self.assertIn("is not on this computer", json.loads(text)["message"])

    def python(self, script):
        return f"python {script}"

    # Covered by RunTest; they do not depend on the runner.
    test_git_worktree_includes_uncommitted_changes = None
    test_hot_loop_counts_all_hits_but_keeps_max_hits = None
    test_link_leading_out_of_the_copy_is_rejected = None


if __name__ == "__main__":
    unittest.main()
