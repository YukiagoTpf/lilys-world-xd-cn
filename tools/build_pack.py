r"""Translation pack compiler for Lily's World XD (BepInEx 5 LilysWorldCN plugin).

Compiles per-module translation files in F:\Project\Localization\data\translations\
together with extracted metadata in data\extracted\ into a single UTF-8 pack.json
strictly conforming to pack.json Schema v1 (aligned with plugin-dev #7 and #9).

Usage:
  tools\.venv\Scripts\python.exe tools\build_pack.py
  tools\.venv\Scripts\python.exe tools\build_pack.py --translations-dir data/translations --out data/build/pack.json
  tools\.venv\Scripts\python.exe tools\build_pack.py --allow-partial --out ...
"""
from __future__ import annotations

import argparse
import datetime
import json
import os
import re
import sys
from typing import Any, Dict, List, Optional, Set

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

from validate_translations import (  # noqa: E402
    DEFAULT_EXTRACTED_DIR,
    DEFAULT_TRANSLATIONS_DIR,
    _extract_translation_map,
    _load_json_if_exists,
    resolve_default_glossary_path,
    validate_directory,
    validate_pack,
)

DEFAULT_OUT_PATH = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "build", "pack.json"))

# Standard component buckets agreed with plugin-dev (#7 + #9)
STANDARD_COMPONENT_BUCKETS = (
    "videoSubtitles",
    "subtitleEntries",
    "quizzes",
    "flavorTexts",
    "consoleHack",
    "emailErrors",
    "dllHardcoded",
    "notepadAndTts",
    "journal",
    "phoneDialer",
    "notifications",
    "uiMisc",
    "yarnHints",
)

# Default protectedRegexes recommended by docs/reverse-findings.md Section 1.6
DEFAULT_PROTECTED_REGEXES = [
    r"^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$",
    r"^(https?://)?[a-zA-Z0-9.-]+\.(com|net|org|cn|io)(/[^\s]*)?$",
    r"^\d{4,}$",
]

RICH_TAG_RE = re.compile(r"<[^>]+>|\[/?(?:color(?:=[^\]]+)?|i2nt)\]", re.IGNORECASE)
WHITESPACE_RE = re.compile(r"\s+")


def normalize_line_endings(text: str) -> str:
    """Normalize CRLF/CR line endings to LF to match C# TextNormalizer.NormalizeLineEndings."""
    return text.replace("\r\n", "\n").replace("\r", "\n")


def normalize_key(text: str) -> str:
    """Normalize whitespace/newlines for pack.json normalizedTexts fallback."""
    return WHITESPACE_RE.sub(" ", normalize_line_endings(text)).strip()


def is_prefab_occurrence(occ: Dict[str, Any]) -> bool:
    """Return True if a scene TMP occurrence comes from a prefab asset (*.assets) rather than a real scene."""
    scene = str(occ.get("scene") or "")
    asset_file = str(occ.get("asset_file") or "")
    return scene.lower().endswith(".assets") or asset_file.lower().endswith(".assets")


def format_scene_path_key(occ: Dict[str, Any], en_le: str) -> str:
    """Build a runtime-reachable scenePaths key: 'prefab::<hierarchy_path>||<en>' for prefabs, '<scene>::<path>||<en>' for scenes."""
    prefix = "prefab" if is_prefab_occurrence(occ) else str(occ["scene"])
    return f"{prefix}::{occ['hierarchy_path']}||{en_le}"


def is_safe_for_global_exact(en: str, protected_lower: Set[str]) -> bool:
    """Mirror to global exactTexts only when unambiguous and non-protected (#9)."""
    plain = RICH_TAG_RE.sub("", en).strip()
    if not plain:
        return False
    if plain.lower() in protected_lower:
        return False
    # Short single-word / short labels stay in scoped buckets or scenePaths to prevent global misfires
    words = plain.split()
    if len(plain) <= 12 and len(words) <= 2:
        return False
    return True


