#!/usr/bin/env python3
"""NatsunoAto Chinese localization workbench.

Commands:
  extract     Scan the installed game (Unity assets + IL2CPP metadata string
              literals) into unique source records, then prepare batches.
  prepare     Re-sort/split existing source records (build/gen/extracted.jsonl
              or the newest committed source index) into batches.
  pair        Pair a plain-text translation file with its batch TSV and emit
              key-sharded translations under translations/zh-CN/ after validation.
  verify      Validate translation JSONL files, key-shard layout and coverage.
  dump        Turn the plugin's untranslated dump into fresh translation batches.
  diff        Compare current source records with a committed source index to
              list added/removed strings and queue new translation batches.
  snapshot    Commit the current source records as sources/v<version>/.
  migrate     Rewrite existing translation JSONL into key-sharded files.
  doctor      Show local prerequisites.

The source corpus is produced by tools/extract_sources.py from the game files,
including the IL2CPP string literal table in global-metadata.dat; no external
dump tool or translation patch data is required.
"""
from __future__ import annotations

import argparse
import gzip
import json
import os
import re
import shutil
import sys
import tempfile
from collections import Counter, defaultdict
from pathlib import Path

from l10n_common import (
    CATEGORY_ORDER,
    CATEGORY_PRIORITY,
    KEY_RE,
    MAX_CHARS,
    MAX_ENTRIES,
    SHARD_RE,
    escape_field,
    record_key,
    shard_name,
    unescape_field,
)

ROOT = Path(__file__).resolve().parent.parent
GEN = ROOT / "build" / "gen"
BATCH_DIR = GEN / "batches"
OUT_DIR = GEN / "out"
TRANS_DIR = ROOT / "translations" / "zh-CN"
KANA_ALLOWLIST = ROOT / "translations" / "kana_allowlist.txt"
SOURCES_DIR = ROOT / "sources"

TIPS_SOURCE_CLASS = "LoadingTipsData"
TIPS_DISPLAY_PREFIXES = ("TIPS: ", "TIPS:")

TOKEN_RE = re.compile(r"\{[^{}\n]+\}|<[^<>\n]+>")
# U+30FB (・) and U+30FC (ー) are accepted as Chinese punctuation; kana
# letters are still rejected.
KANA_RE = re.compile(r"[\u3040-\u30fa\u30fd-\u30ff\u31f0-\u31ff\uff66-\uff9f]")
CJK_RE = re.compile(r"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]")


def tokens_of(value: str) -> list[str]:
    return TOKEN_RE.findall(value)


def translation_line(entry: dict) -> str:
    return json.dumps(
        {"id": entry["id"], "original": entry["original"], "text": entry["text"]},
        ensure_ascii=False,
    )


def collect_translations(directory: Path) -> dict[str, dict]:
    """Load every translation JSONL under directory, keyed by record key.

    Strict: every line must carry an id equal to record_key(original), and
    conflicting duplicate entries abort the operation.
    """
    directory = Path(directory)
    entries: dict[str, dict] = {}
    originals: dict[str, str] = {}
    if not directory.exists():
        return entries
    for path in sorted(directory.rglob("*.jsonl")):
        for lineno, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            if not line.strip():
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError as exc:
                raise SystemExit(f"{path}:{lineno}: bad JSON: {exc}")
            original = item.get("original")
            text = item.get("text")
            if not isinstance(original, str) or not isinstance(text, str):
                raise SystemExit(f"{path}:{lineno}: missing original/text")
            expected = record_key(original)
            item_id = item.get("id")
            if not isinstance(item_id, str) or item_id != expected:
                raise SystemExit(
                    f"{path}:{lineno}: record id {item_id!r} does not match {expected!r}"
                )
            if expected in entries:
                previous = entries[expected]
                if previous["original"] != original or previous["text"] != text:
                    raise SystemExit(
                        f"{path}:{lineno}: conflicting duplicate record {expected}"
                    )
                continue
            if original in originals:
                raise SystemExit(
                    f"{path}:{lineno}: original appears under another id {originals[original]}"
                )
            originals[original] = expected
            entries[expected] = {"id": expected, "original": original, "text": text}
    return entries


def write_shards(directory: Path, entries: dict[str, dict]) -> int:
    directory = Path(directory)
    directory.mkdir(parents=True, exist_ok=True)
    groups: dict[str, list[dict]] = defaultdict(list)
    for entry in entries.values():
        groups[shard_name(entry["id"])].append(entry)
    for name, rows in sorted(groups.items()):
        rows.sort(key=lambda item: item["id"])
        path = directory / name
        temp = path.with_name(path.name + ".partial")
        with temp.open("w", encoding="utf-8", newline="\n") as handle:
            for row in rows:
                handle.write(translation_line(row) + "\n")
        os.replace(temp, path)
    return len(groups)


def legacy_translation_files(directory: Path) -> list[Path]:
    directory = Path(directory)
    if not directory.exists():
        return []
    return [
        path
        for path in sorted(directory.rglob("*.jsonl"))
        if path.parent != directory or not SHARD_RE.match(path.name)
    ]


