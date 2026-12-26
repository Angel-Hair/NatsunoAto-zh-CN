#!/usr/bin/env python3
"""Check that the bundled Chinese font covers the localization corpus.

The runtime plugin uses the bundled font only for translated (Chinese) text.
It also registers that font as the TMP fallback for the game's own fonts, so
the check covers both translation output and the current source index.

Run before building a release:

    python tools/fonts.py check
"""
from __future__ import annotations

import argparse
import sys
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOOLS = Path(__file__).resolve().parent
DEFAULT_FONT = ROOT / "vendor" / "fonts" / "NotoSansSC-Regular.ttf"

sys.path.insert(0, str(TOOLS))
import l10n  # noqa: E402


def collect_chars(texts) -> set[str]:
    chars: set[str] = set()
    for text in texts:
        if not text:
            continue
        for char in text:
            if char in "\r\n\t":
                continue
            if unicodedata.category(char).startswith("C"):
                continue
            chars.add(char)
    return chars


def translation_chars() -> set[str]:
    found = l10n.load_translation_files()
    return collect_chars(item.get("text", "") for item in found.values())


def source_chars(records_arg: str | None) -> tuple[set[str], Path | None]:
    path: Path | None = None
    if records_arg:
        path = Path(records_arg)
    else:
        generated = l10n.GEN / "records.jsonl"
        if generated.exists():
            path = generated
        else:
            path = l10n.latest_snapshot()
    if path is None or not Path(path).exists():
        return set(), None
    records = l10n.load_records(path)
    return collect_chars(record.get("original", "") for record in records), path


def format_points(chars: set[str], limit: int = 40) -> str:
    points = sorted(ord(char) for char in chars)
    rendered = " ".join(f"U+{point:04X}" for point in points[:limit])
    if len(points) > limit:
        rendered += f" ... (+{len(points) - limit})"
    return rendered


def command_check(args: argparse.Namespace) -> int:
    font_path = Path(args.font) if args.font else DEFAULT_FONT
    if not font_path.exists():
        print(f"FAIL missing font: {font_path}")
        return 1

    try:
        from fontTools.ttLib import TTFont
    except ImportError:
        print("FAIL fontTools is not installed; run: python -m pip install -r tools/requirements.txt")
        return 1

    font = TTFont(str(font_path), fontNumber=0, lazy=True)
    cmap = font.getBestCmap() or {}
    print(f"font: {font_path}")
    print(f"glyph codepoints: {len(cmap)}")

    errors = 0
    targets: list[tuple[str, set[str]]] = []
    targets.append(("translations", translation_chars()))
    sources, source_path = source_chars(args.records)
    if source_path is not None:
        try:
            display_path = source_path.relative_to(ROOT)
        except ValueError:
            display_path = source_path
        targets.append((f"sources ({display_path})", sources))
    else:
        print("sources: no committed snapshot or current records found, skipped")

    for label, chars in targets:
        missing = {char for char in chars if ord(char) not in cmap}
        print(f"{label}: {len(chars)} unique characters, missing {len(missing)}")
        if missing:
            print("  missing: " + format_points(missing))
            errors += 1

    if errors:
        print("FAIL bundled font does not cover the corpus")
        return 1

    print("OK bundled font covers the corpus")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command")
    check = sub.add_parser("check", help="check the bundled font against the corpus")
    check.add_argument("--font", default=None, help="font file to check")
    check.add_argument("--records", default=None, help="source index (.jsonl or .jsonl.gz)")
    check.set_defaults(func=command_check)
    args = parser.parse_args()

    if not getattr(args, "command", None):
        args = parser.parse_args(["check"])
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
