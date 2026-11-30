using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;

namespace RTLC.AmINima.RussianTranslation
{
    internal static class FullGameTables
    {
        private static readonly string[] TableNames = { "UI", "Keywords", "Ink" };
        private static readonly Dictionary<string, Dictionary<long, string>> Tables =
            new Dictionary<string, Dictionary<long, string>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> SearchTerms =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> RawInk =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> ChoiceKeywords =
            new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> ChoiceKeywordsIgnoreCase =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConditionalWeakTable<object, string> OriginalValues =
            new ConditionalWeakTable<object, string>();
        private static readonly Regex Escapes = new Regex(@"\\([\\ntr])");

        private static string _directory;
        private static PropertyInfo _table;
        private static PropertyInfo _keyId;
        private static PropertyInfo _key;
        private static PropertyInfo _value;
        private static PropertyInfo _localeIdentifier;
        private static PropertyInfo _localeCode;
        private static PropertyInfo _collectionName;
        private static MethodInfo _getEntryByKey;
        private static ScriptableObject _keywordsTable;
        private static readonly HashSet<string> ObservedTables = new HashSet<string>();
        private static Type _localizeStringEvent;
        private static MethodInfo _refreshString;

        internal static bool IsAvailable { get; private set; }

        internal static void StoryTextPrefix(ref string __0)
        {
            // The game prepends the speaker's voice command after this point.
            RuntimeText.TranslateStringOnly(ref __0);
        }

        internal static void ChoiceTextPrefix(ref string __0)
        {
            RuntimeText.TranslateChoiceOnly(ref __0);
        }

        internal static bool TryGetChoiceKeyword(string source, out string translation)
        {
            translation = null;
            if (string.IsNullOrEmpty(source))
                return false;
            string normalized = TranslationStore.NormalizeChoiceTypography(source);
            return ChoiceKeywords.TryGetValue(source, out translation) ||
                ChoiceKeywords.TryGetValue(normalized, out translation) ||
                ChoiceKeywordsIgnoreCase.TryGetValue(source, out translation) ||
                ChoiceKeywordsIgnoreCase.TryGetValue(normalized, out translation);
        }

        internal static IEnumerable<string> GetChoiceKeywords()
        {
            return ChoiceKeywords.Keys;
        }

        internal static void Initialize(string pluginDirectory, Action<MethodBase, MethodInfo, MethodInfo, string> patch)
        {
            Type entryType = Type.GetType("UnityEngine.Localization.Tables.StringTableEntry, Unity.Localization");
            Type searchType = Type.GetType("ConceptSearchTermsManager, Assembly-CSharp");
            if (entryType == null || searchType == null)
                return;

            Type pseudoLocale = Type.GetType("UnityEngine.Localization.Pseudo.PseudoLocale, Unity.Localization");
            if (pseudoLocale == null)
                return;
            MethodInfo format = AccessTools.Method(entryType, "GetLocalizedString",
                new[] { typeof(IFormatProvider), typeof(IList<object>), pseudoLocale });
            MethodInfo formatCache = AccessTools.Method(entryType, "GetOrCreateFormatCache");
            _table = AccessTools.Property(entryType, "Table");
            _keyId = AccessTools.Property(entryType, "KeyId");
            _key = AccessTools.Property(entryType, "Key");
            _value = AccessTools.Property(entryType, "Value");
            Type stringTable = Type.GetType("UnityEngine.Localization.Tables.StringTable, Unity.Localization");
            _getEntryByKey = stringTable == null ? null : AccessTools.Method(stringTable, "GetEntry", new[] { typeof(string) });
            if (format == null || formatCache == null || _table == null || _keyId == null || _key == null || _value == null)
                return;
            _localeIdentifier = AccessTools.Property(_table.PropertyType, "LocaleIdentifier");
            _collectionName = AccessTools.Property(_table.PropertyType, "TableCollectionName");
            if (_localeIdentifier == null || _collectionName == null)
                return;
            _localeCode = AccessTools.Property(_localeIdentifier.PropertyType, "Code");
            _localizeStringEvent = Type.GetType("UnityEngine.Localization.Components.LocalizeStringEvent, Unity.Localization");
            _refreshString = _localizeStringEvent == null ? null : AccessTools.Method(_localizeStringEvent, "RefreshString");
            if (_localeCode == null)
                return;

            _directory = Path.Combine(pluginDirectory, "Tables");
            ReadTables();
            MethodInfo prefix = AccessTools.Method(typeof(FullGameTables), nameof(ApplyEntryPrefix));
            patch(format, prefix, null, "StringTableEntry.GetLocalizedString");
            patch(formatCache, prefix, null, "StringTableEntry.GetOrCreateFormatCache");
            Type database = Type.GetType("UnityEngine.Localization.Settings.LocalizedStringDatabase, Unity.Localization");
            if (database != null)
            {
                patch(AccessTools.Method(database, "ProcessUntranslatedText"),
                    AccessTools.Method(typeof(FullGameTables), nameof(MissingInkPrefix)), null,
                    "LocalizedStringDatabase.ProcessUntranslatedText");
            }
            IsAvailable = true;
        }

