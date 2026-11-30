using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RTLC.AmINima.RussianTranslation
{
    internal sealed class TextDisplayAudit
    {
        private static readonly Regex Markup = new Regex(@"<[^>]*>|\{[^}]*\}");
        private static readonly Regex English = new Regex(@"[A-Za-z]{2,}");
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private string _report;
        private float _nextSample;

        internal void Toggle(string directory)
        {
            if (_report != null)
            {
                _report = null;
                Plugin.Log.LogInfo("Text display audit stopped.");
                return;
            }

            try
            {
                string path = Path.Combine(directory, "text-display-audit-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".tsv");
                File.WriteAllText(path, "scene\tobject\tissue\tfont\tlayout\ttext\n", Encoding.UTF8);
                _seen.Clear();
                _nextSample = 0;
                _report = path;
                Plugin.Log.LogInfo("Text display audit: " + path);
            }
            catch (IOException ex)
            {
                Plugin.Log.LogWarning("Cannot start text display audit: " + ex.Message);
            }
        }

        internal void Sample()
        {
            if (_report == null || Time.unscaledTime < _nextSample)
                return;

            _nextSample = Time.unscaledTime + 0.5f;
            var rows = new StringBuilder();
            foreach (TMP_Text text in UnityEngine.Object.FindObjectsOfType<TMP_Text>())
            {
                if (!text.isActiveAndEnabled || text.color.a == 0 || text.maxVisibleCharacters == 0)
                    continue;
                var ui = text as TextMeshProUGUI;
                if (ui != null && (ui.canvas == null || !ui.canvas.isActiveAndEnabled || ui.canvasRenderer.cull ||
                    ui.canvasRenderer.GetInheritedAlpha() <= 0))
                    continue;
                if (ui == null)
                {
                    var renderer = text.GetComponent<Renderer>();
                    if (renderer == null || !renderer.isVisible)
                        continue;
                }
                Record(rows, text, text.text, text.isTextOverflowing);
            }
            foreach (Text text in UnityEngine.Object.FindObjectsOfType<Text>())
                if (text.isActiveAndEnabled && text.color.a > 0 && text.canvas != null && text.canvas.isActiveAndEnabled &&
                    !text.canvasRenderer.cull && text.canvasRenderer.GetInheritedAlpha() > 0)
                    Record(rows, text, text.text, false);

            if (rows.Length == 0)
                return;
            try
            {
                File.AppendAllText(_report, rows.ToString(), Encoding.UTF8);
            }
            catch (IOException ex)
            {
                _report = null;
                Plugin.Log.LogWarning("Text display audit stopped: " + ex.Message);
            }
        }

        private void Record(StringBuilder rows, Component component, string value, bool overflow)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            string plain = Markup.Replace(value, "");
            string issue = English.IsMatch(plain) ? "latin" : "";
            if (plain.IndexOfAny(new[] { '\u25A1', '\u25A0', '\uFFFD' }) >= 0)
                issue += " glyph";
            if (overflow)
                issue += " overflow";

            string font = "<legacy-or-none>";
            string layout = "<no-rect>";
            TMP_Text tmp = component as TMP_Text;
            if (tmp != null && tmp.font != null)
            {
                string sourceFont = tmp.font.sourceFontFile == null ? "<none>" : tmp.font.sourceFontFile.name;
                font = tmp.font.name + " [" + sourceFont + "]";
                layout = "box=" + Format(tmp.rectTransform.rect.width) + "x" + Format(tmp.rectTransform.rect.height) +
                    ";fontSize=" + Format(tmp.fontSize);
                string missing = FindMissingTMPGlyphs(tmp.font, plain);
                if (!string.IsNullOrEmpty(missing))
                    issue += " missing-glyph=" + missing;
            }
            else
            {
                Text legacy = component as Text;
                if (legacy != null && legacy.font != null)
                {
                    font = legacy.font.name;
                    RectTransform rect = legacy.rectTransform;
                    layout = "box=" + Format(rect.rect.width) + "x" + Format(rect.rect.height) +
                        ";fontSize=" + legacy.fontSize.ToString(CultureInfo.InvariantCulture);
                    string missing = FindMissingLegacyGlyphs(legacy.font, plain);
                    if (!string.IsNullOrEmpty(missing))
                        issue += " missing-glyph=" + missing;
                }
            }

            string path = component.name;
            for (Transform parent = component.transform.parent; parent != null; parent = parent.parent)
                path = parent.name + "/" + path;
            string row = Escape(SceneManager.GetActiveScene().name) + "\t" + Escape(path) + "\t" +
                issue.Trim() + "\t" + Escape(font) + "\t" + Escape(layout) + "\t" + Escape(value);
            if (_seen.Add(row))
                rows.AppendLine(row);
        }

        private static string FindMissingTMPGlyphs(TMP_FontAsset font, string value)
        {
            var missing = new StringBuilder();
            var seen = new HashSet<char>();
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!IsCyrillic(c) || !seen.Add(c))
                    continue;
                // Check the assigned face only. The audit must expose a missing
                // glyph instead of hiding it through another font asset.
                if (!font.HasCharacter(c, false, true))
                {
                    if (missing.Length > 0)
                        missing.Append(',');
                    missing.Append("U+").Append(((int)c).ToString("X4"));
                }
            }
            return missing.ToString();
        }

        private static string FindMissingLegacyGlyphs(Font font, string value)
        {
            var missing = new StringBuilder();
            var seen = new HashSet<char>();
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!IsCyrillic(c) || !seen.Add(c) || font.HasCharacter(c))
                    continue;
                if (missing.Length > 0)
                    missing.Append(',');
                missing.Append("U+").Append(((int)c).ToString("X4"));
            }
            return missing.ToString();
        }

        private static bool IsCyrillic(char c)
        {
            return (c >= '\u0400' && c <= '\u052F') || c == '\u2116';
        }

        private static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static string Format(float value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
