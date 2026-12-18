"""Tests for probe_check: probe expressions may only read values.

Run with: python -m unittest test_probe_check (from this folder).
"""

import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import probe  # noqa: E402  (needs the path above)
from probe_check import ForbiddenExpression, check_expression  # noqa: E402

PYTHON_ALLOWED = [
    "x", "self.items[0].name", "d['k']", "s[1:-1]", "len(items) > 3 and x is not None", "a + b * 2", "-x",
    "not flag", "s.lower().startswith('ab')", "sorted(d.keys())", "[i.name for i in items]",
    "sum(i.n for i in items)", 'f"{x}/{len(y)}"', "x if x else None", "isinstance(x, int)", "round(v, ndigits=2)",
    "a, b", "self._count", "', '.join(names)", "{k: v for k, v in d.items()}", "sorted(x, reverse=True)",
    "format(x, '.2f')", "type(x)", "f'{x!r:>10}'", "[*a, *b]", "x.isoformat()", "arr.mean()", "divmod(a, b)",
]

PYTHON_REJECTED = [
    # (expression, the part the message must name)
    ("open('victim.txt', 'w').write('pwned')", "'open'"),  # Rainer's case
    ("__import__('os').system('x')", "'__import__'"),
    ("os.system('rm x')", "'os'"),
    ("x.__class__.__mro__", "'__class__'"),
    ("print(x)", "'print'"),
    ("eval('1')", "'eval'"),
    ("getattr(x, 'a')", "'getattr'"),
    ("(y := 5)", ":="),
    ("lambda: 1", "lambda"),
    ("[q.remove(p) for p in ps]", "'remove'"),
    ("f\"{q.system('x')}\"", "'system'"),
    ("sorted(x, key=q.system)", "key="),
    ("max(x, key=print)", "key="),
    ("type('A', (), {})", "'type'"),
    ("'{0.__class__}'.format(x)", "'format'"),
    ("(yield x)", "yield"),
    ("await x", "await"),
    ("x  # c", "comment"),
    ("x)\nprint(1", "[U+000A]"),
    ("x) or (y", "not a single Python expression"),
    ("os.environ['K']", "'os'"),
    ("q.environ['K']", "'environ'"),
    ("x.get('k')", "'get'"),
    ("p.replace('a')", "'replace'"),
    ("names.join(x)", "string literal"),
    ("x[0](1)", "'x[0]'"),
    ("dict(**kw)", "'**'"),
    ("sorted(x, reverse=flag)", "literal value"),
    ("x\u2028", "[U+2028]"),
    ("a\u202eb", "[U+202E]"),
    ("[x.a for x.a in y]", "loop target"),
    ("", "empty"),
]

CSHARP_ALLOWED = [
    "count", "this.items.Count", "items[i].Name", "s.Length > 3 && flag", 'name.ToUpper().StartsWith("A")',
    "x?.Value ?? 0", "Math.Max(a, b)", "System.Math.Abs(x)", "(double)sum / n", "(int?)y", 'string.Join(",", list)',
    'String.Join(",", xs)', "list.Count()", "arr[^1]", "s[1..3]", "s[..2]", "s[2..]", "a < b ? a : b",
    "i < n || j > m", '@"C:\\x"', '"a\\"b"', '"""raw "q" text"""', "'c'", "'\\n'", "1_000L", "0x1F + 2.5m + 1e3 + .5f",
    "x is null", "x is not null", "base.Name", "x!.Length", "x?[0]", "int.MaxValue", "dict.ContainsKey(k)",
    "1.ToString()", "items.FirstOrDefault()", "string.IsNullOrEmpty(s)", "list[0].GetType().Name", "-(a % b)",
    "a << 2 >> 1", "doc.File", "Math.Round(x, 2)", "ids.ElementAt(3)",
]