        internal static void Reload()
        {
            if (!IsAvailable)
                return;

            ReadTables();
            if (_refreshString != null)
            {
                foreach (UnityEngine.Object component in UnityEngine.Object.FindObjectsOfType(_localizeStringEvent))
                    _refreshString.Invoke(component, null);
            }
        }

        private static void ReadTables()
        {
            Tables.Clear();
            SearchTerms.Clear();
            RawInk.Clear();
            ChoiceKeywords.Clear();
            ChoiceKeywordsIgnoreCase.Clear();
            foreach (string name in TableNames)
            {
                var entries = new Dictionary<long, string>();
                ReadRows(name, (key, value) =>
                {
                    long id;
                    if (!long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out id) || entries.ContainsKey(id))
                        return false;
                    entries.Add(id, value);
                    return true;
                });
                if (entries.Count != 0)
                    Tables.Add(name, entries);
            }
            ReadRows("RawInk", (key, value) =>
            {
                if (RawInk.ContainsKey(key))
                    return false;
                RawInk.Add(key, value);
                return true;
            });
            ReadRows("ChoiceKeywords", (key, value) =>
            {
                if (ChoiceKeywords.ContainsKey(key))
                    return false;
                ChoiceKeywords.Add(key, value);
                if (!ChoiceKeywordsIgnoreCase.ContainsKey(key))
                    ChoiceKeywordsIgnoreCase.Add(key, value);
                return true;
            });
            TranslationStore.InvalidateChoiceSuffixCache();
        }

        private static void ReadRows(string name, Func<string, string, bool> add)
        {
            string path = Path.Combine(_directory, name + ".ru.tsv");

            try
            {
                int lineNumber = 0;
                int loaded = 0;
                foreach (string line in BundleBridge.ReadLines("tables/" + name + ".ru.tsv.bytes", path))
                {
                    lineNumber++;
                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    int separator = line.IndexOf('\t');
                    if (separator <= 0 || separator == line.Length - 1 ||
                        !add(line.Substring(0, separator), Escapes.Replace(line.Substring(separator + 1), DecodeEscape)))
                    {
                        Plugin.Log.LogWarning(Path.GetFileName(path) + ": invalid row " + lineNumber);
                        continue;
                    }
                    loaded++;
                }
                Plugin.Log.LogInfo("Loaded " + loaded + " full-game translations for " + name + ".");
            }
            catch (IOException exception)
            {
                Plugin.Log.LogWarning("Could not load " + path + ": " + exception.Message);
            }
        }

        private static string DecodeEscape(Match match)
        {
            switch (match.Groups[1].Value)
            {
                case "n": return "\n";
                case "r": return "\r";
                case "t": return "\t";
                default: return "\\";
            }
        }

