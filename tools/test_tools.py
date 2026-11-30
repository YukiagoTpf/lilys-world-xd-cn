"""End-to-end verification tests for extract_all.py, validate_translations.py, and build_pack.py."""
from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

EXTRACTED_DIR = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "extracted"))

from assemble_dist import (  # noqa: E402
    DEFAULT_PDF_NAME,
    DEFAULT_PLUGIN_DLL,
    PLUGIN_DLL_NAME,
    PLUGIN_FOLDER_NAME,
    PLUGIN_GUID,
    assemble_dist,
    sha256_file,
    validate_media_inputs,
)
from build_pack import STANDARD_COMPONENT_BUCKETS, compile_pack  # noqa: E402
from validate_translations import (  # noqa: E402
    DEFAULT_DOCS_GLOSSARY_PATH,
    check_entry,
    load_glossary,
    resolve_default_glossary_path,
    validate_pack,
)


class TestExtractedData(unittest.TestCase):
    """Verify integrity, completeness, encoding, and counts of data/extracted/*.json."""

    def _load(self, name: str):
        path = os.path.join(EXTRACTED_DIR, name)
        self.assertTrue(os.path.isfile(path), f"Missing extracted file: {path}")
        with open(path, "r", encoding="utf-8") as f:
            raw = f.read()
        self.assertNotIn("\ufffd", raw, f"UTF-8 replacement mojibake found in {name}")
        return json.loads(raw)

    def test_i2_languages(self):
        d = self._load("i2_languages.json")
        self.assertEqual(d["stats"]["total_terms"], 367)
        self.assertEqual(d["stats"]["text_terms"], 352)
        self.assertEqual(d["stats"]["existing_zh_placeholder"], 4)
        self.assertGreater(d["stats"]["needs_translation"], 300)
        # Ensure terms with empty Languages[0] still expose effective_en
        empty_en_terms = [t for t in d["terms"] if t["term_type_id"] == 0 and not t["en"] and t["needs_translation"]]
        self.assertGreater(len(empty_en_terms), 20)
        for t in empty_en_terms:
            self.assertEqual(t["effective_en"], t["term"])

    def test_yarn_dialogues(self):
        d = self._load("yarn_dialogues.json")
        self.assertEqual(d["stats"]["total_lines"], 739)
        self.assertEqual(d["stats"]["unique_line_ids"], 739)
        self.assertTrue(d["meta"]["all_line_ids_globally_unique"])
        self.assertEqual(
            d["stats"]["per_project"],
            {
                "SeclinkChat": 199,
                "SteamChatProject": 8,
                "Phone Chat Program": 460,
                "AlexSeclink": 72,
            },
        )
        # Verify bytecode SetHintMessage extraction
        self.assertEqual(d["stats"]["bytecode_hint_messages_unique"], 9)
        self.assertGreaterEqual(d["stats"]["bytecode_answer_commands"], 15)
        # Ensure rich tags preserved verbatim
        tagged = [ln for ln in d["lines"] if "<color=" in ln["en"]]
        self.assertGreater(len(tagged), 100)

    def test_scene_tmp_texts(self):
        d = self._load("scene_tmp_texts.json")
        by_af = d["stats"]["by_asset_file"]
        for req in ("level1", "level2", "level3", "level4", "level5", "sharedassets2.assets", "resources.assets"):
            self.assertIn(req, by_af)
        self.assertEqual(by_af["level2"]["tmp_total"], 3681)
        self.assertEqual(by_af["level4"]["tmp_total"], 2943)
        self.assertEqual(by_af["sharedassets2.assets"]["tmp_total"], 253)
        self.assertEqual(by_af["resources.assets"]["ui_text_total"], 116)
        self.assertEqual(d["stats"]["engine_debug_ui_occurrences"], 116)
        # Verify GameObject hierarchy paths are populated
        sample_occ = [o for o in d["occurrences"] if o["asset_file"] == "level2"][:50]
        self.assertTrue(all("/" in o["hierarchy_path"] or o["hierarchy_path"] for o in sample_occ))
        # Ensure puzzle clue display words like "Evelyn Tan" are NOT silently dropped
        to_trans_texts = {t["en"] for t in d["to_translate"]}
        self.assertIn("Evelyn Tan", to_trans_texts)

    def test_custom_components(self):
        d = self._load("custom_components.json")
        comps = d["components"]
        self.assertEqual(len(comps["VideoSubtitles"]), 13)
        self.assertEqual(len(comps["QuizManager"]), 7)
        self.assertEqual(len(comps["SimpleQuizManager"]), 3)
        self.assertEqual(len(comps["NotepadTyper"]), 1)
        self.assertEqual(len(comps["EmailKeywordError"]), 3)
        self.assertEqual(len(comps["FlavorTextTrigger_UI"]), 11)
        self.assertEqual(len(comps["ConsoleHackAnimationLocalized"]), 1)
        self.assertEqual(len(comps["ButtonTextChanger"]), 28)
        self.assertEqual(len(comps["JournalController"]), 1)
        self.assertEqual(len(comps["JournalController"][0]["messages"]), 3)
        self.assertEqual(len(comps["PhoneDialer"]), 2)
        self.assertEqual(len(comps["PhoneDialer"][0]["voicemailSubtitles"]), 9)
        self.assertEqual(len(comps["SystemNotification"]), 3)
        self.assertEqual(len(comps["Calculator"]), 1)
        self.assertEqual(len(comps["VoicePlayIris"]), 3)
        # Protected data sanity
        pdata = d["protected_puzzle_data"]
        self.assertIn("radiantlilyhan@hotmail.com", pdata["all_protected_keywords"])
        self.assertIn("20030325", pdata["all_protected_keywords"])
        self.assertIn("4242399559", pdata["all_protected_keywords"])
        self.assertIn("lilysworldxd", pdata["all_protected_keywords"])

    def test_dll_hardcoded(self):
        d = self._load("dll_hardcoded.json")
        per_class = d["stats"]["per_class"]
        # Exact 152 audio subtitles matching docs/reverse-findings.md Section 4.3
        audio_expected = {
            "AudioPlayer": 58,
            "VoicePlay": 44,
            "VoicePlayerThree": 27,
            "VoicePlayIris": 8,
            "VoiceNotePlayer": 8,
            "MeditationPlayer": 7,
        }
        for cls, cnt in audio_expected.items():
            self.assertEqual(per_class.get(cls), cnt, f"Mismatch for {cls}")
        self.assertEqual(sum(per_class[c] for c in audio_expected), 152)

        # Ensure key UI / console / horror hardcoded classes present
        for cls in (
            "ConsoleHackAnimationLocalized",
            "ConsoleTransferInterrupted",
            "RadiantPathSystemAwareness",
            "ObjectiveManager",
            "PhoneDialer",
            "QuizManager",
            "SimpleQuizManager",
            "SecretChatMemberUpdater",
            "ShooterScoreManager",
            "SimpleVideoPlayerUI",
            "NotepadTyper",
            "WindowsTTS",
            "Calculator",
            "SystemNotification",
            "WifiTray",
        ):
            self.assertGreater(per_class.get(cls, 0), 0, f"Missing DLL class {cls}")

        # Ensure zero debug log / shader leakage
        for e in d["entries"]:
            self.assertNotIn("Shader not found", e["en"])
            self.assertNotIn("is not assigned", e["en"])
            self.assertNotIn("SUBTITLES: Loaded", e["en"])
            self.assertNotIn("-ExecutionPolicy", e["en"])

    def test_summary(self):
        s = self._load("summary.json")
        self.assertEqual(s["unity_version"], "2022.3.62f2")
        self.assertGreater(s["totals"]["cross_module_unique_en"], 2400)
        self.assertGreater(s["totals"]["cross_module_unique_words"], 40000)


