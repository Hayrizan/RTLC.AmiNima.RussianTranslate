using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RTLC.AmINima.RussianTranslation
{
    // All entries are approved opaque ending frames and match the game's BC1, single mip format.
    // Copy raw blocks into the original Texture2D: do not touch the Sprite, Animator, UV or material.
    internal static partial class ApprovedEndingTextures
    {
        private sealed class Entry
        {
            public readonly string Name;
            public readonly int Width, Height, Bytes;
            public readonly long Offset;
            public Texture2D Source;
            public Entry(string name, int width, int height, long offset, int bytes)
            {
                Name = name; Width = width; Height = height; Offset = offset; Bytes = bytes;
            }
        }

        private const string PackFileName = "rtlc-approved-textures.pack";
        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        // Weak object identity guards repeated GPU copies without retaining Addressables originals.
        // Checking the actual object avoids skipping a fresh texture when Unity recycles an instance ID.
        private static readonly Dictionary<int, WeakReference<Texture2D>> Applied = new Dictionary<int, WeakReference<Texture2D>>();
        private static FileStream _pack;
        private static int _mainThread, _pendingScan;
        private static bool _addressableHookActive;
        private static float _nextFallbackScan;

        internal static void Initialize(string pluginDirectory, bool developerMode)
        {
            if (developerMode || _pack != null) return;
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            FileStream candidate = null;
            try
            {
                candidate = new FileStream(Path.Combine(pluginDirectory, PackFileName), FileMode.Open, FileAccess.Read, FileShare.Read);
                string sha;
                using (var hash = SHA256.Create())
                    sha = BitConverter.ToString(hash.ComputeHash(candidate)).Replace("-", "").ToLowerInvariant();
                if (candidate.Length != PackLength || sha != PackSha256)
                    throw new InvalidDataException("Approved textures pack length/hash mismatch.");
                Entries.Clear();
                long cursor = 0;
                foreach (Entry entry in CreateIndex())
                {
                    if (entry.Offset != cursor || entry.Bytes != entry.Width * entry.Height / 2)
                        throw new InvalidDataException("Approved textures pack index mismatch.");
                    Entries.Add(entry.Name, entry);
                    cursor += entry.Bytes;
                }
                if (Entries.Count != 89 || cursor != PackLength)
                    throw new InvalidDataException("Incomplete approved textures index.");
                _pack = candidate;
                candidate = null;
                Plugin.Log?.LogInfo("Registered 89 approved ending textures (lazy stock-format BC1 replacements).");
            }
            catch (Exception ex)
            {
                Entries.Clear();
                Plugin.Log?.LogWarning("Approved ending textures unavailable: " + ex.Message);
            }
            finally
            {
                candidate?.Dispose();
            }
        }

        internal static bool Handles(Texture2D texture)
        {
            return _pack != null && texture != null && Entries.ContainsKey(texture.name);
        }

        internal static bool Apply(Texture2D original)
        {
            if (!Handles(original)) return false;
            if (Thread.CurrentThread.ManagedThreadId != _mainThread)
            {
                Interlocked.Exchange(ref _pendingScan, 1);
                return false;
            }
            Entry entry = Entries[original.name];
            if (original.width != entry.Width || original.height != entry.Height ||
                original.format != TextureFormat.DXT1 || original.graphicsFormat != GraphicsFormat.RGBA_DXT1_SRGB ||
                original.mipmapCount != 1 || original.isReadable ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return false;
            int id = original.GetInstanceID();
            WeakReference<Texture2D> weak;
            Texture2D already;
            if (Applied.TryGetValue(id, out weak) && weak.TryGetTarget(out already) &&
                ReferenceEquals(already, original))
                return false;
            try
            {
                if (entry.Source == null)
                {
                    var bytes = new byte[entry.Bytes];
                    _pack.Position = entry.Offset;
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int n = _pack.Read(bytes, offset, bytes.Length - offset);
                        if (n <= 0) throw new EndOfStreamException("Truncated approved texture " + entry.Name);
                        offset += n;
                    }
                    Texture2D source = null;
                    try
                    {
                        source = new Texture2D(entry.Width, entry.Height, TextureFormat.DXT1, false, false);
                        source.name = "RTLC_Approved_" + entry.Name;
                        source.LoadRawTextureData(bytes);
                        source.Apply(false, true); // no mip generation; release CPU-readable copy
                        if (source.graphicsFormat != original.graphicsFormat || source.mipmapCount != original.mipmapCount)
                            throw new InvalidDataException("Replacement format does not match " + entry.Name);
                        entry.Source = source;
                        source = null;
                    }
                    finally { if (source != null) Object.Destroy(source); }
                }
                if (entry.Source == original) return false;
                Graphics.CopyTexture(entry.Source, original);
                Applied[id] = new WeakReference<Texture2D>(original);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning("Could not copy approved ending texture " + entry.Name + ": " + ex.Message);
                return false;
            }
        }

        internal static void RefreshLoaded()
        {
            if (_pack == null) return;
            if (Thread.CurrentThread.ManagedThreadId != _mainThread)
            {
                Interlocked.Exchange(ref _pendingScan, 1);
                return;
            }
            int changed = 0;
            foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
                if (Apply(texture)) changed++;
            // Prune stale IDs after each discrete resource scan, not per animation frame.
            var stale = new List<int>();
            foreach (KeyValuePair<int, WeakReference<Texture2D>> pair in Applied)
            {
                Texture2D texture;
                if (!pair.Value.TryGetTarget(out texture) || texture == null) stale.Add(pair.Key);
            }
            foreach (int id in stale) Applied.Remove(id);
            if (changed > 0) Plugin.Log?.LogInfo("Applied " + changed + " approved ending texture(s).");
        }

        // AddressableContentLoader.InvokeSafely dispatches after InstantiateAsync.
        // This is a prefix: before a subscriber can start a native Animator PPtr-curve.
        // The same dispatcher handles unload; the object-identity guard makes that harmless.
        internal static void BeforeAddressableCallback()
        {
            try { RefreshLoaded(); }
            catch (Exception ex) { Plugin.Log?.LogWarning("Approved ending refresh failed: " + ex.Message); }
        }

        internal static void SetHookActive(bool active)
        {
            _addressableHookActive = active;
        }

        internal static void Pump()
        {
            if (_pack == null) return;
            bool pending = Interlocked.Exchange(ref _pendingScan, 0) != 0;
            // Normal path is discrete Addressables/scene/activation events. If game update
            // removes the known dispatcher, only then use a throttled resource scan.
            if (!_addressableHookActive && Time.realtimeSinceStartup >= _nextFallbackScan)
            {
                _nextFallbackScan = Time.realtimeSinceStartup + 1f;
                pending = true;
            }
            if (pending) BeforeAddressableCallback();
        }

        internal static void Shutdown()
        {
            _pack?.Dispose();
            _pack = null;
            foreach (Entry entry in Entries.Values)
                if (entry.Source != null) Object.Destroy(entry.Source);
            Entries.Clear();
            Applied.Clear();
        }
    }
}
