r"""Full-coverage read-only text extractor for Lily's World XD (Unity 2022.3.62f2 Mono).

Extracts all 6 localization text sources into structured UTF-8 JSON files under
F:\Project\Localization\data\extracted\:
  1. i2_languages.json
  2. yarn_dialogues.json
  3. scene_tmp_texts.json
  4. custom_components.json
  5. dll_hardcoded.json
  6. summary.json

Usage:
  tools\.venv\Scripts\python.exe tools\extract_all.py
  tools\.venv\Scripts\python.exe tools\extract_all.py --game-data "..." --out-dir "..."
"""
from __future__ import annotations

import argparse
import datetime
import json
import os
import re
import sys
from collections import Counter, defaultdict
from typing import Any, Dict, List, Optional, Set, Tuple

# Ensure sibling imports work regardless of CWD
TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from unity_reader import (  # noqa: E402
    AssemblyStringScanner,
    DEFAULT_GAME_DATA_DIR,
    GameAssetContext,
    ILStringHit,
    parse_yarn_program_commands,
)

DEFAULT_OUT_DIR = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "extracted"))

I2_TERM_TYPE_NAMES = {
    0: "Text",
    1: "Font",
    2: "Texture",
    3: "AudioClip",
    4: "GameObject",
    5: "Sprite",
    6: "Material",
    7: "Child",
    8: "Mesh",
    9: "TextMeshPFont",
    10: "Object",
}

# Rich-text & placeholder patterns
RICH_TAG_RE = re.compile(
    r"</?(?:color|b|i|u|s|size|link|sprite|align|alpha|cspace|font|indent|"
    r"line-height|line-indent|lowercase|uppercase|smallcaps|margin|mark|mspace|"
    r"noparse|nobr|page|pos|rotate|space|style|sub|sup|voffset|width|material|"
    r"gradient|allcaps|#[0-9a-fA-F]{3,8})\b[^>]*>|"
    r"\[/?(?:color(?:=[^\]]+)?|i2nt)\]",
    re.IGNORECASE,
)
PLACEHOLDER_RE = re.compile(
    r"\[(?:adminname|date|futuredate|username|name|playername|party|watermelon|alien|i2s_[^\]]+)\]|"
    r"\{[a-zA-Z0-9_]+(?::[^}]+)?\}|"
    r"\{\$[a-zA-Z0-9_]+\}|"
    r"%[sdif]",
    re.IGNORECASE,
)
CJK_RE = re.compile(r"[\u4e00-\u9fff]")
LETTER_RE = re.compile(r"[A-Za-z]")
WORD_RE = re.compile(r"[A-Za-z0-9]+(?:['’\-][A-Za-z0-9]+)*")

PURE_URL_RE = re.compile(
    r"^(?:https?://|www\.)\S+$|"
    r"^[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*\.(?:com|net|org|edu|gov|cn|io|co|tv|me|gg|us|uk)(?:/[^\s]*)?$",
    re.IGNORECASE,
)
PURE_FILENAME_RE = re.compile(
    r"^[A-Za-z0-9_\-\s]+\.(?:txt|png|jpg|jpeg|gif|pdf|mp3|mp4|wav|doc|docx|zip|exe)$",
    re.IGNORECASE,
)
PURE_EMAIL_RE = re.compile(r"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$")
LINK_TAG_ID_RE = re.compile(r'<link=(?:"([^"]+)"|\'([^\']+)\'|([^\s>]+))>', re.IGNORECASE)

# Engine URP Debug UI prefabs inside resources.assets (never player-visible in gameplay)
ENGINE_DEBUG_UI_PREFIXES = (
    "DebugUI",
    "Debug Canvas",
    "Foldout",
    "Panel",
)


def strip_invisible(s: str) -> str:
    return s.replace("\u200b", "").replace("\ufeff", "").replace("\u00a0", " ").strip()


def strip_rich_tags(s: str) -> str:
    return RICH_TAG_RE.sub("", s)


def extract_rich_tags(s: str) -> List[str]:
    return RICH_TAG_RE.findall(s)


def extract_placeholders(s: str) -> List[str]:
    return PLACEHOLDER_RE.findall(s)


def extract_link_ids(s: str) -> List[str]:
    out: List[str] = []
    for m in LINK_TAG_ID_RE.finditer(s):
        val = m.group(1) or m.group(2) or m.group(3)
        if val:
            out.append(val)
    return out


def has_cjk(s: str) -> bool:
    return bool(CJK_RE.search(s))


def count_words(s: str) -> int:
    plain = strip_rich_tags(s)
    return len(WORD_RE.findall(plain))


def count_plain_chars(s: str) -> int:
    return len(strip_rich_tags(s).strip())


def is_non_translatable_literal(text: str) -> Optional[str]:
    """Return a skip reason if text needs no translation, else None."""
    cleaned = strip_invisible(text)
    if not cleaned:
        return "empty_or_whitespace"
    plain = strip_invisible(strip_rich_tags(cleaned))
    if not plain:
        return "tags_only"
    # Remove placeholders and check if any English letters remain
    without_ph = PLACEHOLDER_RE.sub("", plain).strip()
    if not LETTER_RE.search(without_ph):
        return "no_english_letters"
    if PURE_EMAIL_RE.match(plain):
        return "pure_email"
    if PURE_URL_RE.match(plain):
        return "pure_url"
    if PURE_FILENAME_RE.match(plain):
        return "pure_filename"
    # Single-letter UI markers like "X", "v", "x"
    if len(plain) == 1 and plain in ("x", "X", "v", "V", "i", "I"):
        return "single_symbol_char"
    return None


def write_json(path: str, data: Any) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)


# ---------------------------------------------------------------------------
# 1. I2Languages
# ---------------------------------------------------------------------------

def extract_i2_languages(ctx: GameAssetContext) -> Tuple[Dict[str, Any], Set[str]]:
    objs = ctx.get_objs("Assembly-CSharp", "I2.Loc", "LanguageSourceAsset")
    if not objs:
        raise RuntimeError("I2.Loc.LanguageSourceAsset not found in assets")

    obj = objs[0]
    tree = ctx.read_mb(obj, "Assembly-CSharp", "I2.Loc.LanguageSourceAsset")
    src = tree["mSource"]
    languages = [
        {"index": i, "name": lang.get("Name", ""), "code": lang.get("Code", "")}
        for i, lang in enumerate(src.get("mLanguages", []))
    ]

    terms_out: List[Dict[str, Any]] = []
    text_term_keys: Set[str] = set()
    needs_translation_count = 0
    existing_zh_real_count = 0
    existing_zh_placeholder_count = 0

    for idx, term_data in enumerate(src.get("mTerms", [])):
        term_name = term_data.get("Term", "")
        term_type_id = int(term_data.get("TermType", 0))
        term_type = I2_TERM_TYPE_NAMES.get(term_type_id, f"Unknown({term_type_id})")
        langs = term_data.get("Languages", []) or []
        en_raw = langs[0] if len(langs) > 0 else ""
        zh_raw = langs[1] if len(langs) > 1 else ""
        desc_raw = langs[2] if len(langs) > 2 else ""
        description = term_data.get("Description", "") or desc_raw

        effective_en = en_raw if strip_invisible(en_raw) else (term_name if term_type_id == 0 else "")
        zh_is_placeholder = term_type_id == 0 and zh_raw.strip() == "你好"
        skip_reason = is_non_translatable_literal(effective_en) if term_type_id == 0 else f"non_text_type:{term_type}"
        needs_translation = term_type_id == 0 and skip_reason is None

        if term_type_id == 0:
            text_term_keys.add(term_name)
            if needs_translation:
                needs_translation_count += 1
            if zh_raw.strip():
                if zh_is_placeholder:
                    existing_zh_placeholder_count += 1
                else:
                    existing_zh_real_count += 1

        terms_out.append(
            {
                "index": idx,
                "term": term_name,
                "term_type_id": term_type_id,
                "term_type": term_type,
                "en": en_raw,
                "zh_existing": zh_raw,
                "zh_is_placeholder": zh_is_placeholder,
                "description": description,
                "effective_en": effective_en,
                "needs_translation": needs_translation,
                "skip_reason": skip_reason,
                "rich_tags": extract_rich_tags(effective_en),
                "placeholders": extract_placeholders(effective_en),
                "link_ids": extract_link_ids(effective_en),
                "word_count": count_words(effective_en) if needs_translation else 0,
                "char_count": count_plain_chars(effective_en) if needs_translation else 0,
            }
        )

    payload = {
        "meta": {
            "source_file": os.path.basename(obj.assets_file.name),
            "path_id": obj.path_id,
            "languages": languages,
        },
        "stats": {
            "total_terms": len(terms_out),
            "text_terms": len(text_term_keys),
            "non_text_terms": len(terms_out) - len(text_term_keys),
            "needs_translation": needs_translation_count,
            "existing_zh_real": existing_zh_real_count,
            "existing_zh_placeholder": existing_zh_placeholder_count,
            "total_words": sum(t["word_count"] for t in terms_out),
            "total_chars": sum(t["char_count"] for t in terms_out),
        },
        "terms": terms_out,
    }
    return payload, text_term_keys


