#!/usr/bin/env python3
"""Self-contained source text extractor for NatsunoAto (Unity IL2CPP).

Inputs are only the installed game files.  No third-party translation patch
data or scripts are used.  UnityPy is used as a generic parser for Unity
serialized files; IL2CPP string literals are read directly from the game's
global-metadata.dat (metadata version 29).

The extractor emits localization records in the schema consumed by
tools/l10n.py:

    {"key": "u<sha1[:12]>", "original": "...", "category": "...",
     "contexts": [...], "ids": [...]}

Game text comes from:
  * MonoBehaviour string fields (scope rules below skip developer-only data)
  * PixelCrushers Dialogue System databases (typed parser)
  * QuestData / ContactModeDefinition typed fields
  * TextAsset lines and StreamingAssets/readme.txt
  * IL2CPP string literals from global-metadata.dat that were already confirmed
    by translations

String literals are confirmed through translations/zh-CN/u*.jsonl: a metadata
literal enters the source list once its text is already part of the project's
translation corpus.  All remaining Japanese literals are reported in
literal-candidates.tsv for review; runtime dump entries from the BepInEx plugin
remain the authoritative way to discover new visible literals.

Usage (normally invoked through `python tools/l10n.py extract`):

    python tools/extract_sources.py --game-root game \
        --translations translations/zh-CN --out build/gen
"""
from __future__ import annotations

import argparse
import json
import re
import struct
import sys
from collections import Counter
from pathlib import Path

from l10n_common import (
    CATEGORY_ORDER,
    CATEGORY_PRIORITY,
    escape_field,
    record_key,
)

ROOT = Path(__file__).resolve().parent.parent

# Classes whose Japanese strings are known to be developer-facing only
# (inspector notes, tooling, comments) and must not enter the source corpus.
SKIP_MB_CLASSES = {
    "DialogueSystemTrigger",
    "MainGameSceneController",
    "CharacterPosController",
    "ProgressBasedObjectController",
    "BakeryLightmapManager",
    "MMF_Player",
    "ColliderGizmoDrawer",
    "TMP_FontAsset",
}

# Classes handled by a typed parser instead of the generic string scanner.
TYPED_MB_CLASSES = {
    "DialogueDatabase",
    "QuestData",
    "ContactModeDefinition",
}

UI_SYSTEM_CLASSES = {
    "TextMeshProUGUI", "Text", "TMP_Dropdown", "TMP_InputField", "TMPNumberCounter",
    "GameOverManager", "CornerPopupMenu", "InteractableObject", "ToggleInteractableObject",
    "PieMenuController", "DayTransitionHandler", "PriceLabel", "FlagGateHandler",
    "SubQuestListItem", "RecollectionListUI", "TutorialListUI", "RecollectionListItem",
    "ProximityInteractUI", "PoseSelectionUI", "StageSelectUI", "SubQuestListUI",
    "InventoryUIManager", "HeroineStatusUI", "BodyPartStatsDisplay", "MoneyDisplayUI",
    "SaveLoadUIManager", "SaveMemoEditDialog", "SettingsUI", "TutorialWindowV2",
    "TitleOptionButtonRow", "PieMenuButton", "Tooltip",
}

UI_DATA_CLASSES = {
    "Item", "TutorialContent", "TutorialDataAsset", "QuestData", "BodyPartFlavorData",
    "UITooltipTrigger", "EnemyData", "StageData", "MealObjectController", "EffectIconData",
    "ClothingRemovalMode", "ObjectiveData", "PrayEventData", "ScavengeEventData",
    "LoadingTipsData", "PoseData", "HeroinePhaseStatusData", "CharacterAttachmentManager",
    "CharacterCostumeManager", "ActiveEffectIconUI", "TouchMovieSetup", "TouchSceneSetup",
    "TouchSceneSystem", "BarkLipSyncDriver", "ContactModeController", "ContactModeDefinition",
    "DialogueActor", "PoseDataManager", "EquipmentData",
}

# LoadingTipsData.tips is rendered as "TIPS: " + tip by
# LoadingScreenTipsDisplay. Keep those strings in the source corpus so TIPS do
# not depend on a runtime dump round-trip to be discovered.
TIPS_CLASSES = {"LoadingTipsData"}