class TestValidatorRules(unittest.TestCase):
    """Verify every QA rule in validate_translations.py catches defects and accepts valid zh."""

    def test_valid_entry_passes(self):
        glossary = load_glossary_from_obj([{"en": "The Radiant Path", "zh": "光辉之路", "forbidden": ["光明大道"]}])
        issues = check_entry(
            "yarn_dialogues",
            "line:1234",
            'Them: <color=purple><b>Alex</b></color>: Join The Radiant Path at <link="theradiantpath.com">theradiantpath.com</link> [adminname] [party]',
            'Them: <color=purple><b>亚历克斯</b></color>：来 <link="theradiantpath.com">theradiantpath.com</link> 加入光辉之路吧 [adminname] [party]',
            glossary_rules=glossary,
            check_speaker_prefix=True,
        )
        errors = [i for i in issues if i.severity == "ERROR"]
        self.assertEqual(errors, [])

    def test_missing_and_stub(self):
        r1 = check_entry("m", "id1", "Hello world", "")
        self.assertTrue(any(i.rule == "missing_translation" and i.severity == "ERROR" for i in r1))
        r2 = check_entry("m", "id2", "Hello world", "你好")
        self.assertTrue(any(i.rule == "placeholder_stub" for i in r2))
        r3 = check_entry("m", "id3", "Hello world", "正常\ufffd乱码")
        self.assertTrue(any(i.rule == "mojibake" for i in r3))

    def test_multiline_and_control_chars(self):
        # Standard multiline (\n, \r\n) and tabs (\t) MUST pass with zero errors
        r_ok = check_entry(
            "dll_hardcoded.notepadAndTts",
            "dll_nt",
            "I CAN SEE YOU.\nGET OUT.",
            "我看见你了。\n\t快出去。\r\n立刻离开。",
            forbid_non_bmp=True,
        )
        self.assertEqual([i for i in r_ok if i.severity == "ERROR"], [])

        # Real illegal control chars (NUL/BEL) MUST still be caught
        r_bad = check_entry("m", "id_ctrl", "Hello world", "你好\x07世界")
        self.assertTrue(any(i.rule == "control_chars" and i.severity == "ERROR" for i in r_bad))

    def test_rich_tags_and_links(self):
        r1 = check_entry("m", "id1", "<b>Hello</b>", "<b>你好")
        self.assertTrue(any(i.rule == "rich_tag_balance" for i in r1))
        r2 = check_entry("m", "id2", '<link="lilysworldxd.com/studyguidepassword">Click</link>', '<link="bad-id">点击</link>')
        self.assertTrue(any(i.rule == "link_id_mismatch" for i in r2))
        r3 = check_entry("m", "id3", "[color=blue]**irislovesdogs**[/color]: Hint", "[color=blue]**irislovesdogs**: 提示")
        self.assertTrue(any(i.rule == "bbcode_balance" for i in r3))

    def test_placeholders_and_speaker_prefix(self):
        r1 = check_entry("m", "id1", "Welcome, [adminname] on [date] {name}", "欢迎，[adminname]")
        self.assertTrue(any(i.rule == "placeholder_mismatch" for i in r1))
        r2 = check_entry("yarn_dialogues", "line:1", "Me: Hello!", "我：你好！", check_speaker_prefix=True)
        self.assertTrue(any(i.rule == "yarn_speaker_prefix" for i in r2))

    def test_special_runtime_constraints(self):
        r1 = check_entry("custom_components.notepadAndTts", "c1", "I SEE YOU.", "我看见你了💖", forbid_non_bmp=True)
        self.assertTrue(any(i.rule == "notepad_non_bmp" for i in r1))
        r2 = check_entry("custom_components.journal", "c2", "do i look pretty?", "<color=red>我好看吗？</color>", forbid_new_tmp_tags=True)
        self.assertTrue(any(i.rule == "typewriter_rich_tag" for i in r2))

    def test_glossary_and_protected_tokens(self):
        glossary = load_glossary_from_obj([{"en": "The Radiant Path", "zh": "光辉之路", "forbidden": ["光明大道"]}])
        r1 = check_entry("m", "id1", "Welcome to The Radiant Path", "欢迎来到光明大道", glossary_rules=glossary)
        rules = {i.rule for i in r1}
        self.assertIn("glossary_mismatch", rules)
        self.assertIn("glossary_forbidden", rules)

        r2 = check_entry("m", "id2", "Email radiantlilyhan@hotmail.com with code 20030325", "发邮件给莉莉并输入密码")
        self.assertTrue(any(i.rule == "protected_puzzle_token_lost" for i in r2))

        # Multi-line UI label containing a glossary term split across \n must pass
        g_ml = load_glossary_from_obj([{"en": "Pudong Artist Residency", "zh": "浦东艺术家驻留项目"}])
        r3 = check_entry("m", "id3", "Pudong Artist Residency", "浦东艺术家\n驻留项目", glossary_rules=g_ml)
        self.assertEqual([i for i in r3 if i.severity == "ERROR"], [])