def upsert_translations(directory: Path, items: list[dict]) -> tuple[int, int, int]:
    """Upsert validated translation rows into the key-sharded store."""
    directory = Path(directory)
    legacy = legacy_translation_files(directory)
    if legacy:
        raise SystemExit(
            "translations are not in key-shard layout: "
            + ", ".join(display_path(path) for path in legacy[:3])
            + (" ..." if len(legacy) > 3 else "")
            + "; run `python tools/l10n.py migrate` first"
        )
    entries = collect_translations(directory) if directory.exists() else {}
    by_original = {entry["original"]: entry for entry in entries.values()}
    added = updated = unchanged = 0
    for item in items:
        original = item["original"]
        text = item["text"]
        expected = record_key(original)
        item_id = item.get("id") or expected
        if item_id != expected:
            raise SystemExit(
                f"record id {item_id!r} does not match {expected!r} for {original[:40]!r}"
            )
        if expected in entries:
            previous = entries[expected]
            if previous["original"] != original:
                raise SystemExit(f"record key collision for {expected}")
            if previous["text"] == text:
                unchanged += 1
            else:
                updated += 1
            previous["text"] = text
        else:
            if original in by_original:
                raise SystemExit(
                    f"original already stored under another id: {by_original[original]['id']}"
                )
            entry = {"id": expected, "original": original, "text": text}
            entries[expected] = entry
            by_original[original] = entry
            added += 1
    write_shards(directory, entries)
    return added, updated, unchanged


def migrate_translations(directory: Path) -> dict:
    directory = Path(directory)
    if not directory.exists():
        raise SystemExit(f"missing translations directory: {directory}")
    entries = collect_translations(directory)
    old_paths = sorted(directory.rglob("*.jsonl"))
    legacy_before = [
        path
        for path in old_paths
        if path.parent != directory or not SHARD_RE.match(path.name)
    ]

    temp_dir = Path(tempfile.mkdtemp(prefix=".l10n-migrate-", dir=str(directory.parent)))
    try:
        shards = write_shards(temp_dir, entries)
        if collect_translations(temp_dir) != entries:
            raise SystemExit("staged translation store did not match the source store")
        for path in sorted(temp_dir.glob("*.jsonl")):
            os.replace(path, directory / path.name)
        for path in legacy_before:
            path.unlink()
        for path in sorted((p for p in directory.rglob("*") if p.is_dir()), reverse=True):
            try:
                path.rmdir()
            except OSError:
                pass
    finally:
        shutil.rmtree(temp_dir, ignore_errors=True)

    if collect_translations(directory) != entries:
        raise SystemExit("migration verification failed after replacing translation files")
    legacy_after = legacy_translation_files(directory)
    if legacy_after:
        raise SystemExit(
            "legacy translation files remain: "
            + ", ".join(display_path(path) for path in legacy_after[:3])
        )
    return {
        "entries": len(entries),
        "shards": shards,
        "legacy_removed": len(legacy_before),
    }


def audit_translation_store() -> list[str]:
    """Return layout and record-key problems in the translation store."""
    errors: list[str] = []
    directory = TRANS_DIR
    if not directory.exists():
        return [f"layout: missing translations directory {display_path(directory)}"]
    files = sorted(directory.rglob("*.jsonl"))
    if not files:
        return []

    seen_ids: dict[str, str] = {}
    seen_originals: dict[str, str] = {}
    for path in files:
        rel = display_path(path)
        if path.parent != directory or not SHARD_RE.match(path.name):
            errors.append(
                f"layout: {rel}: translations must be stored as u<hex>.jsonl key shards"
            )
        for lineno, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            if not line.strip():
                continue
            where = f"{rel}:{lineno}"
            try:
                item = json.loads(line)
            except json.JSONDecodeError as exc:
                errors.append(f"layout: {where}: bad JSON: {exc}")
                continue
            original = item.get("original")
            text = item.get("text")
            if not isinstance(original, str) or not isinstance(text, str):
                errors.append(f"layout: {where}: missing original/text")
                continue
            expected = record_key(original)
            item_id = item.get("id")
            if not isinstance(item_id, str) or item_id != expected:
                errors.append(
                    f"layout: {where}: id {item_id!r} does not match {expected!r}"
                )
            else:
                if item_id in seen_ids:
                    errors.append(
                        f"layout: {where}: duplicate id {item_id} "
                        f"(first at {seen_ids[item_id]})"
                    )
                else:
                    seen_ids[item_id] = where
                expected_file = shard_name(item_id)
                if path.parent != directory or path.name != expected_file:
                    errors.append(
                        f"layout: {where}: record belongs in {expected_file}"
                    )
            if original in seen_originals:
                errors.append(
                    f"layout: {where}: duplicate original "
                    f"(first at {seen_originals[original]})"
                )
            else:
                seen_originals[original] = where
    return errors