# TextAsset files that are generated/technical data rather than display text.
TEXTASSET_SKIP_NAMES = {"enemy list"}
TEXTASSET_SKIP_PREFIXES = ("LineBreaking",)
TEXTASSET_SKIP_SUFFIXES = ("-template",)

# Broad Japanese detection used by the original corpus extraction.  Includes
# kana, kanji, CJK punctuation and full-width forms so punctuation-only lines
# such as "……" are retained.
JP_RE = re.compile(
    r"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff"
    r"\u3001-\u3006\u3008-\u303f\uff01-\uff5d\uff5f-\uff9f\u2025\u2026\u22ef\u2500\u2501]"
)

UNLOCK_RE = re.compile(r"ShowUnlockNotice\s*,\s*([^)]*)\)")
LEVEL_FILE_RE = re.compile(r"^level\d*$")

# Unity 2022.3 IL2CPP metadata (global-metadata.dat) header layout.
METADATA_SANITY = 0xFAB11BAF
METADATA_VERSION = 29
METADATA_RELATIVE_PATH = (
    Path("NatsunoAto_Data") / "il2cpp_data" / "Metadata" / "global-metadata.dat"
)


def has_japanese(value: str) -> bool:
    return bool(value and JP_RE.search(value))


class RecordSink:
    """Merge extracted source strings into unique records."""

    def __init__(self) -> None:
        self.records: dict[str, dict] = {}
        self.order: list[str] = []

    def add(self, source: str, category: str, uid: str, context: str = "") -> None:
        if not source:
            return
        rec = self.records.get(source)
        if rec is None:
            rec = {
                "key": record_key(source),
                "original": source,
                "category": category,
                "contexts": [],
                "ids": [],
            }
            self.records[source] = rec
            self.order.append(source)
        elif CATEGORY_PRIORITY.get(category, 99) < CATEGORY_PRIORITY.get(rec["category"], 99):
            rec["category"] = category
        if uid:
            rec["ids"].append(uid)
        if context and len(rec["contexts"]) < 2 and context not in rec["contexts"]:
            rec["contexts"].append(context)

    def values(self) -> list[dict]:
        return [self.records[source] for source in self.order]


# ---------------------------------------------------------------------------
# Typed serialized-object parsers
# ---------------------------------------------------------------------------

class ParseError(ValueError):
    pass


class Reader:
    """Little-endian reader matching Unity's serialized layout."""

    __slots__ = ("data", "pos")

    def __init__(self, data: bytes) -> None:
        self.data = data
        self.pos = 0

    def _need(self, count: int) -> None:
        if count < 0 or self.pos + count > len(self.data):
            raise ParseError(
                f"read past end at {self.pos} (need {count}, have {len(self.data)})"
            )

    def align(self) -> None:
        self.pos = (self.pos + 3) & ~3

    def i32(self) -> int:
        self._need(4)
        value = struct.unpack_from("<i", self.data, self.pos)[0]
        self.pos += 4
        return value

    def f32(self) -> float:
        self._need(4)
        value = struct.unpack_from("<f", self.data, self.pos)[0]
        self.pos += 4
        return value

    def boolean(self) -> bool:
        self._need(1)
        value = self.data[self.pos] != 0
        self.pos += 1
        self.align()
        return value

    def string(self) -> str:
        length = self.i32()
        if length < 0:
            raise ParseError(f"negative string length {length} at {self.pos - 4}")
        self._need(length)
        raw = self.data[self.pos:self.pos + length]
        self.pos += length
        self.align()
        return raw.decode("utf-8", "replace")

    def pptr(self) -> tuple[int, int]:
        self._need(12)
        file_id = struct.unpack_from("<i", self.data, self.pos)[0]
        path_id = struct.unpack_from("<q", self.data, self.pos + 4)[0]
        self.pos += 12
        return file_id, path_id

    def vec2(self) -> tuple[float, float]:
        return self.f32(), self.f32()

    def vec4(self) -> tuple[float, float, float, float]:
        return self.f32(), self.f32(), self.f32(), self.f32()

    def count(self) -> int:
        value = self.i32()
        if value < 0 or value > 1_000_000:
            raise ParseError(f"bad list count {value} at {self.pos - 4}")
        return value

    def list(self, fn) -> list:
        return [fn() for _ in range(self.count())]