class TestBuildPackEndToEnd(unittest.TestCase):
    """Test full build_pack.py compilation against pack.json Schema v1."""

    def test_compile_and_validate_pack_schema_v1(self):
        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            os.makedirs(tdir)

            # Create realistic partial translation fixtures covering all 5 modules + auxiliary configs
            with open(os.path.join(tdir, "i2_languages.json"), "w", encoding="utf-8") as f:
                json.dump({"translations": {"Enable webcam": "启用摄像头", "Quit Game": "退出游戏"}}, f, ensure_ascii=False)
            with open(os.path.join(tdir, "yarn_dialogues.json"), "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "lines": {
                            "line:488e9d08": "Them: <color=purple><b>Alex</b></color>：嘿，艾丽丝让我进这个聊天室。你在吗？",
                            "line:c190d6a3": "Friend: 嘿，一切还好吗？",
                        },
                        "hint_messages": {
                            "yarn_hint_004": "[color=blue]**irislovesdogs**[/color]：那些心理咨询师里有没有哪位看起来很不对劲？"
                        },
                    },
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "scene_tmp_texts.json"), "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "by_exact": {
                            "View streamer mode settings (contains mild spoilers)": "查看主播模式设置（含轻微剧透）",
                            "Before": "修图前",
                            "Tab": "标签页",
                        }
                    },
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "custom_components.json"), "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "buckets": {
                            "journal": {"do i look pretty?": "我看起来漂亮吗？"},
                            "phoneDialer": {"*ringing*": "*响铃声*"},
                            "notifications": {"Good luck.": "祝你好运。"},
                            "uiMisc": {"Local Area Connection": "本地连接"},
                            "videoSubtitles": {"hey Seraphine": "嘿，塞拉菲娜"},
                            "notepadAndTts": {"I SEE YOU.": "我看见你了。"},
                        }
                    },
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "dll_hardcoded.json"), "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "entries": [
                            {"en": "[Lily] ok recording this here because", "zh": "[莉莉] 好吧，我在这里录音是因为"},
                            {"en": "You're next.", "zh": "下一个就是你。"},
                            {"en": "2 members", "zh": "2 名成员"},
                            {"en": "Score: ", "zh": "得分："},
                            {"en": "I CAN SEE YOU.\nGET OUT.", "zh": "我看见你了。\n快出去。"},
                            {
                                "en": 'C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n[+] Initializing secure handshake...\n[+] Verifying encryption keys...\n[+] Authentication successful.\n[+] Preparing data stream...\n[+] Transferring emails... (complete)\n\nC:\\Users\\Lily>transfer_data --source="C:\\Users\\You\\Documents" --recursive --stealth\n',
                                "zh": 'C:\\用户\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n[+] 正在初始化安全握手...\n[+] 正在验证加密密钥...\n[+] 身份验证成功。\n[+] 正在准备数据流...\n[+] 正在传输电子邮件...（完成）\n\nC:\\用户\\Lily>transfer_data --source="C:\\用户\\You\\Documents" --recursive --stealth\n',
                            },
                        ]
                    },
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "patterns.json"), "w", encoding="utf-8") as f:
                json.dump(
                    [{"id": "shooter_score", "regex": r"^Score: (?<n>\d+)$", "replacement": "得分：${n}", "scope": "global"}],
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "tts_overrides.json"), "w", encoding="utf-8") as f:
                json.dump({"I can see you, {name}.": {"text": "我看见你了，{name}。", "durationSeconds": 3.0, "rate": -2}}, f, ensure_ascii=False)
            with open(os.path.join(tdir, "texture_overrides.json"), "w", encoding="utf-8") as f:
                json.dump({"Untitled design (12)@@241x187": "tab_thumb_12.png"}, f, ensure_ascii=False)

            out_pack = os.path.join(tmpdir, "pack.json")
            res = subprocess.run(
                [
                    sys.executable,
                    os.path.join(TOOLS_DIR, "build_pack.py"),
                    "--extracted-dir",
                    EXTRACTED_DIR,
                    "--translations-dir",
                    tdir,
                    "--out",
                    out_pack,
                    "--allow-partial",
                    "--no-glossary",
                ],
                capture_output=True,
                text=True,
            )
            self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)

            with open(out_pack, "r", encoding="utf-8") as f:
                pack = json.load(f)
            self.assertEqual(pack["meta"]["schemaVersion"], 1)
            self.assertEqual(pack["meta"]["language"], "zh-CN")
            self.assertEqual(pack["i2Terms"]["Enable webcam"], "启用摄像头")
            self.assertIn("SeclinkChat", pack["yarnByProject"])
            self.assertIn("SteamChatProject", pack["yarnByProject"])
            self.assertEqual(pack["yarnLines"]["line:488e9d08"], pack["yarnByProject"]["SeclinkChat"]["line:488e9d08"])

            # Verify all standard component buckets exist & populated correctly
            for b in STANDARD_COMPONENT_BUCKETS:
                self.assertIn(b, pack["components"])
            self.assertEqual(pack["components"]["journal"]["do i look pretty?"], "我看起来漂亮吗？")
            self.assertEqual(pack["components"]["phoneDialer"]["*ringing*"], "*响铃声*")
            self.assertEqual(pack["components"]["notifications"]["Good luck."], "祝你好运。")
            self.assertEqual(pack["components"]["subtitleEntries"]["AudioPlayer||[Lily] ok recording this here because"], "[莉莉] 好吧，我在这里录音是因为")
            # Verify short dllHardcoded entries get Class.Member||en, Class||en, AND en keys in dllHardcoded bucket
            # while NOT polluting global exactTexts!
            dll_bucket = pack["components"]["dllHardcoded"]
            self.assertEqual(dll_bucket["You're next."], "下一个就是你。")
            self.assertEqual(dll_bucket["ObjectiveManager||You're next."], "下一个就是你。")
            self.assertEqual(dll_bucket["2 members"], "2 名成员")
            self.assertEqual(dll_bucket["SecretChatMemberUpdater||2 members"], "2 名成员")
            self.assertEqual(dll_bucket["Score: "], "得分：")
            self.assertEqual(dll_bucket["ShooterScoreManager||Score: "], "得分：")
            self.assertNotIn("2 members", pack["exactTexts"])
            self.assertNotIn("Score: ", pack["exactTexts"])
            self.assertIn("[color=blue]**irislovesdogs**[/color]: Do any of the therapists stand out to you?", pack["components"]["yarnHints"])

            # Scene-only short ambiguous word "Before" stays in scenePaths and NOT in global exactTexts
            self.assertNotIn("Before", pack["exactTexts"])
            self.assertTrue(any(k.endswith("||Before") for k in pack["scenePaths"]))
            # RB-02: Prefab short word "Tab" uses prefab:: key (no unreachable .assets::) AND mirrors to exactTexts
            self.assertIn("prefab::Tab/Text (TMP)||Tab", pack["scenePaths"])
            self.assertEqual(pack["exactTexts"].get("Tab"), "标签页")
            self.assertEqual([k for k in pack["scenePaths"] if k.split("::", 1)[0].lower().endswith(".assets")], [])
            # Long unambiguous sentence mirrors into exactTexts
            self.assertIn("View streamer mode settings (contains mild spoilers)", pack["exactTexts"])
            self.assertGreater(len(pack["protectedTexts"]), 100)
            self.assertEqual(len(pack["protectedRegexes"]), 3)

            # Verify pack passes validate_pack cleanly
            vr = validate_pack(out_pack, EXTRACTED_DIR)
            self.assertTrue(vr["passed"], msg=vr)

    def test_protected_texts_zero_ui_collision(self):
        """Ensure compiled protectedTexts contains strict technical literals and ZERO translatable UI collisions."""
        with tempfile.TemporaryDirectory() as tmpdir:
            pack = compile_pack(EXTRACTED_DIR, tmpdir)
            pt = set(pack["protectedTexts"])
            pt_lower = {x.lower() for x in pt}

            # UI labels & free-response natural-language words must NOT be in global protectedTexts
            for forbidden_in_protected in (
                "New Tab",
                "History",
                "history",
                "Blog",
                "blog",
                "Evelyn Tan",
                "Holistic Living",
                "cat",
                "help",
                "trash",
                "rubbish",
                "dumpster",
                "garbage",
                "travel",
                "location",
                "teleportation",
                "the kite runner",
            ):
                self.assertNotIn(
                    forbidden_in_protected.lower(),
                    pt_lower,
                    f"UI/free-response word {forbidden_in_protected!r} must not be in global protectedTexts",
                )

            # Strict technical literals MUST be present
            for req in (
                "radiantlilyhan@gmail.com",
                "radiantlilyhan@hotmail.com",
                "lilysworldxd",
                "20030325",
                "4242399559",
                "0140",
                "404Tab",
                "GalleryViewAddress",
                "Me:",
                "Them:",
                "Friend:",
                "lilypad89",
                "Simonb",
                "IAMREADY",
                "FTANS",
            ):
                self.assertIn(req, pt, f"Missing required strict protected literal: {req!r}")

            # Exhaustive zero-collision check against ALL translatable UI entries in data/extracted/
            # (pure alphanumeric forum handles like throwawayyy23940 are intentionally protected handles)
            import re as _re

            handle_re = _re.compile(r"^[A-Za-z_]+[0-9]+$")
            for fname, key_list, field_en, filter_key in (
                ("i2_languages.json", "terms", "effective_en", "needs_translation"),
                ("scene_tmp_texts.json", "to_translate", "en", None),
                ("custom_components.json", "to_translate", "en", None),
                ("dll_hardcoded.json", "entries", "en", None),
            ):
                with open(os.path.join(EXTRACTED_DIR, fname), "r", encoding="utf-8") as f:
                    src = json.load(f)
                for item in src.get(key_list, []):
                    if filter_key and not item.get(filter_key):
                        continue
                    en_s = item[field_en].strip()
                    if handle_re.match(en_s):
                        continue
                    self.assertNotIn(
                        en_s.lower(),
                        pt_lower,
                        f"protectedTexts collides with translatable item in {fname}: {item[field_en]!r}",
                    )

    def test_validate_pack_checks_all_sections(self):
        """Verify validate_pack covers scenePaths, yarnByProject, normalizedTexts, ttsOverrides, and protectedTexts collisions."""
        with tempfile.TemporaryDirectory() as tmpdir:
            bad_pack = {
                "meta": {"schemaVersion": 1},
                "i2Terms": {},
                "yarnLines": {"line:488e9d08": "Them: <color=purple><b>Alex</b></color>：你好"},
                "yarnByProject": {
                    "SeclinkChat": {"line:488e9d08": "错误的说话人前缀：你好"},
                },
                "scenePaths": {
                    "BadKeyWithoutSeparator": "测试",
                    "sharedassets2.assets::Tab/Text (TMP)||Tab": "标签页",
                    "Game::Canvas/Btn||<b>Click</b>": "<b>未闭合",
                },
                "components": {},
                "exactTexts": {},
                "normalizedTexts": {
                    "Welcome [adminname]": "欢迎缺失占位符",
                },
                "patterns": [],
                "protectedTexts": ["New Tab"],
                "protectedPaths": [],
                "protectedRegexes": [],
                "ttsOverrides": {
                    "I can see you, {name}.": {"text": "我看见你了💖", "durationSeconds": -1, "rate": 25},
                },
            }
            p = os.path.join(tmpdir, "bad_pack.json")
            with open(p, "w", encoding="utf-8") as f:
                json.dump(bad_pack, f, ensure_ascii=False)
            rep = validate_pack(p, EXTRACTED_DIR)
            self.assertFalse(rep["passed"])
            rules = {iss["rule"] for iss in rep["issues"]}
            self.assertIn("yarn_project_mismatch", rules)
            self.assertIn("yarn_speaker_prefix", rules)
            self.assertIn("scene_path_format", rules)
            self.assertIn("unreachable_prefab_scene_path", rules)
            self.assertIn("rich_tag_balance", rules)
            self.assertIn("placeholder_mismatch", rules)
            self.assertIn("protected_text_ui_collision", rules)
            self.assertIn("notepad_non_bmp", rules)
            self.assertIn("tts_override_duration", rules)
            self.assertIn("tts_override_rate", rules)

    def test_default_glossary_fallback_resolution(self):
        """Verify resolve_default_glossary_path checks <translations_dir>/glossary.json then docs/glossary.json."""
        with tempfile.TemporaryDirectory() as tmpdir:
            # Explicit glossary wins
            self.assertEqual(resolve_default_glossary_path(tmpdir, explicit_glossary="/custom/g.json"), "/custom/g.json")
            # Disabled returns None
            self.assertIsNone(resolve_default_glossary_path(tmpdir, disable_glossary=True))
            # Local translations_dir glossary wins over docs/glossary.json
            local_g = os.path.join(tmpdir, "glossary.json")
            with open(local_g, "w", encoding="utf-8") as f:
                f.write("{}")
            self.assertEqual(resolve_default_glossary_path(tmpdir), local_g)
            os.unlink(local_g)
            # Without local glossary, resolves to docs/glossary.json if present else None
            expected = DEFAULT_DOCS_GLOSSARY_PATH if os.path.isfile(DEFAULT_DOCS_GLOSSARY_PATH) else None
            self.assertEqual(resolve_default_glossary_path(tmpdir), expected)

    def test_real_docs_glossary_exclude_ids_end_to_end(self):
        """End-to-end build_pack with real docs/glossary.json verifies exclude_ids work in post-pack validation (dll_0012, comp_0001, tmp_0839)."""
        if not os.path.isfile(DEFAULT_DOCS_GLOSSARY_PATH):
            self.skipTest("docs/glossary.json not present")

        with open(os.path.join(EXTRACTED_DIR, "scene_tmp_texts.json"), "r", encoding="utf-8") as f:
            tmp_src = json.load(f)
        credits_item = next(x for x in tmp_src["to_translate"] if x["id"] == "tmp_0839")

        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            os.makedirs(tdir)
            # Translate dll_0012 & comp_0001 (keep Lily in C:\Users\Lily> via exclude_ids) and tmp_0839 (real Credits keeping real people names via exclude_ids)
            with open(os.path.join(tdir, "dll_hardcoded.json"), "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "entries": [
                            {
                                "id": "dll_0001",
                                "en": "C:\\Users\\Lily>",
                                "zh": "C:\\用户\\Lily>",
                            },
                            {
                                "id": "dll_0012",
                                "en": 'C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n[+] Initializing secure handshake...\n[+] Verifying encryption keys...\n[+] Authentication successful.\n[+] Preparing data stream...\n[+] Transferring emails... (complete)\n\nC:\\Users\\Lily>transfer_data --source="C:\\Users\\You\\Documents" --recursive --stealth\n',
                                "zh": 'C:\\用户\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n[+] 正在初始化安全握手...\n[+] 正在验证加密密钥...\n[+] 身份验证成功。\n[+] 正在准备数据流...\n[+] 正在传输电子邮件...（完成）\n\nC:\\用户\\Lily>transfer_data --source="C:\\用户\\You\\Documents" --recursive --stealth\n',
                            },
                        ]
                    },
                    f,
                    ensure_ascii=False,
                )
            with open(os.path.join(tdir, "custom_components.json"), "w", encoding="utf-8") as f:
                json.dump({"buckets": {"consoleHack": {"C:\\Users\\Lily>": "C:\\用户\\Lily>"}}}, f, ensure_ascii=False)

            # Build a realistic Chinese Credits translation keeping real staff names (Stephanie Poetri, Stephen Lightfoot III, etc.) & URLs
            credits_zh = (
                credits_item["en"]
                .replace("<b>Credits</b>", "<b>制作人员名单</b>")
                .replace("Made by SonderingEmily", "作者：SonderingEmily")
                .replace("Lily: Lilypichu", "莉莉：Lilypichu")
                .replace("Iris: SonderingEmily", "艾瑞丝：SonderingEmily")
                .replace("Webcam, Trevor, Scary Voice, Room Voicemail:", "摄像头、特雷弗、诡异声音、房间语音信箱：")
                .replace("Seraphine: Marie Mallillin", "塞拉菲娜：Marie Mallillin")
                .replace("Simon Boyd: Henry Qiu", "西蒙·博伊德：Henry Qiu")
                .replace("Janice K:", "珍妮丝·K：")
                .replace("Hosty Retreat Attendee:", "Hosty 静修营参与者：")
                .replace("Dress Up Game:", "换装游戏：")
                .replace("Thank you to all who playtested!", "感谢所有参与测试的玩家！")
                .replace("<b>Published by Kwalee</b>", "<b>发行商：Kwalee</b>")
            )
            with open(os.path.join(tdir, "scene_tmp_texts.json"), "w", encoding="utf-8") as f:
                json.dump({"by_exact": {credits_item["en"]: credits_zh}}, f, ensure_ascii=False)

            out_pack = os.path.join(tmpdir, "pack.json")
            # Do NOT pass --no-glossary: exercises automatic docs/glossary.json discovery & full pre+post validation!
            res = subprocess.run(
                [
                    sys.executable,
                    os.path.join(TOOLS_DIR, "build_pack.py"),
                    "--extracted-dir",
                    EXTRACTED_DIR,
                    "--translations-dir",
                    tdir,
                    "--out",
                    out_pack,
                    "--allow-partial",
                ],
                capture_output=True,
                text=True,
            )
            self.assertEqual(res.returncode, 0, msg=res.stdout + "\n" + res.stderr)
            self.assertTrue(os.path.isfile(out_pack))

    def test_pack_keys_contain_no_carriage_return(self):
        """Ensure build_pack normalizes \\r\\n/\\r -> \\n on scenePaths, components, exactTexts, normalizedTexts, ttsOverrides (#68)."""
        translations_dir = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "translations"))
        if not os.path.isfile(os.path.join(translations_dir, "scene_tmp_texts.json")):
            self.skipTest("Full translations directory not present")

        pack = compile_pack(EXTRACTED_DIR, translations_dir)
        for section in ("scenePaths", "exactTexts", "normalizedTexts", "ttsOverrides"):
            bad = [k for k in (pack.get(section) or {}) if "\r" in k]
            self.assertEqual(bad, [], f"Found raw \\r in pack.{section} keys: {bad[:5]}")
        for bname, bmap in (pack.get("components") or {}).items():
            bad = [k for k in bmap if "\r" in k]
            self.assertEqual(bad, [], f"Found raw \\r in pack.components.{bname} keys: {bad[:5]}")

        # Specifically assert tmp_0816 (\r<link="hosty.com/radiantpath/radiant-retreat">...) is normalized to \n
        expected_key = 'Game::Canvases/MinigameCanvas (1)/RealMinigameParent/Finished/LinkText||\n<link="hosty.com/radiantpath/radiant-retreat"><color=blue><u>Yes</u></color></link>'
        self.assertIn(expected_key, pack["scenePaths"])

    def test_build_pack_aborts_on_validation_error(self):
        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            os.makedirs(tdir)
            # Inject an invalid broken rich tag + non-BMP NotepadTyper char
            with open(os.path.join(tdir, "yarn_dialogues.json"), "w", encoding="utf-8") as f:
                json.dump({"lines": {"line:488e9d08": "错误前缀：<color=purple><b>未闭合"}}, f, ensure_ascii=False)
            out_pack = os.path.join(tmpdir, "pack.json")
            res = subprocess.run(
                [
                    sys.executable,
                    os.path.join(TOOLS_DIR, "build_pack.py"),
                    "--extracted-dir",
                    EXTRACTED_DIR,
                    "--translations-dir",
                    tdir,
                    "--out",
                    out_pack,
                    "--allow-partial",
                    "--no-glossary",
                ],
                capture_output=True,
                text=True,
            )
            self.assertNotEqual(res.returncode, 0)
            self.assertFalse(os.path.exists(out_pack))
            # Even with thousands of --allow-partial WARNINGs preceding it, ERROR details must be printed!
            self.assertIn("[ERROR]", res.stdout)
            self.assertIn("yarn_speaker_prefix", res.stdout)

    def test_rb01_disabled_i2_localize_enters_to_translate_and_hits_pack(self):
        """RB-01 regression: disabled I2.Loc.Localize must NEVER be marked covered_by_i2, must enter to_translate, and all 86 audit items must resolve."""
        import re as _re

        with open(os.path.join(EXTRACTED_DIR, "scene_tmp_texts.json"), "r", encoding="utf-8") as f:
            tmp_src = json.load(f)

        # 1. Zero disabled Localize occurrences may be classified as covered_by_i2
        bad_covered = [
            o for o in tmp_src["occurrences"]
            if o.get("has_i2_localize") and not o.get("i2_enabled") and o.get("covered_by_i2")
        ]
        self.assertEqual(bad_covered, [], f"Disabled Localize wrongly marked covered_by_i2: {bad_covered[:3]}")

        # 2. Key reclaimed disabled-I2 texts must exist in to_translate
        to_tr_en = {item["en"] for item in tmp_src["to_translate"]}
        self.assertIn("View Full Photosensitive Seizure Warning", to_tr_en)
        self.assertIn("Photosensitive Seizure Warning", to_tr_en)
        self.assertIn("Resolution", to_tr_en)
        self.assertIn("Music Volume", to_tr_en)
        self.assertTrue(any("Photosensitive Seizure Warning:" in s for s in to_tr_en))
        self.assertTrue(any("take the input and information from your PC, Steam, and webcam" in s for s in to_tr_en))

        # 3. Verify all 86 RB-01 items in docs/claude-missing-items.json against latest data/build/pack.json
        audit_path = os.path.abspath(os.path.join(TOOLS_DIR, "..", "docs", "claude-missing-items.json"))
        pack_path = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "build", "pack.json"))
        if not (os.path.isfile(audit_path) and os.path.isfile(pack_path)):
            self.skipTest("Audit or built pack.json not present")

        with open(audit_path, "r", encoding="utf-8") as f:
            audit = json.load(f)
        with open(pack_path, "r", encoding="utf-8") as f:
            pack = json.load(f)

        rb01_items = [it for it in audit["missing_items"] if it["category"] == "scene_text_disabled_i2_localize"]
        self.assertEqual(len(rb01_items), 86)

        occ_by_text = {}
        for o in tmp_src["occurrences"]:
            occ_by_text.setdefault(o["text"], []).append(o)

        sp = pack["scenePaths"]
        ex = pack["exactTexts"]
        nm = pack["normalizedTexts"]

        def _hit(scene, path, en):
            en_le = en.replace("\r\n", "\n").replace("\r", "\n")
            if f"{scene}::{path}||{en_le}" in sp:
                return sp[f"{scene}::{path}||{en_le}"]
            parts = [seg.replace("(Clone)", "") for seg in path.split("/")]
            for i in range(len(parts)):
                k = f"prefab::{'/'.join(parts[i:])}||{en_le}"
                if k in sp:
                    return sp[k]
            if en_le in ex:
                return ex[en_le]
            nk = _re.sub(r"\s+", " ", en_le).strip()
            if nk in nm:
                return nm[nk]
            return None

        hits = 0
        pure_filenames = []
        misses = []
        for it in rb01_items:
            en = it["en"]
            self.assertIn(en, occ_by_text, f"RB-01 item missing from extracted occurrences: {en!r}")
            scene, path = it["location"].split("::", 1)
            zh = _hit(scene, path, en)
            if zh is not None:
                hits += 1
            elif all(o.get("skip_reason") == "pure_filename" for o in occ_by_text[en]):
                pure_filenames.append(en)
            else:
                misses.append((it["location"], en))

        self.assertEqual(misses, [], f"RB-01 items missing from pack.json: {misses[:5]}")
        self.assertEqual(hits + len(pure_filenames), 86)
        self.assertEqual(hits, 82)
        self.assertEqual(sorted(pure_filenames), ["ArtShowInvite.png", "FinalPiece.png", "ovfuim.txt", "seraphine_truth.zip"])

    def test_rb02_zero_unreachable_sharedassets_keys_and_all_31_prefabs_hit_pack(self):
        """RB-02 regression: pack.json must have 0 unreachable *.assets:: keys and all 31 prefab items must hit both prefab:: and exactTexts."""
        import re as _re

        audit_path = os.path.abspath(os.path.join(TOOLS_DIR, "..", "docs", "claude-missing-items.json"))
        pack_path = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "build", "pack.json"))
        if not (os.path.isfile(audit_path) and os.path.isfile(pack_path)):
            self.skipTest("Audit or built pack.json not present")

        with open(audit_path, "r", encoding="utf-8") as f:
            audit = json.load(f)
        with open(pack_path, "r", encoding="utf-8") as f:
            pack = json.load(f)

        sp = pack["scenePaths"]
        ex = pack["exactTexts"]
        nm = pack["normalizedTexts"]

        # 1. Zero unreachable *.assets:: keys in scenePaths
        unreachable = [k for k in sp if k.split("::", 1)[0].lower().endswith(".assets")]
        self.assertEqual(unreachable, [], f"Found unreachable prefab asset keys: {unreachable[:5]}")
        prefab_keys = [k for k in sp if k.startswith("prefab::")]
        self.assertGreaterEqual(len(prefab_keys), 70)

        # 2. All 31 RB-02 items hit BOTH prefab::<hierarchy_path>||<en> AND exactTexts/normalizedTexts
        rb02_items = [it for it in audit["missing_items"] if it["category"] == "prefab_scenepath_key_unreachable"]
        self.assertEqual(len(rb02_items), 31)
        for it in rb02_items:
            en_le = it["en"].replace("\r\n", "\n").replace("\r", "\n")
            _, rel_path = it["location"].split("::", 1)
            prefab_key = f"prefab::{rel_path}||{en_le}"
            self.assertIn(prefab_key, sp, f"Missing prefab:: key for RB-02 item {it['en']!r}")
            nk = _re.sub(r"\s+", " ", en_le).strip()
            self.assertTrue(
                en_le in ex or nk in nm,
                f"RB-02 prefab short text {it['en']!r} missing exactTexts/normalizedTexts fallback",
            )

        # 3. Context-specific disambiguation preserved for Next & Email
        self.assertEqual(
            sp["Game::Canvases/BrowserCanvas/BrowserParent/Websitecontainer/CultWebsite/CultWhitmoreForgotPW/Scroll View/Viewport/Content/CultMembersPage/SecurityQuestion/Continue/Text (TMP)||Next"],
            "下一步",
        )
        self.assertEqual(sp["prefab::GOFixed/Quiz/Quiz/Nextbutton/Text (TMP)||Next"], "下一题")
        self.assertEqual(
            sp["Game::Canvases/BrowserCanvas/BrowserParent/Websitecontainer/CultWebsite/CultMembersArea/Scroll View/Viewport/Content/CultMembersPage/Login/Username||Email"],
            "电子邮箱",
        )
        self.assertEqual(sp["prefab::TaskbarButton 1/Label||Email"], "邮件")

    def test_rb04_taskbar_clock_am_pm_patterns(self):
        """RB-04 regression: pack.json patterns must localize 12-hour AM/PM taskbar clock strings (with and without seconds)."""
        import re as _re

        pack_path = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "build", "pack.json"))
        if not os.path.isfile(pack_path):
            self.skipTest("Built pack.json not present")

        with open(pack_path, "r", encoding="utf-8") as f:
            pack = json.load(f)

        pat_ids = {p.get("id") for p in pack.get("patterns", [])}
        for req_id in ("clock_am_hm", "clock_pm_hm", "clock_am_hms", "clock_pm_hms"):
            self.assertIn(req_id, pat_ids)

        dotnet_named_re = _re.compile(r"\(\?<([A-Za-z_][A-Za-z0-9_]*)>")

        def _apply_patterns(sample: str):
            for p in pack["patterns"]:
                rx = _re.compile(dotnet_named_re.sub(r"(?P<\1>", p["regex"]))
                if rx.search(sample):
                    rep = _re.sub(r"\$\{([A-Za-z_][A-Za-z0-9_]*)\}", r"\\g<\1>", p["replacement"])
                    return rx.sub(rep, sample)
            return None

        for sample, expected in (
            ("8:15 AM", "上午 8:15"),
            ("3:42 PM", "下午 3:42"),
            ("12:00 PM", "下午 12:00"),
            ("9:05:30 AM", "上午 9:05:30"),
            ("11:59:59 PM", "下午 11:59:59"),
        ):
            self.assertEqual(_apply_patterns(sample), expected)