def audit_runtime_output_collisions(entries: dict[str, dict]) -> list[str]:
    """Reject source keys that are also outputs of a different translation.

    The runtime recognises an already translated output before source lookup
    (idempotence). If one source string is itself the output of another record
    with a different translation, that source would silently stop translating.
    Identity mappings such as 好感度 -> 好感度 are safe.
    """
    outputs: dict[str, list[tuple[str, dict]]] = defaultdict(list)
    for original, entry in entries.items():
        outputs[entry["text"]].append((original, entry))

    errors: list[str] = []
    for original, entry in entries.items():
        if original not in outputs or entry["text"] == original:
            continue
        where = f"{entry.get('file', '?')}:{entry.get('line', '?')}"
        producers = ", ".join(
            f"{producer.get('file', '?')}:{producer.get('line', '?')}"
            for _, producer in outputs[original][:3]
        )
        errors.append(
            f"collision: {where}: source {original[:40]!r} is also a translation "
            f"output with a different mapping (output from {producers})"
        )
    return errors


def version_key(value: str) -> tuple:
    parts = re.findall(r"\d+", value)
    return tuple(int(part) for part in parts) if parts else (0,)


def display_path(path: Path) -> str:
    path = Path(path)
    try:
        return str(path.resolve().relative_to(ROOT))
    except ValueError:
        return str(path)


# ---------------------------------------------------------------------------
# Source records
# ---------------------------------------------------------------------------

def _open_records(path: Path):
    if path.suffix == ".gz":
        return gzip.open(path, "rt", encoding="utf-8")
    return path.open("r", encoding="utf-8")


def load_records(path: Path) -> list[dict]:
    path = Path(path)
    records: list[dict] = []
    seen: set[str] = set()
    with _open_records(path) as handle:
        for lineno, line in enumerate(handle, 1):
            if not line.strip():
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError as exc:
                raise SystemExit(f"{path}:{lineno}: bad JSON: {exc}")
            original = item.get("original")
            category = item.get("category")
            if not isinstance(original, str) or not original or not isinstance(category, str):
                raise SystemExit(f"{path}:{lineno}: missing original/category")
            if original in seen:
                raise SystemExit(f"{path}:{lineno}: duplicate source {original[:40]!r}")
            seen.add(original)
            records.append(
                {
                    "key": item.get("key") or record_key(original),
                    "original": original,
                    "category": category,
                    "contexts": item.get("contexts") or [],
                    "ids": item.get("ids") or [],
                }
            )
    return records


def write_records(path: Path, records: list[dict]) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        for record in records:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")


def write_records_gz(path: Path, records: list[dict]) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    data = "".join(json.dumps(record, ensure_ascii=False) + "\n" for record in records)
    with path.open("wb") as raw:
        with gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as handle:
            handle.write(data.encode("utf-8"))


def latest_snapshot(version: str | None = None) -> Path | None:
    candidates: list[tuple[tuple, str, Path]] = []
    if not SOURCES_DIR.exists():
        return None
    for directory in SOURCES_DIR.glob("v*"):
        path = directory / "records.jsonl.gz"
        if not path.is_file():
            continue
        name = directory.name[1:]
        candidates.append((version_key(name), name, path))
    if not candidates:
        return None
    if version is not None:
        for _, name, path in candidates:
            if name == version:
                return path
        return None
    candidates.sort()
    return candidates[-1][2]


def _conv_id_of(record: dict) -> int | None:
    for uid in record.get("ids") or []:
        match = re.match(r"db/conv(\d+)", str(uid))
        if match:
            return int(match.group(1))
    return None


def sort_records(records: list[dict]) -> list[dict]:
    def sort_key(record: dict) -> tuple:
        category = record["category"]
        priority = CATEGORY_PRIORITY.get(category, 99)
        first_id = min(record.get("ids") or [record["key"]])
        if category == "dialogue":
            conv = _conv_id_of(record)
            return (
                priority,
                (conv if conv is not None else 10**9, 0, ""),
                first_id,
                record["original"],
            )
        return (priority, (10**9, 0, ""), first_id, record["original"])

    return sorted(records, key=sort_key)


def split_group(records: list[dict], max_entries: int, max_chars: int) -> list[list[dict]]:
    """Split one contiguous group without reordering it."""
    chunks: list[list[dict]] = []
    cur: list[dict] = []
    chars = 0
    for record in records:
        length = len(record["original"])
        if cur and (len(cur) >= max_entries or chars + length > max_chars):
            chunks.append(cur)
            cur = []
            chars = 0
        cur.append(record)
        chars += length
    if cur:
        chunks.append(cur)
    return chunks


