using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using UnityEngine.Video;
using Object = UnityEngine.Object;
using UIText = UnityEngine.UI.Text;

namespace RTLC.AmINima.RussianTranslation
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "rtlc.aminima.russiantranslation";
        public const string PluginName = "RTLC Am I Nima Russian Translation";
        public const string PluginVersion = "2.1.13";

        internal static Plugin Instance { get; private set; }
        internal static ManualLogSource Log { get; private set; }

        internal ConfigEntry<bool> TextDeveloperMode;
        internal ConfigEntry<bool> TextureDeveloperMode;
        internal ConfigEntry<bool> TextDisplayAuditOnStartup;
        internal ConfigEntry<KeyCode> ReloadTranslationsKey;

        private Harmony _harmony;
        private bool _refreshQueued;
        private int _patchCount;
        private string _pluginDirectory;
        private float _nextRussianLayoutPass;
        private readonly TextDisplayAudit _textDisplayAudit = new TextDisplayAudit();

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            BindConfig();
            _pluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(_pluginDirectory))
            {
                _pluginDirectory = Path.Combine(Paths.PluginPath, "RTLC.AmINima.RussianTranslation");
            }
            Directory.CreateDirectory(_pluginDirectory);

            if (TextDisplayAuditOnStartup.Value)
            {
                _textDisplayAudit.Toggle(Paths.BepInExRootPath);
            }

            BundleBridge.Initialize(_pluginDirectory);
            EnsureTemplateFiles();
            TranslationStore.Initialize(_pluginDirectory, this);
            _harmony = new Harmony(PluginGuid);
            VoiceBridge.Initialize(Config, _harmony, _pluginDirectory, Logger);
            FullGameTables.Initialize(_pluginDirectory, TryPatch);
            if (FullGameTables.IsAvailable)
            {
                // The full game's startup removes the visible BepInEx manager.
                gameObject.hideFlags = HideFlags.HideAndDontSave;
                DontDestroyOnLoad(gameObject);
            }

            FontBridge.Initialize(
                Path.Combine(_pluginDirectory, "Fonts"),
                true,
                "SimSun.ttf",
                true);
            ApprovedDrawings.Initialize(TextureDeveloperMode.Value);
            ApprovedCask.Initialize(TextureDeveloperMode.Value);
            ApprovedScenes.Initialize(TextureDeveloperMode.Value);
            TextureBridge.Initialize(Path.Combine(_pluginDirectory, "Textures"), TextureDeveloperMode.Value);
            ApprovedEndingTextures.Initialize(_pluginDirectory, TextureDeveloperMode.Value);
            VideoBridge.Initialize();
            DreamSubtitles.Load(_pluginDirectory);

            ApplyHarmonyPatches();
            ApplyTextureReplacements("Awake", true);
            ApplyVideoReplacements("Awake", true);

            SceneManager.sceneLoaded += OnSceneLoaded;
            StartCoroutine(DelayedInitialRefresh());

            Logger.LogInfo(PluginName + " " + PluginVersion + " loaded.");
            Logger.LogInfo("Translations: " + TranslationStore.TranslationCount + ". Folder: " + _pluginDirectory);
        }

        private void OnDestroy()
        {
            if (TextDeveloperMode != null && TextDeveloperMode.Value)
                Logger.LogInfo("Russian translation component destroyed.");
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ApprovedScenes.Shutdown();
            ApprovedCask.Shutdown();
            ApprovedDrawings.Shutdown();
            ApprovedEndingTextures.Shutdown();
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
            }
        }

        private void OnGUI()
        {
            DreamSubtitles.Draw();
        }

        private void Update()
        {
            ApprovedCask.Recover();
            ApprovedScenes.Pump();
            ApprovedEndingTextures.Pump();
            if (Input.GetKeyDown(KeyCode.F7))
                _textDisplayAudit.Toggle(Paths.BepInExRootPath);

            if (Input.GetKeyDown(ReloadTranslationsKey.Value))
            {
                TranslationStore.Reload();
                FullGameTables.Reload();
                RefreshAllTexts("ReloadTranslationsKey", true);
            }
        }

        private void LateUpdate()
        {
            _textDisplayAudit.Sample();
            if (Time.unscaledTime >= _nextRussianLayoutPass)
            {
                _nextRussianLayoutPass = Time.unscaledTime + 0.25f;
                ApplyRussianMenuLayouts();
            }
        }

        private void ApplyRussianMenuLayouts()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            if (sceneName == "Title")
            {
                ApplyRussianLoadingLayout();
                TMP_Text creditsSkip = GameObject.Find("Credit Canvas/Skip Button/Text (TMP)")?.GetComponent<TMP_Text>();
                if (creditsSkip != null && creditsSkip.text == "Пропуск")
                    creditsSkip.text = "Пропустить";
                LayoutCreditsSkip(creditsSkip);
                ApplyRussianPanelTextLayout("Settings/Container/Pause menu");
                ApplyRussianPanelTextLayout("Title Screen Options/Save Slots Canvas (disable)");
                return;
            }

            if (sceneName != "MainScene")
                return;

            ApplyRussianPanelTextLayout("Pause Screen/Settings");
            ApplySkipButtonLayout();
            ApplyPauseMenuFishSpacing();
        }

        // The dream checklist has independent TextMeshPro labels and sprite symbols.
        // Keep the original 12 pt lettering at its natural width. Use the entire
        // paper, not the English arrow position, as the horizontal layout limit.
        private const float DreamNoteResultLineOffset = 1.30f;
        private static readonly float[] DreamNoteOriginalRowY = { 4.12f, 2.15f, 0.29f, -1.57f, -3.36f };

        private bool _layingOutDreamNote;

        internal void RefreshDreamNote(Transform changed)
        {
            if (_layingOutDreamNote)
                return;

            Transform note = changed;
            while (note != null && note.name != "Desk Notes Close Up")
                note = note.parent;
            if (changed != null && note == null)
                return;

            _layingOutDreamNote = true;
            try
            {
                ApplyRussianDreamNoteLayout(note);
            }
            finally
            {
                _layingOutDreamNote = false;
            }
        }

        private void ApplyRussianDreamNoteLayout(Transform note)
        {
            TextMeshPro[] labels = note == null ? Resources.FindObjectsOfTypeAll<TextMeshPro>() :
                note.GetComponentsInChildren<TextMeshPro>(true);
            const float originalFontSize = 12f;
            const float gap = 0.12f;
            HashSet<Transform> notes = new HashSet<Transform>();
            for (int i = 0; i < labels.Length; i++)
            {
                TextMeshPro label = labels[i];
                if (label == null || !label.gameObject.scene.IsValid() || label.gameObject.name != "Paper Notes Title")
                    continue;

                RuntimeText.ApplyToComponent(label, false);
                Transform row = label.transform.parent;
                if (row != null && row.name == "Desk Notes Close Up" && label.text == "Сны?")
                {
                    if (label.enableWordWrapping || label.overflowMode != TextOverflowModes.Overflow)
                    {
                        label.enableWordWrapping = false;
                        label.overflowMode = TextOverflowModes.Overflow;
                    }
                    continue;
                }
                if (row == null || !row.name.StartsWith("Memory Combine Hint (", StringComparison.Ordinal) ||
                    row.parent == null || row.parent.name != "Desk Notes Close Up")
                    continue;

                Transform existingSecond = row.Find("RTLC Dream Note Second Word");
                if (existingSecond != null)
                {
                    // A forced dictionary reload can restore the combined source.
                    string restoredFirst;
                    string restoredSecond;
                    if (TryGetDreamNoteWords(label.text.Trim(), out restoredFirst, out restoredSecond))
                    {
                        label.text = restoredFirst;
                        existingSecond.GetComponent<TextMeshPro>().text = restoredSecond;
                    }
                    if (existingSecond.gameObject.activeSelf != label.gameObject.activeSelf)
                        existingSecond.gameObject.SetActive(label.gameObject.activeSelf);
                    notes.Add(row.parent);
                    continue;
                }

                string first;
                string second;
                if (!TryGetDreamNoteWords(label.text.Trim(), out first, out second))
                    continue;

                Transform plus = row.Find("Plus");
                Transform firstCheck = row.Find("Check Mark");
                Transform secondCheck = row.Find("Check Mark (1)");
                Transform arrow = row.Find("Arrow");
                Transform result = row.Find("Paper Notes Title (1)");
                TextMeshPro resultLabel = result == null ? null : result.GetComponent<TextMeshPro>();
                RectTransform rect = label.rectTransform;
                if (plus == null || firstCheck == null || secondCheck == null || arrow == null || rect == null || resultLabel == null)
                    continue;

                // The original x coordinate starts just inside the red paper rule.
                // An earlier -1.50 offset pushed the first letters over that line.
                float left = rect.anchoredPosition.x - rect.rect.width * rect.pivot.x + 0.12f;
                Transform paper = row.parent.Find("Paper Notes BG");
                SpriteRenderer paperRenderer = paper == null ? null : paper.GetComponent<SpriteRenderer>();
                if (paperRenderer == null || paperRenderer.sprite == null)
                    continue;
                Bounds paperBounds = paperRenderer.sprite.bounds;
                float right = row.InverseTransformPoint(paper.TransformPoint(new Vector3(
                    paperBounds.max.x, paperBounds.center.y, 0f))).x - 0.35f;

                RuntimeText.ApplyToComponent(resultLabel, false);
                string resultText = resultLabel.text;
                float firstWidth = MeasureDreamNoteWord(label, first, originalFontSize);
                float secondWidth = MeasureDreamNoteWord(label, second, originalFontSize);
                float resultWidth = MeasureDreamNoteWord(resultLabel, resultText, originalFontSize);
                if (firstWidth <= 0f || secondWidth <= 0f ||
                    resultWidth <= 0f || float.IsNaN(firstWidth + secondWidth + resultWidth) ||
                    float.IsInfinity(firstWidth + secondWidth + resultWidth))
                    continue;

                float plusWidth = DreamNoteSpriteWidth(plus);
                float firstCheckWidth = DreamNoteSpriteWidth(firstCheck);
                float secondCheckWidth = DreamNoteSpriteWidth(secondCheck);
                float arrowWidth = DreamNoteSpriteWidth(arrow);
                // Preserve the original marker sizes whenever they fit. If necessary,
                // reduce only the sprites, never the text or its character width.
                float markers = plusWidth + firstCheckWidth + secondCheckWidth;
                float symbolScale = Mathf.Min(1f, (right - left - firstWidth - secondWidth - 4f * gap) / markers);
                if (symbolScale <= 0f || float.IsNaN(symbolScale))
                {
                    Logger.LogWarning("Dream note pair exceeds paper width at original font size: " + first + " + " + second);
                    continue;
                }
                plusWidth *= symbolScale;
                firstCheckWidth *= symbolScale;
                secondCheckWidth *= symbolScale;

                float originalHeight = rect.sizeDelta.y;
                float originalY = rect.anchoredPosition.y;
                GameObject secondObject = UnityEngine.Object.Instantiate(label.gameObject, row, false);
                secondObject.name = "RTLC Dream Note Second Word";
                TextMeshPro secondLabel = secondObject.GetComponent<TextMeshPro>();
                if (secondLabel == null)
                {
                    UnityEngine.Object.Destroy(secondObject);
                    continue;
                }

                ResizeDreamNoteSymbol(plus, symbolScale);
                ResizeDreamNoteSymbol(firstCheck, symbolScale);
                ResizeDreamNoteSymbol(secondCheck, symbolScale);
                ConfigureDreamNoteWord(label, first, left, originalY, originalHeight, originalFontSize);
                float x = left + firstWidth + gap;
                MoveDreamNoteSymbol(firstCheck, x + firstCheckWidth * 0.5f, originalY + 0.18f);
                x += firstCheckWidth + gap;
                MoveDreamNoteSymbol(plus, x + plusWidth * 0.5f, originalY);
                x += plusWidth + gap;
                ConfigureDreamNoteWord(secondLabel, second, x, originalY, originalHeight, originalFontSize);
                x += secondWidth + gap;
                MoveDreamNoteSymbol(secondCheck, x + secondCheckWidth * 0.5f, originalY + 0.18f);
                x += secondCheckWidth + gap;

                // A discovered combination's result stays on the same line if it
                // fits. Otherwise only the arrow and result use a continuation line.
                bool resultBelow = x + arrowWidth + gap + resultWidth > right;
                float resultY = originalY;
                if (resultBelow)
                {
                    x = left + 0.65f;
                    resultY -= DreamNoteResultLineOffset;
                }
                MoveDreamNoteSymbol(arrow, x + arrowWidth * 0.5f, resultY);
                ConfigureDreamNoteWord(resultLabel, resultText, x + arrowWidth + gap, resultY,
                    originalHeight, originalFontSize);
                notes.Add(row.parent);

                Logger.LogInfo("Reflowed dream checklist: " + first + " + " + second +
                    " (font " + originalFontSize.ToString("0.##", CultureInfo.InvariantCulture) +
                    ", natural width, result " + (resultBelow ? "below" : "inline") + ").");
            }

            foreach (Transform changedNote in notes)
                SpaceDreamNoteRows(changedNote);
        }

        private static float MeasureDreamNoteWord(TextMeshPro label, string word, float fontSize)
        {
            FontBridge.Apply(label, word);
            label.enableAutoSizing = false;
            label.enableWordWrapping = false;
            label.fontSize = fontSize;
            label.margin = Vector4.zero;
            return label.GetPreferredValues(word, Mathf.Infinity, Mathf.Infinity).x;
        }

        private static void SpaceDreamNoteRows(Transform note)
        {
            // Until a result is revealed, retain the five original row positions.
            // If continuation lines become visible, distribute the rows across
            // the free lower part of the sheet without changing the font size.
            Transform[] rows = new Transform[DreamNoteOriginalRowY.Length];
            bool[] extra = new bool[rows.Length];
            int extraBeforeLast = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                Transform row = note.Find("Memory Combine Hint (" + (i + 1) + ")");
                rows[i] = row;
                if (row == null || row.Find("RTLC Dream Note Second Word") == null)
                    return;
                Transform pair = row.Find("Paper Notes Title");
                Transform result = row.Find("Paper Notes Title (1)");
                Transform arrow = row.Find("Arrow");
                if (pair == null || result == null || arrow == null)
                    return;
                RectTransform pairRect = pair.GetComponent<RectTransform>();
                RectTransform resultRect = result.GetComponent<RectTransform>();
                if (pairRect == null || resultRect == null)
                    return;
                extra[i] = row.gameObject.activeSelf && (result.gameObject.activeSelf || arrow.gameObject.activeSelf) &&
                    resultRect.anchoredPosition.y < pairRect.anchoredPosition.y - 0.6f;
                if (extra[i] && i < rows.Length - 1)
                    extraBeforeLast++;
            }
            float span = DreamNoteOriginalRowY[0] - DreamNoteOriginalRowY[rows.Length - 1];
            float scale = Mathf.Min(1f, (10.60f - extraBeforeLast * DreamNoteResultLineOffset) / span);
            float offset = 0f;
            for (int i = 0; i < rows.Length; i++)
            {
                Vector3 position = rows[i].localPosition;
                position.y = DreamNoteOriginalRowY[0] + (DreamNoteOriginalRowY[i] - DreamNoteOriginalRowY[0]) * scale - offset;
                if (Mathf.Abs(rows[i].localPosition.y - position.y) > 0.001f)
                    rows[i].localPosition = position;
                if (extra[i])
                    offset += DreamNoteResultLineOffset;
            }
        }

        private static bool TryGetDreamNoteWords(string text, out string first, out string second)
        {
            first = null;
            second = null;
            switch (text)
            {
                case "Гордость     Вина": first = "Гордость"; second = "Вина"; return true;
                case "Жизнь     Окаменелость": first = "Жизнь"; second = "Окаменелость"; return true;
                case "Дом    Осуждение": first = "Дом"; second = "Осуждение"; return true;
                case "Руина     Наказание":
                case "Разрушение     Наказание":
                case "Крах     Наказание": first = "Крах"; second = "Наказание"; return true;
                case "Побег     Мученик": first = "Побег"; second = "Мученик"; return true;
                default: return false;
            }
        }

        private static void ResizeDreamNoteSymbol(Transform symbol, float factor)
        {
            symbol.localScale *= factor;
        }

        private static float DreamNoteSpriteWidth(Transform symbol)
        {
            SpriteRenderer renderer = symbol.GetComponent<SpriteRenderer>();
            return renderer != null && renderer.sprite != null
                ? renderer.sprite.bounds.size.x * Mathf.Abs(symbol.localScale.x)
                : 0.6f;
        }

        private static void MoveDreamNoteSymbol(Transform symbol, float x, float? y = null)
        {
            Vector3 position = symbol.localPosition;
            position.x = x;
            if (y.HasValue)
                position.y = y.Value;
            symbol.localPosition = position;
        }

        private static void ConfigureDreamNoteWord(TextMeshPro label, string word, float x, float y,
            float height, float fontSize)
        {
            RectTransform rect = label.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 0.5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(14f, height);
            rect.localScale = Vector3.one;
            label.alignment = TextAlignmentOptions.Left;
            label.enableAutoSizing = false;
            label.enableWordWrapping = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.margin = Vector4.zero;
            label.fontSize = fontSize;
            label.text = word;
            label.ForceMeshUpdate();
        }

        private void ApplyRussianPanelTextLayout(string rootPath)
        {
            GameObject rootObject = GameObject.Find(rootPath);
            if (rootObject == null)
                return;

            TMP_Text[] labels = rootObject.GetComponentsInChildren<TMP_Text>(false);
            for (int i = 0; i < labels.Length; i++)
            {
                TMP_Text label = labels[i];
                if (label == null || !label.isActiveAndEnabled || !ContainsCyrillicText(label.text))
                    continue;

                RectTransform rect = label.rectTransform;
                if (rect == null || rect.rect.width <= 0f || rect.rect.height <= 0f)
                    continue;

                if (label.name == "Text Infobox - Debug Mode" && label.text == "Пропустить")
                    label.text = "Пропуск";

                switch (label.transform.parent.name)
                {
                    case "Toggle - Mute Copyrighted Music":
                    case "Toggle - Always Show Skip Button":
                    case "Toggle - Skip after choice":
                    case "Toggle - Skip Unseen":
                        FitSingleLine(label);
                        continue;
                }

                label.ForceMeshUpdate();
                if (!label.isTextOverflowing)
                    continue;

                Vector2 preferred = label.GetPreferredValues(label.text, Mathf.Infinity, Mathf.Infinity);
                float availableWidth = rect.rect.width - label.margin.x - label.margin.z;
                float availableHeight = rect.rect.height - label.margin.y - label.margin.w;
                if (float.IsNaN(preferred.x) || float.IsInfinity(preferred.x) ||
                    float.IsNaN(preferred.y) || float.IsInfinity(preferred.y) ||
                    preferred.x <= 0f || preferred.y <= 0f || availableWidth <= 0f || availableHeight <= 0f)
                    continue;

                float scale = Mathf.Min(1f, availableWidth / preferred.x, availableHeight / preferred.y);
                if (scale >= 0.995f)
                    scale = 0.92f;
                else
                    scale *= 0.94f;

                float minimumSize = Mathf.Max(8f, label.fontSize * 0.65f);
                float newSize = Mathf.Max(minimumSize, label.fontSize * scale);
                if (newSize >= label.fontSize - 0.1f)
                    continue;

                float previousSize = label.fontSize;
                label.enableAutoSizing = false;
                label.fontSize = newSize;
                label.ForceMeshUpdate();
                for (int attempt = 0; attempt < 4 && label.isTextOverflowing && label.fontSize > minimumSize + 0.1f; attempt++)
                {
                    label.fontSize = Mathf.Max(minimumSize, label.fontSize * 0.92f);
                    label.ForceMeshUpdate();
                }

                Logger.LogInfo("Fitted Russian settings label [" + label.text + "] from " +
                    previousSize.ToString("0.##", CultureInfo.InvariantCulture) + " to " +
                    label.fontSize.ToString("0.##", CultureInfo.InvariantCulture) + " pt.");
            }
        }

        private static void LayoutCreditsSkip(TMP_Text label)
        {
            if (label == null || label.text != "Пропустить")
                return;

            FitSingleLine(label);
            Transform button = label.transform.parent;
            var canvas = label.canvas;
            if (button == null || canvas == null)
                return;

            RectTransform head = null;
            RectTransform tail = null;
            foreach (RectTransform part in button.GetComponentsInChildren<RectTransform>(true))
            {
                if (part.name == "Head") head = part;
                if (part.name == "Tail") tail = part;
            }
            if (head == null || tail == null)
                return;

            label.ForceMeshUpdate();
            Bounds text = label.textBounds;
            RectTransform frame = (RectTransform)canvas.rootCanvas.transform;
            float left = frame.InverseTransformPoint(label.transform.TransformPoint(text.min)).x;
            float right = frame.InverseTransformPoint(label.transform.TransformPoint(text.max)).x;
            float gap = 8f;
            float tailWidth = CreditsPartWidth(frame, tail);
            float headWidth = CreditsPartWidth(frame, head);
            float move = Mathf.Min(0f, frame.rect.xMax - 16f - (right + gap + headWidth));
            if (move < -0.1f)
            {
                button.position += frame.TransformVector(Vector3.right * move);
                left += move;
                right += move;
            }
            PositionCreditsPart(frame, tail, left - gap - tailWidth * 0.5f);
            PositionCreditsPart(frame, head, right + gap + headWidth * 0.5f);
        }

        private static float CreditsPartWidth(RectTransform frame, RectTransform part)
        {
            return Mathf.Abs(frame.InverseTransformVector(
                part.TransformVector(Vector3.right * part.rect.width)).x);
        }

        private static void PositionCreditsPart(RectTransform frame, RectTransform part, float center)
        {
            float current = frame.InverseTransformPoint(part.TransformPoint(part.rect.center)).x;
            if (Mathf.Abs(center - current) > 0.1f)
                part.position += frame.TransformVector(Vector3.right * (center - current));
        }

        private static void FitSingleLine(TMP_Text label)
        {
            if (label == null || string.IsNullOrWhiteSpace(label.text))
                return;

            RectTransform rect = label.rectTransform;
            if (label.enableWordWrapping)
                label.enableWordWrapping = false;
            float width = label.GetPreferredValues(label.text, Mathf.Infinity, Mathf.Infinity).x;
            float extra = width + label.margin.x + label.margin.z + 4f - rect.rect.width;
            if (extra <= 0.5f || float.IsNaN(extra) || float.IsInfinity(extra))
                return;

            bool keepLeft = label.alignment == TextAlignmentOptions.Left ||
                label.alignment == TextAlignmentOptions.TopLeft ||
                label.alignment == TextAlignmentOptions.MidlineLeft ||
                label.alignment == TextAlignmentOptions.BottomLeft;
            rect.sizeDelta += new Vector2(extra, 0f);
            rect.anchoredPosition += new Vector2((rect.pivot.x - (keepLeft ? 0f : 0.5f)) * extra, 0f);
        }

        private static bool ContainsCyrillicText(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= '\u0400' && c <= '\u052F') || c == '\u2116')
                    return true;
            }
            return false;
        }

        private void ApplyRussianLoadingLayout()
        {
            GameObject loadingObject = GameObject.Find("Game Scene Loader/Canvas/Black Fade Out (Disable)/Text Loading");
            TMP_Text label = loadingObject == null ? null : loadingObject.GetComponent<TMP_Text>();
            RectTransform rect = label == null ? null : label.rectTransform;
            if (label == null || rect == null || string.IsNullOrWhiteSpace(label.text) ||
                label.text.IndexOf("Загруз", StringComparison.OrdinalIgnoreCase) < 0)
                return;

            bool changed = false;
            if (label.enableWordWrapping)
            {
                label.enableWordWrapping = false;
                changed = true;
            }

            label.ForceMeshUpdate();
            float measuredWidth = label.GetPreferredValues(label.text, Mathf.Infinity, Mathf.Infinity).x;
            if (float.IsNaN(measuredWidth) || float.IsInfinity(measuredWidth) || measuredWidth <= 0f)
                return;

            float preferredWidth = measuredWidth + 16f;
            float currentWidth = rect.rect.width;
            if (currentWidth + 0.5f < preferredWidth)
            {
                float increase = preferredWidth - currentWidth;
                Vector2 size = rect.sizeDelta;
                size.x += increase;
                rect.sizeDelta = size;

                Vector2 position = rect.anchoredPosition;
                position.x += (rect.pivot.x - 0.5f) * increase;
                rect.anchoredPosition = position;
                changed = true;
            }

            if (changed)
            {
                label.ForceMeshUpdate();
                Logger.LogInfo("Adjusted Russian loading label to " +
                    rect.rect.width.ToString("0.##", CultureInfo.InvariantCulture) +
                    " UI units; wrapping disabled.");
            }
        }

        private void ApplySkipButtonLayout()
        {
            GameObject storyCanvas = GameObject.Find("Story Canvas");
            if (storyCanvas == null)
                return;

            Transform button = storyCanvas.transform.Find("Story Control Buttons/Button Skip");
            RectTransform rect = button == null ? null : button.GetComponent<RectTransform>();
            if (rect == null)
                return;

            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            float requiredWidth = 110f;
            if (label != null && !string.IsNullOrWhiteSpace(label.text))
                requiredWidth = Mathf.Clamp(label.GetPreferredValues(label.text).x + 24f, 100f, 150f);

            Vector2 size = rect.sizeDelta;
            float newWidth = Mathf.Max(size.x, requiredWidth);
            float newHeight = Mathf.Max(size.y, 24f);
            if (newWidth <= size.x + 0.5f && newHeight <= size.y + 0.5f)
                return;

            Vector2 position = rect.anchoredPosition;
            Vector2 pivot = rect.pivot;
            float left = position.x - size.x * pivot.x;
            float top = position.y + size.y * (1f - pivot.y);
            rect.sizeDelta = new Vector2(newWidth, newHeight);
            rect.anchoredPosition = new Vector2(left + newWidth * pivot.x, top - newHeight * (1f - pivot.y));
            Logger.LogInfo("Expanded Russian skip button to " + newWidth.ToString("0.##", CultureInfo.InvariantCulture) +
                "x" + newHeight.ToString("0.##", CultureInfo.InvariantCulture) + " while preserving its top-left edge.");
        }

        private void ApplyPauseMenuFishSpacing()
        {
            GameObject options = GameObject.Find("Pause Screen/Settings/Anchor/Options");
            if (options == null)
                return;

            Transform root = options.transform;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform row = root.GetChild(i);
                Transform head = row.Find("Head");
                Transform tail = row.Find("Tail");
                if (head == null || tail == null)
                    continue;

                TMP_Text label = row.GetComponentInChildren<TMP_Text>(true);
                if (label == null || string.IsNullOrWhiteSpace(label.text))
                    continue;

                RectTransform headRect = head.GetComponent<RectTransform>();
                RectTransform tailRect = tail.GetComponent<RectTransform>();
                if (headRect == null || tailRect == null)
                    continue;

                float fishHalfWidth = Mathf.Max(headRect.rect.width, tailRect.rect.width) * 0.5f;
                float desiredCenter = label.GetPreferredValues(label.text).x * 0.5f + fishHalfWidth + 10f;
                Vector2 headPosition = headRect.anchoredPosition;
                Vector2 tailPosition = tailRect.anchoredPosition;
                bool changed = false;
                if (headPosition.x < desiredCenter)
                {
                    headPosition.x = desiredCenter;
                    headRect.anchoredPosition = headPosition;
                    changed = true;
                }
                if (tailPosition.x > -desiredCenter)
                {
                    tailPosition.x = -desiredCenter;
                    tailRect.anchoredPosition = tailPosition;
                    changed = true;
                }

                if (changed)
                    Logger.LogInfo("Expanded pause-menu fish around [" + label.text + "] to " +
                        desiredCenter.ToString("0.##", CultureInfo.InvariantCulture) + " UI units per side.");
            }
        }

        private void BindConfig()
        {
            bool legacyDeveloperMode = ReadLegacyBoolean("EnableDeveloperMode", false);
            TextDeveloperMode = Config.Bind("General", "TextDeveloperMode", legacyDeveloperMode, "Enable text translator/developer files and verbose logs: translations.txt, captured_raw.txt and untranslated_dump.txt.");
            TextureDeveloperMode = Config.Bind("General", "TextureDeveloperMode", false, "Load texture replacements from the external Textures folder next to the DLL instead of the asset bundle.");
            TextDisplayAuditOnStartup = Config.Bind("General", "TextDisplayAuditOnStartup", false, "Write all visible UI text to TSV with flags for English, missing glyphs and overflowing text while the game runs.");
            ReloadTranslationsKey = Config.Bind("General", "ReloadTranslationsKey", KeyCode.F6, "Hotkey used to reload translations.");
            WriteMinimalConfigFile();
        }

        private bool ReadLegacyBoolean(string key, bool fallback)
        {
            try
            {
                if (string.IsNullOrEmpty(Config.ConfigFilePath) || !File.Exists(Config.ConfigFilePath))
                {
                    return fallback;
                }

                foreach (string rawLine in File.ReadAllLines(Config.ConfigFilePath, Encoding.UTF8))
                {
                    string line = rawLine.Trim();
                    if (!line.StartsWith(key + " =", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string value = line.Substring(line.IndexOf('=') + 1).Trim();
                    bool parsed;
                    if (bool.TryParse(value, out parsed))
                    {
                        return parsed;
                    }
                }
            }
            catch
            {
            }
            return fallback;
        }

        private void WriteMinimalConfigFile()
        {
            try
            {
                StringBuilder builder = new StringBuilder();
                builder.AppendLine("## Русификатор создан командой RTLC TEAM");
                builder.AppendLine("## Наш телеграм - https://t.me/RTLC_Team");
                builder.AppendLine("## Наш бусти - https://boosty.to/rtlc");
                builder.AppendLine("## Наш дискорд - https://discord.com/invite/6Hbr8G28SN");
                builder.AppendLine();
                builder.AppendLine("## Файл настроек создан плагином " + PluginName + " v" + PluginVersion);
                builder.AppendLine("## GUID плагина: " + PluginGuid);
                builder.AppendLine();
                builder.AppendLine("[General]");
                builder.AppendLine();
                builder.AppendLine("## Режим разработчика для текста.");
                builder.AppendLine("## true - плагин создаёт и использует внешние translations.txt, captured_raw.txt и untranslated_dump.txt рядом с DLL, а также пишет подробные логи.");
                builder.AppendLine("## false - перевод берётся из AssetBundle, лишние текстовые файлы не создаются.");
                builder.AppendLine("# Тип настройки: Boolean");
                builder.AppendLine("# Значение по умолчанию: false");
                builder.AppendLine("TextDeveloperMode = " + TextDeveloperMode.Value.ToString().ToLowerInvariant());
                builder.AppendLine();
                builder.AppendLine("## Режим разработчика для текстур.");
                builder.AppendLine("## true - замены текстур загружаются из папки Textures рядом с DLL.");
                builder.AppendLine("## false - замены текстур загружаются из AssetBundle.");
                builder.AppendLine("# Тип настройки: Boolean");
                builder.AppendLine("# Значение по умолчанию: false");
                builder.AppendLine("TextureDeveloperMode = " + TextureDeveloperMode.Value.ToString().ToLowerInvariant());
                builder.AppendLine();
                builder.AppendLine("## Запускать аудит видимого текста при старте игры.");
                builder.AppendLine("## Аудит записывает весь видимый текст; поле issue отмечает латиницу, отсутствующие кириллические символы и переполнение.");
                builder.AppendLine("# Тип настройки: Boolean");
                builder.AppendLine("# Значение по умолчанию: false");
                builder.AppendLine("TextDisplayAuditOnStartup = " + TextDisplayAuditOnStartup.Value.ToString().ToLowerInvariant());
                builder.AppendLine();
                builder.AppendLine("## Горячая клавиша для перезагрузки перевода во время игры.");
                builder.AppendLine("## При нажатии плагин перечитывает translations.txt и обновляет уже показанный текст, включая диалоги.");
                builder.AppendLine("# Тип настройки: KeyCode");
                builder.AppendLine("# Значение по умолчанию: F6");
                builder.AppendLine("ReloadTranslationsKey = " + ReloadTranslationsKey.Value);
                VoiceBridge.AppendConfig(Config, builder);
                File.WriteAllText(Config.ConfigFilePath, builder.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Could not rewrite minimal config: " + ex.Message);
            }
        }

        private void EnsureTemplateFiles()
        {
            string translationsFile = Path.Combine(_pluginDirectory, "translations.txt");
            bool developerTextMode = TextDeveloperMode.Value;
            if (developerTextMode && !File.Exists(translationsFile))
            {
                string bundledTranslations = BundleBridge.GetBundledTranslationText();
                File.WriteAllText(
                    translationsFile,
                    string.IsNullOrEmpty(bundledTranslations) ? DefaultFiles.TranslationsTemplate : bundledTranslations,
                    new UTF8Encoding(false));
            }

            if (developerTextMode)
            {
                EnsureDeveloperTextFile("captured_raw.txt");
                EnsureDeveloperTextFile("untranslated_dump.txt");
            }
        }

        private void EnsureDeveloperTextFile(string fileName)
        {
            string file = Path.Combine(_pluginDirectory, fileName);
            if (!File.Exists(file))
            {
                File.WriteAllText(file, string.Empty, new UTF8Encoding(false));
            }
        }

        private IEnumerator DelayedInitialRefresh()
        {
            RefreshAllTexts("Initial.Immediate", false);
            yield return null;
            RefreshAllTexts("Initial", false);
            yield return new WaitForSecondsRealtime(0.5f);
            RefreshAllTexts("Initial.Delay", false);
            ApprovedEndingTextures.BeforeAddressableCallback();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ApprovedCask.DiscoverLoaded();
            ApprovedScenes.RefreshLoaded();
            ApplyTextureReplacements("SceneLoaded." + scene.name + ".Immediate", true);
            ApplyVideoReplacements("SceneLoaded." + scene.name + ".Immediate", true);
            if (scene.name == "MainScene")
                RefreshDreamNote(null);
            RequestRefresh("SceneLoaded." + scene.name);
        }

        internal void RequestRefresh(string reason)
        {
            if (_refreshQueued)
            {
                return;
            }
            _refreshQueued = true;
            try
            {
                if (StartCoroutine(RefreshNextFrames(reason)) == null)
                    _refreshQueued = false;
            }
            catch (Exception ex)
            {
                _refreshQueued = false;
                Logger.LogWarning("Could not start localization refresh: " + ex.Message);
            }
        }

        private IEnumerator RefreshNextFrames(string reason)
        {
            // Paused scenes still need to finish their UI refresh. Always
            // release the queue even if a component disappears mid-refresh.
            try
            {
                yield return null;
                RefreshAllTexts(reason + ".NextFrame", false);
                ApplyVideoReplacements(reason + ".NextFrame", false);
                yield return new WaitForSecondsRealtime(0.25f);
                RefreshAllTexts(reason + ".Delay", false);
                ApplyVideoReplacements(reason + ".Delay", false);
                ApprovedEndingTextures.BeforeAddressableCallback();
            }
            finally
            {
                _refreshQueued = false;
            }
        }

        internal void RefreshAllTexts(string reason, bool force)
        {
            int translated = 0;
            translated += RuntimeText.ApplyToAllTMPTexts(force);
            translated += RuntimeText.ApplyToAllUIText(force);
            translated += RuntimeText.ApplyToAllTextMeshes(force);

            if (translated > 0 || TextDeveloperMode.Value)
            {
                Logger.LogInfo("Runtime refresh [" + reason + "] translated/refreshed " + translated + " text component(s).");
            }
        }

        private void ApplyTextureReplacements(string reason, bool force)
        {
            int textures = TextureBridge.ApplyAllLoadedTextures(force);
            if (textures > 0 || TextDeveloperMode.Value)
            {
                Logger.LogInfo("Runtime texture refresh [" + reason + "] replaced " + textures + " texture(s).");
            }
        }

        private void ApplyVideoReplacements(string reason, bool force)
        {
            int videos = VideoBridge.ApplyAllLoadedVideos(force);
            if (videos > 0 || TextDeveloperMode.Value)
            {
                Logger.LogInfo("Runtime video refresh [" + reason + "] replaced " + videos + " video clip(s).");
            }
        }

        private void ApplyHarmonyPatches()
        {
            PatchTMPMethods();
            PatchUnityTextMethods();
            PatchFebucciMethods();
            PatchInkMethods();
            PatchPixelCrushersMethods();
            PatchGameDisplayMethods();
            PatchMenuMethods();
            PatchTextureMethods();
            PatchVideoMethods();

            Logger.LogInfo("Harmony patches applied: " + _patchCount + ".");
        }

        private void PatchTMPMethods()
        {
            TryPatch(AccessTools.PropertySetter(typeof(TMP_Text), "text"),
                prefix: AccessTools.Method(typeof(TMPPatches), "TextSetterPrefix"),
                name: "TMP_Text.text setter");

            TryPatch(AccessTools.PropertySetter(typeof(TMP_Text), "font"),
                prefix: AccessTools.Method(typeof(TMPPatches), "FontSetterPrefix"),
                name: "TMP_Text.font setter");

            MethodInfo genericPrefix = AccessTools.Method(typeof(TMPPatches), "SetTextPrefix");
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(TMP_Text)))
            {
                if (method.Name == "SetText" && method.GetParameters().Length > 0 && method.GetParameters()[0].ParameterType == typeof(string))
                {
                    TryPatch(method, prefix: genericPrefix, name: "TMP_Text." + DescribeMethod(method));
                }
            }

            TryPatch(AccessTools.Method(typeof(TextMeshProUGUI), "OnEnable"),
                postfix: AccessTools.Method(typeof(TMPPatches), "OnEnablePostfix"),
                name: "TextMeshProUGUI.OnEnable");
            TryPatch(AccessTools.Method(typeof(TextMeshPro), "OnEnable"),
                postfix: AccessTools.Method(typeof(TMPPatches), "OnEnablePostfix"),
                name: "TextMeshPro.OnEnable");

            TryPatch(AccessTools.PropertySetter(typeof(TMP_InputField), "text"),
                prefix: AccessTools.Method(typeof(TMPPatches), "TMPInputTextSetterPrefix"),
                name: "TMP_InputField.text setter");
            TryPatch(AccessTools.Method(typeof(TMP_InputField), "SetText", new[] { typeof(string), typeof(bool) }),
                prefix: AccessTools.Method(typeof(TMPPatches), "TMPInputSetTextPrefix"),
                name: "TMP_InputField.SetText");
            TryPatch(AccessTools.Method(typeof(TMP_InputField), "SetTextWithoutNotify"),
                prefix: AccessTools.Method(typeof(TMPPatches), "TMPInputSetTextWithoutNotifyPrefix"),
                name: "TMP_InputField.SetTextWithoutNotify");
            TryPatch(AccessTools.Method(typeof(TMP_InputField), "OnEnable"),
                postfix: AccessTools.Method(typeof(TMPPatches), "TMPInputOnEnablePostfix"),
                name: "TMP_InputField.OnEnable");

            TryPatch(AccessTools.Method(typeof(TMP_Dropdown), "RefreshShownValue"),
                postfix: AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"),
                name: "TMP_Dropdown.RefreshShownValue");
            TryPatch(AccessTools.Method(typeof(TMP_Dropdown), "Show"),
                postfix: AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"),
                name: "TMP_Dropdown.Show");
        }

        private void PatchUnityTextMethods()
        {
            TryPatch(AccessTools.PropertySetter(typeof(UIText), "text"),
                prefix: AccessTools.Method(typeof(UnityTextPatches), "UITextSetterPrefix"),
                name: "UnityEngine.UI.Text.text setter");
            TryPatch(AccessTools.Method(typeof(UIText), "OnEnable"),
                postfix: AccessTools.Method(typeof(UnityTextPatches), "UITextOnEnablePostfix"),
                name: "UnityEngine.UI.Text.OnEnable");

            TryPatch(AccessTools.PropertySetter(typeof(TextMesh), "text"),
                prefix: AccessTools.Method(typeof(UnityTextPatches), "TextMeshSetterPrefix"),
                name: "UnityEngine.TextMesh.text setter");

            TryPatch(AccessTools.Method(typeof(Dropdown), "RefreshShownValue"),
                postfix: AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"),
                name: "UnityEngine.UI.Dropdown.RefreshShownValue");
            TryPatch(AccessTools.Method(typeof(Dropdown), "Show"),
                postfix: AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"),
                name: "UnityEngine.UI.Dropdown.Show");
        }

        private void PatchFebucciMethods()
        {
            PatchTypeStringMethod("Febucci.UI.Core.TAnimCore", "SetText", "text", AccessTools.Method(typeof(CommonStringPatches), "TextPrefix"));
            PatchTypeStringMethod("Febucci.UI.Core.TAnimCore", "SetTextToSource", "text", AccessTools.Method(typeof(CommonStringPatches), "TextPrefix"));
            PatchTypeStringMethod("Febucci.UI.Core.TypewriterCore", "ShowText", "text", AccessTools.Method(typeof(CommonStringPatches), "TextPrefix"));
            PatchTypeStringMethod("Febucci.UI.TextAnimator_TMP", "SetTextToSource", "text", AccessTools.Method(typeof(CommonStringPatches), "TextPrefix"));
        }

        private void PatchInkMethods()
        {
            Type storyType = AccessTools.TypeByName("Ink.Runtime.Story");

            if (storyType != null)
            {
                TryPatch(AccessTools.Method(storyType, "Continue"),
                    postfix: AccessTools.Method(typeof(InkPatches), "ContinuePostfix"),
                    name: "Ink.Runtime.Story.Continue");
                TryPatch(AccessTools.PropertyGetter(storyType, "currentTags"),
                    postfix: AccessTools.Method(typeof(InkPatches), "CurrentTagsPostfix"),
                    name: "Ink.Runtime.Story.currentTags");
                // In the release game these are the actual Ink state objects.
                // Translate the display argument, never the serialized choice.
                if (!FullGameTables.IsAvailable)
                    TryPatch(AccessTools.PropertyGetter(storyType, "currentChoices"),
                    postfix: AccessTools.Method(typeof(InkPatches), "CurrentChoicesPostfix"),
                    name: "Ink.Runtime.Story.currentChoices");
            }
        }

        private void PatchPixelCrushersMethods()
        {
            PatchAllStringResultOverloads("PixelCrushers.LocalizeUI", "GetLocalizedText");
            PatchPostfix("PixelCrushers.LocalizeUI", "OnEnable", AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));
            PatchPostfix("PixelCrushers.LocalizeUI", "UpdateText", AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));
            PatchPostfix("PixelCrushers.LocalizeUI", "UpdateDropdownOptions", AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));

            PatchAllStringResultOverloads("PixelCrushers.TextTable", "GetFieldTextForLanguage");
            PatchAllStringResultOverloads("PixelCrushers.UILocalizationManager", "GetLocalizedText");
            PatchPostfix("PixelCrushers.UILocalizationManager", "UpdateUIs", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchAllStringResultOverloads("PixelCrushers.GlobalTextTable", "Lookup");

            PatchAllStringResultOverloads("PixelCrushers.DialogueSystem.DialogueManager", "GetLocalizedText");
            PatchAllStringResultOverloads("PixelCrushers.DialogueSystem.FormattedText", "get_text");
            PatchTypeStringMethod("PixelCrushers.DialogueSystem.FormattedText", "set_text", "value", AccessTools.Method(typeof(CommonStringPatches), "ValuePrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.ConversationView", "StartSubtitle", AccessTools.Method(typeof(PixelDialoguePatches), "StartSubtitlePrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.ConversationView", "StartResponses", AccessTools.Method(typeof(PixelDialoguePatches), "StartResponsesPrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.AbstractUISubtitleControls", "SetSubtitle", AccessTools.Method(typeof(PixelDialoguePatches), "SetSubtitlePrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.AbstractUISubtitleControls", "ShowSubtitle", AccessTools.Method(typeof(PixelDialoguePatches), "SetSubtitlePrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.AbstractUIResponseMenuControls", "SetResponseButtons", AccessTools.Method(typeof(PixelDialoguePatches), "SetResponseButtonsPrefix"));
            PatchPrefix("PixelCrushers.DialogueSystem.AbstractUIResponseMenuControls", "ShowResponses", AccessTools.Method(typeof(PixelDialoguePatches), "ShowResponsesPrefix"));
        }

        private void PatchGameDisplayMethods()
        {
            PatchPrefix("UnityEngine.Localization.Components.LocalizeStringEvent", "UpdateString",
                AccessTools.Method(typeof(CommonStringPatches), "ValuePrefix"));
            PatchPostfix("UnityEngine.Localization.Components.LocalizeStringEvent", "UpdateString",
                AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));
            PatchPostfix("UnityEngine.Localization.Components.LocalizeStringEvent", "SetEntry",
                AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));

            if (!FullGameTables.IsAvailable)
            {
                PatchPrefix("BasicInkExample", "CreateContentView", AccessTools.Method(typeof(BasicInkPatches), "CreateContentViewPrefix"));
                PatchPostfix("BasicInkExample", "CreateContentView", AccessTools.Method(typeof(NamePlatePatches), "CreateContentViewPostfix"));
                PatchPostfix("TextSpeed", "updateText", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
                PatchPostfix("WordBank", "<refresh>b__23_1", AccessTools.Method(typeof(WordBankPatches), "SearchPredicatePostfix"));
            }
            else
            {
                PatchPostfix("ConceptSearchTermsManager", "IsMatch", AccessTools.Method(typeof(FullGameTables), "SearchPostfix"));
                PatchPrefix("StoryText", "setStoryText", AccessTools.Method(typeof(FullGameTables), "StoryTextPrefix"));
                PatchPrefix("BasicInkExample", "CreateChoiceView", AccessTools.Method(typeof(FullGameTables), "ChoiceTextPrefix"));
                PatchPostfix("LogObject", "getCleanUpText", AccessTools.Method(typeof(InkHistoryPatches), "CleanTextPostfix"));
                PatchPostfix("BasicInkExample", "CreateContentView", AccessTools.Method(typeof(NamePlatePatches), "CreateContentViewPostfix"));
                PatchPostfix("LocalizedFontSwapper", "OnFontAssetChanged", AccessTools.Method(typeof(RefreshPostfixes), "ComponentPostfix"));
                PatchPostfix("SaveSlotVisual", "UpdateView", AccessTools.Method(typeof(FullGameTables), "SaveSlotPostfix"));
                PatchPostfix("LanguageLocaleSetting", "GetLocaleDisplayName", AccessTools.Method(typeof(FullGameTables), "LocaleNamePostfix"));
                PatchPostfix("LastSaveUIDisplay", "OnEnable", AccessTools.Method(typeof(LastSavePatches), "OnEnablePostfix"));
            }
            PatchPrefix("AnswerBox", "setAnswerBox", AccessTools.Method(typeof(CommonStringPatches), "CaptureArgsPrefix"));
            PatchPostfix("AnswerBox", "setAnswerBox", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));

            PatchPostfix("BasicInkExample", "StartStory", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPrefix("BasicInkExample", "RefreshView", AccessTools.Method(typeof(ExplorationSavePatches), "RefreshViewPrefix"));
            PatchPostfix("BasicInkExample", "RefreshView", AccessTools.Method(typeof(ExplorationSavePatches), "RefreshViewPostfix"));
            PatchPrefix("BasicInkExample", "safeRefresh", AccessTools.Method(typeof(ExplorationSavePatches), "SafeRefreshPrefix"));
            PatchPostfix("BasicInkExample", "RefreshView", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("BasicInkExample", "safeRefresh", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("BasicInkExample", "RefreshView", AccessTools.Method(typeof(ChoiceLayoutPatches), "RefreshChoicesPostfix"));
            PatchPostfix("BasicInkExample", "safeRefresh", AccessTools.Method(typeof(ChoiceLayoutPatches), "RefreshChoicesPostfix"));
            PatchPostfix("BasicInkExample", "CreateChoiceView", AccessTools.Method(typeof(ChoiceLayoutPatches), "CreateChoiceViewPostfix"));
            PatchPostfix("Concept", "SetText", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("ScrollViewController", "toggleExpandScrollView", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("LetterRowController", "GetLetter", AccessTools.Method(typeof(SafeLockPatches), "GetLetterPostfix"));

            PatchCaptureOnly("DialoguePrefab", "AddToBrain");
            PatchCaptureOnly("BrainTracker", "tryAdd");
            PatchCaptureOnly("BrainTracker", "tryAddFix");
            PatchCaptureOnly("WordBank", "tryAdd");
            PatchCaptureOnly("WordBank", "tryAddFix");
            PatchCaptureOnly("WordBank", "tryAddCategories");
            PatchCaptureOnly("FusionManager", "tryFuse");
        }

        private void PatchMenuMethods()
        {
            if (!FullGameTables.IsAvailable)
            {
                PatchPostfix("PauseMenu", "Start", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
                PatchPostfix("PauseMenu", "SetTab", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
                PatchPostfix("PauseMenu", "RefreshTabs", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            }
            PatchPostfix("MenuTab", "Start", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("MenuTab", "SetSelected", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("MenuTab", "RefreshState", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("RadioButtonSettings", "Start", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("RadioButtonSettings", "ButtonClicked", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("VolumeSettings", "Start", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            PatchPostfix("VolumeSettings", "SetLevel", AccessTools.Method(typeof(RefreshPostfixes), "ObjectPostfix"));
            TryPatch(AccessTools.Method(typeof(GameObject), "SetActive"),
                postfix: AccessTools.Method(typeof(RefreshPostfixes), "GameObjectSetActivePostfix"),
                name: "GameObject.SetActive");
        }

        private void PatchTextureMethods()
        {
            TryPatch(AccessTools.PropertySetter(typeof(SpriteRenderer), "sprite"),
                prefix: AccessTools.Method(typeof(TexturePatches), "SpritePrefix"),
                name: "SpriteRenderer.sprite setter");
            TryPatch(AccessTools.PropertySetter(typeof(Image), "sprite"),
                prefix: AccessTools.Method(typeof(TexturePatches), "SpritePrefix"),
                name: "UnityEngine.UI.Image.sprite setter");
            TryPatch(AccessTools.PropertySetter(typeof(Image), "overrideSprite"),
                prefix: AccessTools.Method(typeof(TexturePatches), "SpritePrefix"),
                name: "UnityEngine.UI.Image.overrideSprite setter");
            TryPatch(AccessTools.PropertySetter(typeof(RawImage), "texture"),
                prefix: AccessTools.Method(typeof(TexturePatches), "TexturePrefix"),
                name: "UnityEngine.UI.RawImage.texture setter");
            TryPatch(AccessTools.Method(typeof(Material), "SetTexture", new Type[] { typeof(string), typeof(Texture) }),
                prefix: AccessTools.Method(typeof(TexturePatches), "MaterialSetTexturePrefix"),
                name: "Material.SetTexture(string, Texture)");
            PatchApprovedEndingsAddressables();
        }

        private static void BeforeLocalizationAddressableCallback()
        {
            ApprovedEndingTextures.BeforeAddressableCallback();
            ApprovedCask.DiscoverLoaded();
            ApprovedScenes.RefreshLoaded();
        }

        private void PatchApprovedEndingsAddressables()
        {
            bool active = false;
            try
            {
                Type loader = AccessTools.TypeByName("AddressableContentLoader");
                Type root = AccessTools.TypeByName("AddressableAssetRoot");
                if (loader != null && root != null)
                {
                    MethodInfo callback = AccessTools.Method(loader, "InvokeSafely",
                        new[] { typeof(Action<>).MakeGenericType(root), root });
                    if (callback != null && callback.ReturnType == typeof(void))
                    {
                        MethodInfo prefix = AccessTools.Method(typeof(Plugin), "BeforeLocalizationAddressableCallback");
                        TryPatch(callback, prefix: prefix, name: "AddressableContentLoader.InvokeSafely");
                        var info = Harmony.GetPatchInfo(callback);
                        if (info != null)
                            foreach (var patch in info.Prefixes)
                                if (patch.owner == PluginGuid && patch.PatchMethod == prefix) active = true;
                    }
                }
            }
            catch (Exception ex) { Logger.LogWarning("Approved endings Addressables hook: " + ex.Message); }
            ApprovedEndingTextures.SetHookActive(active);
            ApprovedScenes.SetHookActive(active);
            if (!active)
                Logger.LogWarning("Approved endings: Addressables hook unavailable; using throttled resource refresh.");
        }

        private void PatchVideoMethods()
        {
            TryPatch(AccessTools.PropertySetter(typeof(VideoPlayer), "clip"),
                prefix: AccessTools.Method(typeof(VideoPatches), "ClipSetterPrefix"),
                name: "VideoPlayer.clip setter");
            if (FullGameTables.IsAvailable)
                PatchPostfix("PlaylistVideoPlayer", "GetEntry", AccessTools.Method(typeof(VideoPatches), "PlaylistEntryPostfix"));
        }

        private void PatchTypeStringMethod(string typeName, string methodName, string parameterName, MethodInfo prefix)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
            {
                return;
            }

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name != methodName)
                {
                    continue;
                }
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 0 || parameters[0].ParameterType != typeof(string))
                {
                    continue;
                }
                TryPatch(method, prefix: prefix, name: typeName + "." + DescribeMethod(method));
            }
        }

        private void PatchAllStringResultOverloads(string typeName, string methodName)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
            {
                return;
            }

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == methodName && method.ReturnType == typeof(string))
                {
                    TryPatch(method,
                        postfix: AccessTools.Method(typeof(CommonStringPatches), "StringResultPostfix"),
                        name: typeName + "." + DescribeMethod(method));
                }
            }
        }

        private void PatchPrefix(string typeName, string methodName, MethodInfo prefix)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
            {
                return;
            }

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == methodName)
                {
                    TryPatch(method, prefix: prefix, name: typeName + "." + DescribeMethod(method));
                }
            }
        }

        private void PatchPostfix(string typeName, string methodName, MethodInfo postfix)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
            {
                return;
            }

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == methodName)
                {
                    TryPatch(method, postfix: postfix, name: typeName + "." + DescribeMethod(method));
                }
            }
        }

        private void PatchCaptureOnly(string typeName, string methodName)
        {
            Type type = AccessTools.TypeByName(typeName);
            if (type == null)
            {
                return;
            }

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
            {
                if (method.Name == methodName)
                {
                    TryPatch(method,
                        prefix: AccessTools.Method(typeof(CommonStringPatches), "CaptureArgsPrefix"),
                        name: typeName + "." + DescribeMethod(method) + " capture");
                }
            }
        }

        private void TryPatch(MethodBase original, MethodInfo prefix = null, MethodInfo postfix = null, string name = null)
        {
            if (original == null)
            {
                return;
            }

            MethodInfo originalMethod = original as MethodInfo;
            if (originalMethod != null && originalMethod.IsAbstract)
            {
                return;
            }

            try
            {
                _harmony.Patch(
                    original,
                    prefix == null ? null : new HarmonyMethod(prefix),
                    postfix == null ? null : new HarmonyMethod(postfix));
                _patchCount++;
                if (TextDeveloperMode.Value)
                {
                    Logger.LogInfo("Patched " + (name ?? original.DeclaringType.FullName + "." + original.Name));
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Could not patch " + (name ?? original.Name) + ": " + ex.GetType().Name + " - " + ex.Message);
            }
        }

        private static string DescribeMethod(MethodInfo method)
        {
            ParameterInfo[] parameters = method.GetParameters();
            return method.Name + "(" + parameters.Length + ")";
        }
    }

    internal sealed class TranslationEntry
    {
        public string Source;
        public string Translation;
        public string ForcedVoiceTag;
        public float Size;
        public bool HasSize;
        public bool SizeIsPercent;
    }

    internal static class TranslationStore
    {
        private static readonly Dictionary<string, TranslationEntry> Exact = new Dictionary<string, TranslationEntry>();
        private static readonly Dictionary<string, TranslationEntry> Normalized = new Dictionary<string, TranslationEntry>();
        private static readonly Dictionary<string, TranslationEntry> MarkupNormalized = new Dictionary<string, TranslationEntry>();
        private static readonly Dictionary<string, TranslationEntry> ChoiceNormalized = new Dictionary<string, TranslationEntry>();
        private static readonly Dictionary<string, TranslationEntry> ReverseNormalized = new Dictionary<string, TranslationEntry>();
        private static readonly HashSet<string> Captured = new HashSet<string>();
        private static readonly HashSet<string> Untranslated = new HashSet<string>();
        private static readonly object FileLock = new object();
        private static Plugin _plugin;
        private static string _pluginDirectory;
        private static string _rawFile;
        private static string _untranslatedFile;

        public static int TranslationCount { get { return Exact.Count; } }

        public static void Initialize(string pluginDirectory, Plugin plugin)
        {
            _plugin = plugin;
            _pluginDirectory = pluginDirectory;
            _rawFile = Path.Combine(_pluginDirectory, "captured_raw.txt");
            _untranslatedFile = Path.Combine(_pluginDirectory, "untranslated_dump.txt");
            Directory.CreateDirectory(_pluginDirectory);
            LoadKnownGeneratedKeys();
            Reload();
        }

        public static void Reload()
        {
            lock (FileLock)
            {
                Exact.Clear();
                Normalized.Clear();
                MarkupNormalized.Clear();
                ChoiceNormalized.Clear();
                ReverseNormalized.Clear();

                string bundledTranslations = BundleBridge.GetBundledTranslationText();
                string mainFile = Path.Combine(_pluginDirectory, "translations.txt");
                if (File.Exists(mainFile) && (UseExternalTranslationFiles() || string.IsNullOrEmpty(bundledTranslations)))
                {
                    LoadFile(mainFile);
                }
                else if (!string.IsNullOrEmpty(bundledTranslations))
                {
                    LoadTextContent(bundledTranslations, "AssetBundle/translations.txt");
                }

                foreach (string asset in BundleBridge.FindFiles("text/", ".txt"))
                    LoadTextContent(BundleBridge.ReadFile(asset), asset);

                LoadRelease1024Aliases();

                foreach (string file in EnumerateTranslationOverlays())
                    LoadFile(file);
            }

            if (Plugin.Log != null)
            {
                Plugin.Log.LogInfo("Loaded " + Exact.Count + " text translations including external overlays.");
            }

            InvalidateChoiceSuffixCache();
        }

        public static bool TryTranslate(string input, out string translated, out TranslationEntry entry)
        {
            translated = input;
            entry = null;

            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            if (IsTemplateText(input))
            {
                return false;
            }

            Capture(input);

            if (TryTranslateHistory(input, out translated))
            {
                entry = new TranslationEntry { Source = input, Translation = translated };
                RememberTranslatedSource(translated, input, entry);
                return true;
            }

            if (ContainsCyrillic(input))
            {
                return false;
            }

            if (TryLookup(input, out entry))
            {
                translated = ApplyInputDecorations(input, entry.Translation, entry);
                RememberTranslatedSource(translated, input, entry);
                return true;
            }

            string leading;
            string core;
            string trailing;
            SplitOuterWhitespace(input, out leading, out core, out trailing);
            if (core.Length != input.Length && TryLookup(core, out entry))
            {
                translated = leading + ApplyInputDecorations(core, entry.Translation, entry) + trailing;
                RememberTranslatedSource(translated, core, entry);
                return true;
            }

            DumpMissing(input);
            return false;
        }

        internal static bool TryFindSourceByTranslation(string translation, out string source, out TranslationEntry entry)
        {
            source = null;
            entry = null;
            if (string.IsNullOrEmpty(translation))
            {
                return false;
            }

            string normalized = NormalizeKey(translation);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (!ReverseNormalized.TryGetValue(normalized, out entry) || entry == null || string.IsNullOrEmpty(entry.Source))
            {
                return false;
            }

            source = entry.Source;
            return true;
        }

        public static void CaptureOnly(string input)
        {
            Capture(input);
            if (!HasTranslation(input))
            {
                DumpMissing(input);
            }
        }

        public static bool HasTranslation(string input)
        {
            TranslationEntry ignored;
            return TryLookup(input, out ignored);
        }

        internal static bool TryLookupForPatch(string input, out TranslationEntry entry)
        {
            return TryLookup(input, out entry);
        }

        internal static string TranslateChoiceString(string input)
        {
            if (string.IsNullOrWhiteSpace(input) || IsTemplateText(input) ||
                input.Trim() == "repeat" || input.Trim() == "KEEP_PREVIOUS" || input.Trim() == "!OFF")
            {
                return null;
            }

            Capture(input);

            TranslationEntry entry;
            if (TryLookupChoice(input, out entry))
            {
                return ApplyInputDecorations(input, entry.Translation, entry);
            }

            string leading;
            string core;
            string trailing;
            SplitOuterWhitespace(input, out leading, out core, out trailing);
            if (core.Length == 0)
                return null;

            if (TryLookupChoice(core, out entry))
                return leading + ApplyInputDecorations(core, entry.Translation, entry) + trailing;

            bool quoted = TryStripChoiceQuotes(core, out string choiceCore);
            string translated = TranslateChoiceCore(quoted ? choiceCore : core);
            if (translated == null && !quoted)
            {
                string quotedCandidate = "\"" + NormalizeChoiceTypography(core) + "\"";
                if (TryLookupChoice(quotedCandidate, out entry))
                {
                    translated = ApplyInputDecorations(quotedCandidate, entry.Translation, entry);
                    if (!HasOuterChoiceQuotes(translated))
                        translated = "«" + translated.Trim() + "»";
                }
            }
            if (translated == null)
            {
                DumpMissing(input);
                return null;
            }

            if (quoted && !HasOuterChoiceQuotes(translated))
                translated = "«" + translated.Trim() + "»";

            return leading + translated + trailing;
        }

        private static string TranslateChoiceCore(string input)
        {
            TranslationEntry entry;
            if (TryLookupChoice(input, out entry))
                return ApplyInputDecorations(input, entry.Translation, entry);

            string trimmed = input.Trim();
            if (trimmed.Length != input.Length && TryLookupChoice(trimmed, out entry))
                return ApplyInputDecorations(trimmed, entry.Translation, entry);

            // Composed Ink choices concatenate a base line with a word from the
            // player's brain (e.g. "Getting out of here." Freedom).
            List<string> words = GetChoiceSuffixWords();
            string normalizedTrimmed = NormalizeChoiceTypography(trimmed);
            for (int i = 0; i < words.Count; i++)
            {
                string word = words[i];
                string normalizedWord = NormalizeChoiceTypography(word);
                if (normalizedWord.Length >= normalizedTrimmed.Length || !normalizedTrimmed.EndsWith(normalizedWord, StringComparison.Ordinal))
                {
                    continue;
                }

                int boundary = normalizedTrimmed.Length - normalizedWord.Length;
                if (!char.IsWhiteSpace(normalizedTrimmed[boundary - 1]))
                    continue;
                string basePart = normalizedTrimmed.Substring(0, boundary).TrimEnd();
                if (basePart.Length == 0 || !TryLookupChoice(basePart, out TranslationEntry baseEntry))
                {
                    continue;
                }
                if (!TryLookupChoice(normalizedWord, out TranslationEntry wordEntry))
                {
                    continue;
                }

                string baseRu = ApplyInputDecorations(basePart, baseEntry.Translation, baseEntry);
                string wordRu = wordEntry.Translation.Trim();
                if (baseRu.Length == 0 || wordRu.Length == 0)
                {
                    continue;
                }
                return baseRu + " " + wordRu;
            }

            return null;
        }

        private static bool TryLookupChoice(string input, out TranslationEntry entry)
        {
            if (FullGameTables.TryGetChoiceKeyword(input.Trim(), out string keyword))
            {
                entry = new TranslationEntry { Source = input, Translation = keyword };
                return true;
            }
            if (TryLookup(input, out entry))
                return true;

            string normalized = NormalizeChoiceTypography(input);
            if (!string.Equals(normalized, input, StringComparison.Ordinal) && TryLookup(normalized, out entry))
                return true;

            if (ChoiceNormalized.TryGetValue(NormalizeChoiceKey(input), out entry) && entry != null)
                return true;

            entry = null;
            return false;
        }

        internal static string NormalizeChoiceTypography(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value;

            return value
                .Replace('\u2018', '\'')
                .Replace('\u2019', '\'')
                .Replace('\u201A', '\'')
                .Replace('\u201B', '\'')
                .Replace('\u201C', '"')
                .Replace('\u201D', '"')
                .Replace('\u201E', '"')
                .Replace('\u201F', '"')
                .Replace('\u00AB', '"')
                .Replace('\u00BB', '"');
        }

        private static string NormalizeChoiceKey(string value)
        {
            return Regex.Replace(NormalizeChoiceTypography(NormalizeMarkupKey(value)), @"\s+", " ").Trim();
        }

        // History uses a composite string and may already contain one Russian
        // part. Resolve its two parts separately without touching saved data.
        private static bool TryTranslateHistory(string input, out string translated)
        {
            translated = input;
            Match match = Regex.Match(input, @"^<b>\[(?<word>[^\]]+)\]</b>\s+(?<body>[\s\S]+)$");
            if (!match.Success)
                return false;
            if (Exact.TryGetValue(input, out TranslationEntry exact))
            {
                translated = exact.Translation;
                return translated != input;
            }
            string word = match.Groups["word"].Value;
            string body = match.Groups["body"].Value;
            string wordRu = TranslateChoiceString(word) ?? word;
            string bodyRu = TranslateChoiceString(body) ?? body;
            if (wordRu == word && bodyRu == body)
                return false;
            translated = "<b>[" + CleanHistoryText(wordRu) + "]</b> " + CleanHistoryText(bodyRu);
            return true;
        }

        internal static string CleanHistoryText(string value)
        {
            return Regex.Replace(value, @"<[^>]*>|\{voice\s+[^}]*\}", string.Empty);
        }

        private static bool TryStripChoiceQuotes(string value, out string inner)
        {
            inner = value;
            if (string.IsNullOrEmpty(value) || value.Length < 2)
                return false;

            char opening = value[0];
            char closing = value[value.Length - 1];
            bool matching = (opening == '"' && closing == '"')
                || (opening == '\'' && closing == '\'')
                || (opening == '\u201C' && closing == '\u201D')
                || (opening == '\u2018' && closing == '\u2019')
                || (opening == '\u00AB' && closing == '\u00BB')
                || (opening == '\u201E' && closing == '\u201C');
            if (!matching)
                return false;

            inner = value.Substring(1, value.Length - 2).Trim();
            return inner.Length != 0;
        }

        private static bool HasOuterChoiceQuotes(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length < 2)
                return false;

            char opening = value[0];
            char closing = value[value.Length - 1];
            return (opening == '\u00AB' && closing == '\u00BB')
                || (opening == '\u201C' && closing == '\u201D')
                || (opening == '\u2018' && closing == '\u2019')
                || (opening == '"' && closing == '"');
        }

        private static List<string> _choiceSuffixWords;

        internal static void InvalidateChoiceSuffixCache()
        {
            _choiceSuffixWords = null;
        }

        private static List<string> GetChoiceSuffixWords()
        {
            if (_choiceSuffixWords != null)
            {
                return _choiceSuffixWords;
            }

            List<string> words = new List<string>();
            lock (FileLock)
            {
                foreach (string key in FullGameTables.IsAvailable ? FullGameTables.GetChoiceKeywords() : Exact.Keys)
                {
                    if (string.IsNullOrEmpty(key) || key.Length > 50)
                    {
                        continue;
                    }
                    if (key.IndexOf('\n') >= 0 || key.IndexOf('\r') >= 0)
                    {
                        continue;
                    }
                    if (!ContainsLatinLetter(key) || !ContainsLetterOrDigit(key))
                    {
                        continue;
                    }
                    words.Add(key);
                }
            }
            words.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            _choiceSuffixWords = words;
            return words;
        }

        internal static bool MatchesSearchText(string source, string query)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(query))
            {
                return false;
            }

            string normalizedQuery = NormalizeSearchText(query);
            if (string.IsNullOrEmpty(normalizedQuery))
            {
                return false;
            }

            if (NormalizeSearchText(source).IndexOf(normalizedQuery, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            TranslationEntry entry;
            if (TryLookup(source, out entry))
            {
                if (NormalizeSearchText(entry.Translation).IndexOf(normalizedQuery, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryLookup(string input, out TranslationEntry entry)
        {
            if (Exact.TryGetValue(input, out entry))
            {
                return true;
            }

            string normalized = NormalizeKey(input);
            if (Normalized.TryGetValue(normalized, out entry))
            {
                return true;
            }

            string markupNormalized = NormalizeMarkupKey(normalized);
            if (MarkupNormalized.TryGetValue(markupNormalized, out entry))
            {
                return true;
            }

            return false;
        }

        private static IEnumerable<string> EnumerateTranslationOverlays()
        {
            string textDir = Path.Combine(_pluginDirectory, "Text");
            if (Directory.Exists(textDir))
            {
                string[] files = Directory.GetFiles(textDir, "*.txt", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    yield return file;
                }
            }
        }

        private static bool UseExternalTranslationFiles()
        {
            return _plugin != null && _plugin.TextDeveloperMode.Value;
        }


        // Exact aliases for the 1.0.24 compiled Ink text. The original bundle and all
        // earlier exact keys remain intact. Explicit external overlays retain priority.
        private static void LoadRelease1024Aliases()
        {
            const string resourceName = "RTLC.AmINima.RussianTranslation.release1024.aliases.txt";
            try
            {
                byte[] bytes = new byte[8233];
                using (Stream stream = typeof(TranslationStore).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null || !stream.CanSeek || stream.Length != bytes.Length)
                        throw new InvalidDataException("Release 1.0.24 alias resource missing or invalid.");
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int count = stream.Read(bytes, offset, bytes.Length - offset);
                        if (count <= 0) throw new EndOfStreamException();
                        offset += count;
                    }
                }
                using (var hash = System.Security.Cryptography.SHA256.Create())
                    if (BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() != "8a922028ab5e660bf0dc0e9fd9dcec2e564d77b85e14e5184bbb81727e762dc6")
                        throw new InvalidDataException("Release 1.0.24 alias resource checksum mismatch.");
                LoadTextContent(new UTF8Encoding(false, true).GetString(bytes), resourceName);
                Plugin.Log?.LogInfo("Loaded approved 1.0.24 Ink text aliases.");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Failed to load release 1.0.24 Ink aliases: " + ex.Message);
            }
        }

        private static void LoadFile(string file)
        {
            try
            {
                LoadLines(File.ReadAllLines(file, Encoding.UTF8), file);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Failed to read translation file " + file + ": " + ex.Message);
            }
        }

        private static void LoadTextContent(string content, string sourceName)
        {
            try
            {
                string normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
                LoadLines(normalized.Split('\n'), sourceName);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Failed to read translation text " + sourceName + ": " + ex.Message);
            }
        }

        private static void LoadLines(IEnumerable<string> lines, string sourceName)
        {
            int lineNumber = 0;
            foreach (string rawLine in lines)
            {
                lineNumber++;
                string line = rawLine.TrimEnd('\r', '\n');
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                int separator = FindSeparator(line);
                if (separator < 0)
                {
                    continue;
                }

                string key = Unescape(line.Substring(0, separator));
                string value = Unescape(line.Substring(separator + 1));
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
                {
                    continue;
                }

                TranslationEntry entry = ParseEntry(key, value);
                AddEntry(entry);
            }
        }

        private static TranslationEntry ParseEntry(string key, string value)
        {
            TranslationEntry entry = new TranslationEntry();
            entry.Source = key;

            Match sizeMatch = Regex.Match(value, @"\s*\|\|\s*size\s*=\s*(?<size>[0-9]+(?:[\.,][0-9]+)?%?)\s*$", RegexOptions.IgnoreCase);
            if (sizeMatch.Success)
            {
                value = value.Substring(0, sizeMatch.Index);
                string sizeText = sizeMatch.Groups["size"].Value;
                entry.SizeIsPercent = sizeText.EndsWith("%", StringComparison.Ordinal);
                if (entry.SizeIsPercent)
                {
                    sizeText = sizeText.Substring(0, sizeText.Length - 1);
                }
                float parsed;
                if (float.TryParse(sizeText.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    entry.HasSize = parsed > 0f;
                    entry.Size = parsed;
                }
            }

            entry.Translation = value;
            return entry;
        }

        private static void AddEntry(TranslationEntry entry)
        {
            string sourceSpeaker;
            string sourceBody;
            if (TrySplitSpeakerLine(entry.Source, out sourceSpeaker, out sourceBody))
            {
                entry.ForcedVoiceTag = GetVoiceTagForSpeaker(sourceSpeaker);
            }

            Exact[entry.Source] = entry;
            AddNormalizedEntry(entry.Source, entry);
            AddReverseEntry(entry.Translation, entry);

            TranslationEntry bodyEntry;
            if (TryCreateSpeakerBodyEntry(entry, out bodyEntry))
            {
                AddNormalizedEntry(bodyEntry.Source, bodyEntry);
                AddReverseEntry(bodyEntry.Translation, bodyEntry);
            }
        }

        private static void AddNormalizedEntry(string source, TranslationEntry entry)
        {
            string normalized = NormalizeKey(source);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            if (!Normalized.ContainsKey(normalized))
            {
                Normalized.Add(normalized, entry);
            }
            else
            {
                Normalized[normalized] = entry;
            }

            string markupNormalized = NormalizeMarkupKey(normalized);
            if (!string.IsNullOrEmpty(markupNormalized))
                MarkupNormalized[markupNormalized] = entry;
            string choiceKey = NormalizeChoiceKey(source);
            if (!string.IsNullOrEmpty(choiceKey))
            {
                if (!ChoiceNormalized.TryGetValue(choiceKey, out TranslationEntry previous))
                    ChoiceNormalized[choiceKey] = entry;
                else if (previous != null && previous.Translation != entry.Translation)
                    ChoiceNormalized[choiceKey] = null; // ambiguous alias: exact lookup still wins
            }
        }

        private static void AddReverseEntry(string translation, TranslationEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.Source) || string.IsNullOrEmpty(translation))
            {
                return;
            }

            string normalized = NormalizeKey(translation);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            ReverseNormalized[normalized] = entry;
        }

        internal static void RememberTranslatedSource(string translation, string source, TranslationEntry template)
        {
            if (string.IsNullOrEmpty(translation) || string.IsNullOrEmpty(source) || ContainsCyrillic(source))
            {
                return;
            }

            TranslationEntry entry = new TranslationEntry();
            entry.Source = source;
            entry.Translation = translation;
            if (template != null)
            {
                entry.Size = template.Size;
                entry.HasSize = template.HasSize;
                entry.SizeIsPercent = template.SizeIsPercent;
                entry.ForcedVoiceTag = template.ForcedVoiceTag;
            }
            AddReverseEntry(translation, entry);
        }

        private static bool TryCreateSpeakerBodyEntry(TranslationEntry sourceEntry, out TranslationEntry bodyEntry)
        {
            bodyEntry = null;

            string sourceSpeaker;
            string sourceBody;
            if (!TrySplitSpeakerLine(sourceEntry.Source, out sourceSpeaker, out sourceBody))
            {
                return false;
            }

            string translatedSpeaker;
            string translatedBody;
            if (!TrySplitSpeakerLine(sourceEntry.Translation, out translatedSpeaker, out translatedBody))
            {
                translatedBody = sourceEntry.Translation;
            }

            sourceBody = StripDialogueDecorations(sourceBody);
            translatedBody = StripDialogueDecorations(translatedBody);
            if (string.IsNullOrWhiteSpace(sourceBody) || string.IsNullOrWhiteSpace(translatedBody))
            {
                return false;
            }
            if (!ContainsLetterOrDigit(sourceBody))
            {
                return false;
            }

            bodyEntry = new TranslationEntry();
            bodyEntry.Source = sourceBody;
            bodyEntry.Translation = translatedBody;
            bodyEntry.ForcedVoiceTag = GetVoiceTagForSpeaker(sourceSpeaker);
            bodyEntry.Size = sourceEntry.Size;
            bodyEntry.HasSize = sourceEntry.HasSize;
            bodyEntry.SizeIsPercent = sourceEntry.SizeIsPercent;
            return true;
        }

        private static bool ContainsLetterOrDigit(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsLetterOrDigit(value[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static void LoadKnownGeneratedKeys()
        {
            LoadGeneratedKeys(_rawFile, Captured);
            LoadGeneratedKeys(_untranslatedFile, Untranslated);
        }

        private static void LoadGeneratedKeys(string file, HashSet<string> target)
        {
            if (!File.Exists(file))
            {
                return;
            }

            try
            {
                foreach (string rawLine in File.ReadAllLines(file, Encoding.UTF8))
                {
                    int separator = FindSeparator(rawLine);
                    string key = separator >= 0 ? rawLine.Substring(0, separator) : rawLine;
                    key = Unescape(key);
                    if (!string.IsNullOrEmpty(key))
                    {
                        target.Add(key);
                    }
                }
            }
            catch
            {
            }
        }

        private static void Capture(string input)
        {
            if (_plugin == null || !_plugin.TextDeveloperMode.Value || !ShouldCapture(input))
            {
                return;
            }

            string key = CanonicalizeGeneratedKey(input);
            if (string.IsNullOrEmpty(key) || IsGeneratedDialogueBody(input))
            {
                return;
            }

            lock (FileLock)
            {
                if (!Captured.Add(key))
                {
                    return;
                }
                AppendEntry(_rawFile, key, string.Empty);
            }

            if (_plugin.TextDeveloperMode.Value)
            {
                Plugin.Log.LogInfo("Captured source: " + OneLine(key));
            }
        }

        private static void DumpMissing(string input)
        {
            if (_plugin == null || !_plugin.TextDeveloperMode.Value || !ShouldCapture(input))
            {
                return;
            }

            string key = CanonicalizeGeneratedKey(input);
            if (string.IsNullOrEmpty(key) || IsGeneratedDialogueBody(input))
            {
                return;
            }

            lock (FileLock)
            {
                if (!Untranslated.Add(key))
                {
                    return;
                }
                AppendEntry(_untranslatedFile, key, string.Empty);
            }
        }

        private static bool ShouldCapture(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }
            if (IsTemplateText(input))
            {
                return false;
            }
            if (input.Length > 2000)
            {
                return false;
            }
            if (ContainsCyrillic(input))
            {
                return false;
            }
            return ContainsLatinLetter(input);
        }

        private static bool IsTemplateText(string input)
        {
            string text = NormalizeKey(input);
            return string.Equals(text, "Button", StringComparison.Ordinal)
                || string.Equals(text, "Response Button", StringComparison.Ordinal)
                || string.Equals(text, "Input Field", StringComparison.Ordinal)
                || string.Equals(text, "Label", StringComparison.Ordinal)
                || string.Equals(text, "(NPC Name)", StringComparison.Ordinal)
                || string.Equals(text, "Alert Message", StringComparison.Ordinal)
                || string.Equals(text, "Quest Name", StringComparison.Ordinal)
                || string.Equals(text, "Quest Title", StringComparison.Ordinal)
                || string.Equals(text, "Quest Group", StringComparison.Ordinal)
                || string.Equals(text, "Use Message", StringComparison.Ordinal)
                || string.Equals(text, "Selection Name", StringComparison.Ordinal)
                || string.Equals(text, "Subtitle", StringComparison.Ordinal);
        }

        private static void AppendEntry(string file, string key, string value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.AppendAllText(file, Escape(key) + "=" + Escape(value) + Environment.NewLine, new UTF8Encoding(false));
        }

        private static int FindSeparator(string line)
        {
            bool escaped = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (c == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (c == '=')
                {
                    return i;
                }
            }
            return -1;
        }

        private static string Escape(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            return value
                .Replace("\\", "\\\\")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t")
                .Replace("=", "\\=");
        }

        private static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(value.Length);
            bool escaped = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!escaped)
                {
                    if (c == '\\')
                    {
                        escaped = true;
                    }
                    else
                    {
                        builder.Append(c);
                    }
                    continue;
                }

                switch (c)
                {
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    default:
                        builder.Append(c);
                        break;
                }
                escaped = false;
            }

            if (escaped)
            {
                builder.Append('\\');
            }

            return builder.ToString();
        }

        private static string NormalizeKey(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string normalized = value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            normalized = Regex.Replace(normalized, @"[ \t]+\n", "\n");
            normalized = Regex.Replace(normalized, @"\n[ \t]+", "\n");
            normalized = StripDialogueDecorations(normalized);
            normalized = Regex.Replace(normalized, @"^([^:\n]{1,24}:)[ \t]+", "$1 ");
            return normalized;
        }

        private static string NormalizeMarkupKey(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            // Conversation history and some choice views remove TMP/TextAnimator tags
            // before the text setter runs. Keep the normal key first, then use this
            // tag-free alias as a lookup fallback for the same translated line.
            string withoutMarkup = Regex.Replace(value, @"<[^>]*>", string.Empty);
            return NormalizeKey(withoutMarkup);
        }

        private static string NormalizeSearchText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string normalized = NormalizeKey(value).ToLowerInvariant();
            normalized = normalized.Replace('ё', 'е');
            normalized = Regex.Replace(normalized, @"<[^>]+>", string.Empty);
            normalized = Regex.Replace(normalized, @"[\p{P}\p{S}]+", " ");
            normalized = Regex.Replace(normalized, @"\s+", " ").Trim();
            return normalized;
        }

        internal static bool TrySplitSpeakerLine(string value, out string speaker, out string body)
        {
            speaker = null;
            body = null;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            string normalized = value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            normalized = StripNoParsePrefix(normalized).TrimStart();

            int separator = normalized.IndexOf(": ", StringComparison.Ordinal);
            if (separator <= 0 || normalized[0] == 'C' || separator > 24)
            {
                return false;
            }

            int speakerStart = 0;
            Match voiceMatch = Regex.Match(normalized, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
            if (voiceMatch.Success && voiceMatch.Length < separator)
            {
                speakerStart = voiceMatch.Length;
            }

            speaker = normalized.Substring(speakerStart, separator - speakerStart).Trim();
            if (!IsKnownDialogueSpeaker(speaker))
            {
                return false;
            }

            body = normalized.Substring(separator + 2);
            return true;
        }

        internal static bool IsKnownDialogueSpeaker(string speaker)
        {
            return string.Equals(speaker, "MOM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Mom", StringComparison.Ordinal)
                || string.Equals(speaker, "YOU", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "You", StringComparison.Ordinal)
                || string.Equals(speaker, "???", StringComparison.Ordinal)
                || string.Equals(speaker, "МАМА", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Мама", StringComparison.Ordinal)
                || string.Equals(speaker, "ТЫ", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Ты", StringComparison.Ordinal);
        }

        internal static string TranslateSpeakerName(string speaker)
        {
            if (string.Equals(speaker, "MOM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Mom", StringComparison.Ordinal)
                || string.Equals(speaker, "MAMA", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "МАМА", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Мама", StringComparison.Ordinal))
            {
                return "МАМА";
            }

            if (string.Equals(speaker, "YOU", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "You", StringComparison.Ordinal)
                || string.Equals(speaker, "ТЫ", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Ты", StringComparison.Ordinal))
            {
                return "ТЫ";
            }

            return speaker;
        }

        internal static bool IsMomVoiceSpeaker(string speaker)
        {
            return string.Equals(speaker, "MOM", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Mom", StringComparison.Ordinal)
                || string.Equals(speaker, "???", StringComparison.Ordinal)
                || string.Equals(speaker, "МАМА", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Мама", StringComparison.Ordinal);
        }

        internal static bool IsYouVoiceSpeaker(string speaker)
        {
            return string.Equals(speaker, "YOU", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "You", StringComparison.Ordinal)
                || string.Equals(speaker, "ТЫ", StringComparison.OrdinalIgnoreCase)
                || string.Equals(speaker, "Ты", StringComparison.Ordinal);
        }

        internal static string GetVoiceTagForSpeaker(string speaker)
        {
            if (IsMomVoiceSpeaker(speaker))
            {
                return "{voice a=1}";
            }

            if (IsYouVoiceSpeaker(speaker))
            {
                return "{voice a=2}";
            }

            return null;
        }

        private static string CanonicalizeGeneratedKey(string input)
        {
            string text = NormalizeKey(input);
            return string.IsNullOrEmpty(text) ? string.Empty : text;
        }

        private static bool IsGeneratedDialogueBody(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            string text = input.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart();
            if (text.StartsWith("<noparse></noparse>", StringComparison.Ordinal))
            {
                text = text.Substring("<noparse></noparse>".Length).TrimStart();
            }

            if (Regex.IsMatch(text, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase))
            {
                return true;
            }

            return input.TrimStart().StartsWith("<noparse></noparse> ", StringComparison.Ordinal);
        }

        private static string StripDialogueDecorations(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string normalized = value.Trim();
            bool changed;
            do
            {
                changed = false;
                string withoutNoParse = StripNoParsePrefix(normalized);
                if (!string.Equals(withoutNoParse, normalized, StringComparison.Ordinal))
                {
                    normalized = withoutNoParse.TrimStart();
                    changed = true;
                }

                Match voiceMatch = Regex.Match(normalized, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
                if (voiceMatch.Success)
                {
                    normalized = normalized.Substring(voiceMatch.Length).TrimStart();
                    changed = true;
                }
            }
            while (changed);

            return normalized.Trim();
        }

        private static string StripNoParsePrefix(string value)
        {
            const string noParse = "<noparse></noparse>";
            while (!string.IsNullOrEmpty(value) && value.StartsWith(noParse, StringComparison.Ordinal))
            {
                value = value.Substring(noParse.Length);
            }
            return value;
        }

        private static string ApplyInputDecorations(string input, string translation, TranslationEntry entry)
        {
            string decorations;
            bool hadSpaceAfterDecorations;
            if (!TryReadLeadingDecorations(input, out decorations, out hadSpaceAfterDecorations))
            {
                return translation;
            }

            string forcedVoiceTag = entry == null ? null : entry.ForcedVoiceTag;
            if (FullGameTables.IsAvailable)
            {
                Match originalVoice = Regex.Match(decorations, @"\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
                if (originalVoice.Success)
                    forcedVoiceTag = originalVoice.Value;
            }
            if (!string.IsNullOrEmpty(forcedVoiceTag))
            {
                decorations = ForceVoiceInDecorations(decorations, forcedVoiceTag);
            }

            string trimmedTranslation = translation.TrimStart();
            if (StartsWithDialogueDecoration(trimmedTranslation))
            {
                return string.IsNullOrEmpty(forcedVoiceTag)
                    ? translation
                    : ForceLeadingVoiceTag(translation, forcedVoiceTag);
            }

            return decorations + (hadSpaceAfterDecorations ? " " : string.Empty) + trimmedTranslation;
        }

        private static string ForceVoiceInDecorations(string decorations, string voiceTag)
        {
            if (string.IsNullOrEmpty(voiceTag))
            {
                return decorations;
            }

            bool replaced = false;
            string result = Regex.Replace(
                decorations ?? string.Empty,
                @"\{voice\s+[^}]*\}",
                delegate(Match _)
                {
                    replaced = true;
                    return voiceTag;
                },
                RegexOptions.IgnoreCase);

            return replaced ? result : result + voiceTag;
        }

        internal static string ForceLeadingVoiceTag(string text, string voiceTag)
        {
            if (string.IsNullOrEmpty(voiceTag))
            {
                return text;
            }

            if (string.IsNullOrEmpty(text))
            {
                return voiceTag;
            }

            int leadingLength = 0;
            while (leadingLength < text.Length && char.IsWhiteSpace(text[leadingLength]))
            {
                leadingLength++;
            }

            string leading = leadingLength > 0 ? text.Substring(0, leadingLength) : string.Empty;
            string rest = text.Substring(leadingLength);
            string prefix = string.Empty;
            const string noParse = "<noparse></noparse>";

            while (rest.StartsWith(noParse, StringComparison.Ordinal))
            {
                prefix += noParse;
                rest = rest.Substring(noParse.Length).TrimStart();
            }

            Match voiceMatch = Regex.Match(rest, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
            if (voiceMatch.Success)
            {
                return leading + prefix + voiceTag + rest.Substring(voiceMatch.Length);
            }

            return leading + prefix + voiceTag + (rest.Length == 0 || char.IsWhiteSpace(rest[0]) ? string.Empty : " ") + rest;
        }

        private static bool TryReadLeadingDecorations(string input, out string decorations, out bool hadSpaceAfterDecorations)
        {
            decorations = string.Empty;
            hadSpaceAfterDecorations = false;
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            string text = input.TrimStart();
            int offset = 0;
            bool found = false;
            while (offset < text.Length)
            {
                if (text.Substring(offset).StartsWith("<noparse></noparse>", StringComparison.Ordinal))
                {
                    decorations += "<noparse></noparse>";
                    offset += "<noparse></noparse>".Length;
                    found = true;
                    continue;
                }

                Match voiceMatch = Regex.Match(text.Substring(offset), @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
                if (voiceMatch.Success)
                {
                    decorations += voiceMatch.Value;
                    offset += voiceMatch.Length;
                    found = true;
                    continue;
                }

                break;
            }

            if (!found)
            {
                return false;
            }

            while (offset < text.Length && char.IsWhiteSpace(text[offset]))
            {
                hadSpaceAfterDecorations = true;
                offset++;
            }

            return true;
        }

        private static bool StartsWithDialogueDecoration(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            return value.StartsWith("<noparse></noparse>", StringComparison.Ordinal)
                || Regex.IsMatch(value, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
        }

        private static void SplitOuterWhitespace(string value, out string leading, out string core, out string trailing)
        {
            int start = 0;
            int end = value.Length - 1;
            while (start < value.Length && char.IsWhiteSpace(value[start]))
            {
                start++;
            }
            while (end >= start && char.IsWhiteSpace(value[end]))
            {
                end--;
            }

            leading = value.Substring(0, start);
            core = start <= end ? value.Substring(start, end - start + 1) : string.Empty;
            trailing = end + 1 < value.Length ? value.Substring(end + 1) : string.Empty;
        }

        private static bool ContainsLatinLetter(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsCyrillic(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= '\u0400' && c <= '\u052F') || c == '\u2116')
                {
                    return true;
                }
            }
            return false;
        }

        private static string OneLine(string value)
        {
            value = value.Replace("\r", "\\r").Replace("\n", "\\n");
            return value.Length > 160 ? value.Substring(0, 160) + "..." : value;
        }
    }

    internal sealed class TextComponentState
    {
        public string OriginalText;
        public float OriginalFloatSize;
        public int OriginalIntSize;
        public bool HasFloatSize;
        public bool HasIntSize;
    }

    internal static class RuntimeText
    {
        private static readonly ConditionalWeakTable<Component, TextComponentState> States = new ConditionalWeakTable<Component, TextComponentState>();
        private static int _applying;

        public static bool IsApplying { get { return _applying > 0; } }

        public static IDisposable SuppressTranslation()
        {
            _applying++;
            return new TranslationSuppression();
        }

        public static void TranslateTMPPrefix(TMP_Text component, ref string value)
        {
            if (component == null)
            {
                TranslateStringOnly(ref value);
                return;
            }
            TranslateForComponent(component, ref value);
        }

        public static void TranslateUITextPrefix(UIText component, ref string value)
        {
            if (component == null)
            {
                TranslateStringOnly(ref value);
                return;
            }
            TranslateForComponent(component, ref value);
        }

        public static void TranslateTextMeshPrefix(TextMesh component, ref string value)
        {
            if (component == null)
            {
                TranslateStringOnly(ref value);
                return;
            }
            TranslateForComponent(component, ref value);
        }

        public static void TranslateStringOnly(ref string value)
        {
            if (IsApplying || Plugin.Instance == null)
            {
                return;
            }

            string source = value;
            string translated;
            TranslationEntry entry;
            if (TranslationStore.TryTranslate(value, out translated, out entry))
            {
                value = translated;
                TranslationStore.RememberTranslatedSource(translated, source, entry);
            }
        }

        public static void TranslateChoiceOnly(ref string value)
        {
            if (IsApplying || Plugin.Instance == null || string.IsNullOrEmpty(value))
                return;

            string translated = TranslationStore.TranslateChoiceString(value);
            if (!string.IsNullOrEmpty(translated))
                value = translated;
        }

        public static void CaptureArgs(object[] args)
        {
            if (args == null)
            {
                return;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string text = args[i] as string;
                if (text != null)
                {
                    TranslationStore.CaptureOnly(text);
                }
            }
        }

        public static bool TranslateForComponent(Component component, ref string value)
        {
            if (IsApplying || Plugin.Instance == null || string.IsNullOrEmpty(value))
            {
                return false;
            }

            string translated;
            TranslationEntry entry;
            if (!TranslationStore.TryTranslate(value, out translated, out entry))
            {
                string mappedSource;
                TranslationEntry mappedEntry;
                if (TranslationStore.TryFindSourceByTranslation(value, out mappedSource, out mappedEntry))
                {
                    RememberOriginal(component, mappedSource);
                    ApplyEntryFormatting(component, mappedEntry, value);
                    return false;
                }

                RememberOriginal(component, value);
                FontBridge.Apply(component, value);
                return false;
            }

            RememberOriginal(component, value);
            value = translated;
            ApplyEntryFormatting(component, entry, translated);
            return true;
        }

        public static bool ApplyToComponent(Component component)
        {
            return ApplyToComponent(component, false);
        }

        public static bool ApplyToComponent(Component component, bool force)
        {
            if (component == null || Plugin.Instance == null)
            {
                return false;
            }
            if (!IsSceneObject(component))
            {
                return false;
            }

            TMP_Text tmp = component as TMP_Text;
            if (tmp != null)
            {
                string text = tmp.text;
                if (ApplyText(component, text, delegate(string value) { tmp.text = value; }, force))
                {
                    return true;
                }
                FontBridge.Apply(component, text);
                return false;
            }

            UIText uiText = component as UIText;
            if (uiText != null)
            {
                string text = uiText.text;
                if (ApplyText(component, text, delegate(string value) { uiText.text = value; }, force))
                {
                    return true;
                }
                FontBridge.Apply(component, text);
                return false;
            }

            TextMesh textMesh = component as TextMesh;
            if (textMesh != null)
            {
                string text = textMesh.text;
                if (ApplyText(component, text, delegate(string value) { textMesh.text = value; }, force))
                {
                    return true;
                }
                FontBridge.Apply(component, text);
                return false;
            }

            return false;
        }

        public static int ApplyToAllTMPTexts(bool force)
        {
            int count = 0;
            TMP_Text[] components = Resources.FindObjectsOfTypeAll<TMP_Text>();
            for (int i = 0; i < components.Length; i++)
            {
                if (ApplyToComponent(components[i], force))
                {
                    count++;
                }
            }
            return count;
        }

        public static int ApplyToAllUIText(bool force)
        {
            int count = 0;
            UIText[] components = Resources.FindObjectsOfTypeAll<UIText>();
            for (int i = 0; i < components.Length; i++)
            {
                if (ApplyToComponent(components[i], force))
                {
                    count++;
                }
            }
            return count;
        }

        public static int ApplyToAllTextMeshes(bool force)
        {
            int count = 0;
            TextMesh[] components = Resources.FindObjectsOfTypeAll<TextMesh>();
            for (int i = 0; i < components.Length; i++)
            {
                if (ApplyToComponent(components[i], force))
                {
                    count++;
                }
            }
            return count;
        }

        public static int ApplyToGameObject(GameObject root)
        {
            if (root == null)
            {
                return 0;
            }

            int count = 0;
            TMP_Text[] tmpTexts = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < tmpTexts.Length; i++)
            {
                if (ApplyToComponent(tmpTexts[i]))
                {
                    count++;
                }
            }

            UIText[] uiTexts = root.GetComponentsInChildren<UIText>(true);
            for (int i = 0; i < uiTexts.Length; i++)
            {
                if (ApplyToComponent(uiTexts[i]))
                {
                    count++;
                }
            }

            TextMesh[] textMeshes = root.GetComponentsInChildren<TextMesh>(true);
            for (int i = 0; i < textMeshes.Length; i++)
            {
                if (ApplyToComponent(textMeshes[i]))
                {
                    count++;
                }
            }

            return count;
        }

        private static bool ApplyText(Component component, string currentText, Action<string> setter, bool force)
        {
            TextComponentState state = GetState(component);
            string source = currentText;

            if (ContainsCyrillic(currentText))
            {
                string mappedSource;
                TranslationEntry mappedEntry;
                if (TranslationStore.TryFindSourceByTranslation(currentText, out mappedSource, out mappedEntry))
                {
                    RememberOriginal(component, mappedSource);
                    ApplyEntryFormatting(component, mappedEntry, currentText);
                    if (!force)
                    {
                        return false;
                    }
                    source = mappedSource;
                }
                else if (!string.IsNullOrEmpty(state.OriginalText))
                {
                    if (!force)
                    {
                        FontBridge.Apply(component, currentText);
                        return false;
                    }
                    source = state.OriginalText;
                }
                else
                {
                    FontBridge.Apply(component, currentText);
                    return false;
                }
            }
            else if (!string.IsNullOrEmpty(state.OriginalText))
            {
                source = state.OriginalText;
            }

            string translated;
            TranslationEntry entry;
            if (!TranslationStore.TryTranslate(source, out translated, out entry))
            {
                return false;
            }

            if (currentText == translated)
            {
                ApplyEntryFormatting(component, entry, translated);
                return true;
            }

            RememberOriginal(component, source);
            _applying++;
            try
            {
                setter(translated);
            }
            finally
            {
                _applying--;
            }
            ApplyEntryFormatting(component, entry, translated);
            return true;
        }

        internal static void RememberOriginal(Component component, string original)
        {
            if (component == null || string.IsNullOrEmpty(original))
            {
                return;
            }

            if (ContainsCyrillic(original))
            {
                return;
            }

            TextComponentState state = GetState(component);
            if (string.IsNullOrEmpty(state.OriginalText) || state.OriginalText != original)
            {
                state.OriginalText = original;
            }
            RememberBaseSize(component, state);
        }

        private sealed class TranslationSuppression : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _applying = Math.Max(0, _applying - 1);
            }
        }

        private static TextComponentState GetState(Component component)
        {
            return States.GetValue(component, delegate(Component _) { return new TextComponentState(); });
        }

        private static void RememberBaseSize(Component component, TextComponentState state)
        {
            TMP_Text tmp = component as TMP_Text;
            if (tmp != null && !state.HasFloatSize)
            {
                state.OriginalFloatSize = tmp.fontSize;
                state.HasFloatSize = true;
                return;
            }

            UIText uiText = component as UIText;
            if (uiText != null && !state.HasIntSize)
            {
                state.OriginalIntSize = uiText.fontSize;
                state.HasIntSize = true;
                return;
            }

            TextMesh textMesh = component as TextMesh;
            if (textMesh != null && !state.HasIntSize)
            {
                state.OriginalIntSize = textMesh.fontSize;
                state.HasIntSize = true;
            }
        }

        internal static void ApplyEntryFormatting(Component component, TranslationEntry entry, string translated)
        {
            if (component == null)
            {
                return;
            }

            FontBridge.Apply(component, translated);
            if (entry == null || !entry.HasSize)
            {
                return;
            }

            TextComponentState state = GetState(component);
            RememberBaseSize(component, state);

            TMP_Text tmp = component as TMP_Text;
            if (tmp != null)
            {
                float size = entry.SizeIsPercent && state.HasFloatSize
                    ? state.OriginalFloatSize * entry.Size / 100f
                    : entry.Size;
                tmp.enableAutoSizing = false;
                tmp.fontSize = size;
                return;
            }

            UIText uiText = component as UIText;
            if (uiText != null)
            {
                float baseSize = state.HasIntSize ? state.OriginalIntSize : uiText.fontSize;
                float size = entry.SizeIsPercent ? baseSize * entry.Size / 100f : entry.Size;
                uiText.resizeTextForBestFit = false;
                uiText.fontSize = Mathf.Max(1, Mathf.RoundToInt(size));
                return;
            }

            TextMesh textMesh = component as TextMesh;
            if (textMesh != null)
            {
                float baseSize = state.HasIntSize ? state.OriginalIntSize : textMesh.fontSize;
                float size = entry.SizeIsPercent ? baseSize * entry.Size / 100f : entry.Size;
                textMesh.fontSize = Mathf.Max(1, Mathf.RoundToInt(size));
            }
        }

        private static bool IsSceneObject(Component component)
        {
            GameObject go = component.gameObject;
            if (go == null)
            {
                return false;
            }
            return go.scene.IsValid();
        }

        private static bool ContainsCyrillic(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= '\u0400' && c <= '\u052F') || c == '\u2116')
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal sealed class TextureReplacement
    {
        public string Name;
        public string FilePath;
        public Texture2D Texture;
        public string Source;
    }

    internal sealed class VideoReplacement
    {
        public string Name;
        public VideoClip Clip;
        public string Source;
    }

    internal static class BundleBridge
    {
        private const string BundleFileName = "rtlc.bundle";
        private const string EmbeddedVideoBundleName = "RTLC.AmINima.RussianTranslation.rtlc-video.bundle";
        private static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, VideoClip> Videos = new Dictionary<string, VideoClip>(StringComparer.OrdinalIgnoreCase);
        private static AssetBundle _bundle;
        private static AssetBundle _videoBundle;
        private static string _translationText;
        private static bool _initialized;

        public static void Initialize(string pluginDirectory)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            string bundlePath = Path.Combine(pluginDirectory, BundleFileName);
            if (!File.Exists(bundlePath))
            {
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogWarning("Asset bundle was not found: " + bundlePath);
                }
                return;
            }

            try
            {
                _bundle = AssetBundle.LoadFromFile(bundlePath);
                if (_bundle == null)
                {
                    Plugin.Log.LogWarning("Failed to load asset bundle: " + bundlePath);
                    return;
                }

                LoadTranslations();
                LoadTextures();
                LoadEmbeddedVideoBundle();

                if (Plugin.Log != null)
                {
                    Plugin.Log.LogInfo("Loaded asset bundle: " + Path.GetFileName(bundlePath) + ". Textures: " + Textures.Count + ". Videos: " + Videos.Count + ". Translations: " + (!string.IsNullOrEmpty(_translationText) ? "yes" : "no") + ".");
                }
            }
            catch (Exception ex)
            {
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogWarning("Failed to load asset bundle " + bundlePath + ": " + ex.Message);
                }
            }
        }

        public static string GetBundledTranslationText()
        {
            return _translationText;
        }

        public static IEnumerable<TextureReplacement> EnumerateTextureReplacements()
        {
            foreach (KeyValuePair<string, Texture2D> pair in Textures)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                TextureReplacement replacement = new TextureReplacement();
                replacement.Name = pair.Value.name;
                replacement.Texture = pair.Value;
                replacement.Source = "asset bundle";
                yield return replacement;
            }
        }

        public static IEnumerable<VideoReplacement> EnumerateVideoReplacements()
        {
            foreach (KeyValuePair<string, VideoClip> pair in Videos)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                VideoReplacement replacement = new VideoReplacement();
                replacement.Name = pair.Value.name;
                replacement.Clip = pair.Value;
                replacement.Source = "asset bundle";
                yield return replacement;
            }
        }

        private const string DataRoot = "assets/rtlcdata/";

        internal static IEnumerable<string> FindFiles(string prefix, string extension)
        {
            if (_bundle == null)
                yield break;

            string[] names = _bundle.GetAllAssetNames();
            Array.Sort(names, StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
                if (name.StartsWith(DataRoot + prefix, StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    yield return name.Substring(DataRoot.Length);
        }

        internal static TextAsset GetFile(string name)
        {
            return _bundle == null ? null : _bundle.LoadAsset<TextAsset>(DataRoot + name.ToLowerInvariant());
        }

        internal static string ReadFile(string name)
        {
            return GetFile(name)?.text ?? string.Empty;
        }

        internal static IEnumerable<string> ReadLines(string bundledName, string externalPath)
        {
            if (File.Exists(externalPath))
            {
                foreach (string line in File.ReadLines(externalPath))
                    yield return line;
                yield break;
            }

            using (var reader = new StringReader(ReadFile(bundledName).TrimStart('\uFEFF')))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    yield return line;
            }
        }

        private static void LoadTranslations()
        {
            TextAsset[] texts = _bundle.LoadAllAssets<TextAsset>();
            for (int i = 0; i < texts.Length; i++)
            {
                TextAsset text = texts[i];
                if (text == null)
                {
                    continue;
                }

                string name = NormalizeAssetName(text.name);
                if (string.Equals(name, "translations", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(name, "translations.txt", StringComparison.OrdinalIgnoreCase))
                {
                    _translationText = text.text;
                    return;
                }
            }

            string[] names = _bundle.GetAllAssetNames();
            for (int i = 0; i < names.Length; i++)
            {
                string fileName = Path.GetFileName(names[i]);
                if (!string.Equals(fileName, "translations.txt", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                TextAsset text = _bundle.LoadAsset<TextAsset>(names[i]);
                if (text != null)
                {
                    _translationText = text.text;
                    return;
                }
            }
        }

        private static void LoadTextures()
        {
            Textures.Clear();
            Texture2D[] textures = _bundle.LoadAllAssets<Texture2D>();
            for (int i = 0; i < textures.Length; i++)
            {
                Texture2D texture = textures[i];
                if (texture == null || string.IsNullOrEmpty(texture.name))
                {
                    continue;
                }

                Textures[NormalizeAssetName(texture.name)] = texture;
            }
        }

        private static void LoadEmbeddedVideoBundle()
        {
            // The DLL owns the exact release video set. A loose, older bundle must not
            // override the embedded clips. Keep the successful bundle alive for playback.
            AssetBundle candidate = null;
            try
            {
                byte[] bytes;
                using (Stream stream = typeof(BundleBridge).Assembly.GetManifestResourceStream(EmbeddedVideoBundleName))
                {
                    if (stream == null || stream.Length <= 0 || stream.Length > int.MaxValue)
                        throw new InvalidDataException("Missing or invalid embedded video bundle.");
                    bytes = new byte[(int)stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0)
                            throw new EndOfStreamException("Truncated embedded video bundle.");
                        offset += read;
                    }
                }
                candidate = AssetBundle.LoadFromMemory(bytes);
                if (candidate == null)
                    throw new InvalidDataException("Could not load embedded video bundle.");

                var expected = new HashSet<string>(StringComparer.Ordinal)
                {
                    "Dream_Intro", "Dream_1_FossilLife", "Dream_2_HomeJudgement", "Dream_3_EscapeMartyr"
                };
                var clips = candidate.LoadAllAssets<VideoClip>();
                var verified = new Dictionary<string, VideoClip>(StringComparer.OrdinalIgnoreCase);
                if (clips == null || clips.Length != expected.Count)
                    throw new InvalidDataException("Expected four embedded video clips.");
                foreach (VideoClip clip in clips)
                {
                    if (clip == null || !expected.Remove(clip.name))
                        throw new InvalidDataException("Unexpected or duplicate embedded video clip.");
                    verified.Add(clip.name, clip);
                }
                if (expected.Count != 0)
                    throw new InvalidDataException("Missing embedded video clip.");

                // Commit only after the complete set has been validated.
                foreach (KeyValuePair<string, VideoClip> pair in verified)
                    Videos.Add(pair.Key, pair.Value);
                _videoBundle = candidate;
                candidate = null;
                Plugin.Log?.LogInfo("Loaded 4 embedded Russian video clips.");
            }
            catch (Exception ex)
            {
                Videos.Clear();
                Plugin.Log?.LogWarning("Embedded video unavailable; using original videos and subtitle fallback: " + ex.Message);
            }
            finally
            {
                if (candidate != null)
                {
                    try { candidate.Unload(true); }
                    catch (Exception ex) { Plugin.Log?.LogWarning("Failed to unload invalid video bundle: " + ex.Message); }
                }
            }
        }


        private static string NormalizeAssetName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            string normalized = Path.GetFileName(name.Trim());
            foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".webm", ".mp4" })
                if (normalized.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    return normalized.Substring(0, normalized.Length - extension.Length);
            return normalized;
        }
    }

    internal static class TexturePatches
    {
        public static void SpritePrefix(ref Sprite value)
        {
            TextureBridge.ReplaceSprite(ref value);
        }

        public static void TexturePrefix(ref Texture value)
        {
            TextureBridge.ReplaceTexture(ref value);
        }

        public static void MaterialSetTexturePrefix(ref Texture value)
        {
            TextureBridge.ReplaceTexture(ref value);
        }
    }

    internal static class VideoPatches
    {
        private static FieldInfo _playlistClip;

        public static void PlaylistEntryPostfix(object __result)
        {
            if (__result == null)
                return;
            if (_playlistClip == null)
                _playlistClip = AccessTools.Field(__result.GetType(), "Clip");
            if (_playlistClip == null)
                return;

            VideoClip original = _playlistClip.GetValue(__result) as VideoClip;
            VideoClip clip = original;
            VideoBridge.ReplaceClip(ref clip);
            if (clip != original)
                _playlistClip.SetValue(__result, clip);
        }

        public static void ClipSetterPrefix(VideoPlayer __instance, ref VideoClip value)
        {
            DreamSubtitles.Track(__instance, value);
            VideoBridge.ReplaceClip(ref value);
        }
    }

    internal static class VideoBridge
    {
        private static readonly Dictionary<string, VideoReplacement> Replacements = new Dictionary<string, VideoReplacement>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<int> AppliedPlayerIds = new HashSet<int>();
        private static bool _initialized;

        public static void Initialize()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            Replacements.Clear();
            AppliedPlayerIds.Clear();

            foreach (VideoReplacement replacement in BundleBridge.EnumerateVideoReplacements())
            {
                string key = NormalizeVideoName(replacement.Name);
                if (!string.IsNullOrEmpty(key))
                {
                    Replacements[key] = replacement;
                }
            }

            VideoReplacement intro;
            if (FullGameTables.IsAvailable && !Replacements.ContainsKey("Dream_Intro") &&
                Replacements.TryGetValue("Introdreamnimafullres", out intro))
                Replacements["Dream_Intro"] = intro;

            if (Plugin.Log != null)
            {
                Plugin.Log.LogInfo("Loaded " + Replacements.Count + " translated video replacement(s) from asset bundle.");
            }
        }

        public static bool IsLocalizedClip(VideoClip clip)
        {
            return clip != null && Replacements.TryGetValue(NormalizeVideoName(clip.name), out VideoReplacement item) &&
                item.Clip == clip;
        }

        public static void ReplaceClip(ref VideoClip clip)
        {
            VideoClip replacement = GetReplacementClip(clip);
            if (replacement != null)
            {
                clip = replacement;
            }
        }

        public static int ApplyAllLoadedVideos(bool force)
        {
            if (!_initialized)
            {
                return 0;
            }

            int count = 0;
            VideoPlayer[] players = Resources.FindObjectsOfTypeAll<VideoPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                if (Apply(players[i], force))
                {
                    count++;
                }
            }
            return count;
        }

        public static int ApplyToGameObject(GameObject root)
        {
            if (!_initialized || root == null || !root.scene.IsValid())
            {
                return 0;
            }

            int count = 0;
            VideoPlayer[] players = root.GetComponentsInChildren<VideoPlayer>(true);
            for (int i = 0; i < players.Length; i++)
            {
                if (Apply(players[i], true))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool Apply(VideoPlayer player, bool force)
        {
            if (player == null || player.gameObject == null || !player.gameObject.scene.IsValid())
            {
                return false;
            }

            // Serialized players bypass the managed clip setter. Register
            // the original even if the optional localized video is absent.
            VideoClip original = player.clip;
            DreamSubtitles.Track(player, original);
            int instanceId = player.GetInstanceID();
            if (!force && AppliedPlayerIds.Contains(instanceId))
            {
                return false;
            }

            VideoClip replacement = GetReplacementClip(original);
            if (replacement == null)
            {
                return false;
            }

            try
            {
                player.clip = replacement;
                AppliedPlayerIds.Add(instanceId);
                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogInfo("Replaced video clip: " + original.name + " <- " + replacement.name);
                }
                return true;
            }
            catch (Exception ex)
            {
                AppliedPlayerIds.Add(instanceId);
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogWarning("Failed to replace video clip " + original.name + ": " + ex.Message);
                }
                return false;
            }
        }

        private static VideoClip GetReplacementClip(VideoClip clip)
        {
            if (clip == null)
            {
                return null;
            }

            VideoReplacement replacement;
            if (!Replacements.TryGetValue(NormalizeVideoName(clip.name), out replacement))
            {
                return null;
            }

            if (replacement.Clip == null || replacement.Clip == clip)
            {
                return null;
            }

            return replacement.Clip;
        }

        private static string NormalizeVideoName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            string normalized = name.Trim();
            if (normalized.EndsWith("(Clone)", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(0, normalized.Length - "(Clone)".Length).TrimEnd();
            }

            int dot = normalized.LastIndexOf('.');
            if (dot >= 0 && dot > Math.Max(normalized.LastIndexOf('/'), normalized.LastIndexOf('\\')))
            {
                normalized = normalized.Substring(0, dot);
            }

            return normalized;
        }
    }

    internal static class TextureBridge
    {
        private static readonly Dictionary<string, TextureReplacement> Replacements = new Dictionary<string, TextureReplacement>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, Sprite> SpriteCache = new Dictionary<int, Sprite>();
        private static readonly HashSet<int> AppliedTextureIds = new HashSet<int>();
        private static float _lastForcedScanTime = -1000f;
        private static bool _textureDeveloperMode;
        private static bool _initialized;

        public static void Initialize(string texturesDirectory, bool textureDeveloperMode)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            _textureDeveloperMode = textureDeveloperMode;
            Replacements.Clear();
            AppliedTextureIds.Clear();
            SpriteCache.Clear();

            if (!textureDeveloperMode)
                LoadBundleReplacements();
            LoadReplacementFiles(texturesDirectory);

            if (Plugin.Log != null)
            {
                string source = textureDeveloperMode ? "external Textures folder" : "asset bundle and external overlays";
                Plugin.Log.LogInfo("Loaded " + Replacements.Count + " translated texture replacement(s) from " + source + ".");
            }
        }

        public static int ApplyAllLoadedTextures(bool force)
        {
            if (!_initialized || Replacements.Count == 0)
            {
                return 0;
            }

            int count = 0;
            Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < textures.Length; i++)
            {
                if (Apply(textures[i], force))
                {
                    count++;
                }
            }
            count += ApplyAllLoadedSpriteComponents();
            return count;
        }

        public static int ApplyAllLoadedTexturesForcedThrottled(float minIntervalSeconds)
        {
            float now = Time.realtimeSinceStartup;
            if (now - _lastForcedScanTime < minIntervalSeconds)
            {
                return 0;
            }

            _lastForcedScanTime = now;
            return ApplyAllLoadedTextures(true);
        }

        public static int ApplyToGameObject(GameObject root)
        {
            if (!_initialized || Replacements.Count == 0 || root == null || !root.scene.IsValid())
            {
                return 0;
            }

            int count = 0;
            SpriteRenderer[] spriteRenderers = root.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < spriteRenderers.Length; i++)
            {
                SpriteRenderer renderer = spriteRenderers[i];
                if (renderer == null)
                {
                    continue;
                }

                Sprite sprite = renderer.sprite;
                Sprite replacement = GetReplacementSprite(sprite);
                if (replacement != null && replacement != sprite)
                {
                    renderer.sprite = replacement;
                    count++;
                }
            }

            Image[] images = root.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image image = images[i];
                if (image == null)
                {
                    continue;
                }

                Sprite sprite = image.sprite;
                Sprite replacement = GetReplacementSprite(sprite);
                if (replacement != null && replacement != sprite)
                {
                    image.sprite = replacement;
                    count++;
                }

                Sprite overrideSprite = image.overrideSprite;
                Sprite overrideReplacement = GetReplacementSprite(overrideSprite);
                if (overrideReplacement != null && overrideReplacement != overrideSprite)
                {
                    image.overrideSprite = overrideReplacement;
                    count++;
                }
            }

            RawImage[] rawImages = root.GetComponentsInChildren<RawImage>(true);
            for (int i = 0; i < rawImages.Length; i++)
            {
                RawImage rawImage = rawImages[i];
                if (rawImage == null)
                {
                    continue;
                }

                Texture texture = rawImage.texture;
                Texture replacement = GetReplacementTexture(texture as Texture2D);
                if (replacement != null && replacement != texture)
                {
                    rawImage.texture = replacement;
                    count++;
                }
            }

            return count;
        }

        public static void ReplaceSprite(ref Sprite sprite)
        {
            Sprite replacement = GetReplacementSprite(sprite);
            if (replacement != null)
            {
                sprite = replacement;
                return;
            }

            if (sprite != null)
            {
                Apply(sprite.texture, true);
            }
        }

        public static void ReplaceTexture(ref Texture texture)
        {
            Texture replacement = GetReplacementTexture(texture as Texture2D);
            if (replacement != null)
            {
                texture = replacement;
                return;
            }

            Apply(texture as Texture2D, true);
        }

        private static void LoadBundleReplacements()
        {
            foreach (TextureReplacement replacement in BundleBridge.EnumerateTextureReplacements())
            {
                string key = NormalizeTextureName(replacement.Name);
                if (!string.IsNullOrEmpty(key))
                {
                    Replacements[key] = replacement;
                }
            }
        }

        private static void LoadReplacementFiles(string texturesDirectory)
        {
            if (!Directory.Exists(texturesDirectory))
            {
                return;
            }

            string[] files = Directory.GetFiles(texturesDirectory, "*.*", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                string extension = Path.GetExtension(files[i]);
                if (!string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    string name = Path.GetFileNameWithoutExtension(files[i]);
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    TextureReplacement replacement = new TextureReplacement();
                    replacement.Name = name;
                    replacement.FilePath = files[i];
                    replacement.Texture = LoadExternalTexture(files[i], name);
                    if (replacement.Texture == null)
                    {
                        continue;
                    }
                    replacement.Source = "external file";
                    Replacements[NormalizeTextureName(name)] = replacement;
                }
                catch (Exception ex)
                {
                    if (Plugin.Log != null)
                    {
                        Plugin.Log.LogWarning("Failed to load translated texture " + files[i] + ": " + ex.Message);
                    }
                }
            }
        }

        private static Texture2D LoadExternalTexture(string file, string name)
        {
            byte[] bytes = File.ReadAllBytes(file);
            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.name = name;

            bool loaded = ImageConversion.LoadImage(texture, bytes, false);
            if (!loaded)
            {
                Object.Destroy(texture);
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogWarning("Unity failed to load translated texture " + file + ".");
                }
                return null;
            }

            texture.name = name;
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.anisoLevel = 1;
            texture.mipMapBias = 0f;
            FixTransparentEdges(texture);
            return texture;
        }

        private static int ApplyAllLoadedSpriteComponents()
        {
            int count = 0;

            SpriteRenderer[] spriteRenderers = Resources.FindObjectsOfTypeAll<SpriteRenderer>();
            for (int i = 0; i < spriteRenderers.Length; i++)
            {
                SpriteRenderer renderer = spriteRenderers[i];
                if (renderer == null || renderer.gameObject == null || !renderer.gameObject.scene.IsValid())
                {
                    continue;
                }

                Sprite sprite = renderer.sprite;
                Sprite replacement = GetReplacementSprite(sprite);
                if (replacement != null && replacement != sprite)
                {
                    renderer.sprite = replacement;
                    count++;
                }
            }

            Image[] images = Resources.FindObjectsOfTypeAll<Image>();
            for (int i = 0; i < images.Length; i++)
            {
                Image image = images[i];
                if (image == null || image.gameObject == null || !image.gameObject.scene.IsValid())
                {
                    continue;
                }

                Sprite sprite = image.sprite;
                Sprite replacement = GetReplacementSprite(sprite);
                if (replacement != null && replacement != sprite)
                {
                    image.sprite = replacement;
                    count++;
                }

                Sprite overrideSprite = image.overrideSprite;
                Sprite overrideReplacement = GetReplacementSprite(overrideSprite);
                if (overrideReplacement != null && overrideReplacement != overrideSprite)
                {
                    image.overrideSprite = overrideReplacement;
                    count++;
                }
            }

            RawImage[] rawImages = Resources.FindObjectsOfTypeAll<RawImage>();
            for (int i = 0; i < rawImages.Length; i++)
            {
                RawImage rawImage = rawImages[i];
                if (rawImage == null || rawImage.gameObject == null || !rawImage.gameObject.scene.IsValid())
                {
                    continue;
                }

                Texture texture = rawImage.texture;
                Texture replacement = GetReplacementTexture(texture as Texture2D);
                if (replacement != null && replacement != texture)
                {
                    rawImage.texture = replacement;
                    count++;
                }
            }

            return count;
        }

        private static Texture GetReplacementTexture(Texture2D texture)
        {
            bool drawingCopied;
            if (ApprovedDrawings.TryApply(texture, out drawingCopied)) return null;
            if (ApprovedScenes.TryApply(texture, out drawingCopied)) return null;
            if (ApprovedEndingTextures.Handles(texture))
            {
                ApprovedEndingTextures.Apply(texture);
                return null; // retain the original Texture identity
            }
            if (texture == null)
            {
                return null;
            }

            TextureReplacement replacement;
            if (!Replacements.TryGetValue(NormalizeTextureName(texture.name), out replacement))
            {
                return null;
            }

            return replacement.Texture != null ? replacement.Texture : null;
        }

        // Steam 1.0.19, sharedassets2 SpriteAtlas 5012 and 5017. Limit standalone
        // images to exact sprite/atlas pairs: e.g. Shelf also names an unrelated outline.
        private static bool IsLocalizedAtlasSprite(Sprite sprite, TextureReplacement candidate)
        {
            if (candidate == null || candidate.Source != "asset bundle" || candidate.Texture == null)
                return false;

            string expectedAtlas;
            switch (sprite.name)
            {
                case "Tutorial Advance Story 1":
                case "Tutorial Filters":
                    expectedAtlas = "sactx-0-2048x2048-DXT5|BC3-Tutorial Menu Images-97e4fb84";
                    break;
                case "Tutorial Advance Story 3":
                case "Tutorial Combine words 3":
                case "Tutorial Combine words 4":
                    expectedAtlas = "sactx-1-2048x2048-DXT5|BC3-Tutorial Menu Images-97e4fb84";
                    break;
                case "Tutorial Advance Story 2":
                    expectedAtlas = "sactx-2-2048x1024-DXT5|BC3-Tutorial Menu Images-97e4fb84";
                    break;
                case "Dunk Abyss Word 0 Dredge":
                case "Dunk Abyss Word 1 Veil":
                case "Dunk Abyss Word 2 Nemesis":
                case "Dunk Abyss Word 3 Covet":
                case "Dunk Abyss Word 4 Relinquishment":
                case "Dunk Abyss Word 5 Transcendence":
                    expectedAtlas = "sactx-0-2048x2048-DXT5|BC3-Dunk Merge Words-d17e4c7d";
                    break;
                default:
                    return false;
            }

            // The localized PNG spans the untrimmed canvas, not the packed textureRect.
            Rect box = sprite.rect;
            return sprite.texture.name == expectedAtlas && box.x == 0f && box.y == 0f &&
                box.width == candidate.Texture.width && box.height == candidate.Texture.height;
        }

        private static Sprite GetReplacementSprite(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null)
            {
                return null;
            }

            bool drawingCopied;
            if (ApprovedDrawings.TryApply(sprite.texture, out drawingCopied)) return null;
            if (ApprovedScenes.TryApply(sprite.texture, out drawingCopied)) return null;
            if (ApprovedEndingTextures.Handles(sprite.texture))
            {
                ApprovedEndingTextures.Apply(sprite.texture);
                return null; // retain the original Sprite, rect, pivot and native animation references
            }

            TextureReplacement replacement;
            // Preserve explicit overlays and direct Texture2D matches before trying atlas entries.
            TextureReplacement named;
            bool bySpriteName = Replacements.TryGetValue(NormalizeTextureName(sprite.name), out named)
                && string.Equals(named.Source, "external file", StringComparison.OrdinalIgnoreCase);
            bool fromAtlas = false;
            if (bySpriteName)
                replacement = named;
            else if (!Replacements.TryGetValue(NormalizeTextureName(sprite.texture.name), out replacement))
            {
                if (!IsLocalizedAtlasSprite(sprite, named))
                    return null;
                replacement = named;
                fromAtlas = true;
            }

            if (replacement.Texture == null || replacement.Texture == sprite.texture)
            {
                return null;
            }

            int cacheKey = sprite.GetInstanceID();
            Sprite cached;
            if (SpriteCache.TryGetValue(cacheKey, out cached) && cached != null)
            {
                return cached;
            }

            Rect rect = sprite.rect;
            if (bySpriteName || rect.width <= 0f || rect.height <= 0f
                || rect.xMax > replacement.Texture.width
                || rect.yMax > replacement.Texture.height)
            {
                rect = new Rect(0f, 0f, replacement.Texture.width, replacement.Texture.height);
            }

            Vector2 pivot = rect.width > 0f && rect.height > 0f
                ? new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height)
                : new Vector2(0.5f, 0.5f);
            Sprite replacementSprite = Sprite.Create(
                replacement.Texture,
                rect,
                pivot,
                sprite.pixelsPerUnit,
                0,
                SpriteMeshType.FullRect,
                sprite.border);
            replacementSprite.name = sprite.name;
            SpriteCache[cacheKey] = replacementSprite;
            if (fromAtlas)
                Plugin.Log?.LogInfo("Localized atlas sprite: " + sprite.name + ".");
            return replacementSprite;
        }

        internal static bool Apply(Texture2D texture, bool force)
        {
            bool drawingCopied;
            if (ApprovedDrawings.TryApply(texture, out drawingCopied)) return drawingCopied;
            if (ApprovedScenes.TryApply(texture, out drawingCopied)) return drawingCopied;
            if (ApprovedEndingTextures.Handles(texture))
                return ApprovedEndingTextures.Apply(texture);
            if (texture == null)
            {
                return false;
            }

            int instanceId = texture.GetInstanceID();
            if ((!force || _textureDeveloperMode) && AppliedTextureIds.Contains(instanceId))
            {
                return false;
            }

            string normalizedName = NormalizeTextureName(texture.name);
            if (string.IsNullOrEmpty(normalizedName))
            {
                return false;
            }

            TextureReplacement replacement;
            if (!Replacements.TryGetValue(normalizedName, out replacement))
            {
                return false;
            }

            try
            {
                string originalName = texture.name;
                FilterMode filterMode = texture.filterMode;
                int anisoLevel = texture.anisoLevel;

                if (replacement.Texture == null)
                {
                    return false;
                }

                if (replacement.Texture == texture)
                {
                    AppliedTextureIds.Add(instanceId);
                    return false;
                }

                if (replacement.Texture.width != texture.width || replacement.Texture.height != texture.height ||
                    replacement.Texture.graphicsFormat != texture.graphicsFormat ||
                    replacement.Texture.mipmapCount != texture.mipmapCount)
                    return false;

                Graphics.CopyTexture(replacement.Texture, texture);
                texture.name = originalName;
                texture.filterMode = filterMode;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = anisoLevel;
                texture.mipMapBias = 0f;
                AppliedTextureIds.Add(instanceId);

                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogInfo("Replaced texture asset: " + originalName + " <- " + replacement.FilePath);
                }
                return true;
            }
            catch (Exception ex)
            {
                AppliedTextureIds.Add(instanceId);
                if (Plugin.Log != null)
                {
                    Plugin.Log.LogWarning("Failed to replace texture " + texture.name + ": " + ex.Message);
                }
                return false;
            }
        }

        private static void FixTransparentEdges(Texture2D texture)
        {
            if (texture == null || !texture.isReadable)
            {
                return;
            }

            try
            {
                Color32[] pixels = texture.GetPixels32();
                int width = texture.width;
                int height = texture.height;
                if (pixels == null || pixels.Length != width * height)
                {
                    return;
                }

                BleedTransparentPixels(pixels, width, height, 8);
                texture.SetPixels32(pixels);
                texture.Apply(true, false);
            }
            catch (Exception ex)
            {
                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogWarning("Texture edge cleanup skipped for " + texture.name + ": " + ex.Message);
                }
            }
        }

        private static void BleedTransparentPixels(Color32[] pixels, int width, int height, int passes)
        {
            if (pixels == null || width <= 0 || height <= 0)
            {
                return;
            }

            Color32[] target = pixels;
            Color32[] next = new Color32[pixels.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                Array.Copy(pixels, next, pixels.Length);
                bool changed = false;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int index = y * width + x;
                        if (pixels[index].a > 0)
                        {
                            continue;
                        }

                        int r = 0;
                        int g = 0;
                        int b = 0;
                        int samples = 0;

                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int ny = y + dy;
                            if (ny < 0 || ny >= height)
                            {
                                continue;
                            }

                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0)
                                {
                                    continue;
                                }

                                int nx = x + dx;
                                if (nx < 0 || nx >= width)
                                {
                                    continue;
                                }

                                Color32 sample = pixels[ny * width + nx];
                                if (sample.a == 0)
                                {
                                    continue;
                                }

                                r += sample.r;
                                g += sample.g;
                                b += sample.b;
                                samples++;
                            }
                        }

                        if (samples > 0)
                        {
                            next[index].r = (byte)(r / samples);
                            next[index].g = (byte)(g / samples);
                            next[index].b = (byte)(b / samples);
                            next[index].a = 0;
                            changed = true;
                        }
                    }
                }

                Color32[] swap = pixels;
                pixels = next;
                next = swap;

                if (!changed)
                {
                    break;
                }
            }

            if (!object.ReferenceEquals(target, pixels))
            {
                Array.Copy(pixels, target, target.Length);
            }
        }

        private static string NormalizeTextureName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            string normalized = name.Trim();
            if (normalized.EndsWith("(Clone)", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(0, normalized.Length - "(Clone)".Length).TrimEnd();
            }

            foreach (string extension in new[] { ".png", ".jpg", ".jpeg" })
                if (normalized.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    return normalized.Substring(0, normalized.Length - extension.Length);

            return normalized;
        }
    }

    internal static class FontBridge
    {
        private static readonly List<Font> UnityFonts = new List<Font>();
        private static readonly List<TMP_FontAsset> TMPFonts = new List<TMP_FontAsset>();
        private static readonly Dictionary<string, Font> UnityFontsByName = new Dictionary<string, Font>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, TMP_FontAsset> TMPFontsByName = new Dictionary<string, TMP_FontAsset>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ReportedUnmappedTMPFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ReportedUnmappedLegacyFonts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> ReportedTMPReplacements = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConditionalWeakTable<TMP_Text, TMP_FontAsset> CreditOriginalFonts =
            new ConditionalWeakTable<TMP_Text, TMP_FontAsset>();
        private static TMP_FontAsset _tmpReplacement;
        private static Font _legacyReplacement;
        private static bool _replaceAllGameFonts;
        private static bool _replaceLegacyWhenCyrillic;
        private static bool _initialized;

        public static void Initialize(string fontsDirectory, bool replaceAllGameFonts, string preferredFontFile, bool replaceLegacyWhenCyrillic)
        {
            _replaceAllGameFonts = replaceAllGameFonts;
            _replaceLegacyWhenCyrillic = replaceLegacyWhenCyrillic;
            if (_initialized)
            {
                return;
            }
            _initialized = true;

            LoadBundledFonts(preferredFontFile);
            LoadExternalFonts(fontsDirectory, preferredFontFile);

            Plugin.Log.LogInfo("Font replacement mode: " + (_replaceAllGameFonts ? "direct replacements by name; scoped Montserrat fallback for Russian credits" : "fallback only") + ".");
        }

        private static void LoadExternalFonts(string fontsDirectory, string preferredFontFile)
        {
            if (!Directory.Exists(fontsDirectory))
            {
                return;
            }

            string[] fontFiles = Directory.GetFiles(fontsDirectory, "*.ttf", SearchOption.TopDirectoryOnly);
            Array.Sort(fontFiles, StringComparer.OrdinalIgnoreCase);

            string preferredFullPath = null;
            if (!string.IsNullOrEmpty(preferredFontFile))
            {
                for (int i = 0; i < fontFiles.Length; i++)
                {
                    if (string.Equals(Path.GetFileName(fontFiles[i]), preferredFontFile, StringComparison.OrdinalIgnoreCase))
                    {
                        preferredFullPath = fontFiles[i];
                        break;
                    }
                }
            }

            if (!string.IsNullOrEmpty(preferredFullPath))
            {
                TryLoadFont(preferredFullPath, Path.GetFileName(preferredFullPath), true, "external");
            }

            for (int i = 0; i < fontFiles.Length; i++)
            {
                if (!string.Equals(fontFiles[i], preferredFullPath, StringComparison.OrdinalIgnoreCase))
                {
                    TryLoadFont(fontFiles[i], Path.GetFileName(fontFiles[i]), false, "external");
                }
            }
        }

        public static void Apply(Component component, string text)
        {
            if (!_initialized || component == null)
            {
                return;
            }

            TMP_Text tmp = component as TMP_Text;
            if (tmp != null)
            {
                ApplyTMP(tmp, text);
                return;
            }

            bool shouldReplaceLegacy = _replaceAllGameFonts || (_replaceLegacyWhenCyrillic && ContainsCyrillic(text));
            if (!shouldReplaceLegacy)
            {
                return;
            }

            UIText uiText = component as UIText;
            if (uiText != null)
            {
                Font replacement = GetUnityReplacement(uiText.font);
                if (replacement != null)
                {
                    uiText.font = replacement;
                }
                else
                {
                    ReportUnmappedLegacyFont(component, uiText.font, text);
                }
                return;
            }

            TextMesh textMesh = component as TextMesh;
            if (textMesh != null)
            {
                Font replacement = GetUnityReplacement(textMesh.font);
                if (replacement != null)
                {
                    textMesh.font = replacement;
                }
                else
                {
                    ReportUnmappedLegacyFont(component, textMesh.font, text);
                }
            }
        }

        private static void LoadBundledFonts(string preferredFontFile)
        {
            foreach (string asset in BundleBridge.FindFiles("fonts/", ".bytes"))
            {
                string fileName = Path.GetFileNameWithoutExtension(asset);
                try
                {
                    string cache = Path.Combine(Paths.BepInExRootPath, "cache", "RTLC.AmINima.RussianTranslation", "Fonts");
                    Directory.CreateDirectory(cache);
                    string path = Path.Combine(cache, fileName);
                    File.WriteAllBytes(path, BundleBridge.GetFile(asset).bytes);
                    TryLoadFont(path, fileName, string.Equals(fileName, preferredFontFile, StringComparison.OrdinalIgnoreCase), "bundle");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("Failed to load bundled font " + fileName + ": " + ex.Message);
                }
            }
        }

        private static void TryLoadFont(string file, string displayFileName, bool preferred, string source)
        {
            try
            {
                Font font = new Font(file);
                if (font == null)
                {
                    return;
                }

                UnityFonts.Add(font);
                RegisterUnityFontName(displayFileName, font);
                if (_legacyReplacement == null || preferred)
                {
                    _legacyReplacement = font;
                }

                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(
                    font,
                    90,
                    9,
                    GlyphRenderMode.SDFAA,
                    2048,
                    2048,
                    AtlasPopulationMode.Dynamic,
                    true);
                asset.name = Path.GetFileNameWithoutExtension(displayFileName) + " TMP Cyrillic Replacement";
                asset.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                asset.isMultiAtlasTexturesEnabled = true;
                TMPFonts.Add(asset);
                RegisterTMPFontName(displayFileName, asset);

                if (_tmpReplacement == null || preferred)
                {
                    _tmpReplacement = asset;
                }

                Plugin.Log.LogInfo("Loaded Cyrillic font: " + displayFileName + " [" + source + "]" + (preferred ? " (preferred)" : ""));
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Failed to load font " + displayFileName + " from " + source + ": " + ex.Message);
            }
        }

        private static void ApplyTMP(TMP_Text text, string displayText)
        {
            if (_tmpReplacement == null || text == null)
            {
                return;
            }

            TMP_FontAsset font = text.font;
            TMP_FontAsset replacement = GetTMPReplacement(font);
            if (_replaceAllGameFonts)
            {
                if (TryApplyCreditFont(text, font, replacement, displayText))
                    return;
                if (replacement == null)
                {
                    ReportUnmappedTMPFont(text, font);
                    return;
                }
                if (font != replacement)
                {
                    ReportTMPReplacement(font, replacement);
                    text.font = replacement;
                }
                return;
            }

            if (font == null)
            {
                if (replacement != null)
                {
                    text.font = replacement;
                }
                return;
            }

        }

        // Credit labels reuse a Latin-only Medium atlas. Use the incoming string
        // (setter prefixes run before text.text changes), not a global font alias.
        private static bool TryApplyCreditFont(TMP_Text text, TMP_FontAsset font, TMP_FontAsset replacement, string value)
        {
            TMP_FontAsset regular;
            if (font == null || !TMPFontsByName.TryGetValue("MontserratRegular", out regular) || regular == null)
                return false;

            TMP_FontAsset original;
            if (CreditOriginalFonts.TryGetValue(text, out original))
            {
                if (original != null && font == regular)
                {
                    if (!ContainsCyrillic(value))
                    {
                        CreditOriginalFonts.Remove(text);
                        text.font = original;
                    }
                    return true;
                }
                CreditOriginalFonts.Remove(text); // The game changed the font itself.
            }

            if (replacement != null || font.name != "Montserrat-Medium SDF" ||
                text.name != "Text Names" || !ContainsCyrillic(value))
                return false;
            Transform row = text.transform.parent;
            if (row == null || !row.name.StartsWith("Credit Section Role & Name", StringComparison.Ordinal) ||
                row.parent == null || row.parent.name != "Credit Container Layout Group" ||
                row.parent.parent == null || row.parent.parent.name != "Credit Canvas")
                return false;

            CreditOriginalFonts.Add(text, font);
            text.font = regular;
            if (ReportedTMPReplacements.Add("RTLC:MontserratMediumCredits") && Plugin.Log != null)
                Plugin.Log.LogInfo("Russian credits: using Montserrat Regular for Cyrillic Text Names.");
            return true;
        }

        private static void ReportUnmappedTMPFont(TMP_Text text, TMP_FontAsset font)
        {
            if (text == null || font == null || !ContainsCyrillic(text.text))
                return;

            string sourceName = font.sourceFontFile == null ? "<none>" : font.sourceFontFile.name;
            string reportKey = font.name + "|" + sourceName;
            if (!ReportedUnmappedTMPFonts.Add(reportKey))
                return;

            Plugin.Log.LogWarning("No supplied same-face TMP replacement matched font [" + font.name +
                "], source [" + sourceName + "]; Cyrillic text may show missing glyphs. Component: " + text.name + ".");
        }

        private static void ReportUnmappedLegacyFont(Component component, Font font, string value)
        {
            if (component == null || font == null || !ContainsCyrillic(value))
                return;

            string reportKey = font.name;
            if (!ReportedUnmappedLegacyFonts.Add(reportKey))
                return;

            Plugin.Log.LogWarning("No supplied same-face legacy replacement matched font [" + font.name +
                "]; Cyrillic text may show missing glyphs. Component: " + component.name + ".");
        }

        private static Font GetUnityReplacement(Font original)
        {
            Font byName = null;
            if (original != null && TryFindUnityFontByName(original.name, out byName))
            {
                return byName;
            }
            return null;
        }

        private static TMP_FontAsset GetTMPReplacement(TMP_FontAsset original)
        {
            TMP_FontAsset byName = null;
            if (original != null)
            {
                if (TryFindTMPFontByName(original.name, out byName))
                {
                    return byName;
                }
                if (original.sourceFontFile != null && TryFindTMPFontByName(original.sourceFontFile.name, out byName))
                {
                    return byName;
                }
            }
            return null;
        }

        private static bool TryFindUnityFontByName(string originalName, out Font font)
        {
            font = null;
            if (string.IsNullOrEmpty(originalName))
            {
                return false;
            }

            string normalizedOriginal = NormalizeFontIdentifier(originalName);
            int bestMatchLength = 0;
            foreach (KeyValuePair<string, Font> pair in UnityFontsByName)
            {
                string normalizedKey = NormalizeFontIdentifier(pair.Key);
                if (normalizedKey.Length > bestMatchLength && normalizedOriginal.IndexOf(normalizedKey, StringComparison.Ordinal) >= 0)
                {
                    font = pair.Value;
                    bestMatchLength = normalizedKey.Length;
                }
            }
            return font != null;
        }

        private static bool TryFindTMPFontByName(string originalName, out TMP_FontAsset font)
        {
            font = null;
            if (string.IsNullOrEmpty(originalName))
            {
                return false;
            }

            string normalizedOriginal = NormalizeFontIdentifier(originalName);
            int bestMatchLength = 0;
            foreach (KeyValuePair<string, TMP_FontAsset> pair in TMPFontsByName)
            {
                string normalizedKey = NormalizeFontIdentifier(pair.Key);
                if (normalizedKey.Length > bestMatchLength && normalizedOriginal.IndexOf(normalizedKey, StringComparison.Ordinal) >= 0)
                {
                    font = pair.Value;
                    bestMatchLength = normalizedKey.Length;
                }
            }
            return font != null;
        }

        private static string NormalizeFontIdentifier(string value)
        {
            return string.IsNullOrEmpty(value) ? string.Empty : Regex.Replace(value, @"[^A-Za-z0-9]", string.Empty).ToLowerInvariant();
        }

        private static void RegisterUnityFontName(string file, Font font)
        {
            string key = Path.GetFileNameWithoutExtension(file);
            if (!string.IsNullOrEmpty(key))
            {
                UnityFontsByName[key] = font;
            }
            if (font != null && !string.IsNullOrEmpty(font.name))
            {
                UnityFontsByName[font.name] = font;
            }
            RegisterFontAliases(key, font, null);
        }

        private static void RegisterTMPFontName(string file, TMP_FontAsset font)
        {
            string key = Path.GetFileNameWithoutExtension(file);
            if (!string.IsNullOrEmpty(key))
            {
                TMPFontsByName[key] = font;
            }
            if (font != null && !string.IsNullOrEmpty(font.name))
            {
                TMPFontsByName[font.name] = font;
            }
            RegisterFontAliases(key, null, font);
        }

        private static void RegisterFontAliases(string fileKey, Font unityFont, TMP_FontAsset tmpFont)
        {
            if (string.IsNullOrEmpty(fileKey))
                return;

            string[] aliases = null;
            if (fileKey.StartsWith("MontserratBold-", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "MontserratBold", "Montserrat Bold", "Montserrat-Bold" };
            else if (fileKey.StartsWith("MontserratRegular-", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "MontserratRegular", "Montserrat Regular", "Montserrat-Regular" };
            else if (string.Equals(fileKey, "DMSerifDisplay-Regular", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "DMSerifDisplay", "DM Serif Display", "DM Serif Display Regular" };
            else if (string.Equals(fileKey, "Nima", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "Shantell Sans", "ShantellSans" };
            else if (string.Equals(fileKey, "orange kid", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "Press Start 2P", "PressStart2P" };
            else if (string.Equals(fileKey, "SimSun", StringComparison.OrdinalIgnoreCase))
                aliases = new[] { "Source Serif 4 Light", "SourceSerif4-Light" };

            if (aliases == null)
                return;

            for (int i = 0; i < aliases.Length; i++)
            {
                if (unityFont != null)
                    UnityFontsByName[aliases[i]] = unityFont;
                if (tmpFont != null)
                    TMPFontsByName[aliases[i]] = tmpFont;
            }
        }

        internal static TMP_FontAsset GetDirectTMPReplacement(TMP_FontAsset original)
        {
            if (!_initialized || !_replaceAllGameFonts || original == null)
                return null;

            TMP_FontAsset replacement = GetTMPReplacement(original);
            if (replacement != null && replacement != original)
                ReportTMPReplacement(original, replacement);
            return replacement;
        }

        private static void ReportTMPReplacement(TMP_FontAsset original, TMP_FontAsset replacement)
        {
            string key = (original == null ? "<null>" : original.name) + "=>" + replacement.name;
            if (ReportedTMPReplacements.Add(key) && Plugin.Log != null)
                Plugin.Log.LogInfo("Applied direct same-face TMP replacement [" + original.name + "] -> [" + replacement.name + "].");
        }

        private static void TryRegisterTMPFallback(TMP_FontAsset asset)
        {
            try
            {
                List<TMP_FontAsset> fallbacks = TMP_Settings.fallbackFontAssets;
                if (fallbacks != null && !fallbacks.Contains(asset))
                {
                    fallbacks.Add(asset);
                }
            }
            catch
            {
            }
        }

        private static bool ContainsCyrillic(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= '\u0400' && c <= '\u052F') || c == '\u2116')
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal static class TMPPatches
    {
        public static void TextSetterPrefix(TMP_Text __instance, ref string value)
        {
            RuntimeText.TranslateTMPPrefix(__instance, ref value);
        }

        public static void FontSetterPrefix(ref TMP_FontAsset value)
        {
            TMP_FontAsset replacement = FontBridge.GetDirectTMPReplacement(value);
            if (replacement != null)
                value = replacement;
        }

        public static void SetTextPrefix(TMP_Text __instance, ref string sourceText)
        {
            RuntimeText.TranslateTMPPrefix(__instance, ref sourceText);
        }

        public static void OnEnablePostfix(TMP_Text __instance)
        {
            RuntimeText.ApplyToComponent(__instance);
        }

        public static void TMPInputTextSetterPrefix(TMP_InputField __instance, ref string value)
        {
            RuntimeText.TranslateStringOnly(ref value);
        }

        public static void TMPInputSetTextPrefix(TMP_InputField __instance, ref string value)
        {
            RuntimeText.TranslateStringOnly(ref value);
        }

        public static void TMPInputSetTextWithoutNotifyPrefix(TMP_InputField __instance, ref string input)
        {
            RuntimeText.TranslateStringOnly(ref input);
        }

        public static void TMPInputOnEnablePostfix(TMP_InputField __instance)
        {
            if (__instance != null && __instance.textComponent != null)
            {
                RuntimeText.ApplyToComponent(__instance.textComponent);
            }
        }
    }

    internal static class UnityTextPatches
    {
        public static void UITextSetterPrefix(UIText __instance, ref string value)
        {
            RuntimeText.TranslateUITextPrefix(__instance, ref value);
        }

        public static void UITextOnEnablePostfix(UIText __instance)
        {
            RuntimeText.ApplyToComponent(__instance);
        }

        public static void TextMeshSetterPrefix(TextMesh __instance, ref string value)
        {
            RuntimeText.TranslateTextMeshPrefix(__instance, ref value);
        }
    }

    internal static class CommonStringPatches
    {
        public static void TextPrefix(ref string text)
        {
            RuntimeText.TranslateStringOnly(ref text);
        }

        public static void ValuePrefix(ref string value)
        {
            RuntimeText.TranslateStringOnly(ref value);
        }

        public static void QuestionPrefix(ref string question)
        {
            RuntimeText.TranslateStringOnly(ref question);
        }

        public static void StringResultPostfix(ref string __result)
        {
            RuntimeText.TranslateStringOnly(ref __result);
        }

        public static void CaptureArgsPrefix(object[] __args)
        {
            RuntimeText.CaptureArgs(__args);
        }
    }

    internal static class WordBankPatches
    {
        public static void SearchPredicatePostfix(object __instance, object conceptWord, ref bool __result)
        {
            if (__result || __instance == null || conceptWord == null)
            {
                return;
            }

            try
            {
                FieldInfo searchField = AccessTools.Field(__instance.GetType(), "search");
                FieldInfo wordField = AccessTools.Field(conceptWord.GetType(), "word");
                if (searchField == null || wordField == null)
                {
                    return;
                }

                string search = searchField.GetValue(__instance) as string;
                string word = wordField.GetValue(conceptWord) as string;
                if (TranslationStore.MatchesSearchText(word, search))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogWarning("WordBank search patch failed: " + ex.Message);
                }
            }
        }
    }

    internal static class SafeLockPatches
    {
        public static void GetLetterPostfix(object __instance, int n, ref string __result)
        {
            if (__instance == null || string.IsNullOrEmpty(__result) || Plugin.Instance == null)
            {
                return;
            }

            // Only the displayed letter changes; GetSelected still returns
            // the original English character used by LockController.
            string localized = TranslateLockLetter(__result[0]);
            if (!string.IsNullOrEmpty(localized))
            {
                __result = localized;
            }
        }

        private static string TranslateLockLetter(char letter)
        {
            char upper = char.ToUpperInvariant(letter);

            switch (upper)
            {
                case 'A':
                    return "А";
                case 'B':
                    return "Б";
                case 'C':
                    return "С";
                case 'D':
                    return "Д";
                case 'E':
                    return "Е";
                case 'F':
                    return "Ф";
                case 'H':
                    return "Х";
                case 'I':
                    return "И";
                case 'K':
                    return "К";
                case 'L':
                    return "Л";
                case 'M':
                    return "М";
                case 'N':
                    return "Н";
                case 'O':
                    return "О";
                case 'P':
                    return "П";
                case 'R':
                    return "Р";
                case 'S':
                    return "С";
                case 'T':
                    return "Т";
                case 'V':
                    return "В";
                case 'W':
                    return "У";
                default:
                    return letter.ToString();
            }
        }
    }

    internal static class InkHistoryPatches
    {
        public static void CleanTextPostfix(ref string __result)
        {
            if (string.IsNullOrEmpty(__result))
                return;
            string translated = TranslationStore.TranslateChoiceString(__result);
            if (translated != null)
                __result = TranslationStore.CleanHistoryText(translated);
        }
    }

    internal static class InkPatches
    {
        public static void ContinuePostfix(ref string __result)
        {
            if (!string.IsNullOrEmpty(__result))
            {
                TranslationStore.CaptureOnly(__result);
                if (BasicInkPatches.ShouldTraceInkText(__result))
                {
                    Plugin.Log.LogInfo("InkDiag Continue result=\"" + BasicInkPatches.ShortTraceText(__result) + "\"");
                }
            }
        }

        public static void CurrentChoicesPostfix(object __result)
        {
            if (Plugin.Instance == null)
            {
                return;
            }

            IEnumerable enumerable = __result as IEnumerable;
            if (enumerable == null)
            {
                return;
            }

            foreach (object choice in enumerable)
            {
                TranslateInkChoice(choice);
            }
        }

        private static void TranslateInkChoice(object choice)
        {
            if (choice == null)
            {
                return;
            }

            MemberInfo member = FindMutableStringMember(choice.GetType(), "text");
            if (member == null)
            {
                return;
            }

            string value = ReadStringMember(member, choice);
            string translated = TranslationStore.TranslateChoiceString(value);
            if (!string.IsNullOrEmpty(translated) && !string.Equals(translated, value, StringComparison.Ordinal))
            {
                WriteStringMember(member, choice, translated);
            }
        }

        private static MemberInfo FindMutableStringMember(Type type, string name)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property != null && property.PropertyType == typeof(string) && property.CanRead && property.CanWrite)
            {
                return property;
            }

            FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null && field.FieldType == typeof(string))
            {
                return field;
            }

            return null;
        }

        private static string ReadStringMember(MemberInfo member, object instance)
        {
            PropertyInfo property = member as PropertyInfo;
            if (property != null)
            {
                return (string)property.GetValue(instance, null);
            }

            return (string)((FieldInfo)member).GetValue(instance);
        }

        private static void WriteStringMember(MemberInfo member, object instance, string value)
        {
            PropertyInfo property = member as PropertyInfo;
            if (property != null)
            {
                property.SetValue(instance, value, null);
                return;
            }

            ((FieldInfo)member).SetValue(instance, value);
        }

        public static void CurrentTagsPostfix(ref List<string> __result)
        {
            if (__result == null)
            {
                return;
            }

            for (int i = 0; i < __result.Count; i++)
            {
                TranslationStore.CaptureOnly(__result[i]);
            }
        }
    }

    internal static class BasicInkPatches
    {
        public static bool CreateContentViewPrefix(object __instance, ref string text)
        {
            if (__instance == null || Plugin.Instance == null)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(text))
            {
                TranslationStore.CaptureOnly(text);
            }

            try
            {
                CreateContentView(__instance, text);
                return false;
            }
            catch (Exception ex)
            {
                if (Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogWarning("Safe CreateContentView failed, using original game method: " + ex.Message);
                }
                return true;
            }
        }

        private static void CreateContentView(object instance, string source)
        {
            string speaker;
            string sourceBody;
            bool hasSpeaker = TranslationStore.TrySplitSpeakerLine(source, out speaker, out sourceBody);

            TranslationEntry entry = null;
            string finalText;
            string reloadSource = source;

            if (hasSpeaker)
            {
                ShowName(instance, speaker);
                finalText = BuildDialogueBody(source, speaker, sourceBody, out entry);
                reloadSource = AddVoiceTagIfNeeded(speaker, sourceBody);
            }
            else
            {
                HideName(instance);

                string translated;
                if (TranslationStore.TryTranslate(source, out translated, out entry))
                {
                    finalText = translated;
                }
                else
                {
                    finalText = source;
                }
            }

            bool innerThought = ConsumeInnerThought(instance);
            TMP_Text prefab = innerThought
                ? GetField<TMP_Text>(instance, "textThought")
                : GetField<TMP_Text>(instance, "textPrefab");
            if (prefab == null)
            {
                throw new InvalidOperationException("Text prefab is missing.");
            }

            TraceContentView(source, finalText, hasSpeaker, entry, innerThought);

            TMP_Text storyText = Object.Instantiate(prefab);
            SetField(instance, "storyText", storyText);
            using (RuntimeText.SuppressTranslation())
            {
                storyText.text = finalText;
            }
            RuntimeText.RememberOriginal(storyText, reloadSource);

            GameObject textContainer = GetField<GameObject>(instance, "textContainer");
            if (textContainer != null)
            {
                storyText.transform.SetParent(textContainer.transform, false);
            }
            storyText.transform.SetSiblingIndex(0);

            RuntimeText.ApplyEntryFormatting(storyText, entry, finalText);
        }

        internal static bool ShouldTraceInkText(string text)
        {
            if (Plugin.Instance == null || !Plugin.Instance.TextDeveloperMode.Value || string.IsNullOrEmpty(text))
            {
                return false;
            }

            string normalized = text.Trim();
            return string.Equals(normalized, "...", StringComparison.Ordinal)
                || normalized.IndexOf("How am I supposed to pass", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("I suppose It's only fair", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("Choose your next words carefully", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("What do you want to know", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static string ShortTraceText(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }

            text = text.Replace("\r", "\\r").Replace("\n", "\\n");
            return text.Length > 180 ? text.Substring(0, 180) + "..." : text;
        }

        private static void TraceContentView(string source, string finalText, bool hasSpeaker, TranslationEntry entry, bool innerThought)
        {
            if (!ShouldTraceInkText(source))
            {
                return;
            }

            string entrySource = entry == null ? string.Empty : ShortTraceText(entry.Source);
            string forcedVoice = entry == null ? string.Empty : entry.ForcedVoiceTag;
            Plugin.Log.LogInfo("InkDiag CreateContentView source=\"" + ShortTraceText(source)
                + "\" final=\"" + ShortTraceText(finalText)
                + "\" hasSpeaker=" + hasSpeaker
                + " innerThought=" + innerThought
                + " entrySource=\"" + entrySource
                + "\" forcedVoice=\"" + forcedVoice + "\"");
        }

        private static string BuildDialogueBody(string source, string speaker, string sourceBody, out TranslationEntry entry)
        {
            entry = null;
            string body = sourceBody;

            string translatedFull;
            TranslationEntry fullEntry;
            if (TranslationStore.TryTranslate(source, out translatedFull, out fullEntry))
            {
                entry = fullEntry;

                string translatedSpeaker;
                string translatedBody;
                if (TranslationStore.TrySplitSpeakerLine(translatedFull, out translatedSpeaker, out translatedBody))
                {
                    body = translatedBody;
                }
                else
                {
                    body = translatedFull;
                }
            }
            else
            {
                string translatedBodyOnly;
                TranslationEntry bodyEntry;
                if (TranslationStore.TryTranslate(sourceBody, out translatedBodyOnly, out bodyEntry))
                {
                    entry = bodyEntry;
                    body = translatedBodyOnly;
                }
            }

            return AddVoiceTagIfNeeded(speaker, body);
        }

        private static string AddVoiceTagIfNeeded(string speaker, string body)
        {
            body = body == null ? string.Empty : body.TrimStart();
            string voice = TranslationStore.GetVoiceTagForSpeaker(speaker);
            if (string.IsNullOrEmpty(voice))
            {
                return body;
            }

            if (StartsWithVoiceTag(body))
            {
                return TranslationStore.ForceLeadingVoiceTag(body, voice);
            }

            return body.Length == 0 ? voice : voice + " " + body;
        }

        private static bool StartsWithVoiceTag(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            if (text.StartsWith("<noparse></noparse>", StringComparison.Ordinal))
            {
                text = text.Substring("<noparse></noparse>".Length).TrimStart();
            }

            return Regex.IsMatch(text, @"^\{voice\s+[^}]*\}", RegexOptions.IgnoreCase);
        }

        private static void ShowName(object instance, string speaker)
        {
            GameObject nameContainer = GetField<GameObject>(instance, "nameContainer");
            if (nameContainer != null)
            {
                nameContainer.SetActive(true);
            }

            TMP_Text nameText = GetField<TMP_Text>(instance, "nameText");
            if (nameText != null)
            {
                nameText.text = TranslationStore.TranslateSpeakerName(speaker);
                NamePlatePatches.ApplyNamePlateLayout(nameText);
            }
        }

        private static void HideName(object instance)
        {
            GameObject nameContainer = GetField<GameObject>(instance, "nameContainer");
            if (nameContainer != null)
            {
                nameContainer.SetActive(false);
            }
        }

        private static bool ConsumeInnerThought(object instance)
        {
            object story = GetField<object>(instance, "story");
            if (story == null)
            {
                return false;
            }

            PropertyInfo variablesProperty = AccessTools.Property(story.GetType(), "variablesState");
            object variables = variablesProperty != null ? variablesProperty.GetValue(story, null) : null;
            if (variables == null)
            {
                return false;
            }

            MethodInfo getter = AccessTools.Method(variables.GetType(), "get_Item", new Type[] { typeof(string) });
            MethodInfo setter = AccessTools.Method(variables.GetType(), "set_Item", new Type[] { typeof(string), typeof(object) });
            if (getter == null || setter == null)
            {
                return false;
            }

            object value = getter.Invoke(variables, new object[] { "innerThought" });
            if (!(value is bool) || !(bool)value)
            {
                return false;
            }

            setter.Invoke(variables, new object[] { "innerThought", false });
            return true;
        }

        private static T GetField<T>(object instance, string fieldName) where T : class
        {
            FieldInfo field = AccessTools.Field(instance.GetType(), fieldName);
            return field == null ? null : field.GetValue(instance) as T;
        }

        private static void SetField(object instance, string fieldName, object value)
        {
            FieldInfo field = AccessTools.Field(instance.GetType(), fieldName);
            if (field != null)
            {
                field.SetValue(instance, value);
            }
        }
    }

    internal static class NamePlatePatches
    {
        public static void CreateContentViewPostfix(object __instance)
        {
            if (__instance == null)
            {
                return;
            }

            try
            {
                FieldInfo field = AccessTools.Field(__instance.GetType(), "nameText");
                if (field == null)
                {
                    return;
                }

                TMP_Text nameText = field.GetValue(__instance) as TMP_Text;
                TranslateNamePlateText(nameText);
                ApplyNamePlateLayout(nameText);
            }
            catch (Exception ex)
            {
                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogWarning("Nameplate layout patch failed: " + ex.Message);
                }
            }
        }

        private static void TranslateNamePlateText(TMP_Text nameText)
        {
            if (nameText == null || string.IsNullOrEmpty(nameText.text))
            {
                return;
            }

            string translated = TranslationStore.TranslateSpeakerName(nameText.text);
            if (string.Equals(nameText.text, translated, StringComparison.Ordinal))
            {
                return;
            }

            using (RuntimeText.SuppressTranslation())
            {
                nameText.text = translated;
            }
        }

        internal static void ApplyNamePlateLayout(TMP_Text nameText)
        {
            if (nameText == null)
            {
                return;
            }

            nameText.enableWordWrapping = false;
            nameText.overflowMode = TextOverflowModes.Overflow;
            nameText.ForceMeshUpdate(false, false);
        }
    }

    internal static class PixelDialoguePatches
    {
        public static void StartSubtitlePrefix(object subtitle)
        {
            TranslateSubtitle(subtitle);
        }

        public static void SetSubtitlePrefix(object subtitle)
        {
            TranslateSubtitle(subtitle);
        }

        public static void StartResponsesPrefix(object subtitle, object[] responses)
        {
            TranslateSubtitle(subtitle);
            TranslateResponses(responses);
        }

        public static void SetResponseButtonsPrefix(object[] responses)
        {
            TranslateResponses(responses);
        }

        public static void ShowResponsesPrefix(object subtitle, object[] responses)
        {
            TranslateSubtitle(subtitle);
            TranslateResponses(responses);
        }

        public static void TranslateSubtitle(object subtitle)
        {
            if (subtitle == null)
            {
                return;
            }

            FieldInfo formattedField = FindField(subtitle.GetType(), "formattedText");
            object formatted = formattedField != null ? formattedField.GetValue(subtitle) : null;
            if (formatted != null)
            {
                TranslateObjectTextProperty(formatted, "text");
            }
            TranslateObjectTextProperty(subtitle, "responseMenuSequence");
        }

        public static void TranslateResponses(object[] responses)
        {
            if (responses == null)
            {
                return;
            }

            for (int i = 0; i < responses.Length; i++)
            {
                object response = responses[i];
                if (response == null)
                {
                    continue;
                }
                TranslateObjectTextProperty(response, "formattedText");
                TranslateObjectTextProperty(response, "text");
            }
        }

        public static void TranslateObjectTextProperty(object obj, string name)
        {
            if (obj == null)
            {
                return;
            }

            Type type = obj.GetType();
            PropertyInfo property = FindProperty(type, name);
            if (property != null)
            {
                if (property.PropertyType == typeof(string) && property.CanRead && property.CanWrite)
                {
                    string value = (string)property.GetValue(obj, null);
                    RuntimeText.TranslateStringOnly(ref value);
                    property.SetValue(obj, value, null);
                    return;
                }
                object nested = property.CanRead ? property.GetValue(obj, null) : null;
                if (nested != null)
                {
                    TranslateObjectTextProperty(nested, "text");
                }
                return;
            }

            FieldInfo field = FindField(type, name);
            if (field == null)
            {
                return;
            }
            if (field.FieldType == typeof(string))
            {
                string value = (string)field.GetValue(obj);
                RuntimeText.TranslateStringOnly(ref value);
                field.SetValue(obj, value);
                return;
            }

            object nestedField = field.GetValue(obj);
            if (nestedField != null)
            {
                TranslateObjectTextProperty(nestedField, "text");
            }
        }

        private static PropertyInfo FindProperty(Type type, string name)
        {
            while (type != null)
            {
                PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null)
                {
                    return property;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    return field;
                }

                type = type.BaseType;
            }

            return null;
        }
    }

    internal static class LastSavePatches
    {
        private static readonly Regex AgoPattern = new Regex(@"^(\d+) (mins|hours|days) ago$", RegexOptions.CultureInvariant);

        // LastSaveUIDisplay composes "Last save: <n> mins ago" at runtime, so the
        // string never matches the translation store by itself.
        public static void OnEnablePostfix(object __instance)
        {
            if (__instance == null || Plugin.Instance == null)
            {
                return;
            }

            FieldInfo field = AccessTools.Field(__instance.GetType(), "_displayText");
            TMP_Text text = field == null ? null : field.GetValue(__instance) as TMP_Text;
            if (text == null)
            {
                return;
            }

            string value = text.text;
            string translated = Translate(value);
            if (!string.IsNullOrEmpty(translated) && !string.Equals(translated, value, StringComparison.Ordinal))
            {
                text.text = translated;
            }
        }

        private static string Translate(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            int separator = value.IndexOf(": ", StringComparison.Ordinal);
            if (separator <= 0)
            {
                return null;
            }

            string prefix = value.Substring(0, separator);
            string rest = value.Substring(separator + 2);

            TranslationEntry entry;
            if (!TranslationStore.TryLookupForPatch(prefix, out entry))
            {
                return null;
            }
            string prefixRu = entry.Translation;

            Match match = AgoPattern.Match(rest);
            if (match.Success)
            {
                string unit = match.Groups[2].Value;
                string unitRu = unit == "mins" ? "мин." : (unit == "hours" ? "ч." : "дн.");
                return prefixRu + ": " + match.Groups[1].Value + " " + unitRu + " назад";
            }

            if (TranslationStore.TryLookupForPatch(rest, out entry))
            {
                return prefixRu + ": " + entry.Translation;
            }

            return null;
        }
    }

    internal static class ChoiceLayoutPatches
    {
        // Russian choice lines are longer than the English originals; let TMP
        // shrink the font to fit the button instead of spilling out of it.
        public static void CreateChoiceViewPostfix(Button __result)
        {
            if (__result == null)
            {
                return;
            }

            TMP_Text text = __result.GetComponentInChildren<TMP_Text>();
            if (text == null)
            {
                return;
            }

            try
            {
                FontBridge.Apply(text, text.text);
                if (!text.enableAutoSizing)
                {
                    float original = text.fontSize;
                    text.enableAutoSizing = true;
                    text.fontSizeMin = Mathf.Max(10f, original * 0.55f);
                    text.fontSizeMax = original;
                }
                text.ForceMeshUpdate(false, false);
            }
            catch (Exception ex)
            {
                if (Plugin.Instance != null && Plugin.Instance.TextDeveloperMode.Value)
                {
                    Plugin.Log.LogWarning("Choice layout fix failed: " + ex.Message);
                }
            }
        }

        public static void RefreshChoicesPostfix(object __instance)
        {
            if (__instance == null)
                return;

            FieldInfo field = AccessTools.Field(__instance.GetType(), "choicesContainer");
            GameObject container = field == null ? null : field.GetValue(__instance) as GameObject;
            if (container == null)
                return;

            for (int i = 0; i < container.transform.childCount; i++)
            {
                Button button = container.transform.GetChild(i).GetComponent<Button>();
                if (button != null)
                    CreateChoiceViewPostfix(button);
            }
        }

        internal static void RefreshChoiceForComponent(Component component)
        {
            if (component == null)
                return;

            Button button = component.GetComponentInParent<Button>();
            if (button == null)
                return;

            for (Transform parent = button.transform.parent; parent != null; parent = parent.parent)
            {
                if (parent.name.IndexOf("Choices Container", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    CreateChoiceViewPostfix(button);
                    return;
                }
            }
        }
    }

    internal static class RefreshPostfixes
    {
        public static void ComponentPostfix(Component __instance)
        {
            if (__instance != null)
            {
                RuntimeText.ApplyToComponent(__instance);
                RuntimeText.ApplyToGameObject(__instance.gameObject);
                ChoiceLayoutPatches.RefreshChoiceForComponent(__instance);
            }
        }

        public static void ObjectPostfix(object __instance)
        {
            if (ShouldSkipObjectPostfix(__instance))
            {
                return;
            }

            Component component = __instance as Component;
            if (component != null)
            {
                RuntimeText.ApplyToComponent(component);
                RuntimeText.ApplyToGameObject(component.gameObject);
            }
        }

        private static bool ShouldSkipObjectPostfix(object instance)
        {
            if (instance == null)
            {
                return true;
            }

            string typeName = instance.GetType().Name;
            return string.Equals(typeName, "BasicInkExample", StringComparison.Ordinal)
                || string.Equals(typeName, "Concept", StringComparison.Ordinal);
        }

        public static void GameObjectSetActivePostfix(GameObject __instance, bool value)
        {
            if (value && Plugin.Instance != null)
            {
                TextureBridge.ApplyToGameObject(__instance);
                VideoBridge.ApplyToGameObject(__instance);
                RuntimeText.ApplyToGameObject(__instance);
                Plugin.Instance.RefreshDreamNote(__instance.transform);
            }
        }
    }

    internal static class DefaultFiles
    {
        public const string TranslationsTemplate =
@"# RTLC Am I Nima Russian Translation
# Format: original=translation
# Optional font size per entry:
# original=translation || size=28
# original=translation || size=85%
# Escape line breaks as \n and literal equals as \=.

Settings=Настройки
SETTINGS=НАСТРОЙКИ
<noparse></noparse>SETTINGS=НАСТРОЙКИ
Options=Настройки
BEGIN DEMO=НАЧАТЬ ДЕМО
<noparse></noparse>BEGIN DEMO=НАЧАТЬ ДЕМО
Start=Начать
Click to Start=Нажмите, чтобы начать
New Game=Новая игра
Continue=Продолжить
Back=Назад
Exit=Выход
Quit=Выйти
QUIT=ВЫХОД
<noparse></noparse>QUIT=ВЫХОД
Yes=Да
No=Нет
On=Вкл.
Off=Выкл.
Audio=Звук
Video=Видео
Visuals=Изображение
Effects=Эффекты
Effects\n=Эффекты\n
Controls=Управление
Resolution=Разрешение
Fullscreen=Полный экран
Full screen=Полный экран
Screen Mode=Режим экрана
Window Full screen=Оконный полный экран
Windowed=В окне
Window=Окно
Text Speed=Скорость текста
Slow=Медленно
Medium=Средне
Fast=Быстро
Instant=Мгновенно
Music=Музыка
Master=Общая
Master Volume=Общая громкость
Sound=Звук
Volume=Громкость
Language=Язык
Apply=Применить
Cancel=Отмена
VSYNC=Вертикальная синхронизация
FPS=FPS
DEFAULT=ПО УМОЛЧАНИЮ
Option A=Вариант A
X=X
";
    }
}