def _read_header(r: Reader) -> str:
    r.pptr()          # m_GameObject
    r.boolean()       # m_Enabled
    r.pptr()          # m_Script
    return r.string()  # m_Name


def _read_field(r: Reader) -> tuple[str, str]:
    title = r.string()
    value = r.string()
    r.i32()           # FieldType
    r.string()        # typeString
    return title, value


def _read_fields(r: Reader) -> list[tuple[str, str]]:
    return r.list(lambda: _read_field(r))


def _field_map(fields: list[tuple[str, str]]) -> dict[str, str]:
    result: dict[str, str] = {}
    for title, value in fields:
        result.setdefault(title, value)
    return result


def _skip_input_trigger(r: Reader) -> None:
    r.i32()           # KeyCode key
    r.string()        # buttonName
    r.pptr()          # inputAction


def _skip_unity_event(r: Reader) -> None:
    # Serialized UnityEvent layout as written by this Unity IL2CPP build.
    for _ in range(r.count()):
        r.i32()       # mode
        r.i32()       # state
        r.pptr()      # target
        r.string()    # method
        for _ in range(r.count()):
            r.pptr()
        r.pptr()
        for _ in range(r.count()):
            r.i32()
        for _ in range(r.count()):
            r.f32()
        for _ in range(r.count()):
            r.string()
        for _ in range(r.count()):
            r.boolean()


def _skip_override_settings(r: Reader) -> None:
    for _ in range(6):
        r.boolean()
    r.f32()           # subtitleCharsPerSecond
    r.f32()           # minSubtitleSeconds
    r.i32()           # continueButton
    r.boolean()       # overrideSequenceSettings
    r.string()        # defaultSequence
    r.string()        # defaultPlayerSequence
    r.string()        # defaultResponseMenuSequence
    for _ in range(3):
        r.boolean()
    r.f32()           # responseTimeout
    r.i32()           # emTagForOldResponses
    r.i32()           # emTagForInvalidResponses
    _skip_input_trigger(r)  # cancelSubtitle
    _skip_input_trigger(r)  # cancelConversation
    for _ in range(r.count()):
        r.i32()       # actorID
        r.i32()       # subtitlePanel


def _read_conversation(r: Reader) -> dict:
    conv_id = r.i32()
    fields = _read_fields(r)
    _skip_override_settings(r)
    r.string()        # nodeColor
    entries: list[tuple[int, list[tuple[str, str]]]] = []
    for _ in range(r.count()):
        entry_id = r.i32()
        entry_fields = _read_fields(r)
        r.i32()       # conversationID
        r.boolean()   # isRoot
        r.boolean()   # isGroup
        r.string()    # nodeColor
        r.boolean()   # delaySimStatus
        r.string()    # falseConditionAction
        r.i32()       # conditionPriority
        for _ in range(r.count()):  # outgoingLinks
            r.i32()
            r.i32()
            r.i32()
            r.i32()
            r.boolean()
            r.i32()
        r.string()    # conditionsString
        r.string()    # userScript
        _skip_unity_event(r)
        r.vec4()      # canvasRect
        entries.append((entry_id, entry_fields))
    for _ in range(r.count()):  # entryGroups
        r.string()
        r.vec4()
        r.vec4()
    r.vec2()          # canvasScrollPosition
    r.f32()           # canvasZoom
    return {
        "id": conv_id,
        "title": _field_map(fields).get("Title", "conversation"),
        "entries": entries,
    }