CSHARP_REJECTED = [
    ('System.IO.File.WriteAllText("victim.txt", "pwned")', "'System.IO'"),  # Rainer's case in C#
    ('File.WriteAllText("victim.txt", "pwned")', "'File'"),
    ('Process.Start("cmd")', "'Process'"),
    ("Environment.Exit(1)", "'Environment'"),
    ("System.Environment.UserName", "'System.Environment'"),
    ('System.Diagnostics.Debug.Fail("x")', "'System.Diagnostics'"),
    ("new Foo()", "'new'"),
    ("x => x", "lambda"),
    ("i++", "increment"),
    ("i--", "decrement"),
    ("a = 1", "assignment"),
    ("a += 1", "assignment"),
    ("a ??= b", "assignment"),
    ("typeof(Foo)", "'typeof'"),
    ('x.GetType().GetMethod("M").Invoke(x, null)', "'GetMethod'"),
    ("items.First(IsBad)", "'First' is allowed only without arguments"),
    ("items.Any(DeleteAll)", "'Any' is allowed only without arguments"),
    ("list.Foo<Bar>(y)", "type arguments 'Foo<Bar>'"),
    ("x.Cast<int>()", "type arguments 'Cast<int>'"),
    ("Foo<Bar<Baz>>(x)", "type arguments"),
    ('$"{Delete()}"', "interpolated"),
    ("x /* */", "comment"),
    ("x // c", "comment"),
    ("a; Delete()", "';'"),
    ("{ }", "'{'"),
    ("x switch { }", "'{'"),
    ("await t", "'await'"),
    ("int.TryParse(s, out var v)", "'out'"),
    ("x is Foo f", "'is null' or 'is not null'"),
    ("x is > 5", "'is null' or 'is not null'"),
    ("x as string", "'as'"),
    ("x ?? throw new E()", "'throw'"),
    ("F\\u0069le.Delete(p)", "'\\'"),
    ("@class", "'@'"),
    ("stackalloc int[1]", "'stackalloc'"),
    ("default", "'default'"),
    ("checked(x + 1)", "'checked'"),
    ("nameof(x)", "'nameof'"),
    ("*p", "pointer"),
    ("&x", "pointer"),
    ("p->y", "pointer"),
    ("global::System.Math.Abs(1)", "'::'"),
    ("x) + (y", "unexpected text"),
    ("Delete()", "'Delete'"),
    ("x.Value()", "'Value'"),
    ("(Foo)x", "unexpected text"),
    ("(Foo)(x)", "calls the result of an expression"),
    ("(x)(y)", "calls the result of an expression"),
    ("x.Sort()", "'Sort'"),
    ("x.Reverse()", "'Reverse'"),
    ('string.Format("{0}", x)', "'Format'"),
    ("x.Abs(1)", "'Abs'"),
    ("x.Join(a, b)", "'Join'"),
    ("Math.Max(a, b).Foo()", "'Foo'"),
    ('"unclosed', "not closed"),
    ("x\u2028", "[U+2028]"),
]


class AllowlistTest(unittest.TestCase):
    """Every example of the plan: allowed ones pass, rejected ones name the forbidden part."""

    def test_allowed_python(self):
        for expression in PYTHON_ALLOWED:
            with self.subTest(expression=expression):
                check_expression(expression, "python")

    def test_rejected_python_names_the_forbidden_part(self):
        for expression, part in PYTHON_REJECTED:
            with self.subTest(expression=expression):
                with self.assertRaises(ForbiddenExpression) as raised:
                    check_expression(expression, "python")
                self.assertIn(part, str(raised.exception))

    def test_allowed_csharp(self):
        for expression in CSHARP_ALLOWED:
            with self.subTest(expression=expression):
                check_expression(expression, "csharp")

    def test_rejected_csharp_names_the_forbidden_part(self):
        for expression, part in CSHARP_REJECTED:
            with self.subTest(expression=expression):
                with self.assertRaises(ForbiddenExpression) as raised:
                    check_expression(expression, "csharp")
                self.assertIn(part, str(raised.exception))

    def test_allowed_python_expressions_form_a_valid_statement(self):
        # The expression is pasted into the inserted line; e.g. a tuple must stay one argument of repr.
        for expression in PYTHON_ALLOWED:
            with self.subTest(expression=expression):
                compile(probe.statement("python", 0, [expression]), "<probe>", "exec")
        namespace = {"a": 1, "b": "x"}
        output = []
        line = probe.statement("python", 7, ["a, b"]).replace('file=__import__("sys").stderr, ', "")
        exec(line, {"print": lambda *values, **_: output.append(values)}, namespace)
        self.assertEqual(output, [(f"{probe.MARKER}\t7\t(1, 'x')",)])


if __name__ == "__main__":
    unittest.main()
