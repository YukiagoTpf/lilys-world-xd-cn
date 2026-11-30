r"""Merge split scene_tmp translation parts and audit cross-module translation consistency.

Tasks:
  1. Losslessly merge data/translations/_parts/scene_tmp_part1.json + scene_tmp_part2.json
     into data/translations/scene_tmp_texts.json with strict verification against
     data/extracted/scene_tmp_texts.json.
  2. Scan all 5 translation modules (including by_scene_path and yarn_hints) to produce
     data/build/cross_module_diff.json listing all exact and normalized duplicate English
     texts that received differing Chinese translations across modules/entries.

Usage:
  tools\.venv\Scripts\python.exe tools\merge_and_audit.py --merge --audit
  tools\.venv\Scripts\python.exe tools\merge_and_audit.py --audit
"""
from __future__ import annotations

import argparse
import datetime
import json
import os
import re
from collections import Counter, defaultdict
from typing import Any, Dict, List, Set, Tuple

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT_DIR = os.path.abspath(os.path.join(TOOLS_DIR, ".."))
EXTRACTED_DIR = os.path.join(ROOT_DIR, "data", "extracted")
TRANSLATIONS_DIR = os.path.join(ROOT_DIR, "data", "translations")
PARTS_DIR = os.path.join(TRANSLATIONS_DIR, "_parts")
BUILD_DIR = os.path.join(ROOT_DIR, "data", "build")

WS_RE = re.compile(r"\s+")
TRAILING_PUNCT_EN = " \t\r\n.!?:;,"
TRAILING_PUNCT_ZH = " \t\r\n。！？：；，"


def normalize_en(s: str) -> str:
    """Normalize whitespace, line endings, curly quotes, and case for cross-module matching."""
    t = s.replace("\r\n", "\n").replace("\r", "\n")
    t = t.replace("\u2019", "'").replace("\u2018", "'").replace("\u201c", '"').replace("\u201d", '"')
    t = WS_RE.sub(" ", t).strip().lower()
    return t


def normalize_zh_punct(s: str) -> str:
    t = s.replace("\r\n", "\n").replace("\r", "\n")
    t = WS_RE.sub(" ", t).strip()
    return t.rstrip(TRAILING_PUNCT_ZH + TRAILING_PUNCT_EN)


def merge_scene_tmp_parts(
    extracted_dir: str = EXTRACTED_DIR,
    parts_dir: str = PARTS_DIR,
    out_path: str = os.path.join(TRANSLATIONS_DIR, "scene_tmp_texts.json"),
) -> Dict[str, Any]:
    part1_path = os.path.join(parts_dir, "scene_tmp_part1.json")
    part2_path = os.path.join(parts_dir, "scene_tmp_part2.json")
    ext_path = os.path.join(extracted_dir, "scene_tmp_texts.json")

    with open(part1_path, "r", encoding="utf-8") as f:
        p1 = json.load(f)
    with open(part2_path, "r", encoding="utf-8") as f:
        p2 = json.load(f)
    with open(ext_path, "r", encoding="utf-8") as f:
        ext = json.load(f)

    expected = ext["to_translate"]
    entries1 = p1.get("entries", [])
    entries2 = p2.get("entries", [])
    merged_entries = list(entries1) + list(entries2)

    if len(merged_entries) != len(expected):
        raise ValueError(
            f"Merged count mismatch: part1({len(entries1)}) + part2({len(entries2)}) = {len(merged_entries)}, expected {len(expected)}"
        )

    keep_orig_count = 0
    for idx, (got, exp) in enumerate(zip(merged_entries, expected)):
        if got.get("id") != exp.get("id"):
            raise ValueError(f"Index {idx} ID mismatch: got {got.get('id')!r}, expected {exp.get('id')!r}")
        if got.get("en") != exp.get("en"):
            raise ValueError(f"Index {idx} ({exp['id']}) en mismatch: got {got.get('en')!r}, expected {exp.get('en')!r}")
        if not isinstance(got.get("zh"), str) or not got["zh"].strip():
            raise ValueError(f"Index {idx} ({exp['id']}) has empty zh")
        if got.get("keep_original"):
            keep_orig_count += 1

    merged_sp: Dict[str, str] = {}
    for src_name, part in (("part1", p1), ("part2", p2)):
        sp = part.get("by_scene_path") or {}
        if not isinstance(sp, dict):
            raise ValueError(f"{src_name}.by_scene_path must be a dict")
        for k, v in sp.items():
            if k in merged_sp and merged_sp[k] != v:
                raise ValueError(f"Conflicting by_scene_path key {k!r} between parts")
            merged_sp[k] = v

    out_obj: Dict[str, Any] = {
        "entries": merged_entries,
        "by_scene_path": merged_sp,
    }
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out_obj, f, ensure_ascii=False, indent=2)

    return {
        "out_path": out_path,
        "part1_count": len(entries1),
        "part2_count": len(entries2),
        "merged_count": len(merged_entries),
        "expected_count": len(expected),
        "keep_original_count": keep_orig_count,
        "by_scene_path_count": len(merged_sp),
    }


