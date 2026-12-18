"""Checks that a probe expression only reads values, before anything is copied or shown.

probe_run inserts the agent's expressions into a copy of the program, where they run as part of
it. So that no harmful code can hide in a probe, every expression must consist of parts on an
allowlist; anything else is rejected with a message that names the forbidden part.

Allowed in both languages: names, member access, indexing, literals, arithmetic, comparisons,
boolean operators, the conditional operator, and calls only of the functions and methods below.
Forbidden among others: assignment, lambdas, object creation, imports, comments, line breaks and
invisible characters (which could change how the inserted line is read).

Python is checked with ast (a single expression, mode "eval"), C# with the small tokenizer and
parser for that subset in this module (no Roslyn).

Read-only means that no code of the agent runs, not that no code of the project runs: reading a
property, indexing, an operator, ToString/__repr__ or an allowlisted method name may run code
the project defines under that name. See the known limits in probe.py.
"""

import ast
import io
import re
import tokenize
import unicodedata


class ForbiddenExpression(ValueError):
    """A probe expression contains a part that is not on the allowlist; the message names it."""


ALLOWED_SUMMARY = (
    "Probe expressions may only read values: names, member access, indexing, literals, arithmetic, "
    "comparisons, boolean operators, the conditional operator, and calls of a fixed list of functions and "
    "methods (Python: len, min, max, sorted, str, ... and startswith, split, keys, items, ...; C#: Contains, "
    "StartsWith, IndexOf, Substring, ToString, Count(), Any(), First(), string.Join, Math.Max, ...). "
    "No assignment, lambdas, object creation, imports or comments."
)
"""Added to every rejection, so that the agent can write an allowed probe instead."""

# ---------------------------------------------------------------------------------------------
# Both languages

INVISIBLE_CATEGORIES = {"Cc", "Cf", "Co", "Cn", "Cs", "Zl", "Zp"}
"""Control and format characters, private use, unassigned, surrogates, line and paragraph
separators: they can end the inserted line (U+2028 is a line break in C#) or hide what it does."""


def check_characters(expression):
    """Rejects empty expressions and invisible characters."""
    if not expression.strip():
        raise ForbiddenExpression("the expression is empty")
    for character in expression:
        if unicodedata.category(character) in INVISIBLE_CATEGORIES:
            raise ForbiddenExpression(f"the invisible character [U+{ord(character):04X}] is not allowed "
                                      "(line breaks, tabs, control and format characters)")


def check_expression(expression, language):
    """Raises ForbiddenExpression unless expression only reads values (see the module comment)."""
    check_characters(expression)
    if language == "python":
        check_python(expression)
    elif language == "csharp":
        check_csharp(expression)
    else:
        raise ForbiddenExpression(f"unsupported language '{language}'")


# ---------------------------------------------------------------------------------------------
# Python

PYTHON_FUNCTIONS = frozenset({
    "len", "min", "max", "sum", "abs", "round", "sorted", "any", "all", "type", "isinstance", "bool", "int",
    "float", "str", "repr", "list", "tuple", "set", "dict", "enumerate", "zip", "range", "reversed",
    "id", "hash", "ord", "chr", "hex", "bin", "oct", "divmod", "format",
})
"""Built-in functions a probe may call. format is the built-in (a format spec only); str.format,
which can reach any attribute through its format string, is not allowed."""

PYTHON_METHODS = frozenset({
    "startswith", "endswith", "lower", "upper", "strip", "split", "find", "count", "keys", "values", "items",
    "index", "lstrip", "rstrip", "rfind", "splitlines", "partition", "isdigit", "isalpha", "isspace",
    "isoformat", "strftime", "total_seconds", "mean", "tolist", "item",
})
"""Methods a probe may call, on any object. Not included: get (requests.get or session.get send a
request), replace (pathlib.Path.replace renames a file) and format (see PYTHON_FUNCTIONS)."""

PYTHON_STRING_METHODS = frozenset({"join"})
"""Methods a probe may call only on a string literal, as in ", ".join(names): join on another object
could be Thread.join or Queue.join, which wait."""