def make_batches(records: list[dict], max_entries: int, max_chars: int) -> list[dict]:
    by_category: dict[str, list[dict]] = defaultdict(list)
    for record in records:
        by_category[record["category"]].append(record)

    batches: list[dict] = []
    ordered_categories = list(CATEGORY_ORDER) + sorted(
        category for category in by_category if category not in CATEGORY_PRIORITY
    )
    for category in ordered_categories:
        recs = by_category.get(category, [])
        if not recs:
            continue
        if category == "dialogue":
            groups: dict[int, list[dict]] = defaultdict(list)
            for record in recs:
                conv = _conv_id_of(record)
                groups[conv if conv is not None else 10**9].append(record)
            cur: list[dict] = []
            chars = 0

            def flush() -> None:
                nonlocal cur, chars
                if cur:
                    batches.append({"category": category, "records": cur})
                    cur = []
                    chars = 0

            for conv in sorted(groups):
                group = groups[conv]
                group_chars = sum(len(record["original"]) for record in group)
                if len(group) <= max_entries and group_chars <= max_chars:
                    if cur and (
                        len(cur) + len(group) > max_entries or chars + group_chars > max_chars
                    ):
                        flush()
                    cur.extend(group)
                    chars += group_chars
                    continue
                flush()
                for chunk in split_group(group, max_entries, max_chars):
                    batches.append({"category": category, "records": chunk})
            flush()
        else:
            for chunk in split_group(recs, max_entries, max_chars):
                batches.append({"category": category, "records": chunk})
    return batches


def assign_batch_ids(batches: list[dict], prefix: str | None = None) -> list[dict]:
    counts = Counter(batch["category"] for batch in batches)
    per_category: dict[str, int] = defaultdict(int)
    for index, batch in enumerate(batches, 1):
        category = batch["category"]
        per_category[category] += 1
        if prefix is None:
            suffix = f"_{per_category[category]:02d}" if counts[category] > 1 else ""
            batch["id"] = f"{index:03d}_{category}{suffix}"
        else:
            batch["id"] = f"{prefix}{index:03d}_{category}"
    return batches


def write_batch(batch_id: str, records: list[dict]) -> Path:
    BATCH_DIR.mkdir(parents=True, exist_ok=True)
    lines = ["id\tcategory\tcontext\tsource"]
    for record in records:
        context = " ; ".join(record.get("contexts") or [])[:400]
        lines.append(
            "\t".join(
                [
                    record["key"],
                    record["category"],
                    escape_field(context),
                    escape_field(record["original"]),
                ]
            )
        )
    path = BATCH_DIR / f"{batch_id}.tsv"
    path.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
    return path


def prepare_records(source: Path, max_entries: int, max_chars: int) -> dict:
    records = sort_records(load_records(source))
    batches = assign_batch_ids(make_batches(records, max_entries, max_chars))

    BATCH_DIR.mkdir(parents=True, exist_ok=True)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    for old in BATCH_DIR.glob("*.tsv"):
        # Leave incremental batches (dump dNNN / diff uNNN) alone; only the
        # full prepared set (NNN_category) is regenerated here.
        if re.match(r"^\d{3}_", old.name):
            old.unlink()
    for batch in batches:
        write_batch(batch["id"], batch["records"])

    write_records(GEN / "records.jsonl", records)
    categories = Counter(record["category"] for record in records)
    manifest = {
        "version": 1,
        "source": display_path(source),
        "unique_sources": len(records),
        "unique_chars": sum(len(record["original"]) for record in records),
        "categories": {category: categories.get(category, 0) for category in CATEGORY_ORDER},
        "batches": [
            {
                "id": batch["id"],
                "category": batch["category"],
                "entries": len(batch["records"]),
                "chars": sum(len(record["original"]) for record in batch["records"]),
                "file": f"batches/{batch['id']}.tsv",
            }
            for batch in batches
        ],
    }
    (GEN / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=1), encoding="utf-8"
    )
    print(f"unique sources: {len(records)}, chars: {manifest['unique_chars']}")
    for category in CATEGORY_ORDER:
        count = categories.get(category, 0)
        if count:
            print(f"  {category}: {count}")
    print(f"batches: {len(batches)}")
    for batch in manifest["batches"]:
        print(f"  {batch['id']}: {batch['entries']} entries, {batch['chars']} chars")
    print(f"wrote {GEN / 'manifest.json'}")
    return manifest


def command_prepare(args: argparse.Namespace) -> int:
    if args.records:
        source = Path(args.records)
    elif (GEN / "extracted.jsonl").exists():
        source = GEN / "extracted.jsonl"
    else:
        snapshot = latest_snapshot()
        if snapshot is None:
            raise SystemExit(
                "no source records: run `python tools/l10n.py extract` first "
                "(or commit a source index under sources/)"
            )
        source = snapshot
    if not source.exists():
        raise SystemExit(f"missing source records: {source}")
    prepare_records(source, args.max_entries, args.max_chars)
    return 0