def read_dialogue_database(raw: bytes) -> dict:
    r = Reader(raw)
    _read_header(r)
    r.string()        # version
    r.string()        # author
    r.string()        # description
    r.string()        # globalUserScript
    for _ in range(r.count()):  # emphasisSettings
        r.vec4()
        r.boolean()
        r.boolean()
        r.boolean()
    r.i32()           # baseID

    actors: list[tuple[int, list[tuple[str, str]]]] = []
    for _ in range(r.count()):
        actor_id = r.i32()
        fields = _read_fields(r)
        r.pptr()      # portrait
        r.pptr()      # spritePortrait
        for _ in range(r.count()):
            r.pptr()
        for _ in range(r.count()):
            r.pptr()
        actors.append((actor_id, fields))

    for _ in range(r.count()):  # items
        r.i32()
        _read_fields(r)
    for _ in range(r.count()):  # locations
        r.i32()
        _read_fields(r)

    variables: list[tuple[int, list[tuple[str, str]]]] = []
    for _ in range(r.count()):
        variable_id = r.i32()
        fields = _read_fields(r)
        variables.append((variable_id, fields))

    conversations = [_read_conversation(r) for _ in range(r.count())]

    for _ in range(4):  # syncInfo booleans
        r.boolean()
    for _ in range(4):  # syncInfo database references
        r.pptr()
    r.string()        # templateJson

    if r.pos != len(raw):
        raise ParseError(
            f"DialogueDatabase layout mismatch: parsed {r.pos}/{len(raw)} bytes"
        )
    return {
        "actors": actors,
        "variables": variables,
        "conversations": conversations,
    }


def read_quest_data(raw: bytes) -> dict:
    r = Reader(raw)
    _read_header(r)
    r.string()        # questId
    display_name = r.string()
    r.string()        # description (developer-facing)
    unlock_hint = r.string()
    return {"display_name": display_name, "unlock_hint": unlock_hint}


def read_contact_mode(raw: bytes) -> dict:
    r = Reader(raw)
    _read_header(r)
    r.string()        # modeId
    r.pptr()          # modeCamera

    def skip_pair() -> None:
        r.pptr()      # animator
        r.string()    # boolParameterName
        r.i32()       # paramType
        r.boolean()   # activeValue

    for _ in range(r.count()):  # modeAnimatorBools
        skip_pair()
    for _ in range(r.count()):  # actionAnimatorBools
        skip_pair()
    for _ in range(r.count()):  # objectsToHide
        r.pptr()
    r.boolean()       # suppressPlayerInput
    for _ in range(r.count()):  # hiddenAttachmentGroups
        r.string()
    idle = r.string()
    action = r.string()
    r.string()        # startBarkVoiceLabel (voice label, not display text)
    return {"idle_guide": idle, "action_guide": action}


# ---------------------------------------------------------------------------
# Unity asset scanning
# ---------------------------------------------------------------------------

def serialized_strings(raw: bytes) -> list[str]:
    """Return length-prefixed UTF-8 strings found in a serialized object."""
    # str.isprintable() is false for Unicode spaces and zero-width joiners,
    # but serialized UI labels legitimately contain them (for example
    # "次へ　〉" and the ruby-name field "むらかみ　あき").
    display_space_chars = "\r\n\t\u00a0\u3000\u200b\u200c\u200d\u2060\ufeff\u00ad"
    found: list[str] = []
    at = 0
    size = len(raw)
    while at + 4 <= size:
        length = int.from_bytes(raw[at:at + 4], "little")
        if 0 < length <= size - at - 4:
            try:
                text = raw[at + 4:at + 4 + length].decode("utf-8")
            except UnicodeDecodeError:
                text = ""
            if text.strip() and all(
                ch.isprintable() or ch in display_space_chars for ch in text
            ):
                found.append(text)
                at += 4 + (length + 3) // 4 * 4
                continue
        at += 4
    return found


def find_asset_files(data_dir: Path) -> list[Path]:
    """Serialized asset files that can contain MonoBehaviours/TextAssets."""
    files: list[Path] = []
    for path in sorted(data_dir.iterdir(), key=lambda p: p.name):
        if not path.is_file():
            continue
        name = path.name
        if name.endswith(".assets") or LEVEL_FILE_RE.match(name):
            files.append(path)
    return files


def _external_name(assets_file, file_id: int) -> str:
    if file_id == 0:
        return Path(str(assets_file.name)).name
    try:
        ext = assets_file.externals[file_id - 1]
        value = getattr(ext, "name", None) or getattr(ext, "path", None) or str(ext)
        return Path(str(value)).name
    except Exception:
        return ""


def _collect_script_classes(asset_files: list[Path]) -> dict[tuple[str, int], str]:
    import UnityPy

    classes: dict[tuple[str, int], str] = {}
    for path in asset_files:
        env = UnityPy.load(str(path))
        for obj in env.objects:
            if obj.type.name != "MonoScript":
                continue
            try:
                script = obj.read()
                classes[(Path(str(obj.assets_file.name)).name, obj.path_id)] = (
                    getattr(script, "m_ClassName", "") or "UNRESOLVED"
                )
            except Exception:
                continue
    return classes