PYTHON_DENIED_NAMES = frozenset({
    "os", "sys", "subprocess", "shutil", "socket", "builtins", "importlib", "ctypes", "environ",
})
"""Names (and attributes) that lead to the system; reading them is not needed to observe a program
and could pass secrets such as os.environ to the agent. An alias (import os as q) is not caught;
the allowlist of calls still applies to it."""

PYTHON_NODES = (
    ast.Expression, ast.Name, ast.Attribute, ast.Subscript, ast.Slice, ast.Constant, ast.BinOp, ast.UnaryOp,
    ast.BoolOp, ast.Compare, ast.IfExp, ast.Call, ast.keyword, ast.List, ast.Tuple, ast.Set, ast.Dict,
    ast.Starred, ast.ListComp, ast.SetComp, ast.DictComp, ast.GeneratorExp, ast.comprehension, ast.JoinedStr,
    ast.FormattedValue, ast.operator, ast.unaryop, ast.boolop, ast.cmpop, ast.expr_context,
)
"""The kinds of syntax a Python probe may contain; calls and names are checked further."""

PYTHON_FORBIDDEN_NODES = {
    "NamedExpr": "assignment (:=)",
    "Lambda": "lambda",
    "Yield": "yield (it would turn the probed function into a generator)",
    "YieldFrom": "yield from (it would turn the probed function into a generator)",
    "Await": "await",
}
"""Messages for forbidden syntax that is easy to name."""


def check_python(expression):
    """Checks a Python probe expression; raises ForbiddenExpression naming the forbidden part."""
    try:
        for token in tokenize.generate_tokens(io.StringIO(expression).readline):
            if token.type == tokenize.COMMENT:
                raise ForbiddenExpression(f"the comment '{token.string}' is not allowed (it would hide the rest "
                                          "of the inserted line)")
    except (tokenize.TokenError, SyntaxError):
        pass  # ast reports it below
    try:
        tree = ast.parse(expression, mode="eval")
    except SyntaxError as e:
        raise ForbiddenExpression(f"it is not a single Python expression ({e.msg})") from None
    loop_targets = set()
    for node in ast.walk(tree):
        if isinstance(node, ast.comprehension):
            if node.is_async:
                raise ForbiddenExpression("async comprehensions are not allowed")
            for target in ast.walk(node.target):
                if not isinstance(target, (ast.Name, ast.Tuple, ast.List, ast.expr_context)):
                    raise ForbiddenExpression(f"the loop target '{ast.unparse(node.target)}' is not allowed")
                loop_targets.add(id(target))
    problems = []
    for node in ast.walk(tree):
        try:
            check_python_node(node, loop_targets)
        except ForbiddenExpression as problem:
            problems.append((python_position(node), str(problem)))
    if problems:
        # The first forbidden part in reading order: open, not write, in open('x').write('y').
        raise ForbiddenExpression(min(problems)[1])


def python_position(node):
    """Where the part of node that a problem names starts: the method name of a call or an
    attribute, else the node itself."""
    named = node.func if isinstance(node, ast.Call) else node
    if isinstance(named, ast.Attribute) and hasattr(named, "end_col_offset"):
        return named.end_lineno, named.end_col_offset - len(named.attr)
    if not hasattr(named, "lineno"):
        return float("inf"), float("inf")  # e.g. the arguments of a lambda: the lambda itself comes first
    return named.lineno, named.col_offset


def check_python_node(node, loop_targets):
    """Checks one node of a Python probe expression."""
    kind = type(node).__name__
    if kind in PYTHON_FORBIDDEN_NODES:
        raise ForbiddenExpression(f"{PYTHON_FORBIDDEN_NODES[kind]} is not allowed")
    if not isinstance(node, PYTHON_NODES):
        raise ForbiddenExpression(f"'{ast.unparse(node)}' ({kind}) is not allowed")
    if isinstance(node, (ast.Name, ast.Tuple, ast.List)) and isinstance(node.ctx, ast.Store) \
            and id(node) not in loop_targets:
        raise ForbiddenExpression("assignment is not allowed")
    if isinstance(node, ast.Name):
        check_python_name(node.id)
    elif isinstance(node, ast.Attribute):
        check_python_name(node.attr)
    elif isinstance(node, ast.Call):
        check_python_call(node)


