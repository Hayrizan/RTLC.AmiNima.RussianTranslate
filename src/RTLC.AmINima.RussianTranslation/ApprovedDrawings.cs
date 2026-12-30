using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RTLC.AmINima.RussianTranslation
{
    // Steam 1.0.24 DrawingTest assets. Change original GPU blocks, never the serialized
    // DrawingTest Sprite, its tight geometry, its pivot/UVs or a scene/bundle on disk.
    internal static class ApprovedDrawings
    {
        private const int BytesPerTexture = 1120000;
        private const string Resource = "RTLC.AmINima.RussianTranslation.approved-drawings.bc3";
        private static readonly string[] Names = {
            "BestFriendTest_PetRock", "BestFriendTest_Swimteam", "EmotionTest_Disgust_Waste_Filth"
        };
        private static readonly string[] Digests = {
            "0d2cac7c0da1eabdea72050d546f298155c53317b7e423ea9f0d4565e50d4e89",
            "864fd33bf60b1c1a6164ca755fab92e19e61910f2fe2b642ba41e30531f1a197",
            "6445804ad86b1284ae1616e1731fa659e429bc0e5d7085e587893ad30a4f8301"
        };
        private static readonly Texture2D[] Donors = new Texture2D[3];
        private static readonly bool[] Broken = new bool[3];
        // Does not retain drawings across scene unloads or mistake recycled Unity instance IDs for old objects.
        private static ConditionalWeakTable<Texture2D, object> Done = new ConditionalWeakTable<Texture2D, object>();
        private static readonly object Marker = new object();
        private static int _mainThread;

        internal static void Initialize(bool developerMode)
        {
            _mainThread = developerMode ? 0 : Thread.CurrentThread.ManagedThreadId;
        }

        // true: this name is reserved and must retain the original sprite/texture identity.
        // copied: actual GPU transfer on this invocation, used for refresh counters.
        internal static bool TryApply(Texture2D target, out bool copied)
        {
            copied = false;
            if (Thread.CurrentThread.ManagedThreadId != _mainThread || target == null) return false;
            int index = Array.IndexOf(Names, target.name);
            if (index < 0) return false;
            if (Broken[index] || target.width != 1400 || target.height != 800 ||
                target.mipmapCount != 1 || target.isReadable || target.format != TextureFormat.DXT5 ||
                target.graphicsFormat != GraphicsFormat.RGBA_DXT5_SRGB ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0) return true;
            object marker;
            if (Done.TryGetValue(target, out marker)) return true;
            try
            {
                if (Donors[index] == null) Donors[index] = Read(index);
                Graphics.CopyTexture(Donors[index], target);
                Done.Add(target, Marker);
                copied = true;
                Plugin.Log?.LogInfo("Applied approved drawing: " + Names[index]);
            }
            catch (Exception ex)
            {
                // Invalid resource must never silently corrupt stock GPU content.
                if (ex is InvalidDataException || ex is EndOfStreamException) Broken[index] = true;
                Plugin.Log?.LogWarning("Could not apply approved drawing " + Names[index] + ": " + ex.Message);
            }
            return true;
        }

        private static Texture2D Read(int index)
        {
            byte[] data = new byte[BytesPerTexture];
            using (Stream stream = typeof(ApprovedDrawings).Assembly.GetManifestResourceStream(Resource))
            {
                if (stream == null || !stream.CanSeek || stream.Length != BytesPerTexture * 3)
                    throw new InvalidDataException("Missing or invalid embedded drawing resource.");
                stream.Seek((long)index * BytesPerTexture, SeekOrigin.Begin);
                int at = 0;
                while (at < data.Length)
                {
                    int n = stream.Read(data, at, data.Length - at);
                    if (n <= 0) throw new EndOfStreamException();
                    at += n;
                }
            }
            using (var h = SHA256.Create())
                if (BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != Digests[index])
                    throw new InvalidDataException("Embedded drawing does not match approved bytes.");
            var t = new Texture2D(1400, 800, TextureFormat.DXT5, false, false);
            try
            {
                t.name = "RTLC_ApprovedDrawing_" + Names[index];
                t.hideFlags = HideFlags.HideAndDontSave;
                t.LoadRawTextureData(data);
                t.Apply(false, true);
                if (t.format != TextureFormat.DXT5 || t.graphicsFormat != GraphicsFormat.RGBA_DXT5_SRGB || t.mipmapCount != 1)
                    throw new InvalidDataException("GPU BC3 sRGB donor unavailable.");
                return t;
            }
            catch { Object.Destroy(t); throw; }
        }

        internal static void Shutdown()
        {
            _mainThread = 0;
            for (int i = 0; i < Donors.Length; i++)
            {
                if (Donors[i] != null) Object.Destroy(Donors[i]);
                Donors[i] = null;
                Broken[i] = false;
            }
            Done = new ConditionalWeakTable<Texture2D, object>();
        }
    }
}
