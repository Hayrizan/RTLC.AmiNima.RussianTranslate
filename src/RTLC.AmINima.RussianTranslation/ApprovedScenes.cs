using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RTLC.AmINima.RussianTranslation
{
    // Exact standalone scene textures, including both identical asset instances.
    // Keep sprites, tight geometry, references, materials, alpha and outlines unchanged.
    internal static partial class ApprovedScenes
    {
        private const string Resource = "RTLC.AmINima.RussianTranslation.approved-scenes.raw";
        private sealed class Entry
        {
            public readonly string Name, Sha256;
            public readonly int Width, Height, Bytes;
            public readonly long Offset;
            public readonly TextureFormat Format;
            public readonly GraphicsFormat Graphics;
            public Texture2D Donor;
            public bool Broken;
            public Entry(string name, int width, int height, TextureFormat format, GraphicsFormat graphics, long offset, int bytes, string sha256)
            {
                Name = name; Width = width; Height = height; Format = format; Graphics = graphics;
                Offset = offset; Bytes = bytes; Sha256 = sha256;
            }
        }
        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static ConditionalWeakTable<Texture2D, object> Done = new ConditionalWeakTable<Texture2D, object>();
        private static readonly object Marker = new object();
        private static int _mainThread, _pending;
        private static bool _addressableHookActive;
        private static float _nextScan;

        internal static void Initialize(bool developerMode)
        {
            if (developerMode || _mainThread != 0) return;
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            Entries.Clear();
            long offset = 0;
            foreach (Entry entry in CreateIndex())
            {
                int expected = entry.Format == TextureFormat.RGBA32 ? entry.Width * entry.Height * 4 :
                    entry.Format == TextureFormat.DXT5 ? entry.Width * entry.Height : entry.Width * entry.Height / 2;
                if (entry.Offset != offset || entry.Bytes != expected) throw new InvalidDataException("Approved scenes index mismatch.");
                Entries.Add(entry.Name, entry);
                offset += entry.Bytes;
            }
            if (Entries.Count != 8 || offset != PackLength) throw new InvalidDataException("Approved scenes index incomplete.");
            Plugin.Log?.LogInfo("Registered 8 approved scene textures (native format, original objects).");
            RefreshLoaded();
        }

        // true reserves a known texture name against generic Sprite/Texture replacement.
        // copied is true only after a successful upload. The calendar outline is intentionally
        // never selected by its Sprite name: only the standalone Texture2D "calendar" qualifies.
        internal static bool TryApply(Texture2D target, out bool copied)
        {
            copied = false;
            if (_mainThread == 0) return false;
            if (Thread.CurrentThread.ManagedThreadId != _mainThread)
            {
                Interlocked.Exchange(ref _pending, 1);
                return false;
            }
            if (target == null) return false;
            Entry entry;
            if (!Entries.TryGetValue(target.name, out entry)) return false;
            if (entry.Broken || target.width != entry.Width || target.height != entry.Height ||
                target.mipmapCount != 1 || target.isReadable || target.format != entry.Format ||
                target.graphicsFormat != entry.Graphics ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return true;
            object marker;
            if (Done.TryGetValue(target, out marker)) return true;
            try
            {
                if (entry.Donor == null) entry.Donor = Read(entry);
                Graphics.CopyTexture(entry.Donor, target);
                Done.Add(target, Marker);
                copied = true;
                Plugin.Log?.LogInfo("Applied approved scene: " + entry.Name);
            }
            catch (Exception ex)
            {
                if (ex is InvalidDataException || ex is EndOfStreamException) entry.Broken = true;
                Plugin.Log?.LogWarning("Could not apply approved scene " + entry.Name + ": " + ex.Message);
            }
            return true;
        }

        private static Texture2D Read(Entry entry)
        {
            byte[] data = new byte[entry.Bytes];
            using (Stream stream = typeof(ApprovedScenes).Assembly.GetManifestResourceStream(Resource))
            {
                if (stream == null || !stream.CanSeek || stream.Length != PackLength)
                    throw new InvalidDataException("Missing or invalid approved scenes resource.");
                stream.Seek(entry.Offset, SeekOrigin.Begin);
                int at = 0;
                while (at < data.Length)
                {
                    int n = stream.Read(data, at, data.Length - at);
                    if (n <= 0) throw new EndOfStreamException();
                    at += n;
                }
            }
            using (var h = SHA256.Create())
                if (BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != entry.Sha256)
                    throw new InvalidDataException("Scene texture does not match approved bytes.");
            var t = new Texture2D(entry.Width, entry.Height, entry.Format, false, false);
            try
            {
                t.name = "RTLC_ApprovedScene_" + entry.Name;
                t.hideFlags = HideFlags.HideAndDontSave;
                t.LoadRawTextureData(data);
                t.Apply(false, true);
                if (t.format != entry.Format || t.graphicsFormat != entry.Graphics || t.mipmapCount != 1)
                    throw new InvalidDataException("Native-format scene donor unavailable.");
                return t;
            }
            catch { Object.Destroy(t); throw; }
        }

        internal static void RefreshLoaded()
        {
            if (_mainThread == 0) return;
            if (Thread.CurrentThread.ManagedThreadId != _mainThread)
            {
                Interlocked.Exchange(ref _pending, 1);
                return;
            }
            try
            {
                foreach (Texture2D t in Resources.FindObjectsOfTypeAll<Texture2D>())
                {
                    bool copied;
                    TryApply(t, out copied);
                }
            }
            catch (Exception ex) { Plugin.Log?.LogWarning("Scene texture refresh failed: " + ex.Message); }
        }

        internal static void SetHookActive(bool active)
        {
            _addressableHookActive = active;
        }

        internal static void Pump()
        {
            if (_mainThread == 0) return;
            bool pending = Interlocked.Exchange(ref _pending, 0) != 0;
            if (!_addressableHookActive && Time.realtimeSinceStartup >= _nextScan)
            {
                _nextScan = Time.realtimeSinceStartup + 1f;
                pending = true;
            }
            if (pending) RefreshLoaded();
        }

        internal static void Shutdown()
        {
            _mainThread = 0;
            foreach (Entry entry in Entries.Values)
                if (entry.Donor != null) Object.Destroy(entry.Donor);
            Entries.Clear();
            Done = new ConditionalWeakTable<Texture2D, object>();
            _pending = 0;
            _addressableHookActive = false;
        }
    }
}
