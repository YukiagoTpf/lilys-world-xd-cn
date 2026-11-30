r"""Automated translation QA validator for Lily's World XD Chinese localization.

Validates translation JSON files under F:\Project\Localization\data\translations\
(or a compiled pack.json) against extracted sources in data\extracted\, enforcing:
  1. Completeness (no empty, missing, placeholder stub, or untranslated prose)
  2. UTF-8 cleanliness (no mojibake / U+FFFD / unexpected control characters)
  3. Rich-text tag balance & exact attribute preservation (TMP <...>, <link="ID">,
     <sprite ...>, Yarn [color=...]...[/color], Markdown [text](url))
  4. Placeholder & Yarn speaker prefix preservation ([adminname], [date], {name},
     {0}, {$var}, [party], [watermelon], [alien], Me:/Them:/Friend:)
  5. Special runtime constraints from docs/reverse-findings.md:
     - NotepadTyper: strictly BMP characters only (no UTF-16 surrogate pairs / Emoji)
     - JournalController typewriter entries: no injected TMP <...> rich tags
  6. Forced glossary consistency against glossary.json (required zh + forbidden list)
  7. Puzzle-sensitive / protected keyword preservation (emails, URLs, numeric codes,
     passwords, usernames, <link> IDs)

Usage:
  tools\.venv\Scripts\python.exe tools\validate_translations.py
  tools\.venv\Scripts\python.exe tools\validate_translations.py --translations-dir data/translations --glossary data/translations/glossary.json
  tools\.venv\Scripts\python.exe tools\validate_translations.py --pack data/build/pack.json
"""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
from collections import Counter
from dataclasses import asdict, dataclass
from typing import Any, Dict, List, Optional, Set, Tuple

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
DEFAULT_EXTRACTED_DIR = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "extracted"))
DEFAULT_TRANSLATIONS_DIR = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "translations"))
DEFAULT_DOCS_GLOSSARY_PATH = os.path.abspath(os.path.join(TOOLS_DIR, "..", "docs", "glossary.json"))


def resolve_default_glossary_path(
    translations_dir: str,
    explicit_glossary: Optional[str] = None,
    disable_glossary: bool = False,
) -> Optional[str]:
    """Resolve glossary.json path: explicit > <translations_dir>/glossary.json > docs/glossary.json."""
    if disable_glossary:
        return None
    if explicit_glossary is not None:
        return explicit_glossary if explicit_glossary else None
    for candidate in (
        os.path.join(translations_dir, "glossary.json"),
        DEFAULT_DOCS_GLOSSARY_PATH,
    ):
        if os.path.isfile(candidate):
            return candidate
    return None

# Tag & placeholder regexes
TMP_TAG_RE = re.compile(
    r"<(/?)(color|b|i|u|s|size|link|sprite|align|alpha|cspace|font|indent|"
    r"line-height|line-indent|lowercase|uppercase|smallcaps|margin|mark|mspace|"
    r"noparse|nobr|page|pos|rotate|space|style|sub|sup|voffset|width|material|"
    r"gradient|allcaps|br|#[0-9a-fA-F]{3,8})([^>]*)>",
    re.IGNORECASE,
)
TMP_VOID_TAGS = {"sprite", "br", "space", "pos", "page", "width"}

BBCODE_COLOR_RE = re.compile(r"\[(/?)(color|i2nt)(=[^\]]+)?\]", re.IGNORECASE)
MD_LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")

PLACEHOLDER_RE = re.compile(
    r"\[(?:adminname|date|futuredate|username|name|playername|party|watermelon|alien|i2s_[^\]]+)\]|"
    r"\{[a-zA-Z0-9_]+(?::[^}]+)?\}|"
    r"\{\$[a-zA-Z0-9_]+\}|"
    r"%[sdif]",
    re.IGNORECASE,
)
LINK_ID_RE = re.compile(r'<link=(?:"([^"]+)"|\'([^\']+)\'|([^\s>]+))>', re.IGNORECASE)
SPRITE_TAG_RE = re.compile(r"<sprite\b[^>]*>", re.IGNORECASE)
SPEAKER_PREFIX_RE = re.compile(r"^(Me|Them|Friend)\s*:", re.ASCII)

CJK_RE = re.compile(r"[\u4e00-\u9fff]")
WORD_RE = re.compile(r"[A-Za-z]{2,}")
STUB_VALUES = {"你好", "这里记", "todo", "tbd", "xxx", "???", "待译", "未译"}

# High-sensitivity puzzle tokens that MUST remain verbatim whenever present in source text
STRICT_PROTECTED_PATTERNS = [
    re.compile(r"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b"),  # emails
    re.compile(r"\b(?:https?://|www\.)[^\s<>\"'\)\]]+", re.IGNORECASE),  # explicit URLs
    re.compile(
        r"\b[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*\.(?:com|net|org|edu|gov|cn|io)(?:/[A-Za-z0-9_./:@\-?=&%+]*)?",
        re.IGNORECASE,
    ),  # domain/paths
]

CRITICAL_PUZZLE_TOKENS = [
    "lilysworldxd",
    "20030325",
    "4242399559",
    "8058069860",
    "0140",
    "comefindme123",
    "beautyispain",
    "lilypad89",
    "Simonb",
    "ETAN8",
    "LH 2834",
    "LH-2834",
    "LH2834",
    "CA 1947",
    "CA-1947",
    "CA1947",
    "35.739-284",
    "357-392-84",
    "43521",
    "alex11",
    "Password123",
    "Password1",
    "Password2",
    "Password3",
    "melanielove19",
    "throwawayyy23940",
]


@dataclass
class Issue:
    severity: str  # "ERROR" or "WARNING"
    rule: str
    module: str
    entry_id: str
    message: str
    en_preview: str = ""
    zh_preview: str = ""


def _preview(s: str, limit: int = 80) -> str:
    s = s.replace("\r", "\\r").replace("\n", "\\n")
    return s if len(s) <= limit else s[:limit] + "..."


