"""An expression of the definitions (PEMS.Application/Expressions) as a Python tree, for the scripts that read what a condition compares and what it gives when
only some values are known. Nothing is run. Standard library only."""
from __future__ import annotations

import ast
import keyword
import re
from functools import lru_cache

TOKEN = re.compile(r"'(?:[^'\\]|\\.)*'|\"(?:[^\"\\]|\\.)*\"|\.\s*[A-Za-z_]\w*|[A-Za-z_$][\w$]*|&&|\|\||!=|\s+|.", re.S)
SAID = {"null": "None", "true": "True", "false": "False", "&&": " and ", "||": " or ", "!": " not "}


def _python(token: str) -> str:
    if token[0] == "." and len(token) > 1:
        return token + "_" * keyword.iskeyword(token[1:])
    if token in ("and", "or", "not", "in"):
        return token
    return SAID.get(token, token + "_" if keyword.iskeyword(token) else token.replace("$", "_"))


def _choice(tokens: list[str]) -> list[str]:
    """`a ? b : c` as if_(a, b, c), inside brackets too."""
    out, i = [], 0
    while i < len(tokens):   # the bracketed parts first
        if tokens[i] in "([" and tokens[i]:
            depth, end = 1, i + 1
            while end < len(tokens) and depth:
                depth += (tokens[end] in ("(", "[")) - (tokens[end] in (")", "]"))
                end += 1
            parts, part = [], []
            level = 0
            for t in tokens[i + 1:end - 1]:
                level += (t in ("(", "[")) - (t in (")", "]"))
                if t == "," and not level:
                    parts.append(part)
                    part = []
                else:
                    part.append(t)
            inner = [x for n, p in enumerate([*parts, part]) for x in ([","] * (n > 0) + _choice(p))]
            out.append("".join([tokens[i], *inner, tokens[end - 1]]))
            i = end
        else:
            out.append(tokens[i])
            i += 1
    if "?" not in out:
        return out
    at, level, end = out.index("?"), 0, len(out)
    for n in range(at + 1, len(out)):
        level += (out[n] == "?") - (out[n] == ":")
        if level < 0:
            end = n
            break
    return ["if_(", *out[:at], ",", *_choice(out[at + 1:end]), ",", *_choice(out[end + 1:]), ")"]


@lru_cache(maxsize=None)
def parsed(text: str) -> ast.AST | None:
    """An expression of the definitions as a Python tree; None for a text that is none."""
    try:
        return ast.parse("".join(_choice([_python(t) for t in TOKEN.findall(text)])).replace("\n", " ").strip(), mode="eval").body
    except (SyntaxError, ValueError):
        return None


def path_of(node) -> tuple[str, ...]:
    """row.status and row['on-hand'] as ("row", "status") and ("row", "on-hand"); () for anything else."""
    if isinstance(node, ast.Name):
        return (node.id,)
    if isinstance(node, ast.Attribute):
        before = path_of(node.value)
        return (*before, node.attr.rstrip("_")) if before else ()
    if isinstance(node, ast.Subscript) and isinstance(node.slice, ast.Constant):
        before = path_of(node.value)
        return (*before, str(node.slice.value)) if before else ()
    return ()


def names_in(text: str) -> set[tuple[str, ...]]:
    """Every value an expression reads, the longest path of each."""
    tree = parsed(text)
    if tree is None:
        return set()
    found, inner = set(), set()
    for node in ast.walk(tree):
        if (path := path_of(node)) and node not in inner:
            found.add(path)
            while isinstance(node, (ast.Attribute, ast.Subscript)):
                node = node.value
                inner.add(node)
    return found


class Unknown(Exception):
    """A value the definitions do not say."""


def value(node, known: dict[tuple[str, ...], object]):
    """What an expression gives when only some values are known. A right of the user counts as held: the question is what a person who may do it sees."""
    if isinstance(node, ast.Constant):
        return node.value
    if isinstance(node, (ast.List, ast.Tuple)):
        return [value(x, known) for x in node.elts]
    if (path := path_of(node)) in known:
        return known[path]
    if isinstance(node, ast.UnaryOp) and isinstance(node.op, ast.Not):
        return not value(node.operand, known)
    if isinstance(node, ast.BoolOp):
        stops, unknown = isinstance(node.op, ast.Or), False
        for part in node.values:
            try:
                if bool(value(part, known)) == stops:
                    return stops
            except Unknown:
                unknown = True
        if unknown:
            raise Unknown
        return not stops
    if isinstance(node, ast.Compare) and len(node.ops) == 1:
        a, b, op = value(node.left, known), value(node.comparators[0], known), node.ops[0]
        if isinstance(op, (ast.Eq, ast.NotEq)):
            return (a == b) == isinstance(op, ast.Eq)
        if isinstance(op, (ast.In, ast.NotIn)) and isinstance(b, list):
            return (a in b) == isinstance(op, ast.In)
    if isinstance(node, ast.Call) and (name := path_of(node.func)):
        if name[0] == "hasPermission":
            return True
        given = [value(x, known) for x in node.args]
        if name[0] == "isEmpty":
            return given[0] in (None, "")
        if name[0] == "coalesce":
            return next((g for g in given if g is not None), None)
        if name[0] in ("text", "lower", "trim") and isinstance(given[0], str):
            return given[0].lower() if name[0] == "lower" else given[0]
        if name[0] == "if_":
            return given[1] if given[0] else given[2]
    raise Unknown


def results(node) -> set[str]:
    """The words an expression may give: its constants, the branches of a choice, not what it compares with."""
    if isinstance(node, ast.Constant):
        return {node.value} if isinstance(node.value, str) else set()
    if isinstance(node, ast.Call) and path_of(node.func) in (("if_",), ("coalesce",)):
        return set().union(*map(results, node.args[path_of(node.func) == ("if_",):]))
    return set()