# ---------------------------------------------------------------------------
# 2. Yarn.Unity.Localization
# ---------------------------------------------------------------------------

def _unquote_yarn_arg(raw_cmd: str, prefix: str) -> str:
    arg = raw_cmd[len(prefix) :].strip()
    if len(arg) >= 2 and ((arg[0] == '"' and arg[-1] == '"') or (arg[0] == "'" and arg[-1] == "'")):
        arg = arg[1:-1]
    return arg


def extract_yarn_dialogues(ctx: GameAssetContext) -> Dict[str, Any]:
    loc_to_project: Dict[int, Dict[str, Any]] = {}
    projects_meta: List[Dict[str, Any]] = []
    hint_messages: List[Dict[str, Any]] = []
    answer_commands: List[Dict[str, Any]] = []

    for yp_obj in ctx.get_objs("YarnSpinner.Unity", "Yarn.Unity", "YarnProject"):
        tree = ctx.read_mb(yp_obj, "YarnSpinner.Unity", "Yarn.Unity.YarnProject")
        pname = tree.get("m_Name", f"YarnProject#{yp_obj.path_id}")
        refs = list(tree.get("localizations", []) or [])
        base_loc = tree.get("baseLocalization")
        if isinstance(base_loc, dict) and base_loc.get("m_PathID"):
            refs.append(base_loc)
        loc_pids = sorted({r["m_PathID"] for r in refs if isinstance(r, dict) and r.get("m_PathID")})
        for pid in loc_pids:
            loc_to_project[pid] = {
                "project": pname,
                "yarn_project_path_id": yp_obj.path_id,
            }

        # Parse compiledYarnProgram protobuf for RUN_COMMAND hints & answer keywords
        prog_bytes = bytes(tree.get("compiledYarnProgram", []) or [])
        for node_name, cmd_text in parse_yarn_program_commands(prog_bytes):
            if cmd_text.startswith("SetHintMessage"):
                msg = _unquote_yarn_arg(cmd_text, "SetHintMessage")
                hint_messages.append(
                    {
                        "project": pname,
                        "node": node_name,
                        "raw_command": cmd_text,
                        "en": msg,
                        "rich_tags": extract_rich_tags(msg),
                        "placeholders": extract_placeholders(msg),
                        "word_count": count_words(msg),
                        "char_count": count_plain_chars(msg),
                    }
                )
            elif cmd_text.startswith("SetCorrectAnswers"):
                csv_val = _unquote_yarn_arg(cmd_text, "SetCorrectAnswers")
                tokens = [x.strip() for x in csv_val.split(",") if x.strip()]
                answer_commands.append(
                    {
                        "project": pname,
                        "node": node_name,
                        "command": "SetCorrectAnswers",
                        "raw_arg": csv_val,
                        "keywords": tokens,
                    }
                )
            elif cmd_text.startswith("StripForCorrectAnswers"):
                csv_val = _unquote_yarn_arg(cmd_text, "StripForCorrectAnswers")
                tokens = [x.strip() for x in csv_val.split(",") if x.strip()]
                answer_commands.append(
                    {
                        "project": pname,
                        "node": node_name,
                        "command": "StripForCorrectAnswers",
                        "raw_arg": csv_val,
                        "keywords": tokens,
                    }
                )

        projects_meta.append(
            {
                "project": pname,
                "asset_file": os.path.basename(yp_obj.assets_file.name),
                "path_id": yp_obj.path_id,
                "localization_path_ids": loc_pids,
            }
        )

    # Deduplicate hint messages by exact text
    hint_dedup: Dict[str, Dict[str, Any]] = {}
    for hm in hint_messages:
        en = hm["en"]
        if en not in hint_dedup:
            hint_dedup[en] = {
                "id": "",
                "project": hm["project"],
                "nodes": [hm["node"]],
                "en": en,
                "rich_tags": hm["rich_tags"],
                "placeholders": hm["placeholders"],
                "word_count": hm["word_count"],
                "char_count": hm["char_count"],
            }
        elif hm["node"] not in hint_dedup[en]["nodes"]:
            hint_dedup[en]["nodes"].append(hm["node"])
    unique_hints = list(hint_dedup.values())
    for idx, uh in enumerate(unique_hints, 1):
        uh["id"] = f"yarn_hint_{idx:03d}"

    lines_out: List[Dict[str, Any]] = []
    per_project_counts: Counter = Counter()
    all_line_ids: List[str] = []

    for loc_obj in sorted(
        ctx.get_objs("YarnSpinner.Unity", "Yarn.Unity", "Localization"),
        key=lambda o: o.path_id,
    ):
        tree = ctx.read_mb(loc_obj, "YarnSpinner.Unity", "Yarn.Unity.Localization")
        pinfo = loc_to_project.get(loc_obj.path_id, {"project": tree.get("m_Name", "Unknown"), "yarn_project_path_id": 0})
        proj_name = pinfo["project"]
        loc_name = tree.get("m_Name", "")
        locale = tree.get("_LocaleCode", "")
        st = tree.get("_stringTable", {})
        keys = st.get("keys", []) or []
        vals = st.get("values", []) or []
        if len(keys) != len(vals):
            raise RuntimeError(f"Yarn Localization #{loc_obj.path_id} keys/values mismatch: {len(keys)} vs {len(vals)}")

        for idx, (line_id, text) in enumerate(zip(keys, vals)):
            all_line_ids.append(line_id)
            per_project_counts[proj_name] += 1
            skip_reason = is_non_translatable_literal(text)
            needs_translation = skip_reason is None
            lines_out.append(
                {
                    "project": proj_name,
                    "asset_file": os.path.basename(loc_obj.assets_file.name),
                    "localization_path_id": loc_obj.path_id,
                    "localization_name": loc_name,
                    "locale": locale,
                    "index": idx,
                    "line_id": line_id,
                    "en": text,
                    "needs_translation": needs_translation,
                    "skip_reason": skip_reason,
                    "rich_tags": extract_rich_tags(text),
                    "placeholders": extract_placeholders(text),
                    "link_ids": extract_link_ids(text),
                    "word_count": count_words(text) if needs_translation else 0,
                    "char_count": count_plain_chars(text) if needs_translation else 0,
                }
            )

    unique_en = {x["en"] for x in lines_out if x["needs_translation"]}
    return {
        "meta": {
            "projects": projects_meta,
            "all_line_ids_globally_unique": len(all_line_ids) == len(set(all_line_ids)),
            "note": (
                "hint_messages are extracted from compiledYarnProgram RUN_COMMAND(SetHintMessage) "
                "because they bypass Yarn.Unity.Localization string tables."
            ),
        },
        "stats": {
            "total_lines": len(lines_out),
            "unique_line_ids": len(set(all_line_ids)),
            "needs_translation": sum(1 for x in lines_out if x["needs_translation"]),
            "unique_en_texts": len(unique_en),
            "per_project": dict(per_project_counts),
            "bytecode_hint_messages_total": len(hint_messages),
            "bytecode_hint_messages_unique": len(unique_hints),
            "bytecode_answer_commands": len(answer_commands),
            "total_words": sum(x["word_count"] for x in lines_out) + sum(h["word_count"] for h in unique_hints),
            "total_chars": sum(x["char_count"] for x in lines_out) + sum(h["char_count"] for h in unique_hints),
        },
        "lines": lines_out,
        "hint_messages": unique_hints,
        "answer_commands": answer_commands,
    }


# ---------------------------------------------------------------------------
# 3. Scene TMP_Text & UI.Text (with I2.Loc.Localize cross-linking)
# ---------------------------------------------------------------------------