def command_extract(args: argparse.Namespace) -> int:
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    try:
        import extract_sources
    except ImportError as exc:
        raise SystemExit(f"cannot import tools/extract_sources.py: {exc}")

    game_root = Path(args.game_root).resolve()
    known = set(load_translation_files().keys()) if TRANS_DIR.exists() else set()
    try:
        records, candidates, stats = extract_sources.collect_sources(
            game_root, known, include_literals=not args.no_literals, log=print
        )
    except FileNotFoundError as exc:
        raise SystemExit(str(exc))
    except ValueError as exc:
        raise SystemExit(str(exc))
    except ImportError as exc:
        raise SystemExit(
            f"UnityPy is required for extraction: {exc}\n"
            "Install it with: python -m pip install -r tools/requirements.txt"
        )

    GEN.mkdir(parents=True, exist_ok=True)
    extract_sources.write_records(GEN / "extracted.jsonl", records)
    extract_sources.write_literal_candidates(GEN / "literal-candidates.tsv", candidates)

    extracted_originals = {record["original"] for record in records}
    missing = known - extracted_originals
    untranslated = extracted_originals - known
    categories = Counter(record["category"] for record in records)
    version = args.version or extract_sources.detect_game_version(game_root)
    extract_stats = {
        "game_version": version,
        "unique_sources": len(records),
        "unique_chars": sum(len(record["original"]) for record in records),
        "categories": {
            category: categories.get(category, 0) for category in CATEGORY_ORDER
        },
        "translation_coverage": {
            "translated": len(known),
            "extracted": len(records),
            "translated_but_missing_from_extract": len(missing),
            "extracted_but_not_translated": len(untranslated),
        },
        "asset_scan": stats.get("asset_scan", {}),
        "literals": stats.get("literals", {}),
    }
    (GEN / "extract-stats.json").write_text(
        json.dumps(extract_stats, ensure_ascii=False, indent=1), encoding="utf-8"
    )

    print(f"extracted unique sources: {len(records)}, "
          f"chars: {extract_stats['unique_chars']}")
    print(f"translations covered: {len(known) - len(missing)}/{len(known)}; "
          f"extracted but untranslated: {len(untranslated)}")
    print(f"literal candidates: {len(candidates)} -> {GEN / 'literal-candidates.tsv'}")
    if missing:
        print("  translated but not extracted:")
        for value in sorted(missing)[:10]:
            print("   ", repr(value[:80]))

    if args.no_prepare:
        return 0
    print("==> prepare")
    prepare_records(GEN / "extracted.jsonl", args.max_entries, args.max_chars)
    return 0


# ---------------------------------------------------------------------------
# Pairing and verification
# ---------------------------------------------------------------------------

def read_batch(batch_id: str) -> list[dict]:
    path = BATCH_DIR / f"{batch_id}.tsv"
    if not path.exists():
        raise SystemExit(f"missing batch: {path}")
    rows = []
    lines = path.read_text(encoding="utf-8").splitlines()
    if not lines or lines[0] != "id\tcategory\tcontext\tsource":
        raise SystemExit(f"bad batch header: {path}")
    for line in lines[1:]:
        parts = line.split("\t")
        if len(parts) != 4:
            raise SystemExit(f"bad batch row in {path}: {line[:80]!r}")
        rows.append(
            {
                "id": parts[0],
                "category": parts[1],
                "context": unescape_field(parts[2]),
                "source": unescape_field(parts[3]),
            }
        )
    return rows


def load_kana_allowlist() -> set[str]:
    if not KANA_ALLOWLIST.exists():
        return set()
    return {
        line.strip()
        for line in KANA_ALLOWLIST.read_text(encoding="utf-8").splitlines()
        if line.strip() and not line.lstrip().startswith("#")
    }


def pair_validate(
    rows: list[dict], translations: list[str], kana_allowlist: set[str] | None = None
) -> list[str]:
    errors: list[str] = []
    kana_allowlist = kana_allowlist or set()
    if len(rows) != len(translations):
        errors.append(f"line count mismatch: batch={len(rows)} output={len(translations)}")
        return errors
    for i, (row, text) in enumerate(zip(rows, translations), 1):
        if not text.strip():
            errors.append(f"line {i}: empty translation")
            continue
        src = row["source"]
        if KANA_RE.search(text) and text not in kana_allowlist:
            errors.append(f"line {i}: residual kana in {text[:50]!r}")
        src_tokens = tokens_of(src)
        out_tokens = tokens_of(text)
        if src_tokens != out_tokens:
            errors.append(
                f"line {i}: token mismatch src={src_tokens} out={out_tokens}"
            )
        if src.count("\n") != text.count("\n"):
            errors.append(
                f"line {i}: newline count mismatch src={src.count(chr(10))} out={text.count(chr(10))}"
            )
    return errors