# Strict technical literals that must NEVER be translated on any display surface.
# Deliberately excludes UI tab/page labels ("New Tab", "History", "Blog") and
# natural-language free-response words ("Evelyn Tan", "Holistic Living", "cat",
# "help", "trash", "travel", "location", etc.) so runtime TranslationStore never
# blocks legitimate UI translations.
STRICT_TECHNICAL_PROTECTED_TEXTS = (
    # Emails & credentials
    "radiantlilyhan@gmail.com",
    "radiantlilyhan@hotmail.com",
    "drfelixwhitmore@gmail.com",
    "lilypad000@hotmail.com",
    "lilypad088@hotmail.com",
    "lilypad888@hotmail.com",
    "melaniegreenwork@gmail.com",
    "Admin",
    "Password123",
    "user1",
    "user2",
    "user3",
    "Password1",
    "Password2",
    "Password3",
    "comefindme123",
    "beautyispain",
    "alex11",
    "alex+11",
    "alex+eleven",
    "alexeleven",
    "thekiterunner",
    "kiterunner",
    "evelyntan",
    "tanevelyn",
    "dancingqueen",
    # Account handles / blog IDs / activation & discount codes
    "lilysworldxd",
    "lilypad89",
    "Simonb",
    "melanielove19",
    "throwawayyy23940",
    "IAMREADY",
    "FTANS",
    "secretletter",
    # Numeric / date / phone / license codes
    "20030325",
    "4242399559",
    "8058069860",
    "0140",
    "140",
    "01134",
    "123",
    "12345",
    "43521",
    "CA 1947",
    "CA-1947",
    "CA1947",
    "ETAN8",
    "LH 2834",
    "LH-2834",
    "LH2834",
    "seclink.com 20030325",
    # Internal browser routing tokens & Yarn speaker prefixes
    "404Tab",
    "GalleryViewAddress",
    "galleryreturnaddress",
    "defaultgalleryreturnaddress",
    "PlayGameAddress",
    "FinishedGamePageAddress",
    "Me:",
    "Them:",
    "Friend:",
)

_EMAIL_RE = re.compile(r"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$")
_URL_DOMAIN_RE = re.compile(
    r"^(?:https?://|www\.)\S+$|"
    r"^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.(?:com|net|org|edu|gov|cn|io|co|tv|me|gg|us|uk)(?:/[^\s]*)?$",
    re.IGNORECASE,
)
_NUMERIC_OR_CODE_RE = re.compile(r"^[0-9\s.,:/\-+]+$")
_CODE_ALNUM_RE = re.compile(r"^(?=.*[0-9])[A-Za-z0-9._\-+:/ ]+$")


def is_strict_technical_protected_literal(s: str) -> bool:
    """Return True only for emails, URLs, pure numeric/date/phone codes, or technical IDs."""
    val = s.strip()
    if not val:
        return False
    if _EMAIL_RE.match(val):
        return True
    if _URL_DOMAIN_RE.match(val):
        return True
    # Pure numeric/date/phone/sequence codes (at least 3 digits, no plain English prose)
    digits = sum(ch.isdigit() for ch in val)
    if digits >= 3 and _NUMERIC_OR_CODE_RE.match(val):
        return True
    # Short alphanumeric IDs/passwords/plates containing digits and no multi-word English prose
    if digits >= 1 and len(val.split()) <= 2 and _CODE_ALNUM_RE.match(val):
        # Reject natural-language dates like "April 8 1968" or "1968 april 8"
        alpha_words = [w for w in re.split(r"[^A-Za-z]+", val) if w]
        if not any(len(w) >= 5 and w.islower() for w in alpha_words):
            return True
    return False


def build_strict_protected_texts(pdata: Dict[str, Any]) -> Set[str]:
    """Assemble strict runtime-safe protectedTexts that never collide with UI display strings."""
    out: Set[str] = set(STRICT_TECHNICAL_PROTECTED_TEXTS)
    for kw in pdata.get("all_protected_keywords", []):
        if isinstance(kw, str) and is_strict_technical_protected_literal(kw):
            out.add(kw.strip())
    for url in pdata.get("urls", []):
        if isinstance(url, str):
            u = url.strip()
            if _URL_DOMAIN_RE.match(u) or _EMAIL_RE.match(u):
                out.add(u)
    return out


