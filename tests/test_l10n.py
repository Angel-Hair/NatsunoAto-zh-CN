"""Unit tests for the localization workbench (no game files required)."""
from __future__ import annotations

import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))

import extract_sources  # noqa: E402
import l10n  # noqa: E402
import l10n_common  # noqa: E402


class CommonHelpersTests(unittest.TestCase):
    def test_record_key_is_derived_from_source(self) -> None:
        key = l10n_common.record_key("こんにちは")
        self.assertRegex(key, r"^u[0-9a-f]{12}$")
        self.assertEqual(key, l10n_common.record_key("こんにちは"))
        self.assertNotEqual(key, l10n_common.record_key("こんばんは"))
        self.assertEqual(key, l10n.record_key("こんにちは"))

    def test_shard_name_uses_first_key_character(self) -> None:
        key = l10n_common.record_key("夏")
        self.assertEqual(l10n_common.shard_name(key), f"u{key[1]}.jsonl")
        with self.assertRaises(ValueError):
            l10n_common.shard_name("not-a-key")

    def test_tsv_escape_roundtrip(self) -> None:
        value = "一行目\r\n二行目\t\\終わり"
        escaped = l10n_common.escape_field(value)
        self.assertNotIn("\n", escaped)
        self.assertEqual(l10n_common.unescape_field(escaped), value)

    def test_shared_categories_are_used_by_both_scripts(self) -> None:
        self.assertEqual(extract_sources.CATEGORY_ORDER, l10n_common.CATEGORY_ORDER)
        self.assertEqual(extract_sources.CATEGORY_PRIORITY, l10n_common.CATEGORY_PRIORITY)
        self.assertEqual(l10n.CATEGORY_ORDER, l10n_common.CATEGORY_ORDER)


class PairValidationTests(unittest.TestCase):
    def row(self, source: str) -> dict:
        return {"id": l10n_common.record_key(source), "source": source}

    def test_valid_translation(self) -> None:
        rows = [self.row("こんにちは"), self.row("テスト\n雨")]
        translations = ["你好", "测试\n雨"]
        self.assertEqual(l10n.pair_validate(rows, translations), [])

    def test_line_count_mismatch(self) -> None:
        errors = l10n.pair_validate([self.row("テスト")], [])
        self.assertTrue(any("line count" in error for error in errors))

    def test_empty_translation(self) -> None:
        errors = l10n.pair_validate([self.row("テスト")], [""])
        self.assertTrue(any("empty translation" in error for error in errors))

    def test_kana_is_rejected_unless_allowlisted(self) -> None:
        rows = [self.row("テスト")]
        errors = l10n.pair_validate(rows, ["テスト"])
        self.assertTrue(any("residual kana" in error for error in errors))
        self.assertEqual(l10n.pair_validate(rows, ["テスト"], {"テスト"}), [])

    def test_punctuation_katakana_middle_dot_is_allowed(self) -> None:
        rows = [self.row("秋・夏")]
        self.assertEqual(l10n.pair_validate(rows, ["秋・夏"]), [])

    def test_placeholder_and_tag_tokens_must_match(self) -> None:
        rows = [self.row("{0}と<em>テスト</em>")]
        good = l10n.pair_validate(rows, ["{0}和<em>测试</em>"])
        self.assertEqual(good, [])
        bad = l10n.pair_validate(rows, ["{0}和<em>测试"])
        self.assertTrue(any("token mismatch" in error for error in bad))

    def test_newline_count_must_match(self) -> None:
        rows = [self.row("テスト\n雨")]
        errors = l10n.pair_validate(rows, ["测试雨"])
        self.assertTrue(any("newline count" in error for error in errors))


class BatchTests(unittest.TestCase):
    def record(self, original: str, category: str, uid: str) -> dict:
        return {
            "key": l10n_common.record_key(original),
            "original": original,
            "category": category,
            "contexts": [],
            "ids": [uid],
        }

    def test_split_group_honors_entry_and_char_limits(self) -> None:
        records = [self.record("あいう", "ui_system", "x") for _ in range(5)]
        chunks = l10n.split_group(records, max_entries=2, max_chars=100)
        self.assertEqual([len(chunk) for chunk in chunks], [2, 2, 1])
        chunks = l10n.split_group(records, max_entries=100, max_chars=4)
        self.assertEqual([len(chunk) for chunk in chunks], [1, 1, 1, 1, 1])

    def test_make_batches_keeps_dialogue_conversations_together(self) -> None:
        records = [
            self.record("会話二", "dialogue", "db/conv2/entry1/dialogue"),
            self.record("会話一", "dialogue", "db/conv1/entry1/dialogue"),
            self.record("名前", "names", "names/0"),
        ]
        batches = l10n.make_batches(records, max_entries=10, max_chars=1000)
        self.assertEqual(batches[0]["category"], "names")
        dialogue = batches[1]["records"]
        self.assertEqual([record["original"] for record in dialogue], ["会話一", "会話二"])

    def test_sort_records_orders_categories_then_conversations(self) -> None:
        records = [
            self.record("会話二", "dialogue", "db/conv2/entry1/dialogue"),
            self.record("会話一", "dialogue", "db/conv1/entry1/dialogue"),
            self.record("項目", "ui_data", "item/1"),
        ]
        ordered = l10n.sort_records(records)
        self.assertEqual([record["category"] for record in ordered],
                         ["ui_data", "dialogue", "dialogue"])
        self.assertEqual([record["original"] for record in ordered[1:]],
                         ["会話一", "会話二"])


class RuntimeInvariantTests(unittest.TestCase):
    def test_identity_source_output_overlap_is_allowed(self) -> None:
        entries = {
            "好感度": {
                "text": "好感度",
                "file": "translations/zh-CN/u0.jsonl",
                "line": 1,
            },
            "12件": {
                "text": "12件",
                "file": "translations/zh-CN/u1.jsonl",
                "line": 1,
            },
        }
        self.assertEqual(l10n.audit_runtime_output_collisions(entries), [])

    def test_non_identity_source_output_collision_is_rejected(self) -> None:
        entries = {
            "小物": {
                "text": "小物件",
                "file": "translations/zh-CN/u0.jsonl",
                "line": 1,
            },
            "小物件": {
                "text": "小物品",
                "file": "translations/zh-CN/u1.jsonl",
                "line": 2,
            },
        }
        errors = l10n.audit_runtime_output_collisions(entries)
        self.assertTrue(any("collision" in error for error in errors), errors)
        self.assertTrue(any("小物件" in error for error in errors), errors)


if __name__ == "__main__":
    unittest.main()