def check_tmp_tag_balance(text: str) -> List[str]:
    """Validate TMP rich-text tag pairing & nesting; return list of error strings."""
    errs: List[str] = []
    stack: List[str] = []
    for m in TMP_TAG_RE.finditer(text):
        closing = m.group(1) == "/"
        raw_name = m.group(2).lower()
        # <#RRGGBB> shorthand opens a color tag closed by </color>
        tag_name = "color" if raw_name.startswith("#") else raw_name
        if tag_name in TMP_VOID_TAGS:
            continue
        if not closing:
            stack.append(tag_name)
        else:
            if not stack:
                errs.append(f"unmatched closing tag </{raw_name}>")
            elif stack[-1] == tag_name:
                stack.pop()
            elif tag_name in stack:
                errs.append(f"misnested tag </{raw_name}> (expected </{stack[-1]}>)")
                # unwind to matching tag to avoid cascading noise
                while stack and stack[-1] != tag_name:
                    stack.pop()
                if stack:
                    stack.pop()
            else:
                errs.append(f"orphan closing tag </{raw_name}>")
    for unclosed in stack:
        errs.append(f"unclosed tag <{unclosed}>")
    return errs


def check_bbcode_balance(text: str) -> List[str]:
    errs: List[str] = []
    stack: List[str] = []
    for m in BBCODE_COLOR_RE.finditer(text):
        closing = m.group(1) == "/"
        tag = m.group(2).lower()
        if not closing:
            stack.append(tag)
        else:
            if not stack or stack[-1] != tag:
                errs.append(f"unbalanced BBCode [/{tag}]")
            else:
                stack.pop()
    for unclosed in stack:
        errs.append(f"unclosed BBCode [{unclosed}]")
    return errs


def extract_link_ids(text: str) -> List[str]:
    ids: List[str] = []
    for m in LINK_ID_RE.finditer(text):
        ids.append(m.group(1) or m.group(2) or m.group(3) or "")
    return ids


def extract_tag_signature(text: str) -> Counter:
    """Extract normalized opening tag attributes (tag name + attr) for comparison."""
    sig: Counter = Counter()
    for m in TMP_TAG_RE.finditer(text):
        if m.group(1) == "/":
            continue
        raw_name = m.group(2).lower()
        attr = m.group(3).strip()
        if raw_name.startswith("#"):
            sig[f"color={raw_name}"] += 1
        elif raw_name in ("color", "link", "sprite", "size", "style"):
            sig[f"{raw_name}{attr}"] += 1
        else:
            sig[raw_name] += 1
    for m in BBCODE_COLOR_RE.finditer(text):
        if m.group(1) == "/":
            continue
        sig[f"[{m.group(2).lower()}{(m.group(3) or '').strip()}]"] += 1
    return sig