def compile_pack(
    extracted_dir: str,
    translations_dir: str,
    pack_version: str = "1.0.0",
) -> Dict[str, Any]:
    i2_src = _load_json_if_exists(os.path.join(extracted_dir, "i2_languages.json")) or {}
    yarn_src = _load_json_if_exists(os.path.join(extracted_dir, "yarn_dialogues.json")) or {}
    tmp_src = _load_json_if_exists(os.path.join(extracted_dir, "scene_tmp_texts.json")) or {}
    comp_src = _load_json_if_exists(os.path.join(extracted_dir, "custom_components.json")) or {}
    dll_src = _load_json_if_exists(os.path.join(extracted_dir, "dll_hardcoded.json")) or {}

    # Protected sets: strict technical literals only + optional translations/protected.json
    pdata = comp_src.get("protected_puzzle_data") or {}
    protected_texts_set: Set[str] = build_strict_protected_texts(pdata)

    protected_paths_set: Set[str] = set()
    protected_regexes: List[str] = list(DEFAULT_PROTECTED_REGEXES)

    prot_extra = _load_json_if_exists(os.path.join(translations_dir, "protected.json"))
    if isinstance(prot_extra, dict):
        protected_texts_set.update(x for x in (prot_extra.get("protectedTexts") or []) if isinstance(x, str) and x)
        protected_paths_set.update(x for x in (prot_extra.get("protectedPaths") or []) if isinstance(x, str) and x)
        for rx in prot_extra.get("protectedRegexes") or []:
            if isinstance(rx, str) and rx and rx not in protected_regexes:
                protected_regexes.append(rx)

    protected_lower = {p.lower() for p in protected_texts_set}

    # Initialize Schema v1 sections
    i2_terms: Dict[str, str] = {}
    yarn_lines: Dict[str, str] = {}
    yarn_by_project: Dict[str, Dict[str, str]] = {}
    scene_paths: Dict[str, str] = {}
    components: Dict[str, Dict[str, str]] = {b: {} for b in STANDARD_COMPONENT_BUCKETS}
    exact_texts: Dict[str, str] = {}
    normalized_texts: Dict[str, str] = {}

    def maybe_mirror_exact(en: str, zh: str) -> None:
        if is_safe_for_global_exact(en, protected_lower):
            en_le = normalize_line_endings(en)
            exact_texts.setdefault(en_le, zh)
            nk = normalize_key(en_le)
            if nk and nk != en_le:
                normalized_texts.setdefault(nk, zh)

    # 1. I2Languages -> i2Terms
    i2_raw = _load_json_if_exists(os.path.join(translations_dir, "i2_languages.json"))
    i2_map, _ = _extract_translation_map(i2_raw, ("term", "effective_en", "en"))
    for t in i2_src.get("terms", []):
        if not t.get("needs_translation"):
            continue
        term = t["term"]
        en = t["effective_en"]
        zh = i2_map.get(term) if term in i2_map else i2_map.get(en)
        if zh and zh.strip():
            i2_terms[term] = zh
            maybe_mirror_exact(en, zh)

    # 2. Yarn dialogues -> yarnLines + yarnByProject (keyed by YarnProject.name!) + yarnHints
    yarn_raw = _load_json_if_exists(os.path.join(translations_dir, "yarn_dialogues.json"))
    yarn_map, _ = _extract_translation_map(yarn_raw, ("line_id", "en"))
    hint_map: Dict[str, str] = {}
    if isinstance(yarn_raw, dict) and "hint_messages" in yarn_raw:
        hint_map, _ = _extract_translation_map(yarn_raw["hint_messages"], ("id", "en"))

    for ln in yarn_src.get("lines", []):
        if not ln.get("needs_translation"):
            continue
        lid = ln["line_id"]
        proj = ln["project"]
        en = ln["en"]
        zh = yarn_map.get(lid) if lid in yarn_map else yarn_map.get(en)
        if zh and zh.strip():
            yarn_lines[lid] = zh
            yarn_by_project.setdefault(proj, {})[lid] = zh

    for hm in yarn_src.get("hint_messages", []):
        hid = hm["id"]
        en = hm["en"]
        zh = hint_map.get(hid) or hint_map.get(en) or yarn_map.get(en)
        if zh and zh.strip():
            components["yarnHints"][normalize_line_endings(en)] = zh
            maybe_mirror_exact(en, zh)

    # 3. Scene TMP texts -> scenePaths + exactTexts
    tmp_raw = _load_json_if_exists(os.path.join(translations_dir, "scene_tmp_texts.json"))
    tmp_map, _ = _extract_translation_map(tmp_raw, ("id", "en"))
    tmp_sp_overrides: Dict[str, str] = {}
    if isinstance(tmp_raw, dict) and isinstance(tmp_raw.get("by_scene_path"), dict):
        tmp_sp_overrides = {
            normalize_line_endings(str(k)): str(v)
            for k, v in tmp_raw["by_scene_path"].items()
            if isinstance(v, str) and v.strip()
        }

    for item in tmp_src.get("to_translate", []):
        tid = item["id"]
        en = item["en"]
        en_le = normalize_line_endings(en)
        zh = tmp_map.get(tid) if tid in tmp_map else tmp_map.get(en)
        if not zh or not zh.strip():
            continue
        occs = item.get("occurrences", [])
        has_prefab_occ = any(is_prefab_occurrence(occ) for occ in occs)
        force_scene_path = item.get("recommended_key_mode") == "scene_path" or not is_safe_for_global_exact(en, protected_lower)
        if force_scene_path:
            for occ in occs:
                sp_key = format_scene_path_key(occ, en_le)
                scene_paths[sp_key] = zh
            # RB-02 double insurance: non-protected prefab short texts also write to exactTexts/normalizedTexts
            # while higher-priority scenePaths / prefab:: keys continue to win for context-specific overrides.
            if has_prefab_occ:
                plain = RICH_TAG_RE.sub("", en_le).strip()
                if plain and plain.lower() not in protected_lower:
                    exact_texts.setdefault(en_le, zh)
                    nk = normalize_key(en_le)
                    if nk and nk != en_le:
                        normalized_texts.setdefault(nk, zh)
        else:
            exact_texts[en_le] = zh
            nk = normalize_key(en_le)
            if nk and nk != en_le:
                normalized_texts.setdefault(nk, zh)
            # Also add scenePath entry if occurrence has a puzzle clue warning or short disambiguation
            if item.get("puzzle_clue_warning"):
                for occ in occs:
                    scene_paths[format_scene_path_key(occ, en_le)] = zh

    # Explicit per-scene-path overrides win
    scene_paths.update(tmp_sp_overrides)

    # 4. Custom components -> components.<bucket>
    comp_raw = _load_json_if_exists(os.path.join(translations_dir, "custom_components.json"))
    comp_map, _ = _extract_translation_map(comp_raw, ("id", "en"))
    bucket_overrides: Dict[str, Dict[str, str]] = {}
    if isinstance(comp_raw, dict) and isinstance(comp_raw.get("buckets"), dict):
        for bname, bdict in comp_raw["buckets"].items():
            if isinstance(bdict, dict):
                bucket_overrides[bname] = {
                    normalize_line_endings(str(k)): str(v)
                    for k, v in bdict.items()
                    if isinstance(v, str) and v.strip()
                }

    # Build clip-scoped keys for VideoSubtitles
    vs_clips_by_en: Dict[str, Set[str]] = {}
    for vs in (comp_src.get("components") or {}).get("VideoSubtitles", []):
        cname = vs.get("clip_name") or vs.get("hierarchy_path") or ""
        for sub in vs.get("subtitles", []):
            en = sub.get("en", "")
            if en:
                vs_clips_by_en.setdefault(en, set()).add(cname)

    for item in comp_src.get("to_translate", []):
        cid = item["id"]
        bucket = item["pack_bucket"]
        en = item["en"]
        en_le = normalize_line_endings(en)
        zh = comp_map.get(cid) or bucket_overrides.get(bucket, {}).get(en_le) or comp_map.get(en)
        if not zh or not zh.strip():
            continue
        target_bucket = components.setdefault(bucket, {})
        target_bucket[en_le] = zh
        if bucket == "videoSubtitles":
            for cname in sorted(vs_clips_by_en.get(en, set())):
                if cname:
                    target_bucket[f"{cname}||{en_le}"] = zh
        maybe_mirror_exact(en, zh)

    for bname, bdict in bucket_overrides.items():
        components.setdefault(bname, {}).update(bdict)

    # 5. DLL hardcoded -> components.<bucket>
    dll_raw = _load_json_if_exists(os.path.join(translations_dir, "dll_hardcoded.json"))
    dll_map, _ = _extract_translation_map(dll_raw, ("id", "en"))
    for item in dll_src.get("entries", []):
        did = item["id"]
        bucket = item["pack_bucket"]
        en = item["en"]
        en_le = normalize_line_endings(en)
        root_cls = item["root_class"]
        mkey_raw = f"{item['member_key']}||{en}"
        mkey_le = f"{item['member_key']}||{en_le}"
        zh = dll_map.get(did) or dll_map.get(mkey_raw) or dll_map.get(en)
        if not zh or not zh.strip():
            continue
        target_bucket = components.setdefault(bucket, {})
        if bucket == "subtitleEntries":
            target_bucket[f"{root_cls}||{en_le}"] = zh
            target_bucket[en_le] = zh
        elif bucket == "dllHardcoded":
            target_bucket[mkey_le] = zh
            target_bucket[f"{root_cls}||{en_le}"] = zh
            if en_le.strip().lower() not in protected_lower:
                target_bucket[en_le] = zh
        else:
            target_bucket[en_le] = zh
        maybe_mirror_exact(en, zh)

    # 6. Optional auxiliary tables: patterns, ttsOverrides, fontOverrides, textureOverrides
    patterns: List[Dict[str, Any]] = []
    pat_raw = _load_json_if_exists(os.path.join(translations_dir, "patterns.json"))
    if isinstance(pat_raw, list):
        patterns = pat_raw
    elif isinstance(pat_raw, dict) and isinstance(pat_raw.get("patterns"), list):
        patterns = pat_raw["patterns"]

    tts_raw: Dict[str, Any] = _load_json_if_exists(os.path.join(translations_dir, "tts_overrides.json")) or {}
    tts_overrides: Dict[str, Any] = {normalize_line_endings(str(k)): v for k, v in tts_raw.items()}
    font_overrides: Dict[str, str] = _load_json_if_exists(os.path.join(translations_dir, "font_overrides.json")) or {}
    texture_overrides: Dict[str, str] = _load_json_if_exists(os.path.join(translations_dir, "texture_overrides.json")) or {}

    # Remove normalizedTexts keys that are already covered identically by exactTexts
    # (prevents a multiline variant like "Recovered\nFiles" -> "已恢复\n文件" from shadowing single-line "Recovered Files")
    for k in list(normalized_texts.keys()):
        if k in exact_texts:
            del normalized_texts[k]

    # Prune empty component buckets only? Keep all standard buckets (even if empty) for predictable schema
    total_component_entries = sum(len(v) for v in components.values())

    pack: Dict[str, Any] = {
        "meta": {
            "schemaVersion": 1,
            "language": "zh-CN",
            "packVersion": pack_version,
            "gameVersion": "Unity 2022.3.62f2",
            "generatedAt": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "entryCounts": {
                "i2Terms": len(i2_terms),
                "yarnLines": len(yarn_lines),
                "yarnByProject": sum(len(v) for v in yarn_by_project.values()),
                "scenePaths": len(scene_paths),
                "components": total_component_entries,
                "exactTexts": len(exact_texts),
                "normalizedTexts": len(normalized_texts),
                "patterns": len(patterns),
                "protectedTexts": len(protected_texts_set),
                "protectedPaths": len(protected_paths_set),
                "protectedRegexes": len(protected_regexes),
                "ttsOverrides": len(tts_overrides),
                "fontOverrides": len(font_overrides),
                "textureOverrides": len(texture_overrides),
            },
        },
        "i2Terms": dict(sorted(i2_terms.items())),
        "yarnLines": dict(sorted(yarn_lines.items())),
        "yarnByProject": {p: dict(sorted(m.items())) for p, m in sorted(yarn_by_project.items())},
        "scenePaths": dict(sorted(scene_paths.items())),
        "components": {b: dict(sorted(m.items())) for b, m in components.items()},
        "exactTexts": dict(sorted(exact_texts.items())),
        "normalizedTexts": dict(sorted(normalized_texts.items())),
        "patterns": patterns,
        "protectedTexts": sorted(protected_texts_set),
        "protectedPaths": sorted(protected_paths_set),
        "protectedRegexes": protected_regexes,
        "ttsOverrides": tts_overrides,
        "fontOverrides": font_overrides,
        "textureOverrides": texture_overrides,
    }
    return pack