def _collect_all_translation_records(
    extracted_dir: str,
    translations_dir: str,
) -> List[Dict[str, Any]]:
    records: List[Dict[str, Any]] = []

    # 1. i2_languages.json
    with open(os.path.join(extracted_dir, "i2_languages.json"), "r", encoding="utf-8") as f:
        i2_ext = {t["term"]: t["effective_en"] for t in json.load(f).get("terms", []) if t.get("needs_translation")}
    with open(os.path.join(translations_dir, "i2_languages.json"), "r", encoding="utf-8") as f:
        i2_tr = json.load(f)
    for item in i2_tr.get("entries", []):
        term = item.get("term", "")
        en = item.get("en") or i2_ext.get(term, term)
        records.append(
            {
                "module": "i2_languages",
                "entry_id": term,
                "en": en,
                "zh": item["zh"],
                "keep_original": bool(item.get("keep_original", False)),
                "is_scene_path_override": False,
            }
        )

    # 2. yarn_dialogues.json (lines + hint_messages)
    with open(os.path.join(translations_dir, "yarn_dialogues.json"), "r", encoding="utf-8") as f:
        yd_tr = json.load(f)
    for item in yd_tr.get("entries", []):
        records.append(
            {
                "module": "yarn_dialogues",
                "entry_id": item.get("line_id", ""),
                "project": item.get("project", ""),
                "en": item["en"],
                "zh": item["zh"],
                "keep_original": bool(item.get("keep_original", False)),
                "is_scene_path_override": False,
            }
        )
    hm_raw = yd_tr.get("hint_messages", [])
    if isinstance(hm_raw, list):
        for item in hm_raw:
            records.append(
                {
                    "module": "yarn_hints",
                    "entry_id": item.get("id", ""),
                    "project": item.get("project", ""),
                    "en": item["en"],
                    "zh": item["zh"],
                    "keep_original": bool(item.get("keep_original", False)),
                    "is_scene_path_override": False,
                }
            )

    # 3. scene_tmp_texts.json (entries + by_scene_path)
    with open(os.path.join(translations_dir, "scene_tmp_texts.json"), "r", encoding="utf-8") as f:
        tmp_tr = json.load(f)
    for item in tmp_tr.get("entries", []):
        records.append(
            {
                "module": "scene_tmp_texts",
                "entry_id": item.get("id", ""),
                "en": item["en"],
                "zh": item["zh"],
                "keep_original": bool(item.get("keep_original", False)),
                "is_scene_path_override": False,
            }
        )
    for sp_key, zh in (tmp_tr.get("by_scene_path") or {}).items():
        if "||" in sp_key:
            sp_loc, en_text = sp_key.split("||", 1)
            records.append(
                {
                    "module": "scene_tmp_texts.by_scene_path",
                    "entry_id": sp_loc,
                    "en": en_text,
                    "zh": zh,
                    "keep_original": False,
                    "is_scene_path_override": True,
                }
            )

    # 4. custom_components.json (entries + non-ChatKeyword buckets)
    with open(os.path.join(translations_dir, "custom_components.json"), "r", encoding="utf-8") as f:
        cc_tr = json.load(f)
    for item in cc_tr.get("entries", []):
        records.append(
            {
                "module": f"custom_components.{item.get('pack_bucket', 'unknown')}",
                "entry_id": item.get("id", ""),
                "en": item["en"],
                "zh": item["zh"],
                "keep_original": bool(item.get("keep_original", False)),
                "is_scene_path_override": False,
            }
        )
    for bname, bmap in (cc_tr.get("buckets") or {}).items():
        if not isinstance(bmap, dict):
            continue
        for k, zh in bmap.items():
            # Skip ChatKeyword||<en> CSV synonym lists (runtime keyword matching metadata, not display translations)
            if k.startswith("ChatKeyword||"):
                continue
            en_text = k.split("||", 1)[1] if "||" in k else k
            records.append(
                {
                    "module": f"custom_components.buckets.{bname}",
                    "entry_id": k,
                    "en": en_text,
                    "zh": zh,
                    "keep_original": False,
                    "is_scene_path_override": False,
                }
            )

    # 5. dll_hardcoded.json
    with open(os.path.join(translations_dir, "dll_hardcoded.json"), "r", encoding="utf-8") as f:
        dll_tr = json.load(f)
    for item in dll_tr.get("entries", []):
        records.append(
            {
                "module": f"dll_hardcoded.{item.get('pack_bucket', 'unknown')}",
                "entry_id": item.get("id", ""),
                "member_key": item.get("member_key", ""),
                "en": item["en"],
                "zh": item["zh"],
                "keep_original": bool(item.get("keep_original", False)),
                "is_scene_path_override": False,
            }
        )

    return records