def extract_scene_tmp_texts(
    ctx: GameAssetContext,
    i2_text_terms: Set[str],
    protected_literals: Set[str],
) -> Dict[str, Any]:
    # Index all I2.Loc.Localize by (asset_basename, go_path_id)
    i2_by_go: Dict[Tuple[str, int], List[Dict[str, Any]]] = defaultdict(list)
    for loc_obj in ctx.get_objs("Assembly-CSharp", "I2.Loc", "Localize"):
        tree = ctx.read_mb(loc_obj, "Assembly-CSharp", "I2.Loc.Localize")
        go_pid = tree.get("m_GameObject", {}).get("m_PathID", 0)
        af_name = os.path.basename(loc_obj.assets_file.name)
        i2_by_go[(af_name, go_pid)].append(
            {
                "m_Enabled": int(tree.get("m_Enabled", 1)),
                "mTerm": tree.get("mTerm", "") or "",
                "mTermSecondary": tree.get("mTermSecondary", "") or "",
                "mLocalizeTargetName": tree.get("mLocalizeTargetName", "") or "",
            }
        )

    component_specs = [
        ("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", "m_text", "m_fontAsset"),
        ("Unity.TextMeshPro", "TMPro", "TextMeshPro", "m_text", "m_fontAsset"),
        ("UnityEngine.UI", "UnityEngine.UI", "Text", "m_Text", None),
    ]

    occurrences: List[Dict[str, Any]] = []
    stats_by_asset: Dict[str, Counter] = defaultdict(Counter)
    grouped_to_translate: Dict[str, List[Dict[str, Any]]] = defaultdict(list)
    protected_lower = {p.lower() for p in protected_literals if p.strip()}

    for asm, ns, cn, text_field, font_field in component_specs:
        full_cn = f"{ns}.{cn}" if ns else cn
        for obj in ctx.get_objs(asm, ns, cn):
            af = obj.assets_file
            af_name = os.path.basename(af.name)
            scene_name = ctx.asset_display_scene(af_name)
            tree = ctx.read_mb(obj, asm, full_cn)
            raw_text = tree.get(text_field, "") or ""
            go_pid = tree.get("m_GameObject", {}).get("m_PathID", 0)
            go_name, hier_path, go_active = ctx.get_go_info(af, go_pid)

            stats_by_asset[af_name]["total_components"] += 1
            if cn == "Text":
                stats_by_asset[af_name]["ui_text_total"] += 1
            else:
                stats_by_asset[af_name]["tmp_total"] += 1

            # Resolve font name
            font_name = ""
            if font_field:
                font_name = ctx.get_object_name_safe(af, tree.get(font_field))
            else:
                fdata = tree.get("m_FontData", {})
                if isinstance(fdata, dict):
                    font_name = ctx.get_object_name_safe(af, fdata.get("m_Font"))

            # Resolve I2.Loc.Localize on the same GameObject (RB-01: disabled Localize never runs OnLocalize)
            locs = i2_by_go.get((af_name, go_pid), [])
            has_i2 = len(locs) > 0
            enabled_locs = [loc for loc in locs if loc.get("m_Enabled", 1) != 0]
            has_enabled_i2 = len(enabled_locs) > 0
            primary_loc = enabled_locs[0] if enabled_locs else (locs[0] if locs else None)
            i2_term = primary_loc["mTerm"] if primary_loc else ""
            i2_term_sec = primary_loc["mTermSecondary"] if primary_loc else ""

            # Determine whether an ENABLED I2.Loc.Localize actually translates this text
            i2_effective_term = ""
            i2_disabled_effective_term = ""
            if has_i2:
                stats_by_asset[af_name]["with_i2_component"] += 1
                if not has_enabled_i2:
                    stats_by_asset[af_name]["with_disabled_i2_component"] += 1
                for loc in enabled_locs:
                    loc_term = loc["mTerm"]
                    if loc_term and loc_term in i2_text_terms:
                        i2_effective_term = loc_term
                        break
                    elif not loc_term and raw_text in i2_text_terms:
                        i2_effective_term = raw_text
                        break
                    elif not loc_term and raw_text.strip() in i2_text_terms:
                        i2_effective_term = raw_text.strip()
                        break
                if not i2_effective_term:
                    for loc in locs:
                        if loc.get("m_Enabled", 1) == 0:
                            loc_term = loc["mTerm"]
                            if loc_term and loc_term in i2_text_terms:
                                i2_disabled_effective_term = loc_term
                                break
                            elif not loc_term and raw_text in i2_text_terms:
                                i2_disabled_effective_term = raw_text
                                break
                            elif not loc_term and raw_text.strip() in i2_text_terms:
                                i2_disabled_effective_term = raw_text.strip()
                                break

            covered_by_i2 = bool(i2_effective_term)
            from_disabled_i2 = (not covered_by_i2) and bool(i2_disabled_effective_term)
            is_debug_ui = af_name == "resources.assets" and cn == "Text"

            if not strip_invisible(raw_text):
                stats_by_asset[af_name]["empty_text"] += 1
                continue

            stats_by_asset[af_name]["non_empty"] += 1
            skip_reason = is_non_translatable_literal(raw_text)
            plain_stripped = strip_invisible(strip_rich_tags(raw_text))

            if is_debug_ui:
                classification = "engine_debug_ui"
            elif covered_by_i2:
                classification = "covered_by_i2"
            elif skip_reason is not None:
                classification = "non_translatable"
            else:
                classification = "needs_translation"

            puzzle_clue_warning = (
                classification == "needs_translation"
                and plain_stripped.lower() in protected_lower
            )

            stats_by_asset[af_name][f"class_{classification}"] += 1
            if classification == "needs_translation" and from_disabled_i2:
                stats_by_asset[af_name]["disabled_i2_reclaimed"] += 1

            rec = {
                "asset_file": af_name,
                "scene": scene_name,
                "component_type": cn,
                "path_id": obj.path_id,
                "go_path_id": go_pid,
                "go_name": go_name,
                "hierarchy_path": hier_path,
                "go_active": go_active,
                "font_name": font_name,
                "text": raw_text,
                "has_i2_localize": has_i2,
                "i2_enabled": has_enabled_i2,
                "i2_term": i2_term,
                "i2_term_secondary": i2_term_sec,
                "i2_effective_term": i2_effective_term,
                "covered_by_i2": covered_by_i2,
                "from_disabled_i2": from_disabled_i2,
                "is_engine_debug_ui": is_debug_ui,
                "classification": classification,
                "puzzle_clue_warning": puzzle_clue_warning,
                "skip_reason": skip_reason,
                "rich_tags": extract_rich_tags(raw_text),
                "placeholders": extract_placeholders(raw_text),
                "link_ids": extract_link_ids(raw_text),
            }
            occurrences.append(rec)

            if classification == "needs_translation":
                grouped_to_translate[raw_text].append(
                    {
                        "asset_file": af_name,
                        "scene": scene_name,
                        "hierarchy_path": hier_path,
                        "path_id": obj.path_id,
                        "component_type": cn,
                        "font_name": font_name,
                        "has_i2_font_only": has_i2 and has_enabled_i2 and not covered_by_i2,
                        "from_disabled_i2": from_disabled_i2,
                        "puzzle_clue_warning": puzzle_clue_warning,
                    }
                )

    # Build deduplicated real to-translate list.
    # Sort texts that have non-disabled occurrences first by (-non_disabled_count, text)
    # so existing tmp_0001..tmp_1109 IDs (including glossary exclude_ids tmp_0839) remain
    # 100% deterministic and stable, followed by newly reclaimed disabled-I2 texts.
    def _to_translate_sort_key(kv: Tuple[str, List[Dict[str, Any]]]) -> Tuple[int, int, str]:
        text, locs_list = kv
        non_disabled_cnt = sum(1 for x in locs_list if not x.get("from_disabled_i2"))
        if non_disabled_cnt > 0:
            return (0, -non_disabled_cnt, text)
        return (1, -len(locs_list), text)

    to_translate: List[Dict[str, Any]] = []
    for idx, (text, locs_list) in enumerate(
        sorted(grouped_to_translate.items(), key=_to_translate_sort_key)
    ):
        scenes = sorted({x["scene"] for x in locs_list})
        plain_len = count_plain_chars(text)
        # Short / potentially ambiguous strings benefit from scenePaths scoping
        recommended_key_mode = "scene_path" if plain_len <= 12 and len(locs_list) <= 3 else "exact"
        to_translate.append(
            {
                "id": f"tmp_{idx + 1:04d}",
                "en": text,
                "occurrence_count": len(locs_list),
                "scenes": scenes,
                "recommended_key_mode": recommended_key_mode,
                "puzzle_clue_warning": any(x["puzzle_clue_warning"] for x in locs_list),
                "from_disabled_i2_only": all(x.get("from_disabled_i2") for x in locs_list),
                "rich_tags": extract_rich_tags(text),
                "placeholders": extract_placeholders(text),
                "link_ids": extract_link_ids(text),
                "word_count": count_words(text),
                "char_count": plain_len,
                "occurrences": locs_list,
            }
        )

    # Sort stats_by_asset nicely
    stats_asset_dict = {}
    for af_name in sorted(stats_by_asset.keys()):
        d = dict(stats_by_asset[af_name])
        d["scene"] = ctx.asset_display_scene(af_name)
        stats_asset_dict[af_name] = d

    return {
        "meta": {
            "scene_map": ctx.scene_names,
            "note": (
                "covered_by_i2 is true only when an ENABLED (m_Enabled != 0) I2.Loc.Localize resolves "
                "to a Text term present in I2Languages (excluding disabled Localize and font-only mTermSecondary attachments)."
            ),
        },
        "stats": {
            "total_non_empty_occurrences": len(occurrences),
            "covered_by_i2_occurrences": sum(1 for o in occurrences if o["classification"] == "covered_by_i2"),
            "engine_debug_ui_occurrences": sum(1 for o in occurrences if o["classification"] == "engine_debug_ui"),
            "non_translatable_occurrences": sum(1 for o in occurrences if o["classification"] == "non_translatable"),
            "protected_clue_occurrences": sum(1 for o in occurrences if o["classification"] == "protected_clue"),
            "needs_translation_occurrences": sum(1 for o in occurrences if o["classification"] == "needs_translation"),
            "needs_translation_unique": len(to_translate),
            "unique_words": sum(t["word_count"] for t in to_translate),
            "unique_chars": sum(t["char_count"] for t in to_translate),
            "by_asset_file": stats_asset_dict,
        },
        "to_translate": to_translate,
        "occurrences": occurrences,
    }