def classify_class(class_name: str) -> str:
    if class_name in UI_SYSTEM_CLASSES:
        return "ui_system"
    if class_name in UI_DATA_CLASSES:
        return "ui_data"
    return "ui_misc"


def _emit_dialogue_database(parsed: dict, sink: RecordSink) -> None:
    actor_names: dict[int, str] = {}
    for actor_id, fields in parsed["actors"]:
        name = _field_map(fields).get("Name", "")
        actor_names[actor_id] = name
        if has_japanese(name):
            sink.add(name, "names", f"db/actor{actor_id}/Name", "DialogueDatabase/actors")

    for variable_id, fields in parsed["variables"]:
        value = _field_map(fields).get("Initial Value", "")
        if has_japanese(value):
            sink.add(
                value, "ui_system", f"db/var{variable_id}/InitialValue",
                "DialogueDatabase/variables",
            )

    for conversation in parsed["conversations"]:
        conv_id = conversation["id"]
        scene = f"DialogueDatabase/{conv_id}/{conversation['title']}"
        for entry_id, entry_fields in conversation["entries"]:
            fields = _field_map(entry_fields)
            speaker = None
            actor_value = fields.get("Actor", "")
            if actor_value:
                try:
                    speaker = actor_names.get(int(actor_value))
                except ValueError:
                    speaker = None
            if speaker and not has_japanese(speaker):
                speaker = None
            context = scene + (f" | speaker={speaker}" if speaker else "")

            dialogue_text = fields.get("Dialogue Text", "")
            if has_japanese(dialogue_text):
                sink.add(
                    dialogue_text, "dialogue",
                    f"db/conv{conv_id}/entry{entry_id}/dialogue", context,
                )

            menu_text = fields.get("Menu Text", "")
            if has_japanese(menu_text):
                sink.add(
                    menu_text, "dialogue",
                    f"db/conv{conv_id}/entry{entry_id}/menu", context,
                )

            sequence = fields.get("Sequence", "")
            if "ShowUnlockNotice" in sequence:
                for index, match in enumerate(UNLOCK_RE.finditer(sequence)):
                    arg = match.group(1).strip()
                    if "," in arg:  # strip trailing ", NotificationSystem"
                        arg = arg.split(",", 1)[0].strip()
                    if has_japanese(arg):
                        sink.add(
                            arg, "dialogue",
                            f"db/conv{conv_id}/entry{entry_id}/unlock{index}", context,
                        )


def _emit_quest_data(parsed: dict, sink: RecordSink, fname: str, path_id: int) -> None:
    context = f"{fname}/QuestData/{path_id}"
    if has_japanese(parsed["display_name"]):
        sink.add(
            parsed["display_name"], "ui_data",
            f"quest/{fname}/{path_id}/displayName", context,
        )
    if has_japanese(parsed["unlock_hint"]):
        sink.add(
            parsed["unlock_hint"], "ui_data",
            f"quest/{fname}/{path_id}/unlockHint", context,
        )


def _emit_contact_mode(parsed: dict, sink: RecordSink, fname: str, path_id: int) -> None:
    context = f"{fname}/ContactModeDefinition/{path_id}"
    if has_japanese(parsed["idle_guide"]):
        sink.add(
            parsed["idle_guide"], "ui_data",
            f"contactmode/{fname}/{path_id}/idleGuide", context,
        )
    if has_japanese(parsed["action_guide"]):
        sink.add(
            parsed["action_guide"], "ui_data",
            f"contactmode/{fname}/{path_id}/actionGuide", context,
        )


