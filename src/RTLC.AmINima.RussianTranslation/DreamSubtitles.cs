using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Video;

namespace RTLC.AmINima.RussianTranslation
{
    internal static class DreamSubtitles
    {
        private sealed class Cue
        {
            internal double Start;
            internal double End;
            internal string Text;
        }

        private static readonly Dictionary<string, List<Cue>> Cues =
            new Dictionary<string, List<Cue>>(StringComparer.Ordinal);
        private static readonly List<VideoPlayer> Players = new List<VideoPlayer>();
        private static GUIStyle _style;

        internal static void Load(string pluginDirectory)
        {
            string path = Path.Combine(pluginDirectory, "DreamSubtitles.ru.tsv");

            try
            {
                foreach (string line in BundleBridge.ReadLines("DreamSubtitles.ru.tsv.bytes", path))
                {
                    if (line.Length == 0 || line[0] == '#')
                        continue;

                    string[] fields = line.Split(new[] { '\t' }, 4);
                    if (fields.Length != 4 ||
                        !double.TryParse(fields[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double start) ||
                        !double.TryParse(fields[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double end) ||
                        start < 0 || end <= start || fields[3].Length == 0)
                    {
                        Plugin.Log.LogWarning("Invalid cue in " + Path.GetFileName(path) + ": " + line);
                        continue;
                    }

                    if (!Cues.TryGetValue(fields[0], out List<Cue> cues))
                    {
                        cues = new List<Cue>();
                        Cues.Add(fields[0], cues);
                    }
                    cues.Add(new Cue { Start = start, End = end, Text = fields[3] });
                }
            }
            catch (IOException exception)
            {
                Plugin.Log.LogWarning("Could not load " + path + ": " + exception.Message);
            }
            Plugin.Log.LogInfo("Loaded Russian subtitles for " + Cues.Count + " dream clips.");
        }

        internal static void Track(VideoPlayer player, VideoClip clip)
        {
            if (clip != null && Cues.ContainsKey(clip.name) && !Players.Contains(player))
                Players.Add(player);
        }

        internal static void Draw()
        {
            if (Players.Count == 0 || Event.current.type != EventType.Repaint)
                return;

            for (int i = Players.Count - 1; i >= 0; i--)
            {
                VideoPlayer player = Players[i];
                if (player == null || player.clip == null || !Cues.TryGetValue(player.clip.name, out List<Cue> cues))
                {
                    Players.RemoveAt(i);
                    continue;
                }
                if (!player.isPlaying || VideoBridge.IsLocalizedClip(player.clip))
                    continue;

                double time = player.time;
                foreach (Cue cue in cues)
                {
                    if (time >= cue.Start && time < cue.End)
                    {
                        DrawText(cue.Text);
                        return;
                    }
                }
            }
        }

        private static void DrawText(string text)
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold
                };
                _style.normal.textColor = Color.white;
            }
            _style.fontSize = Mathf.Clamp(Screen.height / 38, 16, 48);
            var size = _style.CalcSize(new GUIContent(text));
            float width = size.x + 32f;
            float height = size.y + 10f;
            var rect = new Rect((Screen.width - width) * 0.5f, Screen.height * 0.88f - height, width, height);
            Color original = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.85f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(rect, text, _style);
            GUI.color = original;
        }
    }
}