# ---------------------------------------------------------------------------
# 4. Custom Components & Protected Puzzle Data
# ---------------------------------------------------------------------------

# Hardcoded protected puzzle & routing literals verified in docs/reverse-findings.md
REVERSE_VERIFIED_PROTECTED_TEXTS = [
    "radiantlilyhan@gmail.com",
    "lilysworldxd",
    "20030325",
    "4242399559",
    "8058069860",
    "0140",
    "140",
    "cat",
    "Admin",
    "Password123",
    "user1",
    "user2",
    "user3",
    "Password1",
    "Password2",
    "Password3",
    "trash",
    "rubbish",
    "dumpster",
    "garbage",
    "help",
    "hopetherapycenter.com",
    "girlygames.com/dressup",
    "girlygames.com/dressupcomplete/id:6565",
    "404Tab",
    "New Tab",
    "history",
    "GalleryViewAddress",
    "galleryreturnaddress",
    "defaultgalleryreturnaddress",
    "PlayGameAddress",
    "FinishedGamePageAddress",
    "Blog",
    "lilypad89",
    "Simonb",
]


def collect_protected_puzzle_data(ctx: GameAssetContext, yarn_data: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
    """Extract all puzzle-critical credentials, emails, URLs, codes, and link IDs."""
    forgot_pw: List[Dict[str, Any]] = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "ForgotPasswordRadiant"):
        af = obj.assets_file
        t = ctx.read_mb(obj, "Assembly-CSharp", "ForgotPasswordRadiant")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        forgot_pw.append(
            {
                "scene": ctx.asset_display_scene(os.path.basename(af.name)),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "loginAcceptedAnswers": t.get("loginAcceptedAnswers", []),
                "securityAcceptedAnswers": t.get("securityAcceptedAnswers", []),
            }
        )

    universal_logins: List[Dict[str, Any]] = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "UniversalLogin"):
        af = obj.assets_file
        t = ctx.read_mb(obj, "Assembly-CSharp", "UniversalLogin")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        entries = []
        for item in t.get("loginList", []) or []:
            routes = []
            for r in item.get("credentialRoutes", []) or []:
                routes.append(
                    {
                        "usernames": r.get("usernames", []),
                        "passwords": r.get("passwords", []),
                        "targetAddress": r.get("targetAddress", ""),
                    }
                )
            ans_fields = []
            for afld in item.get("answerFields", []) or []:
                ans_fields.append(
                    {
                        "acceptedAnswers": afld.get("acceptedAnswers", []),
                    }
                )
            entries.append(
                {
                    "onlyUsePassword": bool(item.get("onlyUsePassword", 0)),
                    "correctUsername": item.get("correctUsername", ""),
                    "correctUsernames": item.get("correctUsernames", []),
                    "correctPassword": item.get("correctPassword", ""),
                    "correctPasswords": item.get("correctPasswords", []),
                    "pageAddress": item.get("pageAddress", ""),
                    "loginPageAddress": item.get("loginPageAddress", ""),
                    "lockedPageAddresses": item.get("lockedPageAddresses", []),
                    "credentialRoutes": routes,
                    "answerFields": ans_fields,
                }
            )
        universal_logins.append(
            {
                "scene": ctx.asset_display_scene(os.path.basename(af.name)),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "loginList": entries,
            }
        )

    passwords_simple: List[Dict[str, Any]] = []
    for cn, field_name in [
        ("PasswordEnter", "correctPassword"),
        ("FixedSequenceTMPInput", "target"),
        ("StartScreen", "rightPassword"),
        ("EmailKeywordError", "keyword"),
        ("PhoneDialer", "targetNumber"),
        ("SaveLoadNotesSystem", "initialNoteText"),
    ]:
        for obj in ctx.get_objs("Assembly-CSharp", "", cn):
            af = obj.assets_file
            t = ctx.read_mb(obj, "Assembly-CSharp", cn)
            val = t.get(field_name, "")
            if not val:
                continue
            _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
            passwords_simple.append(
                {
                    "component": cn,
                    "field": field_name,
                    "scene": ctx.asset_display_scene(os.path.basename(af.name)),
                    "path_id": obj.path_id,
                    "hierarchy_path": path,
                    "value": val,
                }
            )

    # URLs and linkIDs from Website / Webpage / AddressSystemHookup
    urls: Set[str] = set()
    link_ids: Set[str] = set()
    for obj in ctx.get_objs("Assembly-CSharp", "", "Webpage"):
        t = ctx.read_mb(obj, "Assembly-CSharp", "Webpage")
        for k in ("webAddress", "defaultPageAddress"):
            v = (t.get(k) or "").strip()
            if v:
                urls.add(v)
    for obj in ctx.get_objs("Assembly-CSharp", "", "Website"):
        t = ctx.read_mb(obj, "Assembly-CSharp", "Website")
        for p in (t.get("pages") or []) + (t.get("pagesList") or []):
            for a in p.get("pageAddresses", []) or []:
                if a.strip():
                    urls.add(a.strip())
            for bl in p.get("buttonLinks", []) or []:
                ta = (bl.get("targetAddress") or "").strip()
                if ta:
                    urls.add(ta)
    for obj in ctx.get_objs("Assembly-CSharp", "", "AddressSystemHookup"):
        t = ctx.read_mb(obj, "Assembly-CSharp", "AddressSystemHookup")
        for p in t.get("offsitePages", []) or []:
            for a in p.get("pageAddresses", []) or []:
                if a.strip():
                    urls.add(a.strip())
        for p in t.get("offsitePagesNew", []) or []:
            for a in p.get("pageAddresses", []) or []:
                if a.strip():
                    urls.add(a.strip())
            for lm in p.get("linkMappings", []) or []:
                lid = (lm.get("linkID") or "").strip()
                addr = (lm.get("address") or "").strip()
                if lid:
                    link_ids.add(lid)
                if addr:
                    urls.add(addr)

    # Flatten unique protected strings
    protected_keywords: Set[str] = set()
    for item in forgot_pw:
        protected_keywords.update(x for x in item["loginAcceptedAnswers"] if x.strip())
        protected_keywords.update(x for x in item["securityAcceptedAnswers"] if x.strip())
    for item in universal_logins:
        for ll in item["loginList"]:
            for k in ("correctUsername", "correctPassword"):
                if ll[k].strip():
                    protected_keywords.add(ll[k].strip())
            for k in ("correctUsernames", "correctPasswords"):
                protected_keywords.update(x.strip() for x in ll[k] if x.strip())
            for r in ll["credentialRoutes"]:
                protected_keywords.update(x.strip() for x in r["usernames"] if x.strip())
                protected_keywords.update(x.strip() for x in r["passwords"] if x.strip())
            for afld in ll["answerFields"]:
                protected_keywords.update(x.strip() for x in afld["acceptedAnswers"] if x.strip())
    for item in passwords_simple:
        if item["value"].strip():
            protected_keywords.add(item["value"].strip())
    protected_keywords.update(REVERSE_VERIFIED_PROTECTED_TEXTS)

    yarn_answer_keywords: Set[str] = set()
    if yarn_data:
        for ac in yarn_data.get("answer_commands", []) or []:
            for kw in ac.get("keywords", []) or []:
                if kw.strip():
                    yarn_answer_keywords.add(kw.strip())

    return {
        "forgot_password_radiant": forgot_pw,
        "universal_login": universal_logins,
        "simple_credentials_and_clues": passwords_simple,
        "reverse_verified_protected_texts": REVERSE_VERIFIED_PROTECTED_TEXTS,
        "yarn_answer_keywords": sorted(yarn_answer_keywords),
        "urls": sorted(urls),
        "link_ids": sorted(link_ids),
        "all_protected_keywords": sorted(protected_keywords),
    }