def extract_assets(game_root: Path, sink: RecordSink, log=print) -> dict:
    import UnityPy  # local import so non-extract l10n commands work without it

    data_dir = Path(game_root) / "NatsunoAto_Data"
    if not data_dir.is_dir():
        raise FileNotFoundError(f"missing Unity data directory: {data_dir}")

    asset_files = find_asset_files(data_dir)
    script_classes = _collect_script_classes(asset_files)

    stats = {
        "asset_files": len(asset_files),
        "mono_behaviours": 0,
        "text_assets": 0,
        "dialogue_databases": 0,
        "quest_data": 0,
        "contact_modes": 0,
        "readme_lines": 0,
        "tips_objects": 0,
        "tips_strings": 0,
        "unresolved_scripts": 0,
    }
    warnings: list[str] = []

    for path in asset_files:
        env = UnityPy.load(str(path))
        fname = path.name
        for obj in sorted(env.objects, key=lambda o: o.path_id):
            kind = obj.type.name
            if kind == "TextAsset":
                stats["text_assets"] += 1
                try:
                    asset = obj.read()
                    name = getattr(asset, "m_Name", "") or ""
                    if name in TEXTASSET_SKIP_NAMES or name.startswith(TEXTASSET_SKIP_PREFIXES) or \
                            name.endswith(TEXTASSET_SKIP_SUFFIXES):
                        continue
                    data = asset.m_Script
                    if isinstance(data, str):
                        data = data.encode("utf-8", "surrogateescape")
                    text = bytes(data).decode("utf-8", "replace")
                    for line_no, line in enumerate(text.splitlines()):
                        if has_japanese(line):
                            sink.add(
                                line, "ui_misc",
                                f"textasset/{fname}/{obj.path_id}/{line_no}",
                                f"TextAsset/{name}",
                            )
                except Exception as exc:  # pragma: no cover - defensive
                    warnings.append(f"TextAsset {fname}:{obj.path_id}: {exc}")
                continue
            if kind != "MonoBehaviour":
                continue

            stats["mono_behaviours"] += 1
            raw = obj.get_raw_data()
            if len(raw) < 28:
                continue
            script_file, script_path = struct.unpack_from("<iq", raw, 16)
            class_name = script_classes.get(
                (_external_name(obj.assets_file, script_file), script_path),
                "UNRESOLVED",
            )
            if class_name == "UNRESOLVED":
                stats["unresolved_scripts"] += 1
            if class_name in SKIP_MB_CLASSES:
                continue

            typed = False
            if class_name == "DialogueDatabase":
                try:
                    parsed = read_dialogue_database(raw)
                    _emit_dialogue_database(parsed, sink)
                    stats["dialogue_databases"] += 1
                    typed = True
                except Exception as exc:
                    warnings.append(f"DialogueDatabase {fname}:{obj.path_id}: {exc}")
            elif class_name == "QuestData":
                try:
                    parsed = read_quest_data(raw)
                    _emit_quest_data(parsed, sink, fname, obj.path_id)
                    stats["quest_data"] += 1
                    typed = True
                except Exception as exc:
                    warnings.append(f"QuestData {fname}:{obj.path_id}: {exc}")
            elif class_name == "ContactModeDefinition":
                try:
                    parsed = read_contact_mode(raw)
                    _emit_contact_mode(parsed, sink, fname, obj.path_id)
                    stats["contact_modes"] += 1
                    typed = True
                except Exception as exc:
                    warnings.append(f"ContactModeDefinition {fname}:{obj.path_id}: {exc}")
            if typed:
                continue

            category = classify_class(class_name)
            context = f"{fname}/{class_name}/{obj.path_id}"
            strings = serialized_strings(raw)
            if class_name in TIPS_CLASSES:
                stats["tips_objects"] += 1
                stats["tips_strings"] += sum(1 for text in strings if has_japanese(text))
            for index, text in enumerate(strings):
                if has_japanese(text):
                    sink.add(
                        text, category,
                        f"mb/{fname}/{class_name}/{obj.path_id}/{index}", context,
                    )

    readme_path = data_dir / "StreamingAssets" / "readme.txt"
    if readme_path.exists():
        text = readme_path.read_text(encoding="utf-8", errors="replace")
        for line_no, line in enumerate(text.splitlines()):
            if has_japanese(line):
                sink.add(
                    line, "readme", f"readme/{line_no}", "StreamingAssets/readme.txt"
                )
                stats["readme_lines"] += 1

    stats["warnings"] = warnings
    for warning in warnings[:20]:
        if log:
            log("  warning: " + warning)
    return stats


# ---------------------------------------------------------------------------
# IL2CPP string literals
# ---------------------------------------------------------------------------