def command_pair(args: argparse.Namespace) -> int:
    batch_id = args.batch
    rows = read_batch(batch_id)
    raw_path = Path(args.raw) if args.raw else OUT_DIR / f"{batch_id}.txt"
    if not raw_path.exists():
        raise SystemExit(f"missing translation output: {raw_path}")
    raw_lines = raw_path.read_text(encoding="utf-8").splitlines()
    translations = [unescape_field(line) for line in raw_lines]
    errors = pair_validate(rows, translations, load_kana_allowlist())
    for index, row in enumerate(rows, 1):
        expected = record_key(row["source"])
        if row["id"] != expected:
            errors.append(
                f"batch line {index}: id {row['id']!r} does not match {expected!r}"
            )
    if errors:
        print(f"FAIL {batch_id}: {len(errors)} error(s)")
        for error in errors[:30]:
            print("  " + error)
        return 1
    out_dir = Path(args.out_dir) if args.out_dir else TRANS_DIR
    items = [
        {"id": row["id"], "original": row["source"], "text": text}
        for row, text in zip(rows, translations)
    ]
    added, updated, unchanged = upsert_translations(out_dir, items)
    print(
        f"OK {batch_id}: {len(rows)} entries -> {display_path(out_dir)} "
        f"(new {added}, updated {updated}, unchanged {unchanged})"
    )
    return 0


def load_translation_files(directory: Path | None = None) -> dict[str, dict]:
    base = Path(directory) if directory is not None else TRANS_DIR
    found: dict[str, dict] = {}
    if not base.exists():
        return found
    for path in sorted(base.rglob("*.jsonl")):
        for lineno, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            if not line.strip():
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError as exc:
                raise SystemExit(f"{path}:{lineno}: bad JSON: {exc}")
            original = item.get("original")
            text = item.get("text")
            if not isinstance(original, str) or not isinstance(text, str):
                raise SystemExit(f"{path}:{lineno}: missing original/text")
            if original in found and found[original]["text"] != text:
                raise SystemExit(
                    f"{path}:{lineno}: conflicting duplicate for {original[:40]!r}"
                )
            found[original] = {
                "text": text,
                "file": display_path(path),
                "line": lineno,
                "id": item.get("id"),
            }
    return found


def command_verify(args: argparse.Namespace) -> int:
    found = load_translation_files()
    records = []
    if args.records:
        records_path = Path(args.records)
        if not records_path.exists():
            raise SystemExit(f"missing source records: {records_path}")
    elif (GEN / "records.jsonl").exists():
        records_path = GEN / "records.jsonl"
    else:
        records_path = latest_snapshot()
    if records_path is not None and records_path.exists():
        records = load_records(records_path)
    errors = 0
    layout_errors = audit_translation_store()
    for error in layout_errors:
        print(error)
    errors += len(layout_errors)
    collision_errors = audit_runtime_output_collisions(found)
    for error in collision_errors:
        print(error)
    errors += len(collision_errors)
    kana_allowlist = load_kana_allowlist()
    for original, item in found.items():
        text = item["text"]
        where = f"{item['file']}:{item['line']}"
        if KANA_RE.search(text) and text not in kana_allowlist:
            print(f"kana: {where}: {text[:60]!r}")
            errors += 1
        if tokens_of(original) != tokens_of(text):
            print(f"tokens: {where}: {original[:40]!r} -> {text[:40]!r}")
            errors += 1
        if original.count("\n") != text.count("\n"):
            print(f"newlines: {where}: {original[:40]!r}")
            errors += 1
    if records:
        record_sources = {record["original"] for record in records}
        missing = sum(1 for source in record_sources if source not in found)
        extra = sum(1 for source in found if source not in record_sources)
        print(f"coverage: {len(record_sources) - missing}/{len(record_sources)} "
              f"unique sources translated ({display_path(records_path)})")
        if extra:
            print(f"extra translations not in current source set: {extra}")

        tip_records = [
            record for record in records
            if any(TIPS_SOURCE_CLASS in context for context in record.get("contexts", []))
            or any(f"/{TIPS_SOURCE_CLASS}/" in uid for uid in record.get("ids", []))
        ]
        missing_tips = [
            record["original"] for record in tip_records
            if record["original"] not in found
        ]
        print(f"tips: {len(tip_records) - len(missing_tips)}/{len(tip_records)} "
              f"LoadingTipsData sources translated")
        for tip in missing_tips:
            print(f"  missing tip: {tip[:80]!r}")
        errors += len(missing_tips)

        prefab_tips = [
            record["original"] for record in records
            if record["original"].startswith(TIPS_DISPLAY_PREFIXES)
        ]
        missing_prefab_tips = [tip for tip in prefab_tips if tip not in found]
        if prefab_tips:
            print(f"tips: {len(prefab_tips) - len(missing_prefab_tips)}/{len(prefab_tips)} "
                  f"prefixed TIPS sources translated")
            for tip in missing_prefab_tips:
                print(f"  missing prefixed tip: {tip[:80]!r}")
            errors += len(missing_prefab_tips)
    else:
        print("no source index found; skipping coverage check")
    print(f"translated entries: {len(found)}, errors: {errors}")
    return 1 if errors else 0