def _classify_diff_group(
    match_type: str,
    recs: List[Dict[str, Any]],
) -> Tuple[str, str]:
    """Classify a divergent translation group into (category, reason)."""
    distinct_zh = sorted({r["zh"] for r in recs})
    distinct_en = sorted({r["en"] for r in recs})
    modules = {r["module"] for r in recs}

    # 1. Explicit by_scene_path contextual override is intentional
    non_sp_zh = {r["zh"] for r in recs if not r["is_scene_path_override"]}
    has_sp = any(r["is_scene_path_override"] for r in recs)
    if has_sp and len(non_sp_zh) <= 1:
        return ("contextual_reasonable", "explicit_by_scene_path_disambiguation")

    # 2. Normalized-only diff where source English itself differs in punctuation/casing/newlines
    #    and Chinese only differs in matching trailing punctuation or whitespace
    if match_type == "normalized":
        zh_core = {normalize_zh_punct(z) for z in distinct_zh}
        if len(zh_core) == 1:
            return ("contextual_reasonable", "punctuation_or_whitespace_mirroring_source")

    # 3. Same Yarn line text appearing in multiple conversations (e.g., "Yes.", "No", "Okay")
    if modules == {"yarn_dialogues"}:
        # Short conversational replies inside Yarn often vary naturally by character/context
        if all(len(e.split()) <= 3 for e in distinct_en):
            return ("contextual_reasonable", "short_yarn_reply_contextual_tone")
        return ("needs_alignment", "identical_yarn_lines_divergent_translation")

    # 4. Short 1-2 word ambiguous UI/dialogue words (e.g., "Yes", "No", "Me", "Before", "History", "Back")
    #    where one is a Yarn dialogue/chat reply and another is UI label or taskbar app name
    base_mods = {m.split(".")[0] for m in modules}
    if len(distinct_en) == 1 and len(distinct_en[0].split()) <= 2:
        if "yarn_dialogues" in base_mods and len(base_mods) > 1:
            return ("contextual_reasonable", "short_word_dialogue_vs_ui_context")
        if has_sp:
            return ("contextual_reasonable", "short_word_multi_context_with_scene_path")

    # 5. Otherwise flag for terminologist / alignment review!
    if match_type == "exact":
        return ("needs_alignment", "exact_same_en_different_zh_across_modules")
    return ("needs_alignment", "normalized_same_en_different_zh_across_modules")