def check_python_name(name):
    """Rejects dunder and system names."""
    if name.startswith("__"):
        raise ForbiddenExpression(f"the name '{name}' is not allowed (names starting with '__' lead to the "
                                  "interpreter's internals)")
    if name in PYTHON_DENIED_NAMES:
        raise ForbiddenExpression(f"the name '{name}' is not allowed (it leads to the system)")


def check_python_call(call):
    """Allows only calls of allowlisted functions and methods, without functions as arguments."""
    function = call.func
    if isinstance(function, ast.Name):
        if function.id not in PYTHON_FUNCTIONS:
            raise ForbiddenExpression(f"the call of '{function.id}' is not allowed (allowed functions: "
                                      f"{', '.join(sorted(PYTHON_FUNCTIONS))})")
        if function.id == "type" and (len(call.args) != 1 or call.keywords):
            raise ForbiddenExpression("'type' is allowed only with one argument (with three, it creates a class)")
    elif isinstance(function, ast.Attribute):
        method = function.attr
        on_string = isinstance(function.value, ast.Constant) and isinstance(function.value.value, str)
        if method in PYTHON_STRING_METHODS:
            if not on_string:
                raise ForbiddenExpression(f"the method '{method}' is allowed only on a string literal, as in "
                                          f"', '.{method}(...)")
        elif method not in PYTHON_METHODS:
            raise ForbiddenExpression(f"the call of the method '{method}' is not allowed (allowed methods: "
                                      f"{', '.join(sorted(PYTHON_METHODS | PYTHON_STRING_METHODS))})")
    else:
        raise ForbiddenExpression(f"the call of '{ast.unparse(function)}' is not allowed (only allowlisted "
                                  "functions and methods may be called)")
    for keyword in call.keywords:
        if keyword.arg is None:
            raise ForbiddenExpression("'**' in a call is not allowed")
        if keyword.arg == "key":
            raise ForbiddenExpression("'key=' is not allowed (it passes a function that would be called)")
        if not is_python_literal(keyword.value):
            raise ForbiddenExpression(f"'{keyword.arg}=' must be a literal value, not "
                                      f"'{ast.unparse(keyword.value)}'")


def is_python_literal(node):
    """Whether node is a constant, possibly with a sign."""
    if isinstance(node, ast.UnaryOp) and isinstance(node.op, (ast.USub, ast.UAdd)):
        node = node.operand
    return isinstance(node, ast.Constant)


# ---------------------------------------------------------------------------------------------
# C#

CSHARP_METHODS = frozenset({
    "Contains", "StartsWith", "EndsWith", "IndexOf", "Substring", "ToUpper", "ToLower", "Trim", "ToString",
    "GetType", "Equals", "ContainsKey", "ElementAt",
})
"""Methods a probe may call on any object, with values as arguments."""

CSHARP_NO_ARGUMENT_METHODS = frozenset({
    "Count", "Any", "First", "Last", "FirstOrDefault", "LastOrDefault", "ToArray", "ToList", "Sum", "Min", "Max",
    "Average",
})
"""Methods a probe may call only without arguments: with one, they would take a method group (as
in items.Any(DeleteAll)), which they call for each element."""

CSHARP_STATIC_METHODS = {
    "Math": frozenset({"Abs", "Min", "Max", "Round", "Sqrt", "Floor", "Ceiling", "Pow"}),
    "string": frozenset({"Join", "IsNullOrEmpty", "IsNullOrWhiteSpace"}),
}
"""Methods a probe may call on these types (see CSHARP_STATIC_RECEIVERS)."""

CSHARP_STATIC_RECEIVERS = {"Math": "Math", "System.Math": "Math", "string": "string", "String": "string",
                           "System.String": "string"}