def check_entry(
    module: str,
    entry_id: str,
    en: str,
    zh: Optional[str],
    *,
    allow_partial: bool = False,
    keep_original: bool = False,
    glossary_rules: Optional[List[Dict[str, Any]]] = None,
    extra_protected: Optional[Set[str]] = None,
    forbid_non_bmp: bool = False,
    forbid_new_tmp_tags: bool = False,
    check_speaker_prefix: bool = False,
    puzzle_clue_warning: bool = False,
    source_ids: Optional[Set[str]] = None,
) -> List[Issue]:
    issues: List[Issue] = []

    def add(sev: str, rule: str, msg: str) -> None:
        issues.append(Issue(sev, rule, module, entry_id, msg, _preview(en), _preview(zh or "")))

    # 1. Missing / empty check
    if zh is None or not str(zh).strip():
        sev = "WARNING" if allow_partial else "ERROR"
        add(sev, "missing_translation", "Translation is missing or empty")
        return issues

    zh_str = str(zh)

    # 2. Stub & mojibake / control char check
    if zh_str.strip().lower() in STUB_VALUES:
        add("ERROR", "placeholder_stub", f"Translation appears to be a stub value: {zh_str.strip()!r}")

    if "\ufffd" in zh_str:
        add("ERROR", "mojibake", "Translation contains Unicode replacement character U+FFFD")

    bad_ctrl = [ord(c) for c in zh_str if ord(c) < 32 and ord(c) not in (9, 10, 13)]
    if bad_ctrl:
        add("ERROR", "control_chars", f"Unexpected control character codepoints: {bad_ctrl[:5]}")

    # Non-BMP check (mandatory for NotepadTyper WM_CHAR)
    if forbid_non_bmp:
        non_bmp = [f"U+{ord(c):04X}" for c in zh_str if ord(c) > 0xFFFF]
        if non_bmp:
            add("ERROR", "notepad_non_bmp", f"NotepadTyper forbids non-BMP characters (WM_CHAR breaks surrogate pairs): {non_bmp[:5]}")

    # Untranslated English prose check
    if not keep_original and zh_str.strip() == en.strip():
        en_words = WORD_RE.findall(TMP_TAG_RE.sub("", en))
        if len(en_words) >= 3:
            add("WARNING", "possibly_untranslated", "zh equals en verbatim on multi-word English text")

    # 3. Rich-text tag balance & attribute preservation
    # Only enforce TMP tag balance if source itself is balanced (avoid false-positive on partial fragments like DisplayDate '<b>On ')
    en_tmp_errs = check_tmp_tag_balance(en)
    zh_tmp_errs = check_tmp_tag_balance(zh_str)
    if not en_tmp_errs and zh_tmp_errs:
        add("ERROR", "rich_tag_balance", "; ".join(zh_tmp_errs))
    elif en_tmp_errs:
        # Partial fragment (e.g. DisplayDate '<b>On ' or PhoneChat '</b></color>: help'): check exact raw tag list match
        en_raw_tags = [m.group(0) for m in TMP_TAG_RE.finditer(en)]
        zh_raw_tags = [m.group(0) for m in TMP_TAG_RE.finditer(zh_str)]
        if Counter(en_raw_tags) != Counter(zh_raw_tags):
            add("ERROR", "rich_tag_fragment_mismatch", f"Partial tag fragment mismatch: en={en_raw_tags} vs zh={zh_raw_tags}")

    en_bb_errs = check_bbcode_balance(en)
    zh_bb_errs = check_bbcode_balance(zh_str)
    if not en_bb_errs and zh_bb_errs:
        add("ERROR", "bbcode_balance", "; ".join(zh_bb_errs))

    if forbid_new_tmp_tags and not TMP_TAG_RE.search(en) and TMP_TAG_RE.search(zh_str):
        add("ERROR", "typewriter_rich_tag", "JournalController typewriter text must not introduce TMP <...> rich tags")

    # Exact <link="ID"> preservation
    en_links = extract_link_ids(en)
    zh_links = extract_link_ids(zh_str)
    if Counter(en_links) != Counter(zh_links):
        add("ERROR", "link_id_mismatch", f"<link> IDs altered: en={en_links} vs zh={zh_links}")

    # Exact <sprite ...> preservation
    en_sprites = SPRITE_TAG_RE.findall(en)
    zh_sprites = SPRITE_TAG_RE.findall(zh_str)
    if Counter(en_sprites) != Counter(zh_sprites):
        add("ERROR", "sprite_tag_mismatch", f"<sprite> tags altered: en={en_sprites} vs zh={zh_sprites}")

    # Markdown [label](url) URL preservation
    en_md_urls = [m.group(2) for m in MD_LINK_RE.finditer(en)]
    zh_md_urls = [m.group(2) for m in MD_LINK_RE.finditer(zh_str)]
    if Counter(en_md_urls) != Counter(zh_md_urls):
        add("ERROR", "markdown_url_mismatch", f"Markdown link URLs altered: en={en_md_urls} vs zh={zh_md_urls}")

    # Tag attribute consistency (colors/sizes/styles) when en is balanced
    if not en_tmp_errs:
        en_sig = extract_tag_signature(en)
        zh_sig = extract_tag_signature(zh_str)
        if en_sig != zh_sig:
            missing = dict(en_sig - zh_sig)
            extra = dict(zh_sig - en_sig)
            # Missing color/link/sprite tags are errors; extra formatting tags are warnings
            if any(k.startswith(("color", "link", "sprite", "[color")) for k in missing):
                add("ERROR", "rich_tag_attr_mismatch", f"Critical rich tags missing/changed: missing={missing}, extra={extra}")
            else:
                add("WARNING", "rich_tag_diff", f"Rich tag set differs from source: missing={missing}, extra={extra}")

    # 4. Placeholder preservation
    en_ph = Counter(PLACEHOLDER_RE.findall(en))
    zh_ph = Counter(PLACEHOLDER_RE.findall(zh_str))
    if en_ph != zh_ph:
        add("ERROR", "placeholder_mismatch", f"Placeholders altered: en={dict(en_ph)} vs zh={dict(zh_ph)}")

    # Yarn speaker prefix preservation (Me: / Them: / Friend:)
    if check_speaker_prefix:
        m_en = SPEAKER_PREFIX_RE.match(en)
        if m_en:
            expected_prefix = m_en.group(1) + ":"
            if not zh_str.startswith(expected_prefix):
                add("ERROR", "yarn_speaker_prefix", f"Must preserve exact Yarn speaker prefix {expected_prefix!r} at start of line")

    # 5. Protected / puzzle-sensitive token preservation
    required_literals: Set[str] = set()
    for pat in STRICT_PROTECTED_PATTERNS:
        for m in pat.finditer(en):
            tok = m.group(0).rstrip(".,!?;:")
            if tok:
                required_literals.add(tok)
    en_lower = en.lower()
    for tok in CRITICAL_PUZZLE_TOKENS:
        if re.search(rf"(?<![A-Za-z0-9]){re.escape(tok)}(?![A-Za-z0-9])", en, re.IGNORECASE):
            required_literals.add(tok)
    if extra_protected:
        for tok in extra_protected:
            if len(tok) >= 4 and tok.lower() in en_lower:
                if re.search(rf"(?<![A-Za-z0-9]){re.escape(tok)}(?![A-Za-z0-9])", en, re.IGNORECASE):
                    required_literals.add(tok)

    for tok in sorted(required_literals):
        if tok.lower() not in zh_str.lower():
            add("ERROR", "protected_puzzle_token_lost", f"Puzzle/URL/email token {tok!r} present in source was dropped or altered in translation")

    if puzzle_clue_warning and en.strip().lower() not in zh_str.lower():
        add("WARNING", "puzzle_clue_review", f"Source {en.strip()!r} is also an accepted puzzle answer; verify player can still deduce the required input")

    # 6. Glossary consistency check
    if glossary_rules:
        en_plain = TMP_TAG_RE.sub("", en)
        zh_plain = TMP_TAG_RE.sub("", zh_str)
        # Allow line breaks inside multi-line UI labels (e.g. "浦东艺术家\n驻留项目" for "Pudong Artist\nResidency")
        zh_no_breaks = re.sub(r"[\r\n]+", "", zh_plain)
        for rule in glossary_rules:
            excl = rule.get("exclude_ids") or ()
            if entry_id in excl or (source_ids and bool(source_ids & set(excl))):
                continue
            flags = 0 if rule.get("case_sensitive", False) else re.IGNORECASE
            matched_term = False
            for src_variant in rule["en_variants"]:
                if re.search(rf"(?<![A-Za-z0-9]){re.escape(src_variant)}(?![A-Za-z0-9])", en_plain, flags):
                    matched_term = True
                    break
            if not matched_term:
                continue

            expected_zh = rule["zh"]
            acceptable = [expected_zh] + list(rule.get("acceptable_zh", []))
            if rule.get("keep_original", False):
                acceptable.extend(rule["en_variants"])
            if not any((acc in zh_plain or acc in zh_no_breaks) for acc in acceptable if acc):
                add(
                    "ERROR",
                    "glossary_mismatch",
                    f"Glossary term {rule['en']!r} requires {expected_zh!r} in translation",
                )
            for forb in rule.get("forbidden", []):
                if forb and (forb in zh_plain or forb in zh_no_breaks):
                    add(
                        "ERROR",
                        "glossary_forbidden",
                        f"Translation uses forbidden rendering {forb!r} for glossary term {rule['en']!r} (expected {expected_zh!r})",
                    )

    return issues