def main() -> int:
    parser = argparse.ArgumentParser(description="Compile data/translations/ into LilysWorldCN pack.json (Schema v1).")
    parser.add_argument("--extracted-dir", default=DEFAULT_EXTRACTED_DIR)
    parser.add_argument("--translations-dir", default=DEFAULT_TRANSLATIONS_DIR)
    parser.add_argument(
        "--glossary",
        default=None,
        help="Path to glossary.json (defaults to <translations-dir>/glossary.json, then docs/glossary.json)",
    )
    parser.add_argument("--no-glossary", action="store_true", help="Disable automatic glossary lookup")
    parser.add_argument("--out", default=DEFAULT_OUT_PATH, help="Output pack.json path")
    parser.add_argument("--pack-version", default="1.0.0")
    parser.add_argument("--allow-partial", action="store_true", help="Allow incomplete translations during validation")
    parser.add_argument("--skip-validate", action="store_true", help="Skip pre-build validation")
    args = parser.parse_args()

    glossary_path = resolve_default_glossary_path(
        args.translations_dir,
        explicit_glossary=args.glossary,
        disable_glossary=args.no_glossary,
    )

    if not args.skip_validate:
        report = validate_directory(
            args.extracted_dir,
            args.translations_dir,
            glossary_path=glossary_path,
            allow_partial=args.allow_partial,
        )
        print(
            f"[build_pack] pre-validation: passed={report['passed']} checked={report['total_checked']} "
            f"errors={report['error_count']} warnings={report['warning_count']}"
        )
        if not report["passed"]:
            errors = [iss for iss in report["issues"] if iss["severity"] == "ERROR"]
            for iss in errors[:20]:
                print(f"  [ERROR] ({iss['rule']}) {iss['module']}::{iss['entry_id']}: {iss['message']}")
            if len(errors) > 20:
                print(f"  ... (+{len(errors) - 20} more errors)")
            print("[build_pack] Aborting build due to validation errors. Pass --skip-validate to override.")
            return 1

    pack = compile_pack(args.extracted_dir, args.translations_dir, pack_version=args.pack_version)
    os.makedirs(os.path.dirname(os.path.abspath(args.out)), exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        json.dump(pack, f, ensure_ascii=False, indent=2)

    post_report = validate_pack(args.out, args.extracted_dir, glossary_path=glossary_path)
    print(f"[build_pack] Wrote {args.out}")
    print(f"[build_pack] entryCounts={json.dumps(pack['meta']['entryCounts'], ensure_ascii=False)}")
    print(f"[build_pack] post-pack validation: passed={post_report['passed']} errors={post_report['error_count']} warnings={post_report['warning_count']}")
    if not post_report["passed"]:
        post_errors = [iss for iss in post_report["issues"] if iss["severity"] == "ERROR"]
        for iss in post_errors[:20]:
            print(f"  [POST-ERROR] ({iss['rule']}) {iss['module']}::{iss['entry_id']}: {iss['message']}")
        if len(post_errors) > 20:
            print(f"  ... (+{len(post_errors) - 20} more post-validation errors)")
    return 0 if post_report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