def command_dump(args: argparse.Namespace) -> int:
    """Turn the plugin's untranslated dump into fresh batches."""
    path = Path(args.path)
    if not path.exists():
        raise SystemExit(f"missing dump: {path}")
    translated = load_translation_files()

    records: list[dict] = []
    seen: set[str] = set()
    for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
        if not line.strip() or "\t" not in line:
            continue
        kind, raw = line.split("\t", 1)
        source = unescape_field(raw)
        if not source or source in seen or source in translated:
            continue
        if not CJK_RE.search(source):
            continue
        seen.add(source)
        records.append(
            {
                "key": record_key(source),
                "original": source,
                "category": "dump",
                "contexts": [kind],
                "ids": [],
            }
        )

    chunks = split_group(records, args.max_entries, args.max_chars)
    BATCH_DIR.mkdir(parents=True, exist_ok=True)
    ids = []
    for index, chunk in enumerate(chunks, 1):
        batch_id = f"{args.prefix}{index:03d}"
        lines = ["id\tcategory\tcontext\tsource"]
        for record in chunk:
            lines.append(
                "\t".join(
                    [
                        record["key"],
                        record["category"],
                        escape_field(" ; ".join(record["contexts"])),
                        escape_field(record["original"]),
                    ]
                )
            )
        (BATCH_DIR / f"{batch_id}.tsv").write_text(
            "\n".join(lines) + "\n", encoding="utf-8", newline="\n"
        )
        ids.append((batch_id, len(chunk)))

    print(f"dump entries: {len(seen)}, new batches: {len(ids)}")
    for batch_id, count in ids:
        print(f"  {batch_id}: {count}")
    return 0


# ---------------------------------------------------------------------------
# Version snapshots and incremental updates
# ---------------------------------------------------------------------------

def command_snapshot(args: argparse.Namespace) -> int:
    version = args.version
    if not version:
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        try:
            import extract_sources
        except ImportError as exc:
            raise SystemExit(f"cannot import tools/extract_sources.py: {exc}")
        version = extract_sources.detect_game_version(Path(args.game_root))
    if not version:
        raise SystemExit("cannot detect game version; pass --version")
    source = Path(args.records) if args.records else GEN / "records.jsonl"
    if not source.exists():
        raise SystemExit(
            f"missing source records: {source}; run extract or prepare first"
        )
    records = sort_records(load_records(source))
    out_dir = SOURCES_DIR / f"v{version}"
    out_dir.mkdir(parents=True, exist_ok=True)
    write_records_gz(out_dir / "records.jsonl.gz", records)
    categories = Counter(record["category"] for record in records)
    manifest = {
        "version": version,
        "unique_sources": len(records),
        "unique_chars": sum(len(record["original"]) for record in records),
        "categories": {
            category: categories.get(category, 0) for category in CATEGORY_ORDER
        },
        "note": "Generated by tools/l10n.py snapshot from self-extracted game sources.",
    }
    (out_dir / "manifest.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=1), encoding="utf-8"
    )
    print(f"snapshot v{version}: {len(records)} sources -> "
          f"{display_path(out_dir / 'records.jsonl.gz')}")
    return 0


def command_diff(args: argparse.Namespace) -> int:
    current_path = Path(args.records) if args.records else GEN / "records.jsonl"
    if not current_path.exists():
        raise SystemExit(
            f"missing current source records: {current_path}; run extract or prepare first"
        )
    if args.against:
        base_path = Path(args.against)
        if not base_path.exists():
            raise SystemExit(f"missing base source index: {base_path}")
    else:
        base_path = latest_snapshot()
        if base_path is None:
            raise SystemExit(
                "no committed source index under sources/; pass --against <records.jsonl[.gz]>"
            )

    current = load_records(current_path)
    base = load_records(base_path)
    base_sources = {record["original"] for record in base}
    current_sources = {record["original"] for record in current}
    added = [record for record in current if record["original"] not in base_sources]
    removed = [record for record in base if record["original"] not in current_sources]
    translated = set(load_translation_files().keys()) if TRANS_DIR.exists() else set()
    queue = [record for record in added if record["original"] not in translated]

    print(f"base: {display_path(base_path)}")
    print(f"current: {display_path(current_path)}")
    print(f"sources: base={len(base_sources)}, current={len(current_sources)}, "
          f"added={len(added)}, removed={len(removed)}, "
          f"new and untranslated={len(queue)}")
    if removed:
        print("removed sources (translations are kept for reference):")
        for record in removed[:10]:
            print("  ", repr(record["original"][:80]))

    if args.write_batches:
        if not queue:
            print("nothing new to translate")
        else:
            batches = assign_batch_ids(
                make_batches(sort_records(queue), args.max_entries, args.max_chars),
                prefix=args.prefix,
            )
            for batch in batches:
                path = write_batch(batch["id"], batch["records"])
                print(f"  added batch {batch['id']}: {len(batch['records'])} entries "
                      f"-> {display_path(path)}")
    return 0