"""How the types of CSHARP_STATIC_METHODS may be written."""

CSHARP_DENIED_NAMES = frozenset({
    "Environment", "Process", "File", "Directory", "Activator", "AppDomain", "Marshal",
})
"""Types that lead to the system; not allowed as a name, nor as a member of System. A property of
that name of another object (doc.File) is allowed. An alias (using IO = System.IO) is not caught;
the allowlist of calls still applies to it."""

CSHARP_DENIED_NAMESPACES = frozenset({"IO", "Diagnostics", "Reflection"})
"""Namespaces under System that a probe may not name."""

CSHARP_BUILTIN_TYPES = frozenset({
    "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong", "short",
    "ushort", "nint", "nuint", "object", "string",
})
"""Built-in types: allowed in casts and before '.' (string.Join, int.MaxValue)."""

CSHARP_KEYWORDS = frozenset({
    "abstract", "as", "base", "break", "case", "catch", "checked", "class", "const", "continue", "default",
    "delegate", "do", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "for",
    "foreach", "goto", "if", "implicit", "in", "interface", "internal", "is", "lock", "namespace", "new",
    "null", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref",
    "return", "sealed", "sizeof", "stackalloc", "static", "struct", "switch", "this", "throw", "true", "try",
    "typeof", "unchecked", "unsafe", "using", "virtual", "void", "volatile", "while",
    # Contextual keywords that change what the expression does.
    "await", "nameof", "with", "async",
}) | CSHARP_BUILTIN_TYPES
"""Words that are not names in a probe; only true, false, null, this, base, is and the built-in
types have a meaning in the subset."""

CSHARP_FORBIDDEN_OPERATORS = {
    "=": "assignment", "+=": "assignment", "-=": "assignment", "*=": "assignment", "/=": "assignment",
    "%=": "assignment", "&=": "assignment", "|=": "assignment", "^=": "assignment", "<<=": "assignment",
    ">>=": "assignment", ">>>=": "assignment", "??=": "assignment",
    "++": "increment", "--": "decrement", "=>": "a lambda", "->": "pointer access", "::": "an alias qualifier",
    ";": "a statement separator", "{": "a block or initializer", "}": "a block or initializer",
    "#": "a preprocessor directive",
}
"""Operators that are no part of the subset, with the name used in the message."""