def load_metadata_string_literals(metadata_path: Path) -> list[tuple[str, int]]:
    """Read the string literal table straight from global-metadata.dat.

    Only the metadata version used by Unity 2022.3 (29) is supported.  The
    extractor needs neither GameAssembly.dll nor runtime addresses: the
    literal values come from the metadata string literal table and data blob.
    Returns (value, table_index) pairs in table order.
    """
    path = Path(metadata_path)
    if not path.exists():
        raise FileNotFoundError(
            f"missing IL2CPP metadata: {path} "
            "(expected under <game-root>/NatsunoAto_Data/il2cpp_data/Metadata/)"
        )

    data = path.read_bytes()
    if len(data) < 16:
        raise ValueError(f"truncated IL2CPP metadata: {path}")

    sanity, version = struct.unpack_from("<Ii", data, 0)
    if sanity != METADATA_SANITY:
        raise ValueError(
            f"bad IL2CPP metadata sanity 0x{sanity:08X}: {path}"
        )
    if version != METADATA_VERSION:
        raise ValueError(
            f"unsupported IL2CPP metadata version {version} in {path}; "
            f"this extractor supports version {METADATA_VERSION} (Unity 2022.3)"
        )

    literal_offset, literal_size, blob_offset, blob_size = struct.unpack_from(
        "<4I", data, 8
    )
    if (
        literal_offset + literal_size > len(data)
        or blob_offset + blob_size > len(data)
    ):
        raise ValueError(f"IL2CPP metadata section out of range: {path}")
    if literal_size % 8 != 0:
        raise ValueError(
            f"unexpected IL2CPP string literal table size {literal_size}: {path}"
        )

    blob = data[blob_offset:blob_offset + blob_size]
    entries: list[tuple[str, int]] = []
    for table_index in range(literal_size // 8):
        length, data_index = struct.unpack_from(
            "<Ii", data, literal_offset + table_index * 8
        )
        if length == 0:
            continue
        if data_index < 0 or data_index + length > len(blob):
            raise ValueError(
                f"IL2CPP string literal #{table_index} is out of range: {path}"
            )
        raw = blob[data_index:data_index + length]
        entries.append((raw.decode("utf-8", errors="replace"), table_index))
    return entries


def load_japanese_literals(game_root: Path) -> list[tuple[str, str]]:
    path = Path(game_root) / METADATA_RELATIVE_PATH
    items = load_metadata_string_literals(path)
    seen: set[str] = set()
    result: list[tuple[str, str]] = []
    for value, table_index in items:
        if value in seen:
            continue
        if not has_japanese(value):
            continue
        seen.add(value)
        result.append((value, f"metadata/stringliteral#{table_index:05d}"))
    return result


def literal_hint(value: str) -> str:
    """Coarse classification to make the review list easier to scan."""
    if len(value) > 2000:
        return "large"
    if "\n" in value and re.search(r"\n[ \t]{2,}", value):
        return "multiline"
    if re.match(r"^\s*\[[^\]\n]{1,80}\]", value):
        return "log-prefix"
    if re.search(
        r"(?:Exception|NotFoundException|NullReference|GameObject|MonoBehaviour|"
        r"ScriptableObject|\bRVA\b|UnityEngine\.|\bDebug\.)",
        value,
    ):
        return "code"
    if value.startswith(("DBG", "Debug", "#", "//")):
        return "debug"
    if len(value) <= 2:
        return "short"
    return "candidate"


def extract_literals(
    game_root: Path,
    known_literals: set[str],
    sink: RecordSink,
    log=print,
) -> tuple[list[tuple[str, str, str]], dict]:
    """Add confirmed metadata literals and return review candidates.

    Returns (candidates, stats) where candidates are (hint, location, value).
    """
    literals = load_japanese_literals(game_root)
    confirmed = 0
    candidates: list[tuple[str, str, str]] = []
    for index, (value, location) in enumerate(literals):
        if value in known_literals:
            sink.add(
                value, "literals", f"literal/{index:05d}",
                location,
            )
            confirmed += 1
        else:
            candidates.append((literal_hint(value), location, value))
    stats = {
        "japanese_literals": len(literals),
        "confirmed_literals": confirmed,
        "literal_candidates": len(candidates),
    }
    if log:
        log(f"  IL2CPP literals: {len(literals)} Japanese, {confirmed} confirmed, "
            f"{len(candidates)} candidates")
    return candidates, stats


# ---------------------------------------------------------------------------
# Top-level collection
# ---------------------------------------------------------------------------

def detect_game_version(game_root: Path) -> str | None:
    """Read the version from the game's readme_ver*.txt file."""
    for path in sorted(Path(game_root).glob("readme_ver*.txt")):
        match = re.fullmatch(r"readme_ver([0-9A-Za-z][0-9A-Za-z._-]*)\.txt", path.name)
        if match:
            return match.group(1)
    return None


def load_translation_originals(translations_dir: Path) -> set[str]:
    originals: set[str] = set()
    directory = Path(translations_dir)
    if not directory.exists():
        return originals
    for path in sorted(directory.rglob("*.jsonl")):
        for line in path.read_text(encoding="utf-8").splitlines():
            if not line.strip():
                continue
            try:
                item = json.loads(line)
            except json.JSONDecodeError:
                continue
            original = item.get("original")
            if isinstance(original, str):
                originals.add(original)
    return originals


def collect_sources(
    game_root: Path,
    known_literals: set[str] | None = None,
    include_literals: bool = True,
    log=print,
) -> tuple[list[dict], list[tuple[str, str, str]], dict]:
    sink = RecordSink()
    if log:
        log(f"Scanning Unity assets under {Path(game_root) / 'NatsunoAto_Data'}")
    asset_stats = extract_assets(Path(game_root), sink, log=log)
    literal_stats: dict = {"enabled": False}
    candidates: list[tuple[str, str, str]] = []
    if include_literals:
        candidates, literal_stats = extract_literals(
            Path(game_root), known_literals or set(), sink, log=log
        )
        literal_stats["enabled"] = True
    records = sink.values()
    stats = {
        "asset_scan": asset_stats,
        "literals": literal_stats,
    }
    return records, candidates, stats


def write_records(path: Path, records: list[dict]) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        for record in records:
            handle.write(json.dumps(record, ensure_ascii=False) + "\n")


def write_literal_candidates(path: Path, candidates: list[tuple[str, str, str]]) -> None:
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as handle:
        handle.write("hint\tlocation\tsource\n")
        for hint, location, value in candidates:
            handle.write(
                "\t".join([hint, escape_field(location), escape_field(value)]) + "\n"
            )


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", default=str(ROOT / "game"))
    parser.add_argument("--translations", default=str(ROOT / "translations" / "zh-CN"))
    parser.add_argument("--out", default=str(ROOT / "build" / "gen"))
    parser.add_argument(
        "--no-literals", action="store_true",
        help="skip the IL2CPP string literal table (metadata is not read)",
    )
    args = parser.parse_args()

    game_root = Path(args.game_root).resolve()
    out_dir = Path(args.out).resolve()
    known = load_translation_originals(Path(args.translations).resolve())
    records, candidates, stats = collect_sources(
        game_root, known, include_literals=not args.no_literals, log=print
    )
    write_records(out_dir / "extracted.jsonl", records)
    write_literal_candidates(out_dir / "literal-candidates.tsv", candidates)
    categories = Counter(r["category"] for r in records)
    print(f"records: {len(records)} unique, chars: {sum(len(r['original']) for r in records)}")
    for category in CATEGORY_ORDER:
        if categories.get(category):
            print(f"  {category}: {categories[category]}")
    stats["game_version"] = detect_game_version(game_root)
    stats["records"] = len(records)
    stats["categories"] = {c: categories.get(c, 0) for c in CATEGORY_ORDER if categories.get(c)}
    (out_dir / "extract-stats.json").write_text(
        json.dumps(stats, ensure_ascii=False, indent=1), encoding="utf-8"
    )
    missing = known - {r["original"] for r in records}
    extra = {r["original"] for r in records} - known
    print(f"translations covered: {len(known) - len(missing)}/{len(known)}; "
          f"untranslated extracted: {len(extra)}")
    if missing:
        print("  translated but not extracted:", len(missing))
        for value in list(missing)[:10]:
            print("   ", repr(value[:80]))
    return 0


if __name__ == "__main__":
    try:
        import UnityPy  # noqa: F401
    except ImportError:
        print("UnityPy is required: python -m pip install -r tools/requirements.txt",
              file=sys.stderr)
        raise SystemExit(1)
    raise SystemExit(main())