def command_migrate(args: argparse.Namespace) -> int:
    directory = Path(args.directory) if args.directory else TRANS_DIR
    result = migrate_translations(directory)
    print(
        f"migrated {result['entries']} entries into {result['shards']} key shards: "
        f"{display_path(directory)}"
    )
    print(f"legacy files removed: {result['legacy_removed']}")
    return 0


def command_doctor(args: argparse.Namespace) -> int:
    game_root = Path(args.game_root)
    metadata = (
        game_root / "NatsunoAto_Data" / "il2cpp_data" / "Metadata" / "global-metadata.dat"
    )
    checks = [
        ("game data", (game_root / "NatsunoAto_Data").is_dir()),
        ("BepInEx core",
         (game_root / "BepInEx" / "core" / "BepInEx.Unity.IL2CPP.dll").exists()),
        ("interop", (game_root / "BepInEx" / "interop" / "Unity.TextMeshPro.dll").exists()),
        ("IL2CPP metadata", metadata.is_file()),
        ("translations dir", TRANS_DIR.exists()),
        ("committed source index", latest_snapshot() is not None),
        ("bundled Chinese font", (ROOT / "vendor" / "fonts" / "NotoSansSC-Regular.ttf").exists()),
    ]
    for name, ok in checks:
        print(f"{'OK ' if ok else 'MISSING'} {name}")
    try:
        import UnityPy  # noqa: F401
        print("OK  UnityPy")
    except Exception:
        print("MISSING UnityPy (needed for source extraction)")
    try:
        import fontTools  # noqa: F401
        print("OK  fontTools")
    except Exception:
        print("MISSING fontTools (needed for bundled font coverage checks)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)

    p_extract = sub.add_parser("extract", help="extract game sources, then prepare batches")
    p_extract.add_argument("--game-root", default=str(ROOT / "game"))
    p_extract.add_argument("--no-literals", action="store_true",
                           help="skip the IL2CPP string literal table")
    p_extract.add_argument("--no-prepare", action="store_true",
                           help="only write build/gen/extracted.jsonl and reports")
    p_extract.add_argument("--version", default=None)
    p_extract.add_argument("--max-entries", type=int, default=MAX_ENTRIES)
    p_extract.add_argument("--max-chars", type=int, default=MAX_CHARS)
    p_extract.set_defaults(func=command_extract)

    p_prepare = sub.add_parser("prepare", help="build unique source records and batches")
    p_prepare.add_argument("--records", default=None,
                           help="source records (.jsonl or .jsonl.gz); default extracted.jsonl "
                                "or newest snapshot")
    p_prepare.add_argument("--max-entries", type=int, default=MAX_ENTRIES)
    p_prepare.add_argument("--max-chars", type=int, default=MAX_CHARS)
    p_prepare.set_defaults(func=command_prepare)

    p_pair = sub.add_parser("pair", help="validate and pair one translated batch")
    p_pair.add_argument("batch")
    p_pair.add_argument("--raw", default=None)
    p_pair.add_argument("--out-dir", default=None,
                        help="translations directory (default: translations/zh-CN)")
    p_pair.set_defaults(func=command_pair)

    p_verify = sub.add_parser("verify", help="validate all committed translation JSONL")
    p_verify.add_argument("--records", default=None)
    p_verify.set_defaults(func=command_verify)

    p_dump = sub.add_parser("dump", help="turn plugin dump into new translation batches")
    p_dump.add_argument("path")
    p_dump.add_argument("--prefix", default="d")
    p_dump.add_argument("--max-entries", type=int, default=MAX_ENTRIES)
    p_dump.add_argument("--max-chars", type=int, default=MAX_CHARS)
    p_dump.set_defaults(func=command_dump)

    p_snapshot = sub.add_parser("snapshot", help="commit current source records by version")
    p_snapshot.add_argument("--version", default=None)
    p_snapshot.add_argument("--game-root", default=str(ROOT / "game"))
    p_snapshot.add_argument("--records", default=None)
    p_snapshot.set_defaults(func=command_snapshot)

    p_diff = sub.add_parser("diff", help="compare sources with a committed index")
    p_diff.add_argument("--records", default=None)
    p_diff.add_argument("--against", default=None)
    p_diff.add_argument("--write-batches", action="store_true")
    p_diff.add_argument("--prefix", default="u")
    p_diff.add_argument("--max-entries", type=int, default=MAX_ENTRIES)
    p_diff.add_argument("--max-chars", type=int, default=MAX_CHARS)
    p_diff.set_defaults(func=command_diff)

    p_migrate = sub.add_parser(
        "migrate", help="rewrite translation JSONL into key-sharded files"
    )
    p_migrate.add_argument("--directory", default=None,
                           help="translations directory (default: translations/zh-CN)")
    p_migrate.set_defaults(func=command_migrate)

    p_doctor = sub.add_parser("doctor", help="show local prerequisites")
    p_doctor.add_argument("--game-root", default=str(ROOT / "game"))
    p_doctor.set_defaults(func=command_doctor)

    args = parser.parse_args()
    return args.func(args)


if __name__ == "__main__":
    sys.exit(main())
