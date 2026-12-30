using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace RTLC.AmINima.RussianTranslation
{
    // Actor packs only. No media in this assembly. No file writes or hot switching.
    // The full local shadow avoids guessing AddBasePath precedence or mixing
    // the original 100 ms prefetch with a different streaming WEM.
    internal static class VoiceBridge
    {
        const string StockBank = "c2cc005ee76f6b40120b3eae5688e7a91815f2baf6b82c13f568bcf9d30fcc12";
        const string StockTree = "898dd5399d28f65c7f20a4605f332e7a10c490eb4f670f7f69fc7fcf143c1e58";
        const int Prefetch = 19296;
        const string Bank = "Stream_It.bnk";
        // Only verified PCM dialogue and individual hint routes, not mixed dream scores.
        static readonly HashSet<uint> Allowed = new HashSet<uint> {
            58355,153728492,202126008,225464883,265764131,337682623,357645220,378338049,
            381141288,382754809,383192713,410495326,413376096,416948230,432320198,455508512,
            494383613,576039515,616207321,631473572,638469616,657808909,701916723,752177695,
            779844410,837540226,862324565,884711525,914383370,976407480,1012993669,1015654294,
            1033887446,1033952478,1065565025
        };
        static ManualLogSource log;
        static string originalPath, actorPath;

        static bool ReadSettings(ConfigFile config, out string pin)
        {
            bool on = config.Bind("Audio", "EnableRussianVoice", false,
                "Opt in to a separately installed actor pack. Restart required. Default: original English audio.").Value;
            pin = config.Bind("Audio", "ApprovedVoicePackSHA256", "",
                "Expected local actor-tree hash from Build-ActorVoicePack.py. Empty keeps original audio.").Value;
            if (pin == null || pin.Length != 64 || !Array.TrueForAll(pin.ToCharArray(), Uri.IsHexDigit))
                pin = "";
            return on;
        }

        internal static void AppendConfig(ConfigFile config, StringBuilder builder)
        {
            string pin;
            bool on = ReadSettings(config, out pin);
            builder.AppendLine();
            builder.AppendLine("[Audio]");
            builder.AppendLine("## По умолчанию остаётся английская озвучка. Для изменения нужен перезапуск.");
            builder.AppendLine("EnableRussianVoice = " + (on ? "true" : "false"));
            builder.AppendLine("## SHA-256 локального актёрского пакета. Пустое значение отключает замену.");
            builder.AppendLine("ApprovedVoicePackSHA256 = " + pin);
        }

        internal static void Initialize(ConfigFile config, Harmony harmony, string directory, ManualLogSource logger)
        {
            try
            {
                string pin;
                if (!ReadSettings(config, out pin)) return;
                Require(pin.Length == 64, "No approved pack hash");
                string root = Path.GetFullPath(Path.Combine(directory, "ActorVoicePack", "Windows"));
                string stock = Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, "Audio", "GeneratedSoundBanks", "Windows"));
                Validate(Path.Combine(Application.dataPath, "Managed"), stock, root, pin.ToLowerInvariant());
                Type getter = Type.GetType("AkBasePathGetter, AK.Wwise.Unity.API", true);
                FieldInfo singleton = getter.GetField("Instance", BindingFlags.NonPublic | BindingFlags.Static);
                Require(singleton != null && singleton.GetValue(null) == null, "Wwise paths already initialized");
                var evaluate = getter.GetMethod("EvaluateGamePaths", Type.EmptyTypes);
                Require(evaluate != null && evaluate.ReturnType == typeof(void) &&
                    getter.GetProperty("SoundBankBasePath").GetSetMethod(true) != null, "Unrecognized Wwise API");
                originalPath = stock;
                actorPath = root;
                log = logger;
                harmony.Patch(evaluate, postfix: new HarmonyMethod(typeof(VoiceBridge), nameof(SelectPack)));
                logger.LogInfo("Validated external actor pack. Waiting for Wwise path initialization.");
            }
            catch (Exception e)
            {
                actorPath = null;
                logger.LogWarning("Actor pack inactive; keeping original Wwise paths. " + e.Message);
            }
        }

        static void SelectPack(object __instance)
        {
            if (actorPath == null) return;
            try
            {
                Type type = __instance.GetType();
                var path = type.GetProperty("SoundBankBasePath");
                var original = (string)path.GetValue(__instance, null);
                Require(String.Equals(Path.GetFullPath(original), originalPath, StringComparison.OrdinalIgnoreCase),
                    "Unexpected game path");
                // Native integration can add these after setting the primary path.
                foreach (string key in new[] { "PersistentDataPath", "DecodedBankFullPath" })
                {
                    string p = (string)type.GetProperty(key).GetValue(__instance, null);
                    if (String.IsNullOrEmpty(p)) continue;
                    CheckSecondaryPath(p);
                }
                Require(File.Exists(Path.Combine(actorPath, Bank)) && File.Exists(Path.Combine(actorPath, "Init.bnk")),
                    "Pack disappeared");
                path.SetValue(__instance, actorPath, null);
                log.LogInfo("Selected local Wwise actor path (playback not verified).");
            }
            catch (Exception e)
            {
                log.LogWarning("Actor path not selected. " + e.Message);
            }
        }

        static void CheckSecondaryPath(string root)
        {
            Require(Path.IsPathRooted(root), "Unexpected secondary Wwise path");
            foreach (string part in new[] { "", "Event", "Media" })
            {
                string dir = part.Length == 0 ? root : Path.Combine(root, part);
                try
                {
                    Require((File.GetAttributes(dir) & FileAttributes.Directory) != 0, "Invalid secondary Wwise folder");
                }
                catch (DirectoryNotFoundException) { continue; }
                catch (FileNotFoundException) { continue; }
                CheckPath(dir);
                // Only these three levels are addressed by this pinned Windows tree.
                // Empty folders, saves, screenshots and similarly named .bak files are harmless.
                foreach (string file in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(file);
                    Require(!String.Equals(ext, ".bnk", StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(ext, ".wem", StringComparison.OrdinalIgnoreCase), "Conflicting Wwise path");
                }
            }
        }

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidDataException(error);
        }

        static string Hash(Stream stream)
        {
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        static string HashFile(string path)
        {
            using (var input = File.OpenRead(path)) return Hash(input);
        }
        static string HashBytes(byte[] bytes)
        {
            using (var input = new MemoryStream(bytes, false)) return Hash(input);
        }
        static void CheckPath(string path)
        {
            for (var p = new DirectoryInfo(path); p != null; p = p.Parent)
                Require((File.GetAttributes(p.FullName) & FileAttributes.ReparsePoint) == 0, "Linked pack path");
        }
        static List<string> Files(string root)
        {
            CheckPath(root);
            var result = new List<string>();
            foreach (string folder in new[] { "", "Event", "Media" })
            {
                string dir = Path.Combine(root, folder);
                CheckPath(dir);
                foreach (string sub in Directory.GetDirectories(dir))
                    Require(folder == "" && (Path.GetFileName(sub) == "Media" || Path.GetFileName(sub) == "Event"), "Unexpected folder");
                foreach (string file in Directory.GetFiles(dir))
                {
                    Require((File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0, "Linked file");
                    result.Add((folder == "" ? "" : folder + "/") + Path.GetFileName(file));
                }
            }
            result.Sort(StringComparer.Ordinal);
            Require(result.Count == 1126, "Incomplete or incompatible Wwise tree");
            return result;
        }

        internal static void Validate(string managed, string stock, string root, string approved)
        {
            Require(BitConverter.IsLittleEndian, "Unsupported platform");
            Require(HashFile(Path.Combine(managed, "Assembly-CSharp.dll")) == "b5e16747ae534866c155a438156f458d1bd40a3148b20c600a1f1169c336fcec"
                && HashFile(Path.Combine(managed, "AK.Wwise.Unity.API.dll")) == "0374f3e7f0a954d07bb23f0508a0a8b1384d0bd0b45506f5ffd42902ddde4b2f"
                && HashFile(Path.Combine(managed, "AK.Wwise.Unity.MonoBehaviour.dll")) == "73066f49e6daa104396aae467424f39e96d6dae9bb3b2e657a40b60c565e4f92", "Unsupported game build");
            var packs = Files(root);
            var originals = Files(stock);
            var english = File.ReadAllBytes(Path.Combine(stock, Bank));
            Require(HashBytes(english) == StockBank, "Expected unmodified English Stream_It.bnk");
            var known = new StringBuilder();
            var target = new StringBuilder();
            int changed = 0;
            string targetBank = null;
            for (int i = 0; i < originals.Count; ++i)
            {
                string key = originals[i];
                Require(key == packs[i], "Unexpected filenames");
                string src = Path.Combine(stock, key), dst = Path.Combine(root, key);
                string before = HashFile(src), after = HashFile(dst);
                known.Append(before).Append("  ").Append(key).Append('\n');
                target.Append(after).Append("  ").Append(key).Append('\n');
                if (key == Bank) { targetBank = after; continue; }
                if (before == after) continue;
                uint id;
                Require(UInt32.TryParse(Path.GetFileNameWithoutExtension(key), NumberStyles.None,
                    CultureInfo.InvariantCulture, out id) && Allowed.Contains(id)
                    && "Media/" + id.ToString(CultureInfo.InvariantCulture) + ".wem" == key, "Non-dialogue replacement");
                MergePrefetch(english, id, src, dst);
                ++changed;
            }
            Require(HashBytes(Encoding.UTF8.GetBytes(known.ToString())) == StockTree, "Original Wwise tree changed");
            Require(changed > 0 && HashBytes(english) == targetBank, "Unexpected bank edit or prefetch mismatch");
            Require(HashBytes(Encoding.UTF8.GetBytes(target.ToString())) == approved, "Pack approval hash mismatch");
        }

        // DIDX offset, count and DATA offset are pinned by StockBank above.
        static void MergePrefetch(byte[] bank, uint id, string src, string dst)
        {
            int offset = -1;
            for (int i = 68; i < 68 + 1079 * 12; i += 12)
                if (BitConverter.ToUInt32(bank, i) == id && BitConverter.ToInt32(bank, i + 8) == Prefetch)
                { offset = 13024 + BitConverter.ToInt32(bank, i + 4); break; }
            Require(offset >= 13024, "Missing prefetch");
            using (var a = new BinaryReader(File.OpenRead(src)))
            using (var b = new BinaryReader(File.OpenRead(dst)))
            {
                var old = a.ReadBytes(Prefetch);
                long length = b.BaseStream.Length;
                Require(length > Prefetch && length % 4 == 0 && length <= 67108864, "WEM length");
                byte[] data = b.ReadBytes(Prefetch);
                Require(old.Length == Prefetch && data.Length == Prefetch &&
                    BitConverter.ToUInt32(data, 4) == length - 8 && BitConverter.ToUInt32(data, 92) == length - 96, "WEM RIFF length");
                for (int i = 0; i < Prefetch; ++i)
                {
                    Require(bank[offset + i] == old[i], "English prefetch error");
                    if (i < 4 || (i >= 8 && i < 92)) Require(data[i] == old[i], "Unexpected WEM format");
                }
                Buffer.BlockCopy(data, 0, bank, offset, Prefetch);
            }
        }
    }
}