def extract_custom_components(ctx: GameAssetContext, protected_data: Dict[str, Any]) -> Dict[str, Any]:
    components: Dict[str, List[Dict[str, Any]]] = {}
    flat_items: List[Dict[str, Any]] = []

    def add_flat(bucket: str, comp: str, scene: str, path: str, field: str, en: str, extra: Optional[Dict[str, Any]] = None) -> None:
        if is_non_translatable_literal(en) is not None:
            return
        entry = {
            "pack_bucket": bucket,
            "component": comp,
            "scene": scene,
            "hierarchy_path": path,
            "field": field,
            "en": en,
            "rich_tags": extract_rich_tags(en),
            "placeholders": extract_placeholders(en),
            "word_count": count_words(en),
            "char_count": count_plain_chars(en),
        }
        if extra:
            entry.update(extra)
        flat_items.append(entry)

    # 1. VideoSubtitles
    vs_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "VideoSubtitles"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "VideoSubtitles")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        # Resolve VideoPlayer -> VideoClip name
        vp_obj = ctx.resolve_pptr(af, t.get("videoPlayer"))
        clip_name = ""
        if vp_obj is not None:
            try:
                vp_tree = vp_obj.read_typetree()
                clip_name = ctx.get_object_name_safe(vp_obj.assets_file, vp_tree.get("m_VideoClip"))
            except Exception:
                clip_name = ""
        subs_out = []
        for idx, sub in enumerate(t.get("subtitles", []) or []):
            en = sub.get("englishText", "") or ""
            zh = sub.get("chineseText", "") or ""
            subs_out.append(
                {
                    "index": idx,
                    "start_time": round(float(sub.get("startTime", 0.0)), 4),
                    "end_time": round(float(sub.get("endTime", 0.0)), 4),
                    "en": en,
                    "zh_existing": zh,
                }
            )
            add_flat("videoSubtitles", "VideoSubtitles", scene, path, f"subtitles[{idx}].englishText", en, {"clip_name": clip_name})
        vs_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "clip_name": clip_name,
                "subtitle_count": len(subs_out),
                "subtitles": subs_out,
            }
        )
    components["VideoSubtitles"] = vs_list

    # 2. QuizManager
    qm_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "QuizManager"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "QuizManager")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        qs = [q for q in (t.get("questions", []) or []) if strip_invisible(q)]
        for idx, q in enumerate(qs):
            add_flat("quizzes", "QuizManager", scene, path, f"questions[{idx}]", q)
        qm_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "questions": qs,
            }
        )
    components["QuizManager"] = qm_list

    # 3. SimpleQuizManager
    sqm_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "SimpleQuizManager"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "SimpleQuizManager")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        q_out = []
        for idx, q in enumerate(t.get("questions", []) or []):
            rec = {
                "index": idx,
                "questionText": q.get("questionText", "") or "",
                "yesLabel": q.get("yesLabel", "") or "",
                "maybeLabel": q.get("maybeLabel", "") or "",
                "noLabel": q.get("noLabel", "") or "",
            }
            q_out.append(rec)
            for fk in ("questionText", "yesLabel", "maybeLabel", "noLabel"):
                add_flat("quizzes", "SimpleQuizManager", scene, path, f"questions[{idx}].{fk}", rec[fk])
        sqm_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "questions": q_out,
            }
        )
    components["SimpleQuizManager"] = sqm_list

    # 4. NotepadTyper
    nt_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "NotepadTyper"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "NotepadTyper")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        single_msg = (t.get("_message") or {}).get("text", "") or ""
        multi_msgs = [(m.get("text", "") or "") for m in (t.get("_messages") or [])]
        if single_msg:
            add_flat("notepadAndTts", "NotepadTyper", scene, path, "_message.text", single_msg)
        for idx, m in enumerate(multi_msgs):
            add_flat("notepadAndTts", "NotepadTyper", scene, path, f"_messages[{idx}].text", m)
        nt_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "mode": t.get("_mode", 0),
                "localize": bool(t.get("_localize", 0)),
                "message": single_msg,
                "messages": multi_msgs,
            }
        )
    components["NotepadTyper"] = nt_list

    # 5. WindowsTTS (0 scene instances; kept explicitly for completeness)
    wtts_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "WindowsTTS"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "WindowsTTS")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        lines = [(ln.get("text", "") or "") for ln in (t.get("_lines") or [])]
        for idx, ln in enumerate(lines):
            add_flat("notepadAndTts", "WindowsTTS", scene, path, f"_lines[{idx}].text", ln)
        wtts_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "lines": lines})
    components["WindowsTTS"] = wtts_list

    # 6. EmailKeywordError
    eke_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "EmailKeywordError"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "EmailKeywordError")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        err_msg = t.get("errorMessage", "") or ""
        kw = t.get("keyword", "") or ""
        add_flat("emailErrors", "EmailKeywordError", scene, path, "errorMessage", err_msg, {"protected_keyword": kw})
        eke_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "errorMessage": err_msg,
                "keyword_protected": kw,
                "caseInsensitive": bool(t.get("caseInsensitive", 0)),
            }
        )
    components["EmailKeywordError"] = eke_list

    # 7. FlavorTextTrigger_UI (also resolve localizedTemplate TMP!)
    ft_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "FlavorTextTrigger_UI"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "FlavorTextTrigger_UI")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        fb = t.get("fallbackEnglish", "") or ""
        tmpl_obj = ctx.resolve_pptr(af, t.get("localizedTemplate"))
        tmpl_path = ""
        tmpl_text = ""
        if tmpl_obj is not None:
            try:
                tmpl_tree = ctx.read_mb(tmpl_obj, "Unity.TextMeshPro", "TMPro.TextMeshProUGUI")
                tmpl_text = tmpl_tree.get("m_text", "") or ""
                _, tmpl_path, _ = ctx.get_go_info(tmpl_obj.assets_file, tmpl_tree["m_GameObject"]["m_PathID"])
            except Exception:
                pass
        if fb:
            add_flat("flavorTexts", "FlavorTextTrigger_UI", scene, path, "fallbackEnglish", fb)
        if tmpl_text and tmpl_text != fb:
            add_flat("flavorTexts", "FlavorTextTrigger_UI", scene, path, "localizedTemplate.m_text", tmpl_text, {"template_path": tmpl_path})
        ft_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "fallbackEnglish": fb,
                "localizedTemplate_path": tmpl_path,
                "localizedTemplate_text": tmpl_text,
            }
        )
    components["FlavorTextTrigger_UI"] = ft_list

    # 8. ConsoleHackAnimationLocalized
    ch_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "ConsoleHackAnimationLocalized"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "ConsoleHackAnimationLocalized")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        pe = t.get("promptEnglish", "") or ""
        pc = t.get("promptChinese", "") or ""
        add_flat("consoleHack", "ConsoleHackAnimationLocalized", scene, path, "promptEnglish", pe, {"zh_existing": pc})
        ch_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "promptEnglish": pe,
                "promptChinese_existing": pc,
            }
        )
    components["ConsoleHackAnimationLocalized"] = ch_list

    # 9. ButtonTextChanger (cross-reference linked TMPs so nothing is missed)
    btc_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "ButtonTextChanger"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "ButtonTextChanger")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        linked: Dict[str, str] = {}
        for ref_key in ("titleText", "albumText", "durationText", "numText"):
            ref_obj = ctx.resolve_pptr(af, t.get(ref_key))
            if ref_obj is not None:
                try:
                    rt = ctx.read_mb(ref_obj, "Unity.TextMeshPro", "TMPro.TextMeshProUGUI")
                    linked[ref_key] = rt.get("m_text", "") or ""
                except Exception:
                    pass
        btc_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "linked_tmp_texts": linked,
                "note": "No serialized string fields; reads text from linked TMP components in scene_tmp_texts.json.",
            }
        )
    components["ButtonTextChanger"] = btc_list

    # 10. JournalController (multi-paragraph diary entries!)
    jc_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "JournalController"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "JournalController")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        msgs_out = []
        for idx, m in enumerate(t.get("messages", []) or []):
            mid = m.get("ID", "") or ""
            msg = m.get("message", "") or ""
            msgs_out.append(
                {
                    "index": idx,
                    "id": mid,
                    "en": msg,
                    "speed": float(m.get("speed", 0.0)),
                    "uses_typewriter": bool(m.get("usesTypewriter", 0)),
                }
            )
            add_flat("journal", "JournalController", scene, path, f"messages[{idx}].message", msg, {"entry_id": mid})
        jc_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "messages": msgs_out,
            }
        )
    components["JournalController"] = jc_list

    # 11. PhoneDialer (voicemailSubtitles)
    pd_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "PhoneDialer"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "PhoneDialer")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        subs_out = []
        for idx, s in enumerate(t.get("voicemailSubtitles", []) or []):
            en = s.get("text", "") or ""
            subs_out.append(
                {
                    "index": idx,
                    "start_time": round(float(s.get("startTime", 0.0)), 4),
                    "end_time": round(float(s.get("endTime", 0.0)), 4),
                    "en": en,
                }
            )
            add_flat("phoneDialer", "PhoneDialer", scene, path, f"voicemailSubtitles[{idx}].text", en)
        pd_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "targetNumber_protected": t.get("targetNumber", ""),
                "voicemailSubtitles": subs_out,
            }
        )
    components["PhoneDialer"] = pd_list

    # 12. SystemNotification
    sn_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "SystemNotification"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "SystemNotification")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        notifs_out = []
        for idx, n in enumerate(t.get("Notifications", []) or []):
            nid = n.get("ID", "") or ""
            title = n.get("Title", "") or ""
            msg = n.get("Message", "") or ""
            notifs_out.append({"index": idx, "id": nid, "title": title, "message": msg})
            if title:
                add_flat("notifications", "SystemNotification", scene, path, f"Notifications[{idx}].Title", title, {"entry_id": nid})
            if msg:
                add_flat("notifications", "SystemNotification", scene, path, f"Notifications[{idx}].Message", msg, {"entry_id": nid})
        sn_list.append(
            {
                "scene": scene,
                "asset_file": os.path.basename(af.name),
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "notifications": notifs_out,
            }
        )
    components["SystemNotification"] = sn_list

    # 13. Additional UI/Misc components: Calculator, SpeakerDatabase, VoicePlayIris, WifiTray, TaskBar, TabManager, TMP_Dropdown, CyberPhynixAudioSystem
    calc_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "Calculator"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "Calculator")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        oe, oc = t.get("ohioEnglish", "") or "", t.get("ohioChinese", "") or ""
        add_flat("uiMisc", "Calculator", scene, path, "ohioEnglish", oe, {"zh_existing": oc})
        calc_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "ohioEnglish": oe, "ohioChinese_existing": oc})
    components["Calculator"] = calc_list

    sp_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "SpeakerDatabase"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "SpeakerDatabase")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        profs = [{"speakerID": p.get("speakerID", ""), "displayName": p.get("displayName", "")} for p in (t.get("profiles") or [])]
        for idx, p in enumerate(profs):
            add_flat("uiMisc", "SpeakerDatabase", scene, path, f"profiles[{idx}].displayName", p["displayName"], {"speakerID": p["speakerID"]})
        sp_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "profiles": profs})
    components["SpeakerDatabase"] = sp_list

    vpi_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "VoicePlayIris"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "VoicePlayIris")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        titles = [x for x in (t.get("songTitles") or []) if strip_invisible(x)]
        for idx, st in enumerate(titles):
            add_flat("uiMisc", "VoicePlayIris", scene, path, f"songTitles[{idx}]", st)
        vpi_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "songTitles": titles})
    components["VoicePlayIris"] = vpi_list

    wifi_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "WifiTray"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "WifiTray")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        rec = {
            "scene": scene,
            "path_id": obj.path_id,
            "hierarchy_path": path,
            "hiddenNetworkName": t.get("hiddenNetworkName", ""),
            "decoyNetworks": t.get("decoyNetworks", []),
            "fallbackNetworkName": t.get("fallbackNetworkName", ""),
        }
        wifi_list.append(rec)
        if rec["fallbackNetworkName"]:
            add_flat("uiMisc", "WifiTray", scene, path, "fallbackNetworkName", rec["fallbackNetworkName"])
        for idx, d in enumerate(rec["decoyNetworks"]):
            add_flat("uiMisc", "WifiTray", scene, path, f"decoyNetworks[{idx}]", d)
    components["WifiTray"] = wifi_list

    tb_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "TaskBar"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "TaskBar")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        app_names = sorted({e.get("appName", "") for e in (t.get("entries") or []) if strip_invisible(e.get("appName", ""))})
        grp_names = sorted({g.get("displayName", "") for g in (t.get("groups") or []) if strip_invisible(g.get("displayName", ""))})
        for nm in app_names:
            # Skip internal Unity GO names ending with Parent
            if not nm.endswith("Parent"):
                add_flat("uiMisc", "TaskBar", scene, path, "entries[].appName", nm)
        for nm in grp_names:
            add_flat("uiMisc", "TaskBar", scene, path, "groups[].displayName", nm)
        tb_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "appNames": app_names, "groupDisplayNames": grp_names})
    components["TaskBar"] = tb_list

    tm_list = []
    for obj in ctx.get_objs("Assembly-CSharp", "", "TabManager"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Assembly-CSharp", "TabManager")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        start_tab = t.get("startTab", "") or ""
        page_names = sorted({p.get("pageName", "") for p in (t.get("listofTabs") or []) if strip_invisible(p.get("pageName", ""))})
        if start_tab:
            add_flat("uiMisc", "TabManager", scene, path, "UpdateTabName(startTab)", start_tab, {"display_hook_only": True})
        for pn in page_names:
            add_flat("uiMisc", "TabManager", scene, path, "UpdateTabName(pageName)", pn, {"display_hook_only": True})
        tm_list.append(
            {
                "scene": scene,
                "path_id": obj.path_id,
                "hierarchy_path": path,
                "startTab": start_tab,
                "tabPageNames": page_names,
                "note": "DO NOT mutate Tab.pageName/startTab; plugin must translate display title only via TabManager.UpdateTabName.",
            }
        )
    components["TabManager"] = tm_list

    dd_list = []
    for obj in ctx.get_objs("Unity.TextMeshPro", "TMPro", "TMP_Dropdown"):
        af = obj.assets_file
        scene = ctx.asset_display_scene(os.path.basename(af.name))
        t = ctx.read_mb(obj, "Unity.TextMeshPro", "TMPro.TMP_Dropdown")
        _, path, _ = ctx.get_go_info(af, t["m_GameObject"]["m_PathID"])
        opts = [o.get("m_Text", "") for o in ((t.get("m_Options") or {}).get("m_Options") or []) if strip_invisible(o.get("m_Text", ""))]
        for idx, opt in enumerate(opts):
            add_flat("uiMisc", "TMP_Dropdown", scene, path, f"m_Options[{idx}].m_Text", opt)
        dd_list.append({"scene": scene, "path_id": obj.path_id, "hierarchy_path": path, "options": opts})
    components["TMP_Dropdown"] = dd_list

    # Deduplicate flat translatable items by (pack_bucket, en)
    dedup_map: Dict[Tuple[str, str], Dict[str, Any]] = {}
    for item in flat_items:
        key = (item["pack_bucket"], item["en"])
        if key not in dedup_map:
            dedup_map[key] = {
                "id": "",
                "pack_bucket": item["pack_bucket"],
                "en": item["en"],
                "components": [item["component"]],
                "scenes": [item["scene"]],
                "occurrence_count": 1,
                "rich_tags": item["rich_tags"],
                "placeholders": item["placeholders"],
                "word_count": item["word_count"],
                "char_count": item["char_count"],
                "sample_locations": [{"scene": item["scene"], "component": item["component"], "path": item["hierarchy_path"], "field": item["field"]}],
            }
        else:
            rec = dedup_map[key]
            rec["occurrence_count"] += 1
            if item["component"] not in rec["components"]:
                rec["components"].append(item["component"])
            if item["scene"] not in rec["scenes"]:
                rec["scenes"].append(item["scene"])
            if len(rec["sample_locations"]) < 5:
                rec["sample_locations"].append({"scene": item["scene"], "component": item["component"], "path": item["hierarchy_path"], "field": item["field"]})

    to_translate = list(dedup_map.values())
    to_translate.sort(key=lambda x: (x["pack_bucket"], x["components"][0], x["en"]))
    for idx, rec in enumerate(to_translate, 1):
        rec["id"] = f"comp_{idx:04d}"

    bucket_counts = Counter(x["pack_bucket"] for x in to_translate)

    return {
        "meta": {
            "component_types_scanned": list(components.keys()),
        },
        "stats": {
            "total_raw_text_items": len(flat_items),
            "unique_bucket_text_items": len(to_translate),
            "unique_en_texts": len({x["en"] for x in to_translate}),
            "per_pack_bucket_unique": dict(bucket_counts),
            "unique_words": sum(x["word_count"] for x in to_translate),
            "unique_chars": sum(x["char_count"] for x in to_translate),
            "protected_keywords_count": len(protected_data["all_protected_keywords"]),
            "protected_urls_count": len(protected_data["urls"]),
            "protected_link_ids_count": len(protected_data["link_ids"]),
        },
        "to_translate": to_translate,
        "components": components,
        "protected_puzzle_data": protected_data,
    }


# ---------------------------------------------------------------------------
# 5. Assembly-CSharp.dll Hardcoded Player-Visible Strings
# ---------------------------------------------------------------------------

# Excluded third-party / debug / editor namespaces & prefixes
DLL_EXCLUDED_PREFIXES = (
    "I2.Loc.",
    "ES3",
    "Limitless",
    "CyberPhynix.",
    "CodeAuditor.",
    "TMPro.Examples.",
    "DebugConsole",
    "DebugBroadcast",
    "LinkClickForensics",
    "ObjectDestructionDebugger",
)

# Known subtitle constructor targets in Assembly-CSharp.dll
SUBTITLE_CTOR_NAMES = {
    "SubtitleEntry::.ctor",
    "SubtitleEntries::.ctor",
    "SubtitleEntriesNew::.ctor",
    "SubtitleEntriesTwo::.ctor",
    "SubtitleEntriesIris::.ctor",
}

# Known UI text sink method calls
UI_TEXT_SINK_SUFFIXES = (
    "TMP_Text::set_text",
    "TextMeshProUGUI::set_text",
    "Text::set_text",
    "OptionData::.ctor",
    "<PopulateDropdown>g__Add|73_0",
)

# Debug/log/internal call sinks to reject
DEBUG_OR_INTERNAL_SINKS = (
    "UnityEngine.Debug::Log",
    "UnityEngine.Shader::Find",
    "UnityEngine.PlayerPrefs::",
    "PreferencesStore::",
    "ScareSafety::Fail",
    "ScareSafety::AbortAll",
    "Conditional::AddCondition",
    "Conditional::GetCondition",
    "Conditional::SetCondition",
    "UnityEngine.GameObject::Find",
    "UnityEngine.Resources::Load",
    "HexToColor",
)

# Curated player-visible hardcoded text classes (synced with docs/reverse-findings.md Section 4.2 & 4.3)
DEFAULT_PLAYER_VISIBLE_DLL_CLASSES: Dict[str, str] = {
    "AudioPlayer": "subtitleEntries",
    "MeditationPlayer": "subtitleEntries",
    "VoicePlay": "subtitleEntries",
    "VoicePlayIris": "subtitleEntries",
    "VoicePlayerThree": "subtitleEntries",
    "VoiceNotePlayer": "subtitleEntries",
    "ConsoleHackAnimationLocalized": "consoleHack",
    "ConsoleTransferInterrupted": "consoleHack",
    "RadiantPathSystemAwareness": "dllHardcoded",
    "ObjectiveManager": "dllHardcoded",
    "ShooterScoreManager": "dllHardcoded",
    "DisplayDate": "dllHardcoded",
    "DisplayAdminNameInText": "dllHardcoded",
    "SecretChatMemberUpdater": "dllHardcoded",
    "SimpleVideoPlayerUI": "uiMisc",
    "SimpleVideoPlayerUIScrubFix": "uiMisc",
    "AspectRatioEnforcer": "uiMisc",
    "NotepadTyper": "notepadAndTts",
    "WindowsTTS": "notepadAndTts",
    "PhoneDialer": "phoneDialer",
    "QuizManager": "quizzes",
    "SimpleQuizManager": "quizzes",
    "FriendshipTest": "quizzes",
    "EmailKeywordError": "emailErrors",
    "SystemNotification": "notifications",
    "WifiTray": "uiMisc",
    "Calculator": "uiMisc",
}

# Technical/non-player string patterns inside otherwise player-visible classes
DLL_NOISE_PATTERNS = [
    re.compile(r"^\[[A-Za-z0-9_ :/-]+\]"),  # [AudioPlayer], [WindowsTTS], [QuizManager], etc. (note: keep [Lily]/[Iris]/[+]/[Transfer]/[Error]!)
    re.compile(r"^\$[a-zA-Z]"),  # PowerShell variables
    re.compile(r"^(?:Add-Type|using System|public class |Start-Sleep|Wait-Process|try \{|\}\s*'@)"),
    re.compile(r"\.exe$|\.txt$|\.png$|\.jpg$|\.es3$|\.pdf$", re.IGNORECASE),
    re.compile(r"^[0-9a-fA-F]{6}$"),  # hex color codes
    re.compile(r"^\{0[^}]*\}(?::\{1[^}]*\})*$"),  # format-only strings like {0:0}:{1:00}
    re.compile(r"^(?:HH:mm|MMMM d, yyyy|MM/dd/yyyy|h:mm:ss tt|0\.0)$"),
    re.compile(r"^(?:Master|Music|SFX|Chinese|中文|English|true|false|RichEdit|Edit|Members)$"),
    re.compile(r"^(?:RenderResolution|WifiTray_StreamerMode|QuizStarted|QuizCompleted|QuizQuestionIndex|QuizAnswers)$"),
    re.compile(r"^(?:PlayButton is not|Volume Slider is not|AudioSource is not|Progress Bar is not|Invalid hex color|Song button clicked|Volume Changed to|Iris Local Volume|Audio is now |PowerShell failed|Master timeout|Sequence exceeded|Notepad window|RichEdit control|temp file failed|notepad launch failed|typing failed|Speak failed|Launch failed|Haunt launch failed|Stopped via|ConditionalModifier component|No questions assigned|Shader not found|Material not created)"),
    re.compile(r"^(?:SecretChatVariant|AspectRatio_BackgroundCamera|WifiRow_|type_|scare_|read_|connect --remote=|upload --source=| --target=|\" --destination=|:/lily_backup)"),
]

# Explicit whitelist prefixes that look like [Tag] but ARE genuine player-visible dialogue/console text!
PLAYER_BRACKET_WHITELIST = (
    "[Lily]",
    "[Iris]",
    "[+]",
    "[Transfer]",
    "[Error]",
    "[错误]",
)


def is_dll_noise(value: str, root_class: str, declaring_type: str, method_name: str, calls: List[str]) -> bool:
    s = value.strip()
    if not s:
        return True
    # Drop CJK-only strings from English source list (handled separately as zh_existing)
    if has_cjk(s):
        return True
    if is_non_translatable_literal(s) is not None:
        return True
    # Drop direct Debug.Log / internal calls (only when the immediate call is a debug/internal sink)
    if calls:
        first_call = calls[0]
        if any(bad in first_call for bad in DEBUG_OR_INTERNAL_SINKS):
            return True
    # Drop PowerShell & Win32 helper methods & coroutine state machines in WindowsTTS / NotepadTyper
    if root_class in ("WindowsTTS", "NotepadTyper"):
        # Only actual player-facing strings are in .ctor (ScareMessage / VoiceLine defaults)
        if method_name != ".ctor":
            return True
    # Drop debug/log methods on audio/quiz/notification players
    if method_name in (
        "OnSongButtonClicked",
        "OnVolumeSliderValueChanged",
        "TogglePlayPause",
        "UpdateSubtitles",
        "LoadSubtitlesForCurrentClip",
        "LoadSongByIndex",
        "HexToColor",
        "Setup_CreateQuizConditions",
        "TryResumeFromSave",
        "OnDisable",
        "OnEnable",
        "Apply",
        "EnsureBackgroundCamera",
        "ResolveStartupResolution",
        "SetRenderResolution",
        "HandleKeyboardInput",
        "PlayNotificationByID",
        "Awake",
    ) and not (root_class == "VoiceNotePlayer" and method_name == "Awake"):
        return True
    # Calculator.OnEqualsPressed: keep only player-visible "Error"
    if root_class == "Calculator" and method_name == "OnEqualsPressed" and s != "Error":
        return True
    # ObjectiveManager: only keep ShowGunOverlay/ReshowGunOverlayFromSave caption
    if root_class == "ObjectiveManager" and method_name not in ("ShowGunOverlay", "ReshowGunOverlayFromSave"):
        return True
    # Allow explicit player bracket prefixes before noise regex check
    if any(s.startswith(pfx) for pfx in PLAYER_BRACKET_WHITELIST):
        return False
    for pat in DLL_NOISE_PATTERNS:
        if pat.search(s):
            return True
    # Filter obvious developer log fragments or CLI flags
    if s.startswith(" | ") or s.startswith("--target=") or s.endswith(" is not assigned.") or "not assigned in the Inspector" in s:
        return True
    if root_class in ("ConsoleHackAnimationLocalized", "ConsoleTransferInterrupted") and s in ("radiantpath-server.net", "radiantpath-server.cn", "C:\\Users\\Lily\\"):
        return True
    if root_class == "AspectRatioEnforcer" and s in ("1800p", "1440p", "1080p", "900p", "720p", "{0}p"):
        return True  # pure resolution format strings without translatable English words
    return False


def extract_dll_hardcoded(
    ctx: GameAssetContext,
    extra_classes: Optional[Dict[str, str]] = None,
) -> Dict[str, Any]:
    dll_path = os.path.join(ctx.managed_dir, "Assembly-CSharp.dll")
    scanner = AssemblyStringScanner(dll_path)

    target_classes = dict(DEFAULT_PLAYER_VISIBLE_DLL_CLASSES)
    if extra_classes:
        target_classes.update(extra_classes)

    all_hits = scanner.scan_all()
    entries: List[Dict[str, Any]] = []
    auto_discovered_sinks: List[Dict[str, Any]] = []

    # Group hits per (declaring_type, method_name) so we can pair SubtitleEntry english + chinese args!
    by_method: Dict[Tuple[str, str], List[ILStringHit]] = defaultdict(list)
    for h in all_hits:
        if any(h.root_class.startswith(p) for p in DLL_EXCLUDED_PREFIXES):
            continue
        by_method[(h.declaring_type, h.method_name)].append(h)

    seen_keys: Set[Tuple[str, str, str]] = set()

    for (decl_type, mname), hits in sorted(by_method.items()):
        root_cls = decl_type.split("+")[0]
        is_curated = root_cls in target_classes

        for idx, h in enumerate(hits):
            calls = h.next_calls
            is_sub_ctor = any(c in SUBTITLE_CTOR_NAMES for c in calls[:2])
            is_ui_sink = any(any(c.endswith(suf) for suf in UI_TEXT_SINK_SUFFIXES) for c in calls[:2])

            # Check if this hit belongs to a curated class OR directly feeds a known UI/subtitle sink
            if not is_curated and not is_sub_ctor and not is_ui_sink:
                continue

            # Filter noise
            if is_dll_noise(h.value, root_cls, decl_type, mname, calls):
                continue

            # For DisplayDate.Start, keep only the email header template fragments, skip "Stephen" / "gmail.com"
            if root_cls == "DisplayDate" and h.value in ("Stephen", "gmail.com"):
                continue
            # For WifiTray, skip hiddenNetworkName 'StephenWifi' and technical SSIDs
            if root_cls == "WifiTray" and h.value in ("StephenWifi",):
                continue
            # For PhoneDialer, skip default phone number
            if root_cls == "PhoneDialer" and h.value.isdigit():
                continue

            # Look ahead 1 hit in SubtitleEntry ctors for stub Chinese text (e.g. '这里记')
            zh_existing = ""
            if is_sub_ctor and idx + 1 < len(hits) and has_cjk(hits[idx + 1].value):
                zh_existing = hits[idx + 1].value

            # Pair ConsoleHackAnimationLocalized / ConsoleTransferInterrupted existing Chinese if present
            if root_cls in ("ConsoleHackAnimationLocalized", "ConsoleTransferInterrupted"):
                # Note: their C# code already has a parallel Chinese branch, captured for reference
                pass

            bucket = target_classes.get(root_cls, "subtitleEntries" if is_sub_ctor else "dllHardcoded")
            member_key = h.stored_field.split("::")[-1] if h.stored_field else mname
            dedup_key = (root_cls, member_key, h.value)
            if dedup_key in seen_keys:
                continue
            seen_keys.add(dedup_key)

            rec = {
                "id": "",
                "pack_bucket": bucket,
                "root_class": root_cls,
                "declaring_type": decl_type,
                "method": mname,
                "member_key": f"{root_cls}.{member_key}",
                "il_offset": h.il_offset,
                "en": h.value,
                "zh_existing": zh_existing,
                "sink_calls": calls[:2],
                "stored_field": h.stored_field,
                "source_mode": "curated" if is_curated else "auto_sink",
                "rich_tags": extract_rich_tags(h.value),
                "placeholders": extract_placeholders(h.value),
                "word_count": count_words(h.value),
                "char_count": count_plain_chars(h.value),
            }
            entries.append(rec)
            if not is_curated:
                auto_discovered_sinks.append({"root_class": root_cls, "method": mname, "en": h.value, "calls": calls[:2]})

    # Special check for VoiceNotePlayer '*gibberish*' or last SubtitleEntry whose next call is array/List.Add
    # (already caught because VoiceNotePlayer is in curated classes!)
    entries.sort(key=lambda x: (x["pack_bucket"], x["root_class"], x["declaring_type"], x["il_offset"]))
    for idx, rec in enumerate(entries, 1):
        rec["id"] = f"dll_{idx:04d}"

    per_class = Counter(x["root_class"] for x in entries)
    per_bucket = Counter(x["pack_bucket"] for x in entries)
    unique_en = {x["en"] for x in entries}

    return {
        "meta": {
            "assembly": "Assembly-CSharp.dll",
            "curated_classes": sorted(target_classes.keys()),
            "auto_discovered_outside_curated": auto_discovered_sinks,
        },
        "stats": {
            "total_entries": len(entries),
            "unique_en_texts": len(unique_en),
            "per_class": dict(per_class),
            "per_pack_bucket": dict(per_bucket),
            "total_words": sum(x["word_count"] for x in entries),
            "total_chars": sum(x["char_count"] for x in entries),
        },
        "entries": entries,
    }


# ---------------------------------------------------------------------------
# 6. Summary Rollup
# ---------------------------------------------------------------------------

def build_summary(
    i2_data: Dict[str, Any],
    yarn_data: Dict[str, Any],
    tmp_data: Dict[str, Any],
    comp_data: Dict[str, Any],
    dll_data: Dict[str, Any],
) -> Dict[str, Any]:
    i2_en = {t["effective_en"] for t in i2_data["terms"] if t["needs_translation"]}
    yarn_en = {ln["en"] for ln in yarn_data["lines"] if ln["needs_translation"]} | {
        h["en"] for h in yarn_data.get("hint_messages", [])
    }
    tmp_en = {t["en"] for t in tmp_data["to_translate"]}
    comp_en = {t["en"] for t in comp_data["to_translate"]}
    dll_en = {e["en"] for e in dll_data["entries"]}

    all_unique_en = i2_en | yarn_en | tmp_en | comp_en | dll_en

    return {
        "generated_at": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "game_title": "lily's world XD",
        "unity_version": "2022.3.62f2",
        "modules": {
            "i2_languages": {
                "raw_total_terms": i2_data["stats"]["total_terms"],
                "text_terms": i2_data["stats"]["text_terms"],
                "needs_translation": i2_data["stats"]["needs_translation"],
                "unique_en": len(i2_en),
                "words": i2_data["stats"]["total_words"],
                "chars": i2_data["stats"]["total_chars"],
            },
            "yarn_dialogues": {
                "raw_total_lines": yarn_data["stats"]["total_lines"],
                "needs_translation": yarn_data["stats"]["needs_translation"],
                "bytecode_hint_messages_unique": yarn_data["stats"]["bytecode_hint_messages_unique"],
                "unique_en": len(yarn_en),
                "per_project": yarn_data["stats"]["per_project"],
                "words": yarn_data["stats"]["total_words"],
                "chars": yarn_data["stats"]["total_chars"],
            },
            "scene_tmp_texts": {
                "raw_non_empty_occurrences": tmp_data["stats"]["total_non_empty_occurrences"],
                "covered_by_i2_occurrences": tmp_data["stats"]["covered_by_i2_occurrences"],
                "engine_debug_ui_occurrences": tmp_data["stats"]["engine_debug_ui_occurrences"],
                "needs_translation_occurrences": tmp_data["stats"]["needs_translation_occurrences"],
                "unique_en": len(tmp_en),
                "words": tmp_data["stats"]["unique_words"],
                "chars": tmp_data["stats"]["unique_chars"],
            },
            "custom_components": {
                "raw_text_items": comp_data["stats"]["total_raw_text_items"],
                "unique_bucket_items": comp_data["stats"]["unique_bucket_text_items"],
                "unique_en": len(comp_en),
                "per_pack_bucket": comp_data["stats"]["per_pack_bucket_unique"],
                "words": comp_data["stats"]["unique_words"],
                "chars": comp_data["stats"]["unique_chars"],
            },
            "dll_hardcoded": {
                "total_entries": dll_data["stats"]["total_entries"],
                "unique_en": len(dll_en),
                "per_class": dll_data["stats"]["per_class"],
                "words": dll_data["stats"]["total_words"],
                "chars": dll_data["stats"]["total_chars"],
            },
        },
        "totals": {
            "sum_of_module_translatable_entries": (
                i2_data["stats"]["needs_translation"]
                + yarn_data["stats"]["needs_translation"]
                + yarn_data["stats"]["bytecode_hint_messages_unique"]
                + tmp_data["stats"]["needs_translation_unique"]
                + comp_data["stats"]["unique_bucket_text_items"]
                + dll_data["stats"]["total_entries"]
            ),
            "cross_module_unique_en": len(all_unique_en),
            "cross_module_unique_words": sum(count_words(s) for s in all_unique_en),
            "cross_module_unique_chars": sum(count_plain_chars(s) for s in all_unique_en),
            "protected_keywords_count": comp_data["stats"]["protected_keywords_count"],
            "protected_urls_count": comp_data["stats"]["protected_urls_count"],
            "protected_link_ids_count": comp_data["stats"]["protected_link_ids_count"],
        },
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Extract all localization texts from Lily's World XD assets & DLL.")
    parser.add_argument("--game-data", default=DEFAULT_GAME_DATA_DIR, help="Path to lily's world XD_Data directory (read-only)")
    parser.add_argument("--out-dir", default=DEFAULT_OUT_DIR, help="Output directory for extracted JSON files")
    parser.add_argument("--extra-dll-classes", default=None, help="Optional JSON file mapping extra DLL root class -> pack bucket")
    args = parser.parse_args()

    extra_classes = None
    if args.extra_dll_classes:
        with open(args.extra_dll_classes, "r", encoding="utf-8") as f:
            extra_classes = json.load(f)

    print(f"[extract_all] Loading Unity assets (read-only) from: {args.game_data}")
    ctx = GameAssetContext(args.game_data)
    print(f"[extract_all] Loaded {len(ctx.loaded_files)} asset files; scenes={ctx.scene_names}")

    print("[extract_all] 1/5 Extracting I2Languages...")
    i2_data, i2_text_terms = extract_i2_languages(ctx)
    write_json(os.path.join(args.out_dir, "i2_languages.json"), i2_data)

    print("[extract_all] 2/5 Extracting Yarn.Unity.Localization...")
    yarn_data = extract_yarn_dialogues(ctx)
    write_json(os.path.join(args.out_dir, "yarn_dialogues.json"), yarn_data)

    print("[extract_all] 3/5 Collecting protected puzzle data & Custom Components...")
    protected_data = collect_protected_puzzle_data(ctx, yarn_data=yarn_data)
    comp_data = extract_custom_components(ctx, protected_data)
    write_json(os.path.join(args.out_dir, "custom_components.json"), comp_data)

    print("[extract_all] 4/5 Extracting Scene TMP_Text & UI.Text...")
    protected_literals = set(protected_data["all_protected_keywords"])
    tmp_data = extract_scene_tmp_texts(ctx, i2_text_terms, protected_literals)
    write_json(os.path.join(args.out_dir, "scene_tmp_texts.json"), tmp_data)

    print("[extract_all] 5/5 Extracting Assembly-CSharp.dll hardcoded strings...")
    dll_data = extract_dll_hardcoded(ctx, extra_classes=extra_classes)
    write_json(os.path.join(args.out_dir, "dll_hardcoded.json"), dll_data)

    summary = build_summary(i2_data, yarn_data, tmp_data, comp_data, dll_data)
    write_json(os.path.join(args.out_dir, "summary.json"), summary)

    print("\n=== Extraction Summary ===")
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