def load_glossary(path: Optional[str]) -> List[Dict[str, Any]]:
    if not path or not os.path.isfile(path):
        return []
    with open(path, "r", encoding="utf-8") as f:
        raw = json.load(f)

    rules: List[Dict[str, Any]] = []
    if isinstance(raw, dict) and "terms" in raw and isinstance(raw["terms"], list):
        items = raw["terms"]
    elif isinstance(raw, list):
        items = raw
    elif isinstance(raw, dict):
        items = [{"en": k, "zh": v} for k, v in raw.items() if isinstance(v, str)]
    else:
        return []

    for item in items:
        if not isinstance(item, dict) or not item.get("en"):
            continue
        en_main = str(item["en"])
        variants = [en_main] + [str(a) for a in (item.get("aliases") or []) if a]
        rules.append(
            {
                "en": en_main,
                "en_variants": variants,
                "zh": str(item.get("zh", "")),
                "acceptable_zh": [str(x) for x in (item.get("acceptable_zh") or [])],
                "forbidden": [str(x) for x in (item.get("forbidden") or [])],
                "case_sensitive": bool(item.get("case_sensitive", False)),
                "keep_original": bool(item.get("keep_original", False)),
                "exclude_ids": set(item.get("exclude_ids") or []),
            }
        )
    return rules


def _load_json_if_exists(path: str) -> Optional[Any]:
    if not os.path.isfile(path):
        return None
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def _extract_translation_map(raw: Any, key_fields: Tuple[str, ...]) -> Tuple[Dict[str, str], Set[str]]:
    """Normalize either dict or list-of-records translation JSON into (key -> zh, keep_original_keys)."""
    tmap: Dict[str, str] = {}
    keep_orig: Set[str] = set()
    if raw is None:
        return tmap, keep_orig
    if isinstance(raw, dict):
        # Support wrapper keys like {"translations": {...}}, {"terms": [...]}, {"lines": {...}}, {"entries": [...]}
        for wrapper in ("translations", "by_exact", "lines", "terms", "entries", "to_translate", "items"):
            if wrapper in raw and isinstance(raw[wrapper], (dict, list)):
                sub_map, sub_keep = _extract_translation_map(raw[wrapper], key_fields)
                tmap.update(sub_map)
                keep_orig.update(sub_keep)
                if wrapper != "by_exact":
                    return tmap, keep_orig
        # Also pick up hint_messages or by_scene_path if dict has flat string values
        for k, v in raw.items():
            if isinstance(v, str):
                tmap[k] = v
            elif isinstance(v, dict) and "zh" in v:
                tmap[k] = str(v["zh"])
                if v.get("keep_original"):
                    keep_orig.add(k)
    elif isinstance(raw, list):
        for item in raw:
            if not isinstance(item, dict):
                continue
            zh = item.get("zh")
            if zh is None:
                continue
            for kf in key_fields:
                kv = item.get(kf)
                if kv:
                    tmap[str(kv)] = str(zh)
                    if item.get("keep_original"):
                        keep_orig.add(str(kv))
                    break
    return tmap, keep_orig


