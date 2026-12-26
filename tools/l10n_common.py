"""Shared identifiers for the NatsunoAto localization workbench.

This module intentionally has no project-internal imports so both
``tools/l10n.py`` and ``tools/extract_sources.py`` can use the same record
schema, category priority, and TSV escaping.
"""
from __future__ import annotations

import hashlib
import re

MAX_ENTRIES = 320
MAX_CHARS = 6000

SHARD_RE = re.compile(r"^u[0-9a-f]\.jsonl$")
KEY_RE = re.compile(r"^u[0-9a-f]{12}$")

# Earlier categories win when the same source string occurs in several
# categories.
CATEGORY_ORDER = [
    "names",
    "ui_system",
    "literals",
    "ui_data",
    "ui_misc",
    "dialogue",
    "readme",
]
CATEGORY_PRIORITY = {category: index for index, category in enumerate(CATEGORY_ORDER)}


def escape_field(value: str) -> str:
    return (
        value.replace("\\", "\\\\")
        .replace("\t", "\\t")
        .replace("\r", "\\r")
        .replace("\n", "\\n")
    )


def unescape_field(value: str) -> str:
    out = []
    i = 0
    while i < len(value):
        ch = value[i]
        if ch == "\\" and i + 1 < len(value):
            nxt = value[i + 1]
            if nxt == "n":
                out.append("\n")
                i += 2
                continue
            if nxt == "r":
                out.append("\r")
                i += 2
                continue
            if nxt == "t":
                out.append("\t")
                i += 2
                continue
            if nxt == "\\":
                out.append("\\")
                i += 2
                continue
        out.append(ch)
        i += 1
    return "".join(out)


def record_key(source: str) -> str:
    return "u" + hashlib.sha1(source.encode("utf-8")).hexdigest()[:12]


def shard_name(key: str) -> str:
    if not KEY_RE.match(key):
        raise ValueError(f"invalid record key: {key!r}")
    return f"u{key[1]}.jsonl"