        private static void ApplyEntryPrefix(object __instance)
        {
            var table = _table.GetValue(__instance) as ScriptableObject;
            if (table == null)
                return;

            string locale = (string)_localeCode.GetValue(_localeIdentifier.GetValue(table));
            if (Plugin.Instance.TextDeveloperMode.Value && ObservedTables.Add(table.name))
                Plugin.Log.LogInfo("Observed localization table " + table.name + " (" + locale + ").");
            if (!string.Equals(locale, "en", StringComparison.OrdinalIgnoreCase))
                return;
            string tableName = (string)_collectionName.GetValue(table);
            Dictionary<long, string> entries;
            string translation;
            if (Tables.TryGetValue(tableName, out entries) &&
                entries.TryGetValue((long)_keyId.GetValue(__instance), out translation))
            {
                string value = (string)_value.GetValue(__instance);
                if (value != translation)
                {
                    OriginalValues.GetValue(__instance, ignored => value ?? string.Empty);
                    _value.SetValue(__instance, translation);
                }

                if (tableName == "Keywords")
                {
                    _keywordsTable = table;
                    string key = (string)_key.GetValue(__instance);
                    if (!string.IsNullOrEmpty(key))
                        SearchTerms[key] = translation;
                }
            }
            else if (OriginalValues.TryGetValue(__instance, out translation))
            {
                _value.SetValue(__instance, translation);
                OriginalValues.Remove(__instance);
            }
        }

        internal static void SearchPostfix(string keyTerm, string searchUpperInvariant, ref bool __result)
        {
            if (__result || string.IsNullOrEmpty(keyTerm) || string.IsNullOrEmpty(searchUpperInvariant))
                return;

            if (!SearchTerms.TryGetValue(keyTerm, out string translation) && _keywordsTable != null && _getEntryByKey != null)
            {
                object entry = _getEntryByKey.Invoke(_keywordsTable, new object[] { keyTerm });
                if (entry != null && Tables.TryGetValue("Keywords", out Dictionary<long, string> entries) &&
                    entries.TryGetValue((long)_keyId.GetValue(entry), out translation))
                    SearchTerms[keyTerm] = translation;
            }
            __result = (translation != null &&
                translation.IndexOf(searchUpperInvariant, StringComparison.OrdinalIgnoreCase) >= 0) ||
                TranslationStore.MatchesSearchText(keyTerm, searchUpperInvariant);
        }

        private static bool MissingInkPrefix(string key, object table, ref string __result)
        {
            if (key == null || table == null || !RawInk.TryGetValue(key.Trim(), out string translation) ||
                !string.Equals((string)_localeCode.GetValue(_localeIdentifier.GetValue(table)), "en", StringComparison.OrdinalIgnoreCase) ||
                (string)_collectionName.GetValue(table) != "Ink")
                return true;

            __result = translation;
            return false;
        }

        internal static void SaveSlotPostfix(object __instance)
        {
            ReplaceSavePrefix(__instance, "SlotNumberText", "NO. ", "№ ");
            ReplaceSavePrefix(__instance, "LoopText", "Loop ", "Цикл ");
            var date = AccessTools.Field(__instance.GetType(), "DateText")?.GetValue(__instance) as TMP_Text;
            if (date != null && date.text == "New")
                date.text = "Новый";
        }

        internal static void LocaleNamePostfix(object locale, ref string __result)
        {
            if (locale == null)
                return;

            object identifier = AccessTools.Property(locale.GetType(), "Identifier")?.GetValue(locale);
            if (identifier != null && string.Equals((string)_localeCode.GetValue(identifier), "en", StringComparison.OrdinalIgnoreCase))
                __result = "Русский";
        }

        private static void ReplaceSavePrefix(object slot, string field, string source, string translation)
        {
            var label = AccessTools.Field(slot.GetType(), field)?.GetValue(slot) as TMP_Text;
            if (label != null && label.text.StartsWith(source, StringComparison.Ordinal))
                label.text = translation + label.text.Substring(source.Length);
        }
    }
}