def validate_directory(
    extracted_dir: str,
    translations_dir: str,
    glossary_path: Optional[str] = None,
    allow_partial: bool = False,
) -> Dict[str, Any]:
    glossary_rules = load_glossary(glossary_path)
    issues: List[Issue] = []
    checked_counts: Counter = Counter()

    # Load extracted sources
    i2_src = _load_json_if_exists(os.path.join(extracted_dir, "i2_languages.json")) or {}
    yarn_src = _load_json_if_exists(os.path.join(extracted_dir, "yarn_dialogues.json")) or {}
    tmp_src = _load_json_if_exists(os.path.join(extracted_dir, "scene_tmp_texts.json")) or {}
    comp_src = _load_json_if_exists(os.path.join(extracted_dir, "custom_components.json")) or {}
    dll_src = _load_json_if_exists(os.path.join(extracted_dir, "dll_hardcoded.json")) or {}

    # Load extra protected tokens from extracted puzzle data (excluding short ambiguous words)
    extra_protected: Set[str] = set()
    pdata = comp_src.get("protected_puzzle_data") or {}
    for kw in pdata.get("all_protected_keywords", []):
        if "@" in kw or "." in kw or any(ch.isdigit() for ch in kw):
            extra_protected.add(kw)

    # 1. I2Languages
    i2_raw = _load_json_if_exists(os.path.join(translations_dir, "i2_languages.json"))
    i2_map, i2_keep = _extract_translation_map(i2_raw, ("term", "effective_en", "en"))
    for t in i2_src.get("terms", []):
        if not t.get("needs_translation"):
            continue
        term = t["term"]
        en = t["effective_en"]
        zh = i2_map.get(term) if term in i2_map else i2_map.get(en)
        checked_counts["i2_languages"] += 1
        issues.extend(
            check_entry(
                "i2_languages",
                term,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=term in i2_keep or en in i2_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
            )
        )

    # 2. Yarn dialogues + bytecode hint_messages
    yarn_raw = _load_json_if_exists(os.path.join(translations_dir, "yarn_dialogues.json"))
    yarn_map, yarn_keep = _extract_translation_map(yarn_raw, ("line_id", "en"))
    hint_map: Dict[str, str] = {}
    hint_keep: Set[str] = set()
    if isinstance(yarn_raw, dict) and "hint_messages" in yarn_raw:
        hint_map, hint_keep = _extract_translation_map(yarn_raw["hint_messages"], ("id", "en"))
    for ln in yarn_src.get("lines", []):
        if not ln.get("needs_translation"):
            continue
        lid = ln["line_id"]
        en = ln["en"]
        zh = yarn_map.get(lid) if lid in yarn_map else yarn_map.get(en)
        checked_counts["yarn_dialogues"] += 1
        issues.extend(
            check_entry(
                "yarn_dialogues",
                lid,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=lid in yarn_keep or en in yarn_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
                check_speaker_prefix=True,
            )
        )
    for hm in yarn_src.get("hint_messages", []):
        hid = hm["id"]
        en = hm["en"]
        zh = hint_map.get(hid) or hint_map.get(en) or yarn_map.get(en)
        checked_counts["yarn_hints"] += 1
        issues.extend(
            check_entry(
                "yarn_hints",
                hid,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=hid in hint_keep or en in hint_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
            )
        )

    # 3. Scene TMP texts
    tmp_raw = _load_json_if_exists(os.path.join(translations_dir, "scene_tmp_texts.json"))
    tmp_map, tmp_keep = _extract_translation_map(tmp_raw, ("id", "en"))
    tmp_sp_map: Dict[str, str] = {}
    if isinstance(tmp_raw, dict) and isinstance(tmp_raw.get("by_scene_path"), dict):
        tmp_sp_map = {str(k): str(v) for k, v in tmp_raw["by_scene_path"].items() if isinstance(v, str)}
    for item in tmp_src.get("to_translate", []):
        tid = item["id"]
        en = item["en"]
        zh = tmp_map.get(tid) if tid in tmp_map else tmp_map.get(en)
        if zh is None:
            # Check if any scene_path override covers it
            for occ in item.get("occurrences", []):
                sp_key = f"{occ['scene']}::{occ['hierarchy_path']}||{en}"
                sp_key2 = f"{occ['scene']}::{occ['hierarchy_path']}"
                if sp_key in tmp_sp_map:
                    zh = tmp_sp_map[sp_key]
                    break
                if sp_key2 in tmp_sp_map:
                    zh = tmp_sp_map[sp_key2]
                    break
        checked_counts["scene_tmp_texts"] += 1
        issues.extend(
            check_entry(
                "scene_tmp_texts",
                tid,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=tid in tmp_keep or en in tmp_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
                puzzle_clue_warning=bool(item.get("puzzle_clue_warning", False)),
            )
        )

    # 4. Custom components (track typewriter JournalController entries!)
    typewriter_texts: Set[str] = set()
    for jc in (comp_src.get("components") or {}).get("JournalController", []):
        for msg in jc.get("messages", []):
            if msg.get("uses_typewriter"):
                typewriter_texts.add(msg.get("en", ""))

    comp_raw = _load_json_if_exists(os.path.join(translations_dir, "custom_components.json"))
    comp_map, comp_keep = _extract_translation_map(comp_raw, ("id", "en"))
    bucket_maps: Dict[str, Dict[str, str]] = {}
    if isinstance(comp_raw, dict) and isinstance(comp_raw.get("buckets"), dict):
        for bname, bdict in comp_raw["buckets"].items():
            if isinstance(bdict, dict):
                bucket_maps[bname] = {str(k): str(v) for k, v in bdict.items() if isinstance(v, str)}

    for item in comp_src.get("to_translate", []):
        cid = item["id"]
        bucket = item["pack_bucket"]
        en = item["en"]
        bmap = bucket_maps.get(bucket, {})
        zh = comp_map.get(cid) or bmap.get(en) or comp_map.get(en)
        checked_counts["custom_components"] += 1
        issues.extend(
            check_entry(
                f"custom_components.{bucket}",
                cid,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=cid in comp_keep or en in comp_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
                forbid_non_bmp=(bucket == "notepadAndTts"),
                forbid_new_tmp_tags=(en in typewriter_texts),
            )
        )

    # 5. DLL hardcoded
    dll_raw = _load_json_if_exists(os.path.join(translations_dir, "dll_hardcoded.json"))
    dll_map, dll_keep = _extract_translation_map(dll_raw, ("id", "en"))
    for item in dll_src.get("entries", []):
        did = item["id"]
        en = item["en"]
        mkey = f"{item['member_key']}||{en}"
        bucket = item["pack_bucket"]
        zh = dll_map.get(did) or dll_map.get(mkey) or dll_map.get(en)
        checked_counts["dll_hardcoded"] += 1
        issues.extend(
            check_entry(
                f"dll_hardcoded.{bucket}",
                did,
                en,
                zh,
                allow_partial=allow_partial,
                keep_original=did in dll_keep or mkey in dll_keep or en in dll_keep,
                glossary_rules=glossary_rules,
                extra_protected=extra_protected,
                forbid_non_bmp=(bucket == "notepadAndTts"),
            )
        )

    error_cnt = sum(1 for x in issues if x.severity == "ERROR")
    warn_cnt = sum(1 for x in issues if x.severity == "WARNING")
    return {
        "passed": error_cnt == 0,
        "checked_counts": dict(checked_counts),
        "total_checked": sum(checked_counts.values()),
        "error_count": error_cnt,
        "warning_count": warn_cnt,
        "glossary_rules_loaded": len(glossary_rules),
        "issues": [asdict(x) for x in issues],
    }


