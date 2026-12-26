// =============================================================================
// ME Workshop — Middle Euphrates Workshop · finished-site clean-up
// The first version of the site marked unconfirmed details with a "*" (at the end of a
// line, in front of a note, or after a number such as "3*") and showed notes saying the
// details were placeholders. Runs at start-up on the saved data: it takes those marks and
// notes out, and leaves every word of the text as it is. Safe to run on every start.
// =============================================================================

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ConsanWebApp
{
    public static partial class Store
    {
        // Notes that only said the site's details were placeholders.
        private static readonly string[] PlaceholderNoteKeys = { "footerMock", "reachNote", "visitMapNote" };

        private static readonly Regex TrailingStars = new Regex(@"\s*\*+\s*$", RegexOptions.Compiled);
        private static readonly Regex LeadingStars = new Regex(@"^\s*\*+\s+", RegexOptions.Compiled);

        /// <summary>Text without a placeholder "*" at its start or end. Web addresses are left alone.</summary>
        internal static string Unstar(string? s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            if (s.Contains("://") || s.StartsWith("/")) return s;
            string t = TrailingStars.Replace(s, "");
            if (t.IndexOf('\n') < 0) t = LeadingStars.Replace(t, "");   // one-line notes only, so a list in longer text keeps its bullets
            return t;
        }

        // Walks an object's text (properties, lists and dictionaries) and cleans it in place.
        // Returns true when anything changed.
        private static bool UnstarAll(object? obj, int depth = 0)
        {
            if (obj == null || depth > 6) return false;
            bool changed = false;

            if (obj is IDictionary dict)
            {
                foreach (var key in dict.Keys.Cast<object>().ToList())
                {
                    var v = dict[key];
                    if (v is string s)
                    {
                        string c = Unstar(s);
                        if (c != s) { dict[key] = c; changed = true; }
                    }
                    else changed |= UnstarAll(v, depth + 1);
                }
                return changed;
            }

            if (obj is IList list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var v = list[i];
                    if (v is string s)
                    {
                        string c = Unstar(s);
                        if (c != s) { list[i] = c; changed = true; }
                    }
                    else changed |= UnstarAll(v, depth + 1);
                }
                return changed;
            }

            var type = obj.GetType();
            if (type.IsPrimitive || type.IsEnum || obj is string || obj is DateTime || obj is decimal) return false;

            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                if (p.PropertyType == typeof(string))
                {
                    if (!p.CanWrite) continue;
                    var s = (string?)p.GetValue(obj);
                    if (s == null) continue;
                    string c = Unstar(s);
                    if (c != s) { p.SetValue(obj, c); changed = true; }
                }
                else if (!p.PropertyType.IsValueType)
                {
                    changed |= UnstarAll(p.GetValue(obj), depth + 1);
                }
            }
            return changed;
        }

        private static bool DropPlaceholderNotes(Dictionary<string, Dictionary<string, string>>? translations)
        {
            if (translations == null) return false;
            bool changed = false;
            foreach (var lang in translations.Values)
                foreach (var key in PlaceholderNoteKeys)
                    if (lang != null && lang.Remove(key)) changed = true;
            return changed;
        }

        private static void CleanPlaceholderMarks()
        {
            try
            {
                bool c = DropPlaceholderNotes(_content?.Translations);
                c |= UnstarAll(_content?.Translations);
                if (c) Persist(ContentPath, _content);

                if (UnstarAll(_indContent?.Translations)) Persist(IndustrialContentPath, _indContent);
                if (UnstarAll(_archival)) Persist(ArchivalPath, _archival);
                if (UnstarAll(_explorerCards)) Persist(ExplorerCardsPath, _explorerCards);
                if (UnstarAll(_guideContent)) Persist(GuideContentPath, _guideContent);

                // Two locations added from the map form carry only their Arabic name, so the
                // English page showed Arabic. Give them their English names.
                var englishNames = new Dictionary<string, string>
                {
                    ["ورشة الفرات الاوسط"] = "Middle Euphrates Workshop",
                    ["ورشة الفرات الأوسط"] = "Middle Euphrates Workshop",
                    ["الورشة المركزية"] = "Central Workshop"
                };
                bool pins = false;
                foreach (var pin in _mapPins)
                {
                    string ar = (pin.NameAr ?? "").Trim();
                    if (englishNames.TryGetValue(ar, out var en) && (string.IsNullOrWhiteSpace(pin.NameEn) || pin.NameEn.Trim() == ar))
                    { pin.NameEn = en; pins = true; }
                }
                if (pins) Persist(MapPinsPath, _mapPins);

                var gallery = GalleryList();
                if (UnstarAll(gallery)) Persist(GalleryPath, gallery);
            }
            catch (Exception ex)
            {
                Console.WriteLine("Placeholder clean-up skipped: " + ex.Message);
            }
        }
    }
}