CSHARP_OPERATORS = sorted([
    ">>>=", "<<=", ">>=", "??=", ">>>", "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "?[", "..", "++",
    "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "->", "::", "<<", ">>",
    "+", "-", "*", "/", "%", "&", "|", "^", "!", "~", "<", ">", "=", "?", ":", ".", ",", "(", ")", "[", "]",
    ";", "{", "}", "#",
], key=len, reverse=True)
"""All operators the tokenizer knows, longest first."""

CSHARP_NUMBER = re.compile(
    r"(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|(?:\d[\d_]*)?\.\d[\d_]*(?:[eE][+-]?\d[\d_]*)?|\d[\d_]*(?:[eE][+-]?\d[\d_]*)?)"
    r"(?:[uU][lL]?|[lL][uU]?|[fFdDmM])?")
"""A C# number literal with an optional suffix."""

CSHARP_IDENTIFIER = re.compile(r"[^\W\d]\w*")
"""A C# identifier (without @ and without \\u escapes, which are rejected)."""

CSHARP_CHAR = re.compile(r"'(?:\\(?:u[0-9a-fA-F]{4}|U[0-9a-fA-F]{8}|x[0-9a-fA-F]{1,4}|.)|[^'\\])'")
"""A C# character literal."""


class Token:
    """A C# token: kind is 'name', 'number', 'string', 'char', 'op' or 'end'."""

    def __init__(self, kind, text):
        self.kind = kind
        self.text = text

    def __repr__(self):
        return f"{self.kind}:{self.text}"


def csharp_string_end(expression, start):
    """The index after the string literal that starts at start (at its first quote or at @)."""
    verbatim = expression[start] == "@"
    index = start + 1 if verbatim else start
    quotes = len(expression[index:]) - len(expression[index:].lstrip('"'))
    if not verbatim and quotes >= 3:  # a raw string literal: """text"""
        end = expression.find('"' * quotes, index + quotes)
        if end < 0 or expression[end + quotes:end + quotes + 1] == '"':
            raise ForbiddenExpression("a raw string literal is not closed")
        return end + quotes
    index += 1
    while index < len(expression):
        character = expression[index]
        if verbatim and character == '"':
            if expression[index + 1:index + 2] == '"':
                index += 2
                continue
            return index + 1
        if not verbatim and character == "\\":
            index += 2
            continue
        if not verbatim and character == '"':
            return index + 1
        index += 1
    raise ForbiddenExpression("a string literal is not closed")


def csharp_tokens(expression):
    """The tokens of a C# probe expression; rejects comments, interpolation, escapes in names and
    the operators in CSHARP_FORBIDDEN_OPERATORS."""
    tokens = []
    index = 0
    while index < len(expression):
        character = expression[index]
        rest = expression[index:]
        if character == " ":
            index += 1
        elif rest.startswith("//") or rest.startswith("/*"):
            raise ForbiddenExpression(f"the comment '{rest[:2]}' is not allowed (it would hide the rest of the "
                                      "inserted line)")
        elif character == "$" or rest.startswith("@$"):
            raise ForbiddenExpression("an interpolated string ($\"...\") is not allowed (it contains code); log each "
                                      "value as an expression of its own")
        elif rest.startswith('@"') or character == '"':
            end = csharp_string_end(expression, index)
            tokens.append(Token("string", expression[index:end]))
            index = end
        elif character == "@":
            raise ForbiddenExpression("'@' is allowed only before a verbatim string (@\"...\")")
        elif character == "\\":
            raise ForbiddenExpression("'\\' is allowed only inside string and character literals (an escape such as "
                                      "\\u0046 in a name would hide what it names)")
        elif character == "'":
            match = CSHARP_CHAR.match(rest)
            if not match:
                raise ForbiddenExpression("a character literal is not valid")
            tokens.append(Token("char", match.group()))
            index += match.end()
        elif character.isdigit() or (character == "." and rest[1:2].isdigit()):
            match = CSHARP_NUMBER.match(rest)
            tokens.append(Token("number", match.group()))
            index += match.end()
        elif CSHARP_IDENTIFIER.match(rest):
            match = CSHARP_IDENTIFIER.match(rest)
            tokens.append(Token("name", match.group()))
            index += match.end()
        else:
            operator = next((op for op in CSHARP_OPERATORS if rest.startswith(op)), None)
            if operator is None:
                raise ForbiddenExpression(f"the character '{character}' is not allowed")
            if operator in CSHARP_FORBIDDEN_OPERATORS:
                raise ForbiddenExpression(f"'{operator}' ({CSHARP_FORBIDDEN_OPERATORS[operator]}) is not allowed")
            tokens.append(Token("op", operator))
            index += len(operator)
    tokens.append(Token("end", ""))
    return tokens


class CSharpChecker:
    """A recursive-descent parser for the C# subset of probe expressions. It only checks and builds
    no tree. The parse methods return the dotted name they parsed (as "System.Math") if it is a
    chain of names, else None, so that calls can be checked against CSHARP_STATIC_METHODS."""

    BINARY_LEVELS = [("||",), ("&&",), ("|",), ("^",), ("&",), ("==", "!="), ("<", ">", "<=", ">="),
                     ("<<", ">>", ">>>"), ("+", "-"), ("*", "/", "%")]
    """Binary operators by precedence, lowest first; 'is' sits with the relational operators."""

    RELATIONAL_LEVEL = 6
    """The index of the relational operators in BINARY_LEVELS."""

    TYPE_ARGUMENT_TOKENS = frozenset({".", ",", "?", "[", "]", "<", ">", ">>", ">>>"})
    """Operators that may occur in a list of type arguments."""

    def __init__(self, expression):
        self.tokens = csharp_tokens(expression)
        self.position = 0

    @property
    def token(self):
        return self.tokens[self.position]

    def peek(self, offset=1):
        return self.tokens[min(self.position + offset, len(self.tokens) - 1)]

    def at(self, *texts):
        return self.token.kind == "op" and self.token.text in texts

    def at_word(self, *words):
        return self.token.kind == "name" and self.token.text in words

    def advance(self):
        token = self.token
        self.position += 1
        return token

    def expect(self, text):
        if not self.at(text):
            self.fail_here(f"'{text}' expected")
        self.advance()

    def fail_here(self, reason):
        shown = self.token.text or "the end"
        raise ForbiddenExpression(f"{reason} at '{shown}' (it is not a C# expression of the allowed kind)")

    def check(self):
        self.expression()
        if self.token.kind != "end":
            self.fail_here("unexpected text")

    # Operators, lowest precedence first.

    def expression(self):
        result = self.null_coalescing()
        if self.at("?"):
            self.advance()
            self.expression()
            self.expect(":")
            self.expression()
            return None
        return result

    def null_coalescing(self):
        result = self.binary(0)
        if self.at("??"):
            self.advance()
            self.null_coalescing()
            return None
        return result

    def binary(self, level):
        if level == len(self.BINARY_LEVELS):
            return self.range_expression()
        result = self.binary(level + 1)
        while True:
            if self.at(*self.BINARY_LEVELS[level]):
                self.advance()
                self.binary(level + 1)
                result = None
            elif level == self.RELATIONAL_LEVEL and self.at_word("is"):
                self.advance()
                if self.at_word("not"):
                    self.advance()
                if not self.at_word("null"):
                    self.fail_here("'is' is allowed only as 'is null' or 'is not null'")
                self.advance()
                result = None
            elif level == self.RELATIONAL_LEVEL and self.at_word("as"):
                raise ForbiddenExpression("'as' is not allowed (use a cast to a built-in type)")
            else:
                return result

    def range_expression(self):
        result = None if self.at("..") else self.unary()
        if self.at(".."):
            self.advance()
            if self.token.kind in ("name", "number", "string", "char") or self.at("(", "-", "+", "!", "~", "^"):
                self.unary()
            return None
        return result

    def unary(self):
        if self.at("+", "-", "!", "~", "^"):
            self.advance()
            self.unary()
            return None
        if self.at("*", "&"):
            raise ForbiddenExpression(f"the pointer operator '{self.token.text}' is not allowed")
        if self.at("(") and self.peek().kind == "name" and self.peek().text in CSHARP_BUILTIN_TYPES:
            nullable = self.peek(2).kind == "op" and self.peek(2).text == "?"
            closing = self.peek(3 if nullable else 2)
            if closing.kind == "op" and closing.text == ")":
                self.position += 4 if nullable else 3  # a cast to a built-in type
                self.unary()
                return None
        return self.primary()

    # Primary expressions and their postfixes.

    def primary(self):
        name = self.atom()
        while True:
            if self.at(".", "?."):
                plain = self.advance().text == "."
                member = self.member_name()
                if name is not None and name.split(".")[0] == "System" \
                        and (member in CSHARP_DENIED_NAMESPACES or member in CSHARP_DENIED_NAMES):
                    raise ForbiddenExpression(f"'System.{member}' is not allowed (it leads to the system)")
                if self.at("("):
                    self.call(name if plain else None, member)
                    name = None
                else:
                    name = f"{name}.{member}" if name is not None and plain else None
            elif self.at("[", "?["):
                self.advance()
                self.arguments("]")
                name = None
            elif self.at("("):
                if name is None or "." in name:
                    self.fail_here("only allowlisted methods may be called; this calls the result of an expression")
                self.call(None, name)
                name = None
            elif self.at("!") and self.peek().kind == "op" and self.peek().text in (".", "?.", "["):
                self.advance()  # the null-forgiving operator
                name = None
            else:
                return name

    def atom(self):
        token = self.token
        if token.kind in ("number", "string", "char"):
            self.advance()
            return None
        if self.at("("):
            self.advance()
            self.expression()
            self.expect(")")
            return None
        if token.kind != "name":
            self.fail_here("a value expected")
        word = token.text
        if word in ("true", "false", "null", "this", "base"):
            self.advance()
            return None
        if word in CSHARP_BUILTIN_TYPES:
            self.advance()
            if not self.at("."):
                self.fail_here(f"the type '{word}' is allowed only in a cast or before '.'")
            return word
        if word in CSHARP_KEYWORDS:
            raise ForbiddenExpression(f"the keyword '{word}' is not allowed")
        if word in CSHARP_DENIED_NAMES:
            raise ForbiddenExpression(f"the name '{word}' is not allowed (it leads to the system)")
        self.advance()
        self.reject_type_arguments(word)
        return word

    def member_name(self):
        if self.token.kind != "name":
            self.fail_here("a member name expected")
        word = self.advance().text
        if word in CSHARP_KEYWORDS:
            raise ForbiddenExpression(f"the keyword '{word}' is not allowed")
        self.reject_type_arguments(word)
        return word

    def reject_type_arguments(self, word):
        """Rejects 'word<...>' where C# could read type arguments (a generic method or type), as in
        x.Foo<Bar>(y), which a naive parser would take for two comparisons."""
        if not self.at("<"):
            return
        end = self.type_arguments_end(self.position)
        if end is not None:
            shown = "".join(t.text for t in self.tokens[self.position:end])
            raise ForbiddenExpression(f"the type arguments '{word}{shown}' are not allowed (no generic methods or "
                                      "types)")

    def type_arguments_end(self, position):
        """The token position after what may be a type argument list starting at position ('<'),
        or None. Deliberately broad (names and the operators of TYPE_ARGUMENT_TOKENS, with
        balanced angle brackets; '>>' closes two lists): in doubt, the expression is rejected."""
        depth = 0
        names = 0
        for p in range(position, len(self.tokens)):
            token = self.tokens[p]
            if token.kind == "name" and (token.text not in CSHARP_KEYWORDS or token.text in CSHARP_BUILTIN_TYPES):
                names += 1
            elif token.kind == "op" and token.text in self.TYPE_ARGUMENT_TOKENS:
                depth += {"<": 1, ">": -1, ">>": -2, ">>>": -3}.get(token.text, 0)
                if depth <= 0:
                    return p + 1 if names else None
            else:
                return None
        return None

    def arguments(self, closing):
        """Parses a comma-separated list up to closing; returns the number of arguments."""
        count = 0
        while not self.at(closing):
            if self.at_word("out", "ref", "in"):
                raise ForbiddenExpression(f"'{self.token.text}' arguments are not allowed (they can assign)")
            self.expression()
            count += 1
            if not self.at(","):
                break
            self.advance()
        self.expect(closing)
        return count

    def call(self, receiver, method):
        """Checks the call of method on receiver (a dotted name, or None for another value)."""
        self.expect("(")
        count = self.arguments(")")
        if method in CSHARP_STATIC_METHODS.get(CSHARP_STATIC_RECEIVERS.get(receiver), ()):
            return
        if method in CSHARP_METHODS:
            return
        if method in CSHARP_NO_ARGUMENT_METHODS:
            if count:
                raise ForbiddenExpression(f"'{method}' is allowed only without arguments (an argument could be a "
                                          "method that it calls for each element)")
            return
        allowed = sorted(CSHARP_METHODS) + [f"{m}()" for m in sorted(CSHARP_NO_ARGUMENT_METHODS)] \
            + [f"{t}.{m}" for t, ms in CSHARP_STATIC_METHODS.items() for m in sorted(ms)]
        raise ForbiddenExpression(f"the call of '{method}' is not allowed (allowed methods: {', '.join(allowed)})")


def check_csharp(expression):
    """Checks a C# probe expression; raises ForbiddenExpression naming the forbidden part."""
    CSharpChecker(expression).check()