def audit_cross_module_diffs(
    extracted_dir: str = EXTRACTED_DIR,
    translations_dir: str = TRANSLATIONS_DIR,
    out_path: str = os.path.join(BUILD_DIR, "cross_module_diff.json"),
) -> Dict[str, Any]:
    records = _collect_all_translation_records(extracted_dir, translations_dir)

    by_exact: Dict[str, List[Dict[str, Any]]] = defaultdict(list)
    by_norm: Dict[str, List[Dict[str, Any]]] = defaultdict(list)

    for r in records:
        by_exact[r["en"]].append(r)
        by_norm[normalize_en(r["en"])].append(r)

    exact_needs: List[Dict[str, Any]] = []
    exact_ctx: List[Dict[str, Any]] = []
    exact_diff_norm_keys: Set[str] = set()

    for en, recs in sorted(by_exact.items(), key=lambda kv: (-len(kv[1]), kv[0])):
        distinct_zh = sorted({r["zh"] for r in recs})
        if len(distinct_zh) <= 1:
            continue
        exact_diff_norm_keys.add(normalize_en(en))
        cat, reason = _classify_diff_group("exact", recs)
        zh_groups: Dict[str, List[Dict[str, Any]]] = defaultdict(list)
        for r in recs:
            zh_groups[r["zh"]].append(
                {
                    "module": r["module"],
                    "entry_id": r["entry_id"],
                    **({"project": r["project"]} if r.get("project") else {}),
                    **({"member_key": r["member_key"]} if r.get("member_key") else {}),
                    **({"keep_original": True} if r.get("keep_original") else {}),
                }
            )
        item = {
            "match_type": "exact",
            "category": cat,
            "reason": reason,
            "en": en,
            "total_occurrences": len(recs),
            "distinct_zh_count": len(distinct_zh),
            "modules": sorted({r["module"] for r in recs}),
            "variants": [
                {"zh": zh, "count": len(locs), "locations": locs}
                for zh, locs in sorted(zh_groups.items(), key=lambda kv: (-len(kv[1]), kv[0]))
            ],
        }
        if cat == "needs_alignment":
            exact_needs.append(item)
        else:
            exact_ctx.append(item)

    norm_needs: List[Dict[str, Any]] = []
    norm_ctx: List[Dict[str, Any]] = []

    for norm_key, recs in sorted(by_norm.items(), key=lambda kv: (-len(kv[1]), kv[0])):
        if not norm_key:
            continue
        distinct_zh = sorted({r["zh"] for r in recs})
        if len(distinct_zh) <= 1:
            continue
        # Skip if all records share the exact same en (already reported under exact_diffs)
        distinct_en = sorted({r["en"] for r in recs})
        if len(distinct_en) == 1:
            continue
        # Also skip if already fully explained by an exact diff group unless multiple en forms exist
        cat, reason = _classify_diff_group("normalized", recs)
        zh_groups = defaultdict(list)
        for r in recs:
            zh_groups[r["zh"]].append(
                {
                    "module": r["module"],
                    "entry_id": r["entry_id"],
                    "en": r["en"],
                    **({"project": r["project"]} if r.get("project") else {}),
                    **({"keep_original": True} if r.get("keep_original") else {}),
                }
            )
        item = {
            "match_type": "normalized",
            "category": cat,
            "reason": reason,
            "normalized_en": norm_key,
            "en_forms": distinct_en,
            "total_occurrences": len(recs),
            "distinct_zh_count": len(distinct_zh),
            "modules": sorted({r["module"] for r in recs}),
            "variants": [
                {"zh": zh, "count": len(locs), "locations": locs}
                for zh, locs in sorted(zh_groups.items(), key=lambda kv: (-len(kv[1]), kv[0]))
            ],
        }
        if cat == "needs_alignment":
            norm_needs.append(item)
        else:
            norm_ctx.append(item)

    # Module-pair summary for needs_alignment items
    mod_pair_counts: Counter = Counter()
    for grp in exact_needs + norm_needs:
        base_mods = sorted({m.split(".")[0] for m in grp["modules"]})
        mod_pair_counts[" + ".join(base_mods)] += 1

    report = {
        "meta": {
            "generated_at": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "total_translation_records_scanned": len(records),
            "unique_exact_en": len(by_exact),
            "unique_normalized_en": len(by_norm),
        },
        "summary": {
            "exact_diff_groups_total": len(exact_needs) + len(exact_ctx),
            "exact_needs_alignment": len(exact_needs),
            "exact_contextual_reasonable": len(exact_ctx),
            "normalized_only_diff_groups_total": len(norm_needs) + len(norm_ctx),
            "normalized_needs_alignment": len(norm_needs),
            "normalized_contextual_reasonable": len(norm_ctx),
            "total_needs_alignment": len(exact_needs) + len(norm_needs),
            "total_contextual_reasonable": len(exact_ctx) + len(norm_ctx),
            "needs_alignment_by_module_combo": dict(mod_pair_counts.most_common()),
        },
        "exact_diffs_needs_alignment": exact_needs,
        "normalized_diffs_needs_alignment": norm_needs,
        "exact_diffs_contextual_reasonable": exact_ctx,
        "normalized_diffs_contextual_reasonable": norm_ctx,
    }

    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(report, f, ensure_ascii=False, indent=2)
    return report


def main() -> int:
    parser = argparse.ArgumentParser(description="Merge scene_tmp parts and run cross-module translation diff audit.")
    parser.add_argument("--merge", action="store_true", help="Merge _parts/scene_tmp_part1+2 into scene_tmp_texts.json")
    parser.add_argument("--audit", action="store_true", help="Generate data/build/cross_module_diff.json")
    args = parser.parse_args()

    if not args.merge and not args.audit:
        args.merge = True
        args.audit = True

    if args.merge:
        res = merge_scene_tmp_parts()
        print("[merge] OK:", json.dumps(res, ensure_ascii=False))

    if args.audit:
        rep = audit_cross_module_diffs()
        print("[audit] OK:", json.dumps(rep["summary"], ensure_ascii=False, indent=2))

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
