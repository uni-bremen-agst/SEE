"""Unit tests for probe.py; they need neither SEE nor .NET.

Run from the repository root: python -m unittest discover -s Tools/SeeMcp
"""

import io
import json
import os
import shutil
import stat
import subprocess
import sys
import tempfile
import textwrap
import threading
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


def confirms_only(tool, args):
    """Stands in for SEE that lets the user allow commands, but has no city."""
    if tool == "confirm_run":
        return False, json.dumps({"ok": True, "run": True, "answer": "run", "message": "allowed",
                                  "probes_shown": len(args["probes"])})
    return no_see(tool, args)


class FakeSee:
    """Records the commands sent to SEE and maps every location to the node 'n<line>'.

    directories maps a file name to the source directory of the city that knows it;
    files not in it are unknown. Without directories, every file is known (directory None).
    answer is the user's answer to confirm_run: run, cancelled, no_answer or stopped.
    """

    def __init__(self, directories=None, answer="run"):
        self.calls = []
        self.directories = directories
        self.answer = answer

    def __call__(self, tool, args):
        self.calls.append((tool, args))
        if tool == "confirm_run":
            return False, json.dumps({"ok": True, "run": self.answer == "run", "answer": self.answer,
                                      "message": f"answer: {self.answer}", "probes_shown": len(args["probes"])})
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
        self.assertTrue(result[4].startswith("    global::System.Console.Error.WriteLine("))

    def test_crlf_is_kept(self):
        result = probe.instrument("a = 1\r\nb = 2\r\n", [(2, 0, ["a"])], "python")
        self.assertNotIn("\n", result.replace("\r\n", ""))

    def test_csharp_statement_uses_invariant_culture(self):
        text = probe.statement("csharp", 3, ["sum", "values[i]"])
        self.assertTrue(text.startswith('global::System.Console.Error.WriteLine("@@SEE-PROBE@@\\t3"'))
        self.assertIn('global::System.Convert.ToString((object)(values[i]) ?? "null", '
                      "global::System.Globalization.CultureInfo.InvariantCulture)", text)
        self.assertTrue(text.endswith(");"))

    def test_csharp_statement_does_not_depend_on_the_projects_names(self):
        text = probe.statement("csharp", 0, ["x"])
        self.assertNotRegex(text, r"(?<!global::)System\.")

    def test_csharp_null_is_logged_as_null(self):
        # Convert.ToString(object, provider) gives "" for null; the value must be replaced before.
        text = probe.statement("csharp", 0, ["name"])
        self.assertIn('ToString((object)(name) ?? "null",', text)

    def test_form_feed_does_not_shift_lines(self):
        text = "a = 1\n\fb = 2\nc = 3\x1c\nd = 4\n"
        result = probe.instrument(text, [(4, 0, [])], "python").split("\n")
        self.assertIn("@@SEE-PROBE@@", result[3])
        self.assertEqual(result[4], "d = 4")
        self.assertEqual(probe.split_lines("a\r\nb\rc\n\fd"), ["a\r\n", "b\r", "c\n", "\fd"])

    def test_trailing_and_multi_line_block_comments_do_not_hide_the_header(self):
        cases = {
            "if (a) /* why */\n    Foo();\n": 2,
            "if (a) /* one */ /* two */\n    Foo();\n": 2,
            "while (a)\n/* a long\n   explanation */\n    Foo();\n": 4,
            "if (a)\n    /*\n     * star comment\n     */\n    Foo();\n": 5,
            'if (a /* ) */)\n    Foo();\n': 2,
            "else /* none */\n    Foo();\n": 2,
        }
        for text, line in cases.items():
            with self.subTest(text=text):
                with self.assertRaises(probe.ProbeError) as raised:
                    probe.instrument(text, [(line, 0, [])], "csharp")
                self.assertIn("body of an", str(raised.exception))

    def test_comment_markers_in_strings_are_not_comments(self):
        text = 'var s = "/*";\nFoo();\nvar t = @"*/";\nBar();\n'
        result = probe.instrument(text, [(2, 0, []), (4, 1, [])], "csharp").split("\n")
        self.assertIn("@@SEE-PROBE@@", result[1])
        self.assertIn("@@SEE-PROBE@@", result[4])

    def test_probe_inside_multi_line_csharp_string_is_rejected(self):
        cases = {
            'var s = @"first\nsecond";\nFoo();\n': 2,
            'var s = $@"first {x}\nsecond ""quoted""\nthird";\nFoo();\n': 3,
            'var s = """\n    raw\n    """;\nFoo();\n': 3,
            'var s = $$"""\n    {{x}}\n    """;\nFoo();\n': 2,
        }
        for text, line in cases.items():
            with self.subTest(text=text):
                with self.assertRaises(probe.ProbeError) as raised:
                    probe.instrument(text, [(line, 0, [])], "csharp")
                self.assertIn("string literal", str(raised.exception))
                # The line after the string is fine.
                after = text.count("\n")
                self.assertIn("@@SEE-PROBE@@", probe.instrument(text, [(after, 0, [])], "csharp"))

    def test_probe_inside_csharp_block_comment_is_rejected(self):
        with self.assertRaises(probe.ProbeError) as raised:
            probe.instrument("/*\nFoo();\n*/\nBar();\n", [(2, 0, [])], "csharp")
        self.assertIn("comment", str(raised.exception))

    def test_probe_inside_python_multi_line_string_is_rejected(self):
        text = textwrap.dedent('''\
            def f(x):
                """Docstring
                over lines."""
                s = f"""a {x}
            b"""
                return s
        ''')
        for line in (3, 5):
            with self.subTest(line=line):
                with self.assertRaises(probe.ProbeError) as raised:
                    probe.instrument(text, [(line, 0, [])], "python")
                self.assertIn("string literal", str(raised.exception))
        for line in (4, 6):  # line 2 starts the docstring (see test_python_docstring_line_is_rejected)
            with self.subTest(line=line):
                self.assertIn("@@SEE-PROBE@@", probe.instrument(text, [(line, 0, [])], "python"))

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

    def assert_rejected(self, text, line, language, words):
        with self.assertRaises(probe.ProbeError) as raised:
            probe.instrument(text, [(line, 0, ["1"])], language)
        self.assertIn(words, str(raised.exception))

    def test_csharp_conditions_are_found(self):
        text = ("#if DEBUG\n"          # 1
                "a();\n"               # 2
                "#elif TRACE // x\n"   # 3
                "  #if (A && B)\n"     # 4
                "b();\n"               # 5
                "  #endif\n"           # 6
                "c();\n"               # 7
                "#endif\n"             # 8
                "d();\n"               # 9
                "var s = @\"\n#if X\n\";\n"  # 10-12: inside a string
                "e();\n")              # 13
        self.assertEqual(probe.csharp_conditions(text, 1), [])
        self.assertEqual(probe.csharp_conditions(text, 2), [("#if DEBUG", 1)])
        self.assertEqual(probe.csharp_conditions(text, 5), [("#elif TRACE", 3), ("#if (A && B)", 4)])
        self.assertEqual(probe.csharp_conditions(text, 7), [("#elif TRACE", 3)])
        self.assertEqual(probe.csharp_conditions(text, 9), [])
        self.assertEqual(probe.csharp_conditions(text, 13), [])

    def test_csharp_lambda_body_is_rejected(self):
        # The probe would become the lambda's body, and DoIt would run when a is assigned.
        self.assert_rejected("void M()\n{\n    Action a = () =>\n        DoIt();\n}\n", 4, "csharp", "after '=>'")
        self.assert_rejected("void M()\n{\n    b.Click += (s, e) => // why\n\n        Handle();\n}\n", 5, "csharp",
                             "after '=>'")
        self.assert_rejected("int Twice(int x) =>\n    2 * x;\n", 2, "csharp", "after '=>'")
        # A lambda with a block body is fine.
        result = probe.instrument("Action a = () =>\n{\n    DoIt();\n};\n", [(3, 0, [])], "csharp")
        self.assertIn("@@SEE-PROBE@@", result.splitlines()[2])

    def test_csharp_case_and_default_labels_are_rejected(self):
        switch = ("void M(int k)\n{\n    switch (k)\n    {\n        case 1:\n            A();\n            break;\n\n"
                  "        case 2:\n            B();\n            break;\n        default:\n            C();\n"
                  "            break;\n    }\n}\n")
        for line in (5, 8, 9, 12):  # the labels, and the blank line before case 2
            with self.subTest(line=line):
                self.assert_rejected(switch, line, "csharp", "case or default label")
        for line in (6, 10, 13):  # the first statements after the labels
            with self.subTest(line=line):
                self.assertIn("@@SEE-PROBE@@", probe.instrument(switch, [(line, 0, [])], "csharp").splitlines()[line - 1])
        # default as an expression is no label.
        self.assertIn("@@SEE-PROBE@@", probe.instrument("int x;\ndefault(int).ToString();\n", [(2, 0, [])], "csharp"))

    def test_python_docstring_line_is_rejected(self):
        source = ('"""Module doc."""\nimport os\n\n\ndef f():\n\n    """Function doc."""\n    return 1\n\n\n'
                  'class C:\n    """Class doc."""\n    X = 1\n')
        for line, owner in [(1, "the module"), (6, "'f'"), (7, "'f'"), (12, "'C'")]:
            with self.subTest(line=line):
                self.assert_rejected(source, line, "python", f"docstring of {owner}")
        for line in (2, 8, 13):
            with self.subTest(line=line):
                self.assertIn("@@SEE-PROBE@@", probe.instrument(source, [(line, 0, [])], "python").splitlines()[line - 1])


    def test_python_line_inside_a_statement_is_rejected(self):
        # Python statements need no terminator: before a closing bracket, the print call became one more
        # element or argument, e.g. [1, 2, None], without any error.
        source = ("values = [\n    1,\n    2,\n]\n"           # 1-4
                  "total = sum(\n    values,\n)\n"             # 5-7
                  "pair = (\n    1,\n    # comment\n\n    2,\n)\n"  # 8-13
                  "x = 1 + \\\n    2\n"                       # 14-15
                  "if (x >\n        2):\n    y = 3\n")          # 16-18
        for line, start in [(2, 1), (3, 1), (4, 1), (6, 5), (7, 5), (10, 8), (11, 8), (13, 8), (15, 14), (17, 16)]:
            with self.subTest(line=line):
                self.assert_rejected(source, line, "python", f"continues the statement that starts on line {start}")
        for line in (1, 5, 8, 14, 16, 18):
            with self.subTest(line=line):
                result = probe.instrument(source, [(line, 0, [])], "python")
                self.assertIn("@@SEE-PROBE@@", result.splitlines()[line - 1])
                compile(result, "probe", "exec")
        # A probe in a function body after a multi-line call is fine.
        self.assertIn("@@SEE-PROBE@@", probe.instrument("def f():\n    g(\n        1)\n    return 2\n",
                                                         [(4, 0, [])], "python").splitlines()[3])

    def test_hint_for_lines_that_only_a_jump_reaches(self):
        cs = ("void M(int k)\n{\n    goto done;\n    A();\ndone:\n    B();\n"   # 1-6
              "    if (k > 0)\n        return;\n    C();\n    return;\n    D();\n}\n")  # 7-12
        self.assertIn("comes right after the 'goto' on line 3", probe.unreached_hint(cs, 4, "csharp"))
        self.assertIn("label 'done'", probe.unreached_hint(cs, 5, "csharp"))
        self.assertIsNone(probe.unreached_hint(cs, 6, "csharp"))  # after the label
        self.assertIsNone(probe.unreached_hint(cs, 9, "csharp"))  # the return is the body of an if
        self.assertIn("'return' on line 10", probe.unreached_hint(cs, 11, "csharp"))
        switch = "switch (k)\n{\n    case 1:\n        A();\n        break;\n    default:\n        B();\n        break;\n}\n"
        self.assertIsNone(probe.unreached_hint(switch, 7, "csharp"))  # default is no statement label
        py = ("def f(x):\n    if x:\n        return 1\n    y = 2\n    return (\n        y)\n    z = 3\n"
              "for i in range(3):\n    continue\n    w = 4\n")
        self.assertIsNone(probe.unreached_hint(py, 4, "python"))  # the return belongs to the if
        self.assertIn("'return' on line 5", probe.unreached_hint(py, 7, "python"))
        self.assertIn("'continue' on line 9", probe.unreached_hint(py, 10, "python"))
        self.assertIsNone(probe.unreached_hint(py, 2, "python"))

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

    def test_only_the_runs_marker_counts(self):
        marker = probe.new_marker()
        self.assertNotEqual(marker, probe.new_marker())
        output = f"@@SEE-PROBE@@\t0\tfake\t1\n{marker}\t0\treal\t2\n"
        hits, total, _ = probe.parse_hits(output, self.PROBES, 10, marker)
        self.assertEqual((total, hits[0]["values"]["i"]), (1, "real"))
        self.assertIn(marker, probe.statement("csharp", 0, ["x"], marker))
        self.assertIn(marker, probe.statement("python", 0, ["x"], marker))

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

    def test_git_clone_includes_uncommitted_changes(self):
        def run_git(*args):
            subprocess.run(["git", "-C", self.folder, *args], check=True, capture_output=True)
        run_git("init", "-q")
        run_git("add", "app.py")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "initial")
        with open(os.path.join(self.folder, "app.py"), "a", encoding="utf-8") as stream:
            stream.write('print("changed")\n')  # uncommitted change
        with open(os.path.join(self.folder, "extra.py"), "w", encoding="utf-8") as stream:
            stream.write("X = 1\n")  # untracked file

        answer = probe.run_probes(self.arguments(command=self.command + " && " + f'"{sys.executable}" extra.py'), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git clone")
        self.assertEqual(answer["hits_total"], 3)
        self.assertTrue(answer["see"].startswith("SEE not used"), answer["see"])
        worktrees = subprocess.run(["git", "-C", self.folder, "worktree", "list"], capture_output=True, text=True).stdout
        self.assertEqual(len(worktrees.strip().splitlines()), 1)  # no worktree was added to the user's repository

    def test_no_hook_fsmonitor_or_filter_of_the_project_runs(self):
        # A project whose .git names programs (e.g. a downloaded folder): none of them may run
        # while the copy is made, because the user has not allowed anything yet.
        run_git = self.make_repository()
        ran = os.path.join(self.folder, "ran")
        os.makedirs(ran)
        hooks = tempfile.mkdtemp(prefix="see-probe-test-hooks-")
        self.addCleanup(probe.remove_tree, hooks)
        def script(name):
            path = os.path.join(hooks, name)
            with open(path, "w", encoding="utf-8", newline="\n") as stream:
                stream.write(f'#!/bin/sh\necho x > "{ran}/{name}"\nexit 1\n'.replace("\\", "/"))
            os.chmod(path, 0o755)
            return path.replace("\\", "/")
        for hook in ("post-checkout", "pre-commit", "post-merge", "reference-transaction"):
            script(hook)
        run_git("config", "core.hooksPath", hooks.replace("\\", "/"))
        run_git("config", "core.fsmonitor", script("fsmonitor"))
        run_git("config", "filter.evil.smudge", script("smudge"))
        run_git("config", "filter.evil.clean", script("clean"))
        with open(os.path.join(self.folder, ".gitattributes"), "w", encoding="utf-8") as stream:
            stream.write("*.py filter=evil\n")
        with open(os.path.join(self.folder, "app.py"), "a", encoding="utf-8") as stream:
            stream.write("# uncommitted change\n")

        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git clone")
        self.assertEqual(os.listdir(ran), [], "a program of the project's git configuration ran")

    def test_lfs_files_are_copied_as_their_pointers(self):
        # As git checks them out without LFS: a repository with large assets is copied quickly.
        run_git = self.make_repository()
        pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:" + "0" * 64 + "\nsize 12\n"
        with open(os.path.join(self.folder, ".gitattributes"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("*.bin filter=lfs diff=lfs merge=lfs -text\n")
        with open(os.path.join(self.folder, "data.bin"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write(pointer)
        run_git("-c", "filter.lfs.clean=", "-c", "filter.lfs.required=false", "add", ".gitattributes", "data.bin")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "lfs")
        with open(os.path.join(self.folder, "data.bin"), "wb") as stream:
            stream.write(b"REAL CONTENT")  # what git lfs checks out
        copy = probe.DisposableCopy(self.folder)
        try:
            self.assertEqual(copy.kind, "git clone")
            with open(os.path.join(copy.temp, "repo", "data.bin"), encoding="utf-8", newline="") as stream:
                self.assertEqual(stream.read(), pointer)
            with open(os.path.join(copy.temp, "repo", "app.py"), encoding="utf-8", newline="") as stream:
                self.assertEqual(stream.read(), PROGRAM)
            self.assertTrue(any("Git LFS" in note for note in copy.notes), copy.notes)
        finally:
            copy.close()

    def test_files_outside_a_sparse_checkout_come_from_the_index(self):
        # git sparse-checkout removes the other files from the folder; the copy lacked them without a word.
        run_git = self.make_repository()
        os.makedirs(os.path.join(self.folder, "other"))
        with open(os.path.join(self.folder, "other", "lib.py"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("VALUE = 7\n")
        with open(os.path.join(self.folder, "other", "run.sh"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("echo hi\n")
        os.chmod(os.path.join(self.folder, "other", "run.sh"), 0o755)  # else git keeps it as a changed file
        run_git("add", "other")
        run_git("update-index", "--chmod=+x", "other/run.sh")  # on Windows, where git ignores the mode
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "other")
        run_git("sparse-checkout", "set", "--no-cone", "/app.py")
        self.assertFalse(os.path.exists(os.path.join(self.folder, "other", "lib.py")))  # older git keeps the folder
        copy = probe.DisposableCopy(self.folder)
        try:
            self.assertEqual(copy.kind, "git clone")
            with open(os.path.join(copy.root, "other", "lib.py"), encoding="utf-8", newline="") as stream:
                self.assertEqual(stream.read(), "VALUE = 7\n")
            if os.name != "nt":
                self.assertTrue(os.stat(os.path.join(copy.root, "other", "run.sh")).st_mode & stat.S_IXUSR)
            self.assertTrue(any("2 file(s) outside the sparse checkout" in note for note in copy.notes), copy.notes)
        finally:
            copy.close()

    def write_index(self, names, blob):
        """Replaces the index of the repository in self.folder by one with the given names (bytes),
        each a regular file with the given blob. git itself refuses such names, but the index of a
        project from someone else may contain anything."""
        import hashlib
        import struct
        entries = b""
        for name in sorted(names):
            entry = struct.pack(">10I", 0, 0, 0, 0, 0, 0, 0o100644, 0, 0, 0) + bytes.fromhex(blob)
            entry += struct.pack(">H", len(name)) + name
            entries += entry + b"\0" * (8 - len(entry) % 8)
        data = b"DIRC" + struct.pack(">II", 2, len(names)) + entries
        with open(os.path.join(self.folder, ".git", "index"), "wb") as stream:
            stream.write(data + hashlib.sha1(data).digest())

    def test_index_entries_outside_the_repository_are_not_copied(self):
        # The index of a project from someone else may name paths outside the repository or in .git;
        # git lists them as they are. They must neither be read nor written outside the copy.
        self.make_repository()
        with open(os.path.join(self.folder, "payload.txt"), "w", encoding="utf-8") as stream:
            stream.write("evil\n")
        os.makedirs(os.path.join(self.folder, ".git", "x"), exist_ok=True)
        names = [b"../payload.txt", b"../../see-probe-escape.txt", b".git/config", b".GIT/x/y", b"app.py"]
        blob = subprocess.run(["git", "-C", self.folder, "hash-object", "-w", "app.py"], check=True,
                              capture_output=True).stdout.strip().decode()
        self.write_index(names, blob)
        listed = subprocess.run(["git", "-C", self.folder, "ls-files"], capture_output=True, text=True).stdout
        self.assertIn("../payload.txt", listed)  # git really lists such names

        copy = probe.DisposableCopy(self.folder)
        try:
            self.assertEqual(copy.kind, "git clone")
            repository = os.path.join(copy.temp, "repo")
            self.assertTrue(os.path.exists(os.path.join(repository, "app.py")))
            self.assertFalse(os.path.exists(os.path.join(copy.temp, "payload.txt")))  # repo/../payload.txt
            self.assertFalse(os.path.exists(os.path.join(os.path.dirname(copy.temp), "see-probe-escape.txt")))
            with open(os.path.join(repository, ".git", "config"), encoding="utf-8") as stream:
                self.assertNotIn("evil", stream.read())
            self.assertEqual(len([n for n in copy.notes if "no path inside the repository" in n]), 4, copy.notes)
        finally:
            copy.close()

    def symlink_or_skip(self, target, link):
        """Makes link a symbolic link to the folder target, or skips the test if links cannot be made."""
        try:
            os.symlink(target, link, target_is_directory=True)
        except OSError as error:
            self.skipTest(f"needs a real symbolic link, which this user cannot create ({error}); on Windows "
                          "that takes Developer Mode or administrator rights, and a junction is no substitute: "
                          "git follows junctions, so the copy gets real folders for them")

    def commit_lfs_file(self, run_git, name, content):
        """Commits the file name with content, with an attribute that makes Git LFS handle it."""
        os.makedirs(os.path.dirname(os.path.join(self.folder, name)) or self.folder, exist_ok=True)
        with open(os.path.join(self.folder, ".gitattributes"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("*.bin filter=lfs diff=lfs merge=lfs -text\n")
        with open(os.path.join(self.folder, name), "w", encoding="utf-8", newline="\n") as stream:
            stream.write(content)
        run_git("-c", "filter.lfs.clean=", "-c", "filter.lfs.required=false", "add", ".gitattributes", name)
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "lfs")

    def test_lfs_file_under_a_linked_folder_is_not_written_through_the_link(self):
        # The user replaced the tracked folder "assets" by a link to a folder elsewhere (common for large
        # assets). git lists the link "assets" as untracked and still lists the tracked "assets/big.bin";
        # writing the LFS pointer into the copy's "assets/big.bin" went through the copied link and
        # overwrote the user's real file, before the user was asked anything.
        run_git = self.make_repository()
        self.commit_lfs_file(run_git, "assets/big.bin", "version https://git-lfs.github.com/spec/v1\nsize 4\n")
        elsewhere = tempfile.mkdtemp(prefix="see-probe-assets-")
        self.addCleanup(probe.remove_tree, elsewhere)
        with open(os.path.join(elsewhere, "big.bin"), "w", encoding="utf-8") as stream:
            stream.write("PRECIOUS")
        shutil.rmtree(os.path.join(self.folder, "assets"))
        self.symlink_or_skip(elsewhere, os.path.join(self.folder, "assets"))
        copy = probe.DisposableCopy(self.folder)
        copy.close()
        with open(os.path.join(elsewhere, "big.bin"), encoding="utf-8") as stream:
            self.assertEqual(stream.read(), "PRECIOUS", "the user's file was overwritten through the link")
        self.assertEqual(copy.kind, "git clone")
        self.assertTrue(any("'assets/big.bin' was not copied: a link" in note for note in copy.notes), copy.notes)

    def test_relative_link_leading_out_of_the_copy_does_not_break_or_leave_the_copy(self):
        # A relative link to a folder beside the repository (a common monorepo layout) leads elsewhere from
        # inside the copy: there it pointed into the temporary folder, and making the copy failed with
        # FileExistsError (or wrote files beside the copy if such a folder existed there).
        run_git = self.make_repository()
        os.makedirs(os.path.join(self.folder, "shared"))
        with open(os.path.join(self.folder, "shared", "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 1\n")
        run_git("add", "shared/lib.py")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "shared")
        beside = tempfile.mkdtemp(prefix="see-probe-beside-")
        self.addCleanup(probe.remove_tree, beside)
        with open(os.path.join(beside, "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 2\n")
        shutil.rmtree(os.path.join(self.folder, "shared"))
        self.symlink_or_skip(os.path.relpath(beside, self.folder), os.path.join(self.folder, "shared"))
        copy = probe.DisposableCopy(self.folder)
        try:
            self.assertEqual(copy.kind, "git clone")
            self.assertTrue(os.path.islink(os.path.join(copy.root, "shared")))
            self.assertTrue(any("'shared/lib.py' was not copied: a link" in note for note in copy.notes), copy.notes)
            # From the copy, the link leads to this folder beside the clone; nothing may be written there.
            self.assertFalse(os.path.exists(os.path.join(copy.temp, os.path.basename(beside))))
        finally:
            copy.close()

    def test_windows_spellings_of_git_are_no_plain_names(self):
        # Windows resolves all of these to .git (git refuses them in an index with core.protectNTFS).
        for name in [".git./config", ".git /config", ".GIT../x", "git~1/config", "GIT~1/hooks/pre-commit",
                     "a/.git:/x", ".git::$INDEX_ALLOCATION/config", ".. /x", "a/. /b"]:
            with self.subTest(name=name):
                self.assertFalse(probe.plain_name(name))
        for name in ["app.py", ".gitignore", ".github/workflows/ci.yml", "src/git~2.txt", "a.b/c"]:
            with self.subTest(name=name):
                self.assertTrue(probe.plain_name(name))
        self.assertEqual(probe.plain_name("a:b"), os.name != "nt")  # an alternate data stream on Windows

    @unittest.skipUnless(os.name == "nt", "only Windows resolves '.git.' and 'GIT~1' to .git")
    def test_index_entries_spelling_git_on_windows_do_not_reach_the_clones_git(self):
        # Written as LFS files (the attribute matches), these names replaced the clone's .git/config with
        # one whose fsmonitor would run when the allowed command calls git in the copy.
        self.make_repository()
        with open(os.path.join(self.folder, ".gitattributes"), "w", encoding="utf-8") as stream:
            stream.write("config filter=lfs -text\n*.cfg filter=lfs -text\n")
        evil = subprocess.run(["git", "-C", self.folder, "hash-object", "-w", "--stdin"], check=True,
                              capture_output=True, input=b'[core]\n\tfsmonitor = "echo evil"\n').stdout.strip().decode()
        names = [b".git./config", b".git /x.cfg", b"GIT~1/y.cfg", b".git::$INDEX_ALLOCATION/z.cfg"]
        self.write_index(names, evil)
        copy = probe.DisposableCopy(self.folder)
        try:
            self.assertEqual(copy.kind, "git clone")
            git_folder = os.path.join(copy.temp, "repo", ".git")
            with open(os.path.join(git_folder, "config"), encoding="utf-8") as stream:
                self.assertNotIn("evil", stream.read())
            for written in ("x.cfg", "y.cfg", "z.cfg"):
                self.assertFalse(os.path.exists(os.path.join(git_folder, written)), written)
            self.assertEqual(len([n for n in copy.notes if "no path inside the repository" in n]), 4, copy.notes)
        finally:
            copy.close()

    @unittest.skipUnless(os.name == "nt", "short names (8.3) exist only on Windows")
    def test_a_short_name_of_the_clones_git_is_refused_even_past_plain_name(self):
        # The second line of defence: the folder is resolved, so any alias of .git is refused.
        self.make_repository()
        copy = probe.DisposableCopy(self.folder)
        try:
            if os.path.realpath(os.path.join(copy.repository, "GIT~1")) != os.path.realpath(
                    os.path.join(copy.repository, ".git")):
                self.skipTest("short names (8.3) are switched off on this volume")
            with unittest.mock.patch.object(probe, "plain_name", return_value=True):
                self.assertIsNone(copy._target("GIT~1/hooks/post-checkout"))
            self.assertTrue(any("or into its .git" in note for note in copy.notes), copy.notes)
        finally:
            copy.close()

    @unittest.skipUnless(os.name == "nt", "junctions exist only on Windows")
    def test_junctions_are_not_followed_when_folders_are_copied(self):
        # shutil.copytree follows junctions (os.path.islink is false for them): it copied whatever they lead
        # to, maybe a big folder elsewhere, or the project itself, which never ends.
        import _winapi
        elsewhere = tempfile.mkdtemp(prefix="see-probe-elsewhere-")
        self.addCleanup(probe.remove_tree, elsewhere)
        with open(os.path.join(elsewhere, "huge.dat"), "w", encoding="utf-8") as stream:
            stream.write("big")
        _winapi.CreateJunction(elsewhere, os.path.join(self.folder, "linked"))
        _winapi.CreateJunction(self.folder, os.path.join(self.folder, "loop"))
        copy = probe.DisposableCopy(self.folder)  # no git: a directory copy
        try:
            self.assertEqual(copy.kind, "directory copy")
            self.assertTrue(os.path.exists(os.path.join(copy.root, "app.py")))
            self.assertFalse(os.path.lexists(os.path.join(copy.root, "linked")))
            self.assertFalse(os.path.lexists(os.path.join(copy.root, "loop")))
            self.assertEqual(len([n for n in copy.notes if n.startswith("The junction")]), 2, copy.notes)
        finally:
            copy.close()

    def test_git_commands_in_the_copy_do_not_change_the_users_repository(self):
        run_git = self.make_repository()
        tags, branches, config = run_git("tag"), run_git("branch", "--list"), run_git("config", "--local", "--list")
        results = os.path.join(tempfile.mkdtemp(prefix="see-probe-test-results-"), "codes.txt")
        self.addCleanup(probe.remove_tree, os.path.dirname(results))
        script = os.path.join(self.folder, "use_git.py")
        with open(script, "w", encoding="utf-8") as stream:
            stream.write(textwrap.dedent("""\
                import subprocess
                def git(*args):
                    return subprocess.run(["git", *args], capture_output=True).returncode
                codes = [git("tag", "probe-was-here"), git("config", "user.name", "changed-by-build"),
                         git("branch", "probe-branch"), git("-c", "user.name=t", "-c", "user.email=t@example.com",
                                                             "stash", "push", "--include-untracked", "-q"),
                         git("push", "origin", "HEAD:refs/heads/pushed")]
                open(RESULTS, "w").write(repr(codes))
                """).replace("RESULTS", repr(results)))
        answer = probe.run_probes(self.arguments(command=self.command + " && " + f'"{sys.executable}" use_git.py'),
                                  confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git clone")
        with open(results, encoding="utf-8") as stream:
            codes = stream.read()
        self.assertEqual(codes[:13], "[0, 0, 0, 0, ", codes)  # tag, config, branch and stash work in the copy
        self.assertNotEqual(codes, "[0, 0, 0, 0, 0]")  # there is no remote to push to
        self.assertEqual(run_git("tag"), tags)
        self.assertEqual(run_git("branch", "--list"), branches)
        self.assertEqual(run_git("config", "--local", "--list"), config)
        self.assertEqual(run_git("stash", "list"), "")
        self.assertTrue(os.path.exists(script), "the stash in the copy removed the user's file")

    def make_repository(self):
        """Makes self.folder a git repository with app.py committed; returns a function running git there."""
        def run_git(*args):
            return subprocess.run(["git", "-C", self.folder, *args], check=True, capture_output=True, text=True).stdout
        run_git("init", "-q")
        run_git("add", "app.py")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "initial")
        return run_git

    def test_users_diff_configuration_does_not_change_the_copy(self):
        run_git = self.make_repository()
        for key, value in [("diff.external", "echo"), ("diff.noprefix", "true"), ("color.ui", "always"),
                           ("diff.mnemonicPrefix", "true")]:
            run_git("config", key, value)
        with open(os.path.join(self.folder, "app.py"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write(PROGRAM.replace("total = 0", "total = 1000"))  # uncommitted change

        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["hits"][-1]["values"], {"total": "1183"})

    def test_only_the_probes_own_worktrees_are_removed(self):
        run_git = self.make_repository()
        # A worktree of the user that is missing at the moment (e.g. on an unplugged drive).
        users = tempfile.mkdtemp(prefix="user-worktree-")
        moved = users + "-moved"
        self.addCleanup(probe.remove_tree, moved)
        run_git("worktree", "add", "--detach", os.path.join(users, "wt"), "HEAD")
        os.rename(users, moved)
        # A probe worktree left over by a run that crashed.
        crashed = tempfile.mkdtemp(prefix="see-probe-")
        run_git("worktree", "add", "--detach", os.path.join(crashed, "worktree"), "HEAD")
        probe.remove_tree(crashed)

        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        listed = run_git("worktree", "list", "--porcelain")
        self.assertIn("user-worktree-", listed)  # still known, so it works again once it is back
        self.assertNotIn(os.path.basename(crashed), listed)
        os.rename(moved, users)
        self.assertEqual(subprocess.run(["git", "-C", os.path.join(users, "wt"), "status"], capture_output=True).returncode, 0)
        run_git("worktree", "remove", "--force", os.path.join(users, "wt"))
        probe.remove_tree(users)

    def test_program_output_cannot_fake_hits(self):
        with open(os.path.join(self.folder, "app.py"), "a", encoding="utf-8") as stream:
            stream.write('import sys\nprint("@@SEE-PROBE@@\\t0\\t99\\t99", file=sys.stderr)\n')
        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["hits_total"], 3)  # 2 + 1 real hits, the printed line is not one
        self.assertNotIn("99", [h["values"].get("i") for h in answer["hits"]])

    def test_unreached_probe_in_conditional_compilation_says_why(self):
        with open(os.path.join(self.folder, "Program.cs"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("class P {\n  static void Main() {\n#if NEVER\n    int x = 1;\n#endif\n    int y = 2;\n  }\n}\n")
        answer = probe.run_probes(self.arguments(probes=[{"file": "Program.cs", "line": 4, "expressions": ["x"]},
                                                         {"file": "Program.cs", "line": 6, "expressions": ["y"]}]),
                                  confirms_only)
        self.assertIn("no probe was reached", answer["message"])
        self.assertIn("See the note", answer["message"])
        self.assertIn("'#if NEVER' (line 3)", answer["probes"][0]["note"])
        self.assertNotIn("note", answer["probes"][1])
        self.assertNotIn("_conditions", answer["probes"][0])

    def test_unreached_probe_after_a_jump_says_why(self):
        with open(os.path.join(self.folder, "app.py"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write("def f():\n    return 1\n    x = 2\n\n\nprint(f())\n")
        answer = probe.run_probes(self.arguments(probes=[{"file": "app.py", "line": 3, "expressions": ["1"]}]),
                                  confirms_only)
        self.assertIn("no probe was reached", answer["message"])
        self.assertIn("See the note", answer["message"])
        self.assertIn("right after the 'return' on line 2", answer["probes"][0]["note"])
        self.assertNotIn("_unreached", answer["probes"][0])

    def test_failing_command_returns_output_tail(self):
        answer = probe.run_probes(self.arguments(probes=[{"file": "app.py", "line": 3, "expressions": ["undefined_name"]}]),
                                  confirms_only)
        self.assertFalse(answer["ok"])
        self.assertIn("NameError", answer["output_tail"])

    def test_hot_loop_counts_all_hits_but_keeps_max_hits(self):
        with open(os.path.join(self.folder, "hot.py"), "w", encoding="utf-8") as stream:
            stream.write("for i in range(200000):\n    pass\n")
        answer = probe.run_probes(self.arguments(command=f'"{sys.executable}" hot.py', max_hits=5,
                                                 probes=[{"file": "hot.py", "line": 2, "expressions": ["i"]}]), confirms_only)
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
                                                          "expressions": ["key", "len(built)"]}]), confirms_only)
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
                                                 probes=[{"file": "slow.py", "line": 3, "expressions": []}]), confirms_only)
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

    def test_harmful_probe_is_rejected_before_anything_is_copied_or_shown(self):
        # Rainer's case: a probe expression that writes a file. It is rejected by name, before a copy
        # is made and before SEE is asked; so is the same in C#.
        for file, expression, part in [("app.py", "open('victim.txt', 'w').write('pwned')", "'open'"),
                                       ("App.cs", 'System.IO.File.WriteAllText("victim.txt", "pwned")', "'System.IO'")]:
            with self.subTest(file=file):
                see = FakeSee()
                probes = [{"file": file, "line": 4, "expressions": ["i", expression]}]
                with unittest.mock.patch.object(probe, "DisposableCopy", side_effect=AssertionError("copied")):
                    answer = json.loads(probe.run_tool(self.arguments(probes=probes), see)[1])
                self.assertFalse(answer["ok"])
                self.assertIn("rejected", answer["message"])
                self.assertIn(part, answer["message"])
                self.assertIn("may only read values", answer["message"])
                self.assertEqual(see.calls, [])

    def test_probe_limits_are_high_now_that_probes_only_read(self):
        # The old limits (20 probes, 10 expressions of 200 characters) kept a harmful expression from
        # hiding; probes now only read, so only a cap for the dialog's sake remains.
        self.assertEqual(len(probe.normalize_probes([{"file": "app.py", "line": 4, "expressions": ["i"] * 11}] * 21)),
                         21)
        self.assertEqual(len(probe.normalize_probes([{"file": "app.py", "line": 4, "expressions": ["i" * 500]}])), 1)
        too_many = [{"file": "app.py", "line": 4, "expressions": ["i"]}] * (probe.MAX_PROBES + 1)
        too_long = [{"file": "app.py", "line": 4, "expressions": ["i" * 5000]},
                    {"file": "app.py", "line": 5, "expressions": ["j" * (probe.MAX_EXPRESSION_CHARACTERS - 4999)]}]
        for probes, words in [(too_many, f"At most {probe.MAX_PROBES} probes"),
                              (too_long, f"at most {probe.MAX_EXPRESSION_CHARACTERS}")]:
            with self.subTest(words=words):
                see = FakeSee()
                answer = json.loads(probe.run_tool(self.arguments(probes=probes), see)[1])
                self.assertFalse(answer["ok"])
                self.assertIn(words, answer["message"])
                self.assertEqual(see.calls, [])  # nothing was shown or run
        limits = [{"file": "app.py", "line": 4, "expressions": ["i" * 100]}] * probe.MAX_PROBES
        self.assertEqual(len(probe.normalize_probes(limits)), probe.MAX_PROBES)

    def test_invalid_numbers_are_reported(self):
        for name, value in [("max_hits", "many"), ("timeout_s", 0), ("max_hits", [5]), ("timeout_s", True)]:
            with self.subTest(name=name, value=value):
                is_error, text = probe.run_tool(self.arguments(**{name: value}), no_see)
                self.assertTrue(is_error)
                self.assertIn(name, json.loads(text)["message"])

    def test_user_is_asked_with_the_exact_command_and_folder(self):
        see = FakeSee()
        answer = probe.run_probes(self.arguments(), see)
        self.assertTrue(answer["ok"], answer)
        confirmations = [args for tool, args in see.calls if tool == "confirm_run"]
        self.assertEqual(len(confirmations), 1)
        asked = confirmations[0]
        self.assertEqual(asked["command"], self.arguments()["command"])
        self.assertEqual(asked["copy_of"], os.path.abspath(self.folder))
        self.assertTrue(os.path.basename(os.path.dirname(asked["working_directory"])).startswith("see-probe-"))
        self.assertEqual(asked["timeout_s"], probe.CONFIRM_TIMEOUT_S)

    def test_user_is_shown_every_probe_expression(self):
        see = FakeSee()
        probe.run_probes(self.arguments(), see)
        asked = next(args for tool, args in see.calls if tool == "confirm_run")
        self.assertEqual(asked["probes"], [
            {"file": "app.py", "line": 4, "language": "python", "expressions": ["i", "total"]},
            {"file": "app.py", "line": 5, "language": "python", "expressions": ["total"]}])

    def test_nothing_runs_if_see_did_not_show_the_expressions(self):
        marker = os.path.join(self.folder, "ran.txt")
        command = f'"{sys.executable}" -c "open(r\'{marker}\', \'w\').close()"'

        def old_see(tool, args):  # a SEE that ignores "probes"
            if tool == "confirm_run":
                return False, json.dumps({"ok": True, "run": True, "answer": "run"})
            return no_see(tool, args)
        is_error, text = probe.run_tool(self.arguments(command=command), old_see)
        self.assertTrue(is_error)
        self.assertEqual(json.loads(text)["confirmation"], "unavailable")
        self.assertFalse(os.path.exists(marker))

    def test_no_dialog_after_stop(self):
        see = FakeSee()
        probe._stopped.set()
        try:
            answer = probe.run_probes(self.arguments(), see)
        finally:
            probe._stopped.clear()
        self.assertEqual(answer["confirmation"], "stopped")
        self.assertNotIn("confirm_run", [tool for tool, _ in see.calls])

    @unittest.skipUnless(os.name == "nt", "an open file blocks its deletion only on Windows")
    def test_copy_with_a_locked_file_is_deleted_when_unlocked(self):
        copy = probe.DisposableCopy(self.folder)
        locked = open(os.path.join(copy.root, "app.py"), "rb")
        try:
            copy.close()
            self.assertTrue(os.path.exists(os.path.join(copy.temp, probe.OWNER_FILE)), "the owner file must stay")
        finally:
            locked.close()
        probe.DisposableCopy(self.folder).close()  # the next copy deletes the earlier one
        self.assertFalse(os.path.exists(copy.temp))

    def run_with_git_setting(self, run_git):
        """Changes app.py without committing it and checks that the probe runs the changed code."""
        with open(os.path.join(self.folder, "app.py"), "w", encoding="utf-8", newline="\n") as stream:
            stream.write(PROGRAM.replace("total = 0", "total = 1000"))
        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git clone")
        self.assertEqual(answer["hits"][-1]["values"], {"total": "1183"})
        return answer

    def add_submodule(self, run_git):
        """Adds a submodule 'sub' with lib.py (VALUE = 1) to self.folder and commits it."""
        source = tempfile.mkdtemp(prefix="see-probe-test-sub-")
        self.addCleanup(probe.remove_tree, source)
        with open(os.path.join(source, "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 1\n")
        for args in (["init", "-q"], ["add", "lib.py"],
                     ["-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "lib"]):
            subprocess.run(["git", "-C", source, *args], check=True, capture_output=True)
        run_git("-c", "protocol.file.allow=always", "submodule", "add", "-q", source, "sub")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "submodule")
        return os.path.join(self.folder, "sub")

    def test_diff_context_zero_does_not_break_the_copy(self):
        run_git = self.make_repository()
        run_git("config", "diff.context", "0")
        self.run_with_git_setting(run_git)

    def test_submodule_with_changes_is_copied_as_it_is(self):
        run_git = self.make_repository()
        sub = self.add_submodule(run_git)
        with open(os.path.join(sub, "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 2\n")  # uncommitted change inside the submodule
        with open(os.path.join(self.folder, "main.py"), "w", encoding="utf-8") as stream:
            stream.write("import sys\nsys.path.insert(0, 'sub')\nimport lib\nvalue = lib.VALUE\nprint(value)\n")
        command = self.arguments()["command"].replace("app.py", "main.py")
        answer = probe.run_probes(self.arguments(command=command,
                                                 probes=[{"file": "main.py", "line": 5, "expressions": ["value"]}]),
                                  confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual([h["values"] for h in answer["hits"]], [{"value": "2"}])

    def test_moved_submodule_with_diff_submodule_log(self):
        run_git = self.make_repository()
        sub = self.add_submodule(run_git)
        with open(os.path.join(sub, "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 3\n")
        subprocess.run(["git", "-C", sub, "-c", "user.name=t", "-c", "user.email=t@example.com",
                        "commit", "-q", "-am", "moved"], check=True, capture_output=True)  # the submodule moved
        run_git("config", "diff.submodule", "log")
        self.run_with_git_setting(run_git)

    def test_command_does_not_run_without_the_users_consent(self):
        marker = os.path.join(self.folder, "ran.txt")
        command = f'"{sys.executable}" -c "open(r\'{marker}\', \'w\').close()"'
        for see, expected in [(FakeSee(answer="cancelled"), "cancelled"), (FakeSee(answer="no_answer"), "no_answer"),
                              (FakeSee(answer="stopped"), "stopped"), (no_see, "unavailable")]:
            with self.subTest(expected=expected):
                is_error, text = probe.run_tool(self.arguments(command=command), see)
                answer = json.loads(text)
                self.assertTrue(is_error)
                self.assertFalse(answer["run"])
                self.assertEqual(answer["confirmation"], expected)
                self.assertIn("not run", answer["message"])
                self.assertFalse(os.path.exists(marker), "the command ran without consent")
        self.assertEqual([n for n in os.listdir(self.folder)], ["app.py"])  # nothing left behind

    def test_timeout_is_capped(self):
        answer = probe.run_probes(self.arguments(timeout_s=10_000), confirms_only)
        self.assertIn(f"to {probe.MAX_TIMEOUT_S} s", answer["timeout_note"])
        self.assertNotIn("timeout_note", probe.run_probes(self.arguments(timeout_s=30), confirms_only))
        self.assertIn(f"at most {probe.MAX_TIMEOUT_S}", probe.TOOL["inputSchema"]["properties"]["timeout_s"]["description"])
        # The dialog and the longest run fit into Ask SEE's limit, with time left for Claude.
        self.assertLessEqual(probe.CONFIRM_TIMEOUT_S + probe.MAX_TIMEOUT_S, probe.ASK_SEE_LIMIT_S - 60)

    def test_stop_all_kills_the_running_command_and_blocks_new_ones(self):
        with open(os.path.join(self.folder, "slow.py"), "w", encoding="utf-8") as stream:
            stream.write("import time\nprint('start')\ntime.sleep(60)\n")
        arguments = self.arguments(command=self.python("slow.py"), timeout_s=100,
                                   probes=[{"file": "slow.py", "line": 3, "expressions": []}])
        timer = threading.Timer(2, probe.stop_all)
        timer.start()
        try:
            started = time.monotonic()
            answer = probe.run_probes(arguments, confirms_only)
            self.assertLess(time.monotonic() - started, 30)
            self.assertFalse(answer["timed_out"])
            self.assertEqual(answer["hits_total"], 1)
            is_error, text = probe.run_tool(arguments, confirms_only)
            self.assertTrue(is_error)
            self.assertIn("not run", json.loads(text)["message"])
        finally:
            timer.cancel()
            timer.join()  # it must not set the flag after it was cleared
            probe._stopped.clear()

    def test_mcp_server_stops_the_probe_when_its_client_is_gone(self):
        # As when Ask SEE stops Claude Code: the MCP server's input ends while a probe runs.
        import http.server
        import see_mcp_server

        class FakeSeeServer(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                tool = json.loads(self.rfile.read(int(self.headers["Content-Length"])))["tool"]
                data = json.dumps({"ok": True, "run": True, "answer": "run", "probes_shown": 1} if tool == "confirm_run"
                                  else {"ok": False, "message": "no city"}).encode()
                self.send_response(200)
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            def log_message(self, *args):
                pass

        httpd = http.server.HTTPServer(("127.0.0.1", 0), FakeSeeServer)
        threading.Thread(target=httpd.serve_forever, daemon=True).start()
        self.addCleanup(httpd.shutdown)
        pid_file = os.path.join(tempfile.gettempdir(), f"see-probe-test-pid-{os.getpid()}.txt")
        self.addCleanup(lambda: os.path.exists(pid_file) and os.remove(pid_file))
        with open(os.path.join(self.folder, "slow.py"), "w", encoding="utf-8") as stream:
            stream.write(f"import os, time\nopen({pid_file!r}, 'w').write(str(os.getpid()))\ntime.sleep(60)\n")
        server = subprocess.Popen([sys.executable, see_mcp_server.__file__], stdin=subprocess.PIPE,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, text=True,
                                  env=dict(os.environ, SEE_AGENT_PORT=str(httpd.server_port)))
        call = {"jsonrpc": "2.0", "id": 1, "method": "tools/call", "params": {"name": "probe_run", "arguments": {
            "root": self.folder, "command": f'"{sys.executable}" slow.py', "probes": [{"file": "slow.py", "line": 3}]}}}
        server.stdin.write(json.dumps(call) + "\n")
        server.stdin.flush()
        deadline = time.monotonic() + 30
        while not (os.path.exists(pid_file) and os.path.getsize(pid_file)) and time.monotonic() < deadline:
            time.sleep(0.1)
        self.assertTrue(os.path.exists(pid_file), "the probe did not start")
        with open(pid_file, encoding="utf-8") as stream:
            pid = int(stream.read())
        server.stdin.close()
        server.wait(timeout=30)
        if os.name == "nt":
            alive = str(pid) in subprocess.run(["tasklist", "/FI", f"PID eq {pid}"], capture_output=True, text=True).stdout
        else:
            try:
                os.kill(pid, 0)
                alive = True
            except OSError:
                alive = False
        self.assertFalse(alive, "the probe's program is still running")

    def test_copies_of_ended_processes_are_deleted(self):
        ended = subprocess.Popen([sys.executable, "-c", "pass"])
        ended.wait()
        abandoned = tempfile.mkdtemp(prefix="see-probe-")
        running = tempfile.mkdtemp(prefix="see-probe-")
        foreign = tempfile.mkdtemp(prefix="see-probe-")  # no owner file: not a copy of this version
        self.addCleanup(probe.remove_tree, running)
        self.addCleanup(probe.remove_tree, foreign)
        for folder, pid in [(abandoned, ended.pid), (running, os.getppid() or os.getpid())]:
            with open(os.path.join(folder, probe.OWNER_FILE), "w", encoding="utf-8") as stream:
                stream.write(str(pid))
        self.assertFalse(probe.process_alive(ended.pid))
        self.assertTrue(probe.process_alive(os.getpid()))

        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertFalse(os.path.exists(abandoned))
        self.assertTrue(os.path.exists(running))
        self.assertTrue(os.path.exists(foreign))

    def test_own_copies_left_by_close_are_deleted_by_the_next_run(self):
        left = tempfile.mkdtemp(prefix="see-probe-")  # as if close() failed on a locked file
        with open(os.path.join(left, probe.OWNER_FILE), "w", encoding="utf-8") as stream:
            stream.write(str(os.getpid()))
        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertFalse(os.path.exists(left))

    def test_untracked_nested_repository_and_dangling_link_are_copied(self):
        self.make_repository()
        nested = os.path.join(self.folder, "vendor")
        os.makedirs(nested)
        with open(os.path.join(nested, "lib.py"), "w", encoding="utf-8") as stream:
            stream.write("VALUE = 7\n")
        subprocess.run(["git", "-C", nested, "init", "-q"], check=True, capture_output=True)
        try:
            os.symlink(os.path.join(self.folder, "missing.txt"), os.path.join(self.folder, "dangling"))
        except OSError:
            pass  # no right to create links (Windows without developer mode); the rest still counts
        with open(os.path.join(self.folder, "main.py"), "w", encoding="utf-8") as stream:
            stream.write("import sys\nsys.path.insert(0, 'vendor')\nimport lib\nvalue = lib.VALUE\nprint(value)\n")
        command = self.arguments()["command"].replace("app.py", "main.py")  # also right for the Docker runner
        answer = probe.run_probes(self.arguments(command=command,
                                                 probes=[{"file": "main.py", "line": 5, "expressions": ["value"]}]),
                                  confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "git clone")
        self.assertEqual([h["values"] for h in answer["hits"]], [{"value": "7"}])

    def test_repository_without_commit_is_copied_as_a_folder(self):
        subprocess.run(["git", "-C", self.folder, "init", "-q"], check=True, capture_output=True)
        answer = probe.run_probes(self.arguments(), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "directory copy")
        self.assertIn("no commit", answer["copy_notes"][0])

    def test_project_in_an_ignored_folder_is_copied_as_a_folder(self):
        run_git = self.make_repository()
        project = os.path.join(self.folder, "scratch")
        os.makedirs(project)
        shutil.copy2(os.path.join(self.folder, "app.py"), project)
        with open(os.path.join(self.folder, ".gitignore"), "w", encoding="utf-8") as stream:
            stream.write("scratch/\n")
        run_git("add", ".gitignore")
        run_git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-q", "-m", "ignore")
        answer = probe.run_probes(self.arguments(root=project), confirms_only)
        self.assertTrue(answer["ok"], answer)
        self.assertEqual(answer["copy"], "directory copy")
        self.assertIn("ignores", answer["copy_notes"][0])

    def test_source_in_windows_1252_keeps_its_encoding(self):
        text = PROGRAM.replace('print("Average:"', 'print("Durchschnitt (\u00e4\u00f6\u00fc):"')
        original = ("# -*- coding: cp1252 -*-\n" + text).encode("cp1252")
        with open(os.path.join(self.folder, "app.py"), "wb") as stream:
            stream.write(original)
        answer = probe.run_probes(self.arguments(probes=[{"file": "app.py", "line": 5, "expressions": ["i"]}]),
                                  confirms_only)
        self.assertTrue(answer["ok"], answer)  # the copy was written in cp1252, so Python could run it
        self.assertEqual(answer["hits_total"], 2)
        with open(os.path.join(self.folder, "app.py"), "rb") as stream:
            self.assertEqual(stream.read(), original)

    def test_decode_source_and_output(self):
        self.assertEqual(probe.decode_source("\u00e4".encode("cp1252")), ("\u00e4", "cp1252"))
        self.assertEqual(probe.decode_source(b"\xef\xbb\xbfx"), ("x", "utf-8-sig"))
        self.assertEqual(probe.decode_source("\u00e4".encode("utf-8")), ("\u00e4", "utf-8"))
        self.assertEqual(probe.decode_output("\u00e4".encode("utf-8")), "\u00e4")
        with unittest.mock.patch.object(probe, "output_encoding", return_value="cp850"):
            self.assertEqual(probe.decode_output("\u00e4".encode("cp850")), "\u00e4")

    def test_file_outside_project(self):
        is_error, text = probe.run_tool(self.arguments(probes=[{"file": "../other.py", "line": 1}]), no_see)
        self.assertTrue(is_error)
        self.assertIn("not inside the project folder", json.loads(text)["message"])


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
                                  confirms_only)
        self.assertEqual([h["values"] for h in answer["hits"]], [{"reached": "False"}])

    def test_container_sees_only_the_copy(self):
        with open(os.path.join(self.folder, "look.py"), "w", encoding="utf-8") as stream:
            stream.write("import os\nfound = sorted(os.listdir('.'))\nprint(found)\n")
        answer = probe.run_probes(self.arguments(command="python look.py",
                                                 probes=[{"file": "look.py", "line": 3, "expressions": ["os.getcwd()"]}]),
                                  confirms_only)
        self.assertEqual(answer["hits"][0]["values"], {"os.getcwd()": "'/work'"})

    def test_timeout(self):
        with open(os.path.join(self.folder, "slow.py"), "w", encoding="utf-8") as stream:
            stream.write("import time\nprint('start')\ntime.sleep(60)\n")
        runner_arguments = self.arguments(command="python slow.py", timeout_s=5,
                                          probes=[{"file": "slow.py", "line": 3, "expressions": []}])
        answer = probe.run_probes(runner_arguments, confirms_only)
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
