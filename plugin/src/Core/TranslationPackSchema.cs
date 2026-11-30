using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace LilysWorldCN.Core
{
    public sealed class TranslationPack
    {
        public const int CurrentSchemaVersion = 1;

        [JsonProperty("meta")]
        public PackMeta Meta { get; set; } = new PackMeta();

        [JsonProperty("i2Terms")]
        public Dictionary<string, string> I2Terms { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("yarnLines")]
        public Dictionary<string, string> YarnLines { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("yarnByProject")]
        public Dictionary<string, Dictionary<string, string>> YarnByProject { get; set; } =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("scenePaths")]
        public Dictionary<string, string> ScenePaths { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("components")]
        public ComponentTranslations Components { get; set; } = new ComponentTranslations();

        [JsonProperty("exactTexts")]
        public Dictionary<string, string> ExactTexts { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("normalizedTexts")]
        public Dictionary<string, string> NormalizedTexts { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("patterns")]
        public List<PatternRule> Patterns { get; set; } = new List<PatternRule>();

        [JsonProperty("protectedTexts")]
        public List<string> ProtectedTexts { get; set; } = new List<string>();

        [JsonProperty("protectedPaths")]
        public List<string> ProtectedPaths { get; set; } = new List<string>();

        [JsonProperty("protectedRegexes")]
        public List<string> ProtectedRegexes { get; set; } = new List<string>();

        [JsonProperty("ttsOverrides")]
        public Dictionary<string, TtsOverrideEntry> TtsOverrides { get; set; } =
            new Dictionary<string, TtsOverrideEntry>(StringComparer.Ordinal);

        [JsonProperty("fontOverrides")]
        public Dictionary<string, string> FontOverrides { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [JsonProperty("textureOverrides")]
        public Dictionary<string, string> TextureOverrides { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public void MergeFrom(TranslationPack overlay)
        {
            if (overlay == null)
            {
                return;
            }

            if (overlay.Meta != null)
            {
                if (!string.IsNullOrEmpty(overlay.Meta.PackVersion))
                {
                    Meta.PackVersion = overlay.Meta.PackVersion;
                }
                if (!string.IsNullOrEmpty(overlay.Meta.Language))
                {
                    Meta.Language = overlay.Meta.Language;
                }
                if (!string.IsNullOrEmpty(overlay.Meta.GeneratedAt))
                {
                    Meta.GeneratedAt = overlay.Meta.GeneratedAt;
                }
            }

            MergeDict(I2Terms, overlay.I2Terms);
            MergeDict(YarnLines, overlay.YarnLines);
            MergeDict(ScenePaths, overlay.ScenePaths);
            MergeDict(ExactTexts, overlay.ExactTexts);
            MergeDict(NormalizedTexts, overlay.NormalizedTexts);
            MergeDict(FontOverrides, overlay.FontOverrides);
            MergeDict(TextureOverrides, overlay.TextureOverrides);

            if (overlay.YarnByProject != null)
            {
                foreach (var kv in overlay.YarnByProject)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == null)
                    {
                        continue;
                    }

                    if (!YarnByProject.TryGetValue(kv.Key, out var bucket))
                    {
                        bucket = new Dictionary<string, string>(StringComparer.Ordinal);
                        YarnByProject[kv.Key] = bucket;
                    }

                    MergeDict(bucket, kv.Value);
                }
            }

            if (overlay.Components != null)
            {
                Components ??= new ComponentTranslations();
                Components.MergeFrom(overlay.Components);
            }

            if (overlay.Patterns != null && overlay.Patterns.Count > 0)
            {
                var byId = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < Patterns.Count; i++)
                {
                    if (!string.IsNullOrEmpty(Patterns[i]?.Id))
                    {
                        byId[Patterns[i].Id] = i;
                    }
                }

                foreach (var rule in overlay.Patterns)
                {
                    if (rule == null || string.IsNullOrEmpty(rule.Regex))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(rule.Id) && byId.TryGetValue(rule.Id, out int idx))
                    {
                        Patterns[idx] = rule;
                    }
                    else
                    {
                        Patterns.Add(rule);
                        if (!string.IsNullOrEmpty(rule.Id))
                        {
                            byId[rule.Id] = Patterns.Count - 1;
                        }
                    }
                }
            }

            MergeUniqueList(ProtectedTexts, overlay.ProtectedTexts);
            MergeUniqueList(ProtectedPaths, overlay.ProtectedPaths);
            MergeUniqueList(ProtectedRegexes, overlay.ProtectedRegexes);

            if (overlay.TtsOverrides != null)
            {
                foreach (var kv in overlay.TtsOverrides)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                    {
                        TtsOverrides[kv.Key] = kv.Value;
                    }
                }
            }
        }

        internal static void MergeDict(Dictionary<string, string> target, Dictionary<string, string> source)
        {
            if (target == null || source == null)
            {
                return;
            }

            foreach (var kv in source)
            {
                if (kv.Key != null && kv.Value != null)
                {
                    target[kv.Key] = kv.Value;
                }
            }
        }

        private static void MergeUniqueList(List<string> target, List<string> source)
        {
            if (target == null || source == null)
            {
                return;
            }

            var existing = new HashSet<string>(target, StringComparer.Ordinal);
            foreach (var item in source)
            {
                if (!string.IsNullOrEmpty(item) && existing.Add(item))
                {
                    target.Add(item);
                }
            }
        }
    }

    public sealed class PackMeta
    {
        [JsonProperty("schemaVersion")]
        public int SchemaVersion { get; set; } = TranslationPack.CurrentSchemaVersion;

        [JsonProperty("language")]
        public string Language { get; set; } = "zh-CN";

        [JsonProperty("packVersion")]
        public string PackVersion { get; set; } = "0.0.0";

        [JsonProperty("gameVersion")]
        public string GameVersion { get; set; } = "Unity 2022.3.62f2";

        [JsonProperty("generatedAt")]
        public string GeneratedAt { get; set; } = string.Empty;

        [JsonProperty("entryCounts")]
        public Dictionary<string, int> EntryCounts { get; set; } = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    public sealed class ComponentTranslations
    {
        public const string BucketVideoSubtitles = "videoSubtitles";
        public const string BucketSubtitleEntries = "subtitleEntries";
        public const string BucketQuizzes = "quizzes";
        public const string BucketFlavorTexts = "flavorTexts";
        public const string BucketConsoleHack = "consoleHack";
        public const string BucketEmailErrors = "emailErrors";
        public const string BucketDllHardcoded = "dllHardcoded";
        public const string BucketNotepadAndTts = "notepadAndTts";
        public const string BucketJournal = "journal";
        public const string BucketPhoneDialer = "phoneDialer";
        public const string BucketNotifications = "notifications";
        public const string BucketUiMisc = "uiMisc";
        public const string BucketYarnHints = "yarnHints";

        [JsonProperty("videoSubtitles")]
        public Dictionary<string, string> VideoSubtitles { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("subtitleEntries")]
        public Dictionary<string, string> SubtitleEntries { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("quizzes")]
        public Dictionary<string, string> Quizzes { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("flavorTexts")]
        public Dictionary<string, string> FlavorTexts { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("consoleHack")]
        public Dictionary<string, string> ConsoleHack { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("emailErrors")]
        public Dictionary<string, string> EmailErrors { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("dllHardcoded")]
        public Dictionary<string, string> DllHardcoded { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("notepadAndTts")]
        public Dictionary<string, string> NotepadAndTts { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("journal")]
        public Dictionary<string, string> Journal { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("phoneDialer")]
        public Dictionary<string, string> PhoneDialer { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("notifications")]
        public Dictionary<string, string> Notifications { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("uiMisc")]
        public Dictionary<string, string> UiMisc { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonProperty("yarnHints")]
        public Dictionary<string, string> YarnHints { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonExtensionData]
        public Dictionary<string, Newtonsoft.Json.Linq.JToken> ExtraRawBuckets { get; set; } =
            new Dictionary<string, Newtonsoft.Json.Linq.JToken>(StringComparer.OrdinalIgnoreCase);

        [JsonIgnore]
        public Dictionary<string, Dictionary<string, string>> ExtraBuckets { get; } =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public void MaterializeExtraBuckets()
        {
            if (ExtraRawBuckets == null || ExtraRawBuckets.Count == 0)
            {
                return;
            }

            foreach (var kv in ExtraRawBuckets)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null)
                {
                    continue;
                }

                if (kv.Value.Type == Newtonsoft.Json.Linq.JTokenType.Object)
                {
                    var dict = kv.Value.ToObject<Dictionary<string, string>>();
                    if (dict != null)
                    {
                        if (!ExtraBuckets.TryGetValue(kv.Key, out var existing))
                        {
                            existing = new Dictionary<string, string>(StringComparer.Ordinal);
                            ExtraBuckets[kv.Key] = existing;
                        }
                        TranslationPack.MergeDict(existing, dict);
                    }
                }
            }
            ExtraRawBuckets.Clear();
        }

        public Dictionary<string, string> GetBucket(string bucketName)
        {
            if (string.IsNullOrEmpty(bucketName))
            {
                return null;
            }

            switch (bucketName)
            {
                case BucketVideoSubtitles: return VideoSubtitles;
                case BucketSubtitleEntries: return SubtitleEntries;
                case BucketQuizzes: return Quizzes;
                case BucketFlavorTexts: return FlavorTexts;
                case BucketConsoleHack: return ConsoleHack;
                case BucketEmailErrors: return EmailErrors;
                case BucketDllHardcoded: return DllHardcoded;
                case BucketNotepadAndTts: return NotepadAndTts;
                case BucketJournal: return Journal;
                case BucketPhoneDialer: return PhoneDialer;
                case BucketNotifications: return Notifications;
                case BucketUiMisc: return UiMisc;
                case BucketYarnHints: return YarnHints;
                default:
                    MaterializeExtraBuckets();
                    return ExtraBuckets.TryGetValue(bucketName, out var extra) ? extra : null;
            }
        }

        public IEnumerable<KeyValuePair<string, Dictionary<string, string>>> EnumerateBuckets()
        {
            MaterializeExtraBuckets();
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketVideoSubtitles, VideoSubtitles);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketSubtitleEntries, SubtitleEntries);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketQuizzes, Quizzes);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketFlavorTexts, FlavorTexts);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketConsoleHack, ConsoleHack);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketEmailErrors, EmailErrors);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketDllHardcoded, DllHardcoded);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketNotepadAndTts, NotepadAndTts);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketJournal, Journal);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketPhoneDialer, PhoneDialer);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketNotifications, Notifications);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketUiMisc, UiMisc);
            yield return new KeyValuePair<string, Dictionary<string, string>>(BucketYarnHints, YarnHints);
            foreach (var extra in ExtraBuckets)
            {
                yield return extra;
            }
        }

        public void MergeFrom(ComponentTranslations other)
        {
            if (other == null)
            {
                return;
            }

            MaterializeExtraBuckets();
            other.MaterializeExtraBuckets();

            TranslationPack.MergeDict(VideoSubtitles, other.VideoSubtitles);
            TranslationPack.MergeDict(SubtitleEntries, other.SubtitleEntries);
            TranslationPack.MergeDict(Quizzes, other.Quizzes);
            TranslationPack.MergeDict(FlavorTexts, other.FlavorTexts);
            TranslationPack.MergeDict(ConsoleHack, other.ConsoleHack);
            TranslationPack.MergeDict(EmailErrors, other.EmailErrors);
            TranslationPack.MergeDict(DllHardcoded, other.DllHardcoded);
            TranslationPack.MergeDict(NotepadAndTts, other.NotepadAndTts);
            TranslationPack.MergeDict(Journal, other.Journal);
            TranslationPack.MergeDict(PhoneDialer, other.PhoneDialer);
            TranslationPack.MergeDict(Notifications, other.Notifications);
            TranslationPack.MergeDict(UiMisc, other.UiMisc);
            TranslationPack.MergeDict(YarnHints, other.YarnHints);

            foreach (var kv in other.ExtraBuckets)
            {
                if (!ExtraBuckets.TryGetValue(kv.Key, out var target))
                {
                    target = new Dictionary<string, string>(StringComparer.Ordinal);
                    ExtraBuckets[kv.Key] = target;
                }
                TranslationPack.MergeDict(target, kv.Value);
            }
        }
    }

    public sealed class PatternRule
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("regex")]
        public string Regex { get; set; } = string.Empty;

        [JsonProperty("replacement")]
        public string Replacement { get; set; } = string.Empty;

        [JsonProperty("scope")]
        public string Scope { get; set; } = "global";
    }

    public sealed class TtsOverrideEntry
    {
        [JsonProperty("text")]
        public string Text { get; set; } = string.Empty;

        [JsonProperty("durationSeconds")]
        public float DurationSeconds { get; set; }

        [JsonProperty("rate")]
        public int Rate { get; set; }
    }

    public sealed class PackLoadReport
    {
        public bool Success { get; set; }
        public List<string> LoadedFiles { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
        public int I2TermCount { get; set; }
        public int YarnLineCount { get; set; }
        public int ScenePathCount { get; set; }
        public int ComponentEntryCount { get; set; }
        public int ExactTextCount { get; set; }
        public int NormalizedTextCount { get; set; }
        public int PatternCount { get; set; }
        public int ProtectedTextCount { get; set; }
        public int ProtectedPathCount { get; set; }
    }
}