class TestAssembleDist(unittest.TestCase):
    """End-to-end tests for tools/assemble_dist.py and generated PowerShell scripts."""

    REAL_TRANSLATIONS_DIR = os.path.abspath(os.path.join(TOOLS_DIR, "..", "data", "translations"))

    @staticmethod
    def _make_mock_media(root_dir: str):
        tex_dir = os.path.join(root_dir, "textures", "out")
        pdf_dir = os.path.join(root_dir, "pdf")
        os.makedirs(tex_dir, exist_ok=True)
        os.makedirs(pdf_dir, exist_ok=True)

        png_header = b"\x89PNG\r\n\x1a\n" + b"\x00" * 64
        p1 = "s1.png"
        p2 = "Group 181@@1080x1946@@584dacce.png"
        with open(os.path.join(tex_dir, p1), "wb") as f:
            f.write(png_header + b"S1")
        with open(os.path.join(tex_dir, p2), "wb") as f:
            f.write(png_header + b"G181")

        overrides = {
            "s1": p1,
            "Group 181@@1080x1946@@584dacce": p2,
            "Game::Canvases/DatingCanvas/Profile@@Group 181": p2,
        }
        overrides_path = os.path.join(root_dir, "textures", "texture_overrides.json")
        with open(overrides_path, "w", encoding="utf-8", newline="\n") as f:
            json.dump(overrides, f, ensure_ascii=False, indent=2)

        pdf_path = os.path.join(pdf_dir, DEFAULT_PDF_NAME)
        with open(pdf_path, "wb") as f:
            f.write(b"%PDF-1.7\n" + b"%mock localized ebook\n" * 100)

        return overrides_path, tex_dir, pdf_path, overrides

    def test_assemble_dist_validation_guards(self):
        with tempfile.TemporaryDirectory() as tmpdir:
            overrides_path, tex_dir, pdf_path, _ = self._make_mock_media(tmpdir)

            # Valid baseline passes
            errs, warns, ov, pngs, has_pdf = validate_media_inputs(overrides_path, tex_dir, pdf_path)
            self.assertEqual(errs, [])
            self.assertEqual(warns, [])
            self.assertEqual(len(ov), 3)
            self.assertEqual(len(pngs), 2)
            self.assertTrue(has_pdf)

            # Extra unreferenced PNG fails in strict mode
            extra_png = os.path.join(tex_dir, "stray.png")
            with open(extra_png, "wb") as f:
                f.write(b"\x89PNG\r\n\x1a\n" + b"\x00" * 32)
            errs, _, _, _, _ = validate_media_inputs(overrides_path, tex_dir, pdf_path)
            self.assertTrue(any("unreferenced PNG" in e for e in errs), errs)
            os.unlink(extra_png)

            # Bare-name collision with @@ disambiguated key fails
            bad_ov = os.path.join(tmpdir, "bad_ov.json")
            with open(bad_ov, "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "Group 181": "Group 181@@1080x1946@@584dacce.png",
                        "Group 181@@1080x1946@@584dacce": "Group 181@@1080x1946@@584dacce.png",
                    },
                    f,
                )
            errs, _, _, _, _ = validate_media_inputs(bad_ov, tex_dir, pdf_path)
            self.assertTrue(any("Bare-name collision" in e for e in errs), errs)

            # Missing referenced PNG and path traversal fail
            with open(bad_ov, "w", encoding="utf-8") as f:
                json.dump({"a": "missing.png", "b": "../evil.png"}, f)
            errs, _, _, _, _ = validate_media_inputs(bad_ov, tex_dir, pdf_path)
            self.assertTrue(any("missing" in e.lower() for e in errs), errs)
            self.assertTrue(any("Path traversal" in e for e in errs), errs)

            # Corrupted PDF header fails
            bad_pdf = os.path.join(tmpdir, "bad.pdf")
            with open(bad_pdf, "wb") as f:
                f.write(b"NOT_A_PDF" * 300)
            errs, _, _, _, _ = validate_media_inputs(overrides_path, tex_dir, bad_pdf)
            self.assertTrue(any("Invalid PDF header" in e for e in errs), errs)

    def test_assemble_dist_dry_run_no_side_effects(self):
        if not os.path.isfile(os.path.join(self.REAL_TRANSLATIONS_DIR, "scene_tmp_texts.json")):
            self.skipTest("Full translations directory not present")
        if not os.path.isfile(DEFAULT_PLUGIN_DLL):
            self.skipTest("Release LilysWorldCN.dll not present")

        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            shutil.copytree(self.REAL_TRANSLATIONS_DIR, tdir)
            existing_ov = os.path.join(tdir, "texture_overrides.json")
            if os.path.exists(existing_ov):
                os.unlink(existing_ov)
            media_dir = os.path.join(tmpdir, "media")
            self._make_mock_media(media_dir)
            out_dir = os.path.join(tmpdir, "dist_out")

            res = assemble_dist(
                out_dir=out_dir,
                plugin_dll=DEFAULT_PLUGIN_DLL,
                extracted_dir=EXTRACTED_DIR,
                translations_dir=tdir,
                build_pack_out=None,
                media_dir=media_dir,
                dry_run=True,
            )
            self.assertTrue(res["ok"], res)
            self.assertTrue(res["dry_run"])
            self.assertFalse(os.path.exists(out_dir))
            self.assertFalse(os.path.exists(os.path.join(tdir, "texture_overrides.json")))
            self.assertEqual(res["texture_count"], 2)
            self.assertEqual(res["texture_override_rules"], 3)
            self.assertEqual(res["entry_counts"]["textureOverrides"], 3)
            self.assertTrue(res["has_pdf"])

    def test_assemble_dist_full_build_and_manifest_hashes(self):
        if not os.path.isfile(os.path.join(self.REAL_TRANSLATIONS_DIR, "scene_tmp_texts.json")):
            self.skipTest("Full translations directory not present")
        if not os.path.isfile(DEFAULT_PLUGIN_DLL):
            self.skipTest("Release LilysWorldCN.dll not present")

        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            shutil.copytree(self.REAL_TRANSLATIONS_DIR, tdir)
            media_dir = os.path.join(tmpdir, "media")
            _, _, _, expected_overrides = self._make_mock_media(media_dir)
            out_dir = os.path.join(tmpdir, "dist_out")
            build_pack_out = os.path.join(tmpdir, "build", "pack.json")

            res = assemble_dist(
                out_dir=out_dir,
                plugin_dll=DEFAULT_PLUGIN_DLL,
                extracted_dir=EXTRACTED_DIR,
                translations_dir=tdir,
                build_pack_out=build_pack_out,
                media_dir=media_dir,
                dry_run=False,
            )
            self.assertTrue(res["ok"], res)
            self.assertTrue(res["synced_texture_overrides"])

            # Verify synced texture_overrides.json in translations dir
            synced_ov_path = os.path.join(tdir, "texture_overrides.json")
            self.assertTrue(os.path.isfile(synced_ov_path))
            with open(synced_ov_path, "r", encoding="utf-8") as f:
                self.assertEqual(json.load(f), expected_overrides)

            # Verify exact runtime paths inside dist
            plugin_root = os.path.join(out_dir, "BepInEx", "plugins", PLUGIN_FOLDER_NAME)
            dist_dll = os.path.join(plugin_root, PLUGIN_DLL_NAME)
            dist_pack = os.path.join(plugin_root, "translations", "pack.json")
            dist_pdf = os.path.join(plugin_root, "media", DEFAULT_PDF_NAME)
            dist_tex1 = os.path.join(plugin_root, "textures", "s1.png")
            dist_tex2 = os.path.join(plugin_root, "textures", "Group 181@@1080x1946@@584dacce.png")
            for p in (dist_dll, dist_pack, dist_pdf, dist_tex1, dist_tex2):
                self.assertTrue(os.path.isfile(p), f"Missing expected assembled file: {p}")

            # Verify pack.json matches build_pack_out and contains textureOverrides
            with open(dist_pack, "rb") as f1, open(build_pack_out, "rb") as f2:
                self.assertEqual(f1.read(), f2.read())
            with open(dist_pack, "r", encoding="utf-8") as f:
                pack_data = json.load(f)
            self.assertEqual(pack_data["textureOverrides"], expected_overrides)

            # Verify install.ps1 and uninstall.ps1 are UTF-8 with BOM + CRLF
            for ps_name in ("install.ps1", "uninstall.ps1"):
                with open(os.path.join(out_dir, ps_name), "rb") as f_ps:
                    raw_ps = f_ps.read()
                self.assertTrue(raw_ps.startswith(b"\xef\xbb\xbf"), f"{ps_name} missing UTF-8 BOM")
                self.assertIn(b"\r\n", raw_ps, f"{ps_name} should use CRLF for PowerShell 5.1")

            # Verify MANIFEST.json covers every file and SHA-256 matches disk bytes
            manifest_path = os.path.join(out_dir, "MANIFEST.json")
            with open(manifest_path, "r", encoding="utf-8") as f:
                manifest = json.load(f)
            self.assertEqual(manifest["pluginGuid"], PLUGIN_GUID)
            manifest_map = {entry["path"]: entry for entry in manifest["files"]}
            disk_rel_paths = set()
            for dp, _, fns in os.walk(out_dir):
                for fn in fns:
                    rel = os.path.relpath(os.path.join(dp, fn), out_dir).replace("\\", "/")
                    if rel != "MANIFEST.json":
                        disk_rel_paths.add(rel)
            self.assertEqual(set(manifest_map.keys()), disk_rel_paths)
            for rel, entry in manifest_map.items():
                digest, size = sha256_file(os.path.join(out_dir, rel.replace("/", os.sep)))
                self.assertEqual(entry["sha256"], digest, f"SHA-256 mismatch for {rel}")
                self.assertEqual(entry["size"], size, f"Size mismatch for {rel}")

    def test_installer_and_uninstaller_powershell_51_end_to_end(self):
        if sys.platform != "win32":
            self.skipTest("Windows PowerShell test only runs on Windows")
        ps_exe = shutil.which("powershell.exe")
        if not ps_exe:
            self.skipTest("powershell.exe not found")
        if not os.path.isfile(os.path.join(self.REAL_TRANSLATIONS_DIR, "scene_tmp_texts.json")):
            self.skipTest("Full translations directory not present")
        if not os.path.isfile(DEFAULT_PLUGIN_DLL):
            self.skipTest("Release LilysWorldCN.dll not present")

        with tempfile.TemporaryDirectory() as tmpdir:
            tdir = os.path.join(tmpdir, "translations")
            shutil.copytree(self.REAL_TRANSLATIONS_DIR, tdir)
            media_dir = os.path.join(tmpdir, "media")
            self._make_mock_media(media_dir)
            dist_dir = os.path.join(tmpdir, "dist")

            res = assemble_dist(
                out_dir=dist_dir,
                plugin_dll=DEFAULT_PLUGIN_DLL,
                extracted_dir=EXTRACTED_DIR,
                translations_dir=tdir,
                build_pack_out=None,
                media_dir=media_dir,
                dry_run=False,
            )
            self.assertTrue(res["ok"], res)

            install_ps1 = os.path.join(dist_dir, "install.ps1")
            uninstall_ps1 = os.path.join(dist_dir, "uninstall.ps1")

            # 1. Verify zero AST parse errors under Windows PowerShell 5.1
            for ps_file in (install_ps1, uninstall_ps1):
                parse_cmd = (
                    "$t=$null;$e=$null;"
                    f"[void][System.Management.Automation.Language.Parser]::ParseFile('{ps_file}',[ref]$t,[ref]$e);"
                    "if($e.Count -gt 0){$e|ForEach-Object{$_.Message};exit 1}"
                )
                r = subprocess.run([ps_exe, "-NoProfile", "-Command", parse_cmd], capture_output=True, text=True)
                self.assertEqual(r.returncode, 0, f"PS 5.1 parse error in {ps_file}: {r.stdout}\n{r.stderr}")

            # 2. Mock game root with apostrophe & spaces in folder name
            mock_game = os.path.join(tmpdir, "SteamLibrary", "lily's world XD")
            mock_data = os.path.join(mock_game, "lily's world XD_Data")
            os.makedirs(mock_data, exist_ok=True)
            with open(os.path.join(mock_game, "lily's world XD.exe"), "wb") as f:
                f.write(b"MZ" + b"\x00" * 16)
            sentinel_assets = os.path.join(mock_data, "resources.assets")
            sentinel_bytes = b"ORIGINAL_GAME_ASSETS_MUST_NEVER_CHANGE"
            with open(sentinel_assets, "wb") as f:
                f.write(sentinel_bytes)

            # 2a. Missing BepInEx 5 must abort with exit code 2 and leave game dir clean
            r_no_bep = subprocess.run(
                [ps_exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", install_ps1, "-GameDir", mock_game, "-Force"],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            self.assertEqual(r_no_bep.returncode, 2, r_no_bep.stdout + "\n" + r_no_bep.stderr)
            self.assertIn("BepInEx", r_no_bep.stdout)
            self.assertFalse(os.path.exists(os.path.join(mock_game, "BepInEx", "plugins")))

            # 2b. Add BepInEx 5 core markers + BepInEx.cfg (HideManagerGameObject = false) -> install succeeds, updates config & preserves game assets
            os.makedirs(os.path.join(mock_game, "BepInEx", "core"), exist_ok=True)
            cfg_dir = os.path.join(mock_game, "BepInEx", "config")
            os.makedirs(cfg_dir, exist_ok=True)
            bep_cfg_path = os.path.join(cfg_dir, "BepInEx.cfg")
            bep_cfg_initial = (
                "[Caching]\r\n"
                "EnableAssemblyCache = true\r\n"
                "\r\n"
                "[Chainloader]\r\n"
                "# Setting type: Boolean\r\n"
                "HideManagerGameObject = false\r\n"
                "\r\n"
                "[Logging.Console]\r\n"
                "Enabled = false\r\n"
            )
            with open(bep_cfg_path, "w", encoding="utf-8", newline="") as f:
                f.write(bep_cfg_initial)
            with open(os.path.join(mock_game, "winhttp.dll"), "wb") as f:
                f.write(b"MZ")
            with open(os.path.join(mock_game, "BepInEx", "core", "BepInEx.dll"), "wb") as f:
                f.write(b"MZ")

            r_ok = subprocess.run(
                [ps_exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", install_ps1, "-GameDir", mock_game, "-Force"],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            self.assertEqual(r_ok.returncode, 0, r_ok.stdout + "\n" + r_ok.stderr)
            installed_root = os.path.join(mock_game, "BepInEx", "plugins", PLUGIN_FOLDER_NAME)
            self.assertTrue(os.path.isfile(os.path.join(installed_root, PLUGIN_DLL_NAME)))
            self.assertTrue(os.path.isfile(os.path.join(installed_root, "translations", "pack.json")))
            self.assertTrue(os.path.isfile(os.path.join(installed_root, "textures", "s1.png")))
            self.assertTrue(os.path.isfile(os.path.join(installed_root, "media", DEFAULT_PDF_NAME)))
            with open(sentinel_assets, "rb") as f:
                self.assertEqual(f.read(), sentinel_bytes)
            with open(bep_cfg_path, "r", encoding="utf-8", newline="") as f:
                bep_cfg_after = f.read()
            self.assertEqual(
                bep_cfg_after,
                bep_cfg_initial.replace("HideManagerGameObject = false", "HideManagerGameObject = true"),
                "install.ps1 must only change HideManagerGameObject = false -> true inside [Chainloader]",
            )

            # 2b-2. When BepInEx.cfg does not exist yet (pre-first-run), install still succeeds cleanly
            os.unlink(bep_cfg_path)
            r_no_cfg = subprocess.run(
                [ps_exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", install_ps1, "-GameDir", mock_game, "-Force"],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            self.assertEqual(r_no_cfg.returncode, 0, r_no_cfg.stdout + "\n" + r_no_cfg.stderr)
            self.assertFalse(os.path.exists(bep_cfg_path))

            # 2c. Tamper a packaged file -> SHA-256 check must reject install with exit code 3
            staged_tex = os.path.join(dist_dir, "BepInEx", "plugins", PLUGIN_FOLDER_NAME, "textures", "s1.png")
            with open(staged_tex, "ab") as f:
                f.write(b"TAMPERED")
            r_bad_hash = subprocess.run(
                [ps_exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", install_ps1, "-GameDir", mock_game, "-Force"],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            self.assertEqual(r_bad_hash.returncode, 3, r_bad_hash.stdout + "\n" + r_bad_hash.stderr)

            # 2d. Uninstall removes ONLY plugin dir and optional cfg, leaving BepInEx & game assets intact
            os.makedirs(cfg_dir, exist_ok=True)
            cfg_path = os.path.join(cfg_dir, f"{PLUGIN_GUID}.cfg")
            with open(cfg_path, "w", encoding="utf-8") as f:
                f.write("[General]\nEnabled = true\n")

            r_un = subprocess.run(
                [ps_exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", uninstall_ps1, "-GameDir", mock_game, "-RemoveConfig", "-Force"],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
            )
            self.assertEqual(r_un.returncode, 0, r_un.stdout + "\n" + r_un.stderr)
            self.assertFalse(os.path.exists(installed_root))
            self.assertFalse(os.path.exists(cfg_path))
            self.assertTrue(os.path.isfile(os.path.join(mock_game, "winhttp.dll")))
            self.assertTrue(os.path.isfile(os.path.join(mock_game, "BepInEx", "core", "BepInEx.dll")))
            with open(sentinel_assets, "rb") as f:
                self.assertEqual(f.read(), sentinel_bytes)


def load_glossary_from_obj(terms):
    with tempfile.NamedTemporaryFile("w", suffix=".json", encoding="utf-8", delete=False) as tf:
        json.dump({"terms": terms}, tf, ensure_ascii=False)
        p = tf.name
    try:
        return load_glossary(p)
    finally:
        os.unlink(p)


if __name__ == "__main__":
    unittest.main(verbosity=2)