def validate_pack(
    pack_path: str,
    extracted_dir: str,
    glossary_path: Optional[str] = None,
) -> Dict[str, Any]:
    """Validate a compiled pack.json directly against Schema v1 and QA rules."""
    with open(pack_path, "r", encoding="utf-8") as f:
        pack = json.load(f)
    glossary_rules = load_glossary(glossary_path)
    issues: List[Issue] = []

    meta = pack.get("meta")
    if not isinstance(meta, dict) or meta.get("schemaVersion") != 1:
        issues.append(Issue("ERROR", "schema_meta", "pack.json", "meta", "meta.schemaVersion must be 1"))

    # Load extracted sources to recover source English & check protectedTexts collisions
    i2_src = _load_json_if_exists(os.path.join(extracted_dir, "i2_languages.json")) or {}
    yarn_src = _load_json_if_exists(os.path.join(extracted_dir, "yarn_dialogues.json")) or {}
    tmp_src = _load_json_if_exists(os.path.join(extracted_dir, "scene_tmp_texts.json")) or {}
    comp_src = _load_json_if_exists(os.path.join(extracted_dir, "custom_components.json")) or {}
    dll_src = _load_json_if_exists(os.path.join(extracted_dir, "dll_hardcoded.json")) or {}

    i2_en_by_term = {t["term"]: t["effective_en"] for t in i2_src.get("terms", [])}
    yarn_en_by_id = {ln["line_id"]: ln["en"] for ln in yarn_src.get("lines", [])}
    yarn_known_projects = {p["project"] for p in (yarn_src.get("meta") or {}).get("projects", []) if p.get("project")}

    def _norm_le(s: str) -> str:
        return s.replace("\r\n", "\n").replace("\r", "\n")

    scene_path_en: Dict[str, str] = {}
    for occ in tmp_src.get("occurrences", []):
        occ_scene = str(occ.get("scene") or "")
        occ_af = str(occ.get("asset_file") or "")
        prefix = "prefab" if (occ_scene.lower().endswith(".assets") or occ_af.lower().endswith(".assets")) else occ_scene
        sp = f"{prefix}::{occ['hierarchy_path']}"
        scene_path_en.setdefault(sp, _norm_le(occ.get("text", "")))

    typewriter_texts: Set[str] = set()
    for jc in (comp_src.get("components") or {}).get("JournalController", []):
        for msg in jc.get("messages", []):
            if msg.get("uses_typewriter"):
                raw_m = msg.get("en", "")
                typewriter_texts.add(raw_m)
                typewriter_texts.add(_norm_le(raw_m))

    # Reverse lookup maps: en / normalized_en / scene_path -> Set[source_id]
    # Ensures glossary exclude_ids (e.g. 'dll_0012', 'comp_0001', 'tmp_0839') still apply
    # when validating compiled pack.json tables keyed by English text or Scene::Path.
    norm_ws_re = re.compile(r"\s+")

    def _norm_en(s: str) -> str:
        return norm_ws_re.sub(" ", _norm_le(s)).strip()

    ids_by_en: Dict[str, Set[str]] = {}
    ids_by_norm_en: Dict[str, Set[str]] = {}
    ids_by_scene_path: Dict[str, Set[str]] = {}

    def _reg_source_id(en_text: str, sid: str) -> None:
        if not en_text or not sid:
            return
        ids_by_en.setdefault(en_text, set()).add(sid)
        ids_by_en.setdefault(_norm_le(en_text), set()).add(sid)
        ids_by_norm_en.setdefault(_norm_en(en_text), set()).add(sid)

    for t in i2_src.get("terms", []):
        if t.get("needs_translation"):
            _reg_source_id(t.get("effective_en", ""), t.get("term", ""))
    for ln in yarn_src.get("lines", []):
        if ln.get("needs_translation"):
            _reg_source_id(ln.get("en", ""), ln.get("line_id", ""))
    for hm in yarn_src.get("hint_messages", []):
        _reg_source_id(hm.get("en", ""), hm.get("id", ""))
    for item in tmp_src.get("to_translate", []):
        tid = item.get("id", "")
        en_text = item.get("en", "")
        en_le = _norm_le(en_text)
        _reg_source_id(en_text, tid)
        for occ in item.get("occurrences", []):
            occ_scene = str(occ.get("scene") or "")
            occ_af = str(occ.get("asset_file") or "")
            prefix = "prefab" if (occ_scene.lower().endswith(".assets") or occ_af.lower().endswith(".assets")) else occ_scene
            sp_base = f"{prefix}::{occ['hierarchy_path']}"
            ids_by_scene_path.setdefault(sp_base, set()).add(tid)
            ids_by_scene_path.setdefault(f"{sp_base}||{en_text}", set()).add(tid)
            ids_by_scene_path.setdefault(f"{sp_base}||{en_le}", set()).add(tid)
    for item in comp_src.get("to_translate", []):
        _reg_source_id(item.get("en", ""), item.get("id", ""))
    for item in dll_src.get("entries", []):
        _reg_source_id(item.get("en", ""), item.get("id", ""))

    # Build lookup of translatable UI/component/I2 texts (excluding pure handle-with-digits like throwawayyy23940)
    # to catch accidental protectedTexts collisions that would block runtime UI translation.
    handle_with_digits_re = re.compile(r"^[A-Za-z_]+[0-9]+$")
    translatable_ui_lower: Dict[str, str] = {}
    for t in i2_src.get("terms", []):
        if t.get("needs_translation"):
            en_s = t["effective_en"].strip()
            if not handle_with_digits_re.match(en_s):
                translatable_ui_lower.setdefault(en_s.lower(), f"i2:{t['term']}")
    for item in tmp_src.get("to_translate", []):
        en_s = item["en"].strip()
        if not handle_with_digits_re.match(en_s):
            translatable_ui_lower.setdefault(en_s.lower(), f"tmp:{item['id']}")
    for item in comp_src.get("to_translate", []):
        en_s = item["en"].strip()
        if not handle_with_digits_re.match(en_s):
            translatable_ui_lower.setdefault(en_s.lower(), f"comp:{item['id']}")
    for item in dll_src.get("entries", []):
        en_s = item["en"].strip()
        if not handle_with_digits_re.match(en_s):
            translatable_ui_lower.setdefault(en_s.lower(), f"dll:{item['id']}")

    checked = 0

    # 1. i2Terms
    for term, zh in (pack.get("i2Terms") or {}).items():
        checked += 1
        en = i2_en_by_term.get(term, term)
        issues.extend(
            check_entry(
                "pack.i2Terms",
                term,
                en,
                zh,
                glossary_rules=glossary_rules,
                source_ids=ids_by_en.get(en),
            )
        )

    # 2. yarnLines
    yarn_lines_map = pack.get("yarnLines") or {}
    for lid, zh in yarn_lines_map.items():
        checked += 1
        en = yarn_en_by_id.get(lid, "")
        if en:
            issues.extend(
                check_entry(
                    "pack.yarnLines",
                    lid,
                    en,
                    zh,
                    glossary_rules=glossary_rules,
                    check_speaker_prefix=True,
                    source_ids=ids_by_en.get(en),
                )
            )
        elif not str(zh).strip():
            issues.append(Issue("ERROR", "missing_translation", "pack.yarnLines", lid, "Empty yarnLines translation"))

    # 3. yarnByProject
    for proj, pmap in (pack.get("yarnByProject") or {}).items():
        if yarn_known_projects and proj not in yarn_known_projects:
            issues.append(
                Issue(
                    "WARNING",
                    "unknown_yarn_project",
                    "pack.yarnByProject",
                    proj,
                    f"Unknown YarnProject name {proj!r}; expected one of {sorted(yarn_known_projects)}",
                )
            )
        if not isinstance(pmap, dict):
            issues.append(Issue("ERROR", "schema_type", "pack.yarnByProject", proj, "Project entry must be an object"))
            continue
        for lid, zh in pmap.items():
            checked += 1
            if lid in yarn_lines_map and yarn_lines_map[lid] != zh:
                issues.append(
                    Issue(
                        "ERROR",
                        "yarn_project_mismatch",
                        f"pack.yarnByProject.{proj}",
                        lid,
                        "yarnByProject value differs from global yarnLines value for the same line_id",
                        _preview(str(yarn_lines_map[lid])),
                        _preview(str(zh)),
                    )
                )
            en = yarn_en_by_id.get(lid, "")
            if en:
                issues.extend(
                    check_entry(
                        f"pack.yarnByProject.{proj}",
                        lid,
                        en,
                        zh,
                        glossary_rules=glossary_rules,
                        check_speaker_prefix=True,
                        source_ids=ids_by_en.get(en),
                    )
                )
            elif not str(zh).strip():
                issues.append(Issue("ERROR", "missing_translation", f"pack.yarnByProject.{proj}", lid, "Empty yarnByProject translation"))

    # 4. scenePaths
    for key, zh in (pack.get("scenePaths") or {}).items():
        checked += 1
        if "::" not in key:
            issues.append(
                Issue(
                    "ERROR",
                    "scene_path_format",
                    "pack.scenePaths",
                    key[:60],
                    "scenePaths key must start with '<SceneName>::<HierarchyPath>'",
                )
            )
            continue
        scene_prefix = key.split("::", 1)[0]
        if scene_prefix.lower().endswith(".assets"):
            issues.append(
                Issue(
                    "ERROR",
                    "unreachable_prefab_scene_path",
                    "pack.scenePaths",
                    key[:80],
                    f"scenePaths key uses unreachable asset filename prefix {scene_prefix!r}; must use 'prefab::'",
                )
            )
            continue
        if "||" in key:
            en = key.split("||", 1)[1]
        else:
            en = scene_path_en.get(key, "")
        sids = set(ids_by_scene_path.get(key, set()))
        if en:
            sids |= ids_by_en.get(en, set())
            issues.extend(
                check_entry(
                    "pack.scenePaths",
                    key[:80],
                    en,
                    zh,
                    glossary_rules=glossary_rules,
                    source_ids=sids or None,
                )
            )
        else:
            # No source English recovered; still validate non-empty/stub/mojibake/tag balance
            issues.extend(check_entry("pack.scenePaths", key[:80], "", zh, keep_original=True, source_ids=sids or None))

    # 5. components
    for bucket, bmap in (pack.get("components") or {}).items():
        if not isinstance(bmap, dict):
            continue
        for key, zh in bmap.items():
            checked += 1
            en = key.split("||", 1)[1] if "||" in key else key
            sids = ids_by_en.get(en) or ids_by_norm_en.get(_norm_en(en))
            issues.extend(
                check_entry(
                    f"pack.components.{bucket}",
                    key[:60],
                    en,
                    zh,
                    glossary_rules=glossary_rules,
                    forbid_non_bmp=(bucket == "notepadAndTts"),
                    forbid_new_tmp_tags=(bucket == "journal" and en in typewriter_texts),
                    source_ids=sids,
                )
            )

    # 6. exactTexts
    for en, zh in (pack.get("exactTexts") or {}).items():
        checked += 1
        sids = ids_by_en.get(en) or ids_by_norm_en.get(_norm_en(en))
        issues.extend(check_entry("pack.exactTexts", en[:60], en, zh, glossary_rules=glossary_rules, source_ids=sids))

    # 7. normalizedTexts
    for norm_en, zh in (pack.get("normalizedTexts") or {}).items():
        checked += 1
        sids = ids_by_norm_en.get(norm_en) or ids_by_norm_en.get(_norm_en(norm_en))
        issues.extend(check_entry("pack.normalizedTexts", norm_en[:60], norm_en, zh, glossary_rules=glossary_rules, source_ids=sids))

    # 8. ttsOverrides
    for en, ov in (pack.get("ttsOverrides") or {}).items():
        checked += 1
        if not isinstance(ov, dict):
            issues.append(Issue("ERROR", "tts_override_schema", "pack.ttsOverrides", en[:60], "ttsOverrides entry must be an object"))
            continue
        txt = ov.get("text")
        sids = ids_by_en.get(en) or ids_by_norm_en.get(_norm_en(en))
        issues.extend(
            check_entry(
                "pack.ttsOverrides",
                en[:60],
                en,
                txt if isinstance(txt, str) else None,
                glossary_rules=glossary_rules,
                forbid_non_bmp=True,
                source_ids=sids,
            )
        )
        dur = ov.get("durationSeconds")
        if dur is not None and (not isinstance(dur, (int, float)) or isinstance(dur, bool) or dur < 0):
            issues.append(
                Issue("ERROR", "tts_override_duration", "pack.ttsOverrides", en[:60], f"durationSeconds must be a non-negative number, got {dur!r}")
            )
        rate = ov.get("rate")
        if rate is not None and (not isinstance(rate, (int, float)) or isinstance(rate, bool) or rate < -10 or rate > 10):
            issues.append(
                Issue("ERROR", "tts_override_rate", "pack.ttsOverrides", en[:60], f"SAPI5 rate must be in [-10, 10], got {rate!r}")
            )

    # 9. protectedTexts collision check against both pack translations and extracted translatable UI texts
    pack_translated_lower: Dict[str, str] = {}
    for en, zh in (pack.get("exactTexts") or {}).items():
        if str(zh).strip() != en.strip():
            pack_translated_lower.setdefault(en.strip().lower(), "pack.exactTexts")
    for k, zh in (pack.get("scenePaths") or {}).items():
        en = k.split("||", 1)[1] if "||" in k else scene_path_en.get(k, "")
        if en and str(zh).strip() != en.strip():
            pack_translated_lower.setdefault(en.strip().lower(), f"pack.scenePaths:{k[:40]}")
    for bucket, bmap in (pack.get("components") or {}).items():
        if not isinstance(bmap, dict):
            continue
        for k, zh in bmap.items():
            en = k.split("||", 1)[1] if "||" in k else k
            if str(zh).strip() != en.strip():
                pack_translated_lower.setdefault(en.strip().lower(), f"pack.components.{bucket}")

    for pt in pack.get("protectedTexts") or []:
        if not isinstance(pt, str):
            continue
        pt_low = pt.strip().lower()
        if pt_low in pack_translated_lower:
            issues.append(
                Issue(
                    "ERROR",
                    "protected_text_ui_collision",
                    "pack.protectedTexts",
                    pt,
                    f"protectedTexts entry {pt!r} blocks translated entry in {pack_translated_lower[pt_low]}",
                )
            )
        elif pt_low in translatable_ui_lower:
            issues.append(
                Issue(
                    "ERROR",
                    "protected_text_ui_collision",
                    "pack.protectedTexts",
                    pt,
                    f"protectedTexts entry {pt!r} collides with translatable UI item {translatable_ui_lower[pt_low]} and will block runtime translation",
                )
            )

    # 10. Validate compiled regexes in patterns and protectedRegexes
    # Note: pack.json patterns use .NET named group syntax (?<name>...); convert to Python (?P<name>...) for syntax check
    dotnet_named_group_re = re.compile(r"\(\?<([A-Za-z_][A-Za-z0-9_]*)>")
    for p in pack.get("patterns") or []:
        rx_py = dotnet_named_group_re.sub(r"(?P<\1>", p.get("regex", ""))
        try:
            re.compile(rx_py)
        except re.error as e:
            issues.append(Issue("ERROR", "invalid_regex", "pack.patterns", str(p.get("id", "?")), f"Invalid regex: {e}"))
    for rx in pack.get("protectedRegexes") or []:
        rx_py = dotnet_named_group_re.sub(r"(?P<\1>", rx)
        try:
            re.compile(rx_py)
        except re.error as e:
            issues.append(Issue("ERROR", "invalid_regex", "pack.protectedRegexes", rx, f"Invalid regex: {e}"))

    error_cnt = sum(1 for x in issues if x.severity == "ERROR")
    warn_cnt = sum(1 for x in issues if x.severity == "WARNING")
    return {
        "passed": error_cnt == 0,
        "total_checked": checked,
        "error_count": error_cnt,
        "warning_count": warn_cnt,
        "glossary_rules_loaded": len(glossary_rules),
        "issues": [asdict(x) for x in issues],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate Lily's World XD Chinese translations.")
    parser.add_argument("--extracted-dir", default=DEFAULT_EXTRACTED_DIR)
    parser.add_argument("--translations-dir", default=DEFAULT_TRANSLATIONS_DIR)
    parser.add_argument(
        "--glossary",
        default=None,
        help="Path to glossary.json (defaults to <translations-dir>/glossary.json, then docs/glossary.json)",
    )
    parser.add_argument("--no-glossary", action="store_true", help="Disable automatic glossary lookup")
    parser.add_argument("--pack", default=None, help="Validate a compiled pack.json instead of translations-dir")
    parser.add_argument("--allow-partial", action="store_true", help="Treat missing translations as warnings instead of errors")
    parser.add_argument("--report", default=None, help="Optional path to write full JSON validation report")
    parser.add_argument("--max-print", type=int, default=40, help="Max issues to print to stdout")
    args = parser.parse_args()

    glossary_path = resolve_default_glossary_path(
        args.translations_dir,
        explicit_glossary=args.glossary,
        disable_glossary=args.no_glossary,
    )

    if args.pack:
        report = validate_pack(args.pack, args.extracted_dir, glossary_path=glossary_path)
    else:
        report = validate_directory(
            args.extracted_dir,
            args.translations_dir,
            glossary_path=glossary_path,
            allow_partial=args.allow_partial,
        )

    if args.report:
        os.makedirs(os.path.dirname(os.path.abspath(args.report)), exist_ok=True)
        with open(args.report, "w", encoding="utf-8", newline="\n") as f:
            json.dump(report, f, ensure_ascii=False, indent=2)

    print(
        f"[validate] passed={report['passed']} checked={report['total_checked']} "
        f"errors={report['error_count']} warnings={report['warning_count']} "
        f"glossary_rules={report['glossary_rules_loaded']}"
    )
    ordered_issues = [i for i in report["issues"] if i["severity"] == "ERROR"] + [
        i for i in report["issues"] if i["severity"] != "ERROR"
    ]
    for iss in ordered_issues[: args.max_print]:
        print(f"  [{iss['severity']}] ({iss['rule']}) {iss['module']} :: {iss['entry_id']}: {iss['message']}")
    if len(ordered_issues) > args.max_print:
        print(f"  ... (+{len(ordered_issues) - args.max_print} more issues)")

    return 0 if report["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
