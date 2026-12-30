using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace RTLC.AmINima.RussianTranslation
{
    // The approved letters exceed stock tight meshes. Never overwrite this shared atlas,
    // Animator/AnimationClip or geometry. For these five exact renderers only, present a
    // standalone full original canvas during rendering and restore native Sprite afterwards.
    internal static class ApprovedCask
    {
        private const string Atlas = "sactx-5-4096x4096-DXT5|BC3-Cask Ending Frames-b7aea1df";
        private const string RootName = "2_Cask Of Amonti-Nima";
        private const string ControllerName = "Cask Of Amonti-Nima";
        private const float Ppu = 42.0706672668457f;
        private static readonly string[] Names = { "Cask_Frame__5.1", "Cask_Frame__5.2", "Cask_Frame__5.3" };
        private static readonly string[] Hashes = {
            "a6d76d12afedb186412c1864bc7033dfc21471c18ea89ab3b92c1f67a8bcc5d3",
            "d779977100f34beee8cdbcb4653181f035c243cd1d76e8e4fd375cebfea2fb27",
            "ea007f91a81f7629c7980d295acf3dbbb873d7928b7d66ec431971a9ee64f7c4" };
        private static readonly int[] Lengths = { 110538, 119072, 52887 };
        private static readonly Sprite[] Frames = new Sprite[3];
        private static readonly Texture2D[] Textures = new Texture2D[3];
        private static readonly bool[] Broken = new bool[3];
        private static readonly List<SpriteRenderer> Renderers = new List<SpriteRenderer>();
        private sealed class Swap
        {
            public SpriteRenderer Renderer;
            public Sprite Original, Replacement;
        }
        private static readonly List<Swap> Swaps = new List<Swap>();
        private static int _mainThread, _depth;
        private static float _nextScan;

        private static bool IsMainThread { get { return Thread.CurrentThread.ManagedThreadId == _mainThread; } }

        internal static void Initialize(bool developerMode)
        {
            if (developerMode || _mainThread != 0) return;
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            RenderPipelineManager.beginContextRendering += BeginSrp;
            RenderPipelineManager.endContextRendering += EndSrp;
            Camera.onPreCull += BeginBuiltin;
            Camera.onPostRender += EndBuiltin;
            DiscoverLoaded();
        }

        private static bool IsScoped(SpriteRenderer renderer)
        {
            if (renderer == null || !renderer.gameObject.scene.IsValid() || !renderer.gameObject.scene.isLoaded || renderer.drawMode != SpriteDrawMode.Simple)
                return false;
            switch (renderer.gameObject.name)
            {
                case "Fullscreen Sprite BG":
                case "Fullscreen Sprite BG Cross Fade (Front)":
                case "Fullscreen Sprite Front 1":
                case "Fullscreen Sprite Front 2":
                case "Fullscreen Sprite Front 3": break;
                default: return false;
            }
            Transform root = renderer.transform.parent;
            if (root == null || (root.name != RootName && root.name != RootName + "(Clone)")) return false;
            Animator animator = root.GetComponent<Animator>();
            return animator != null && animator.runtimeAnimatorController != null &&
                animator.runtimeAnimatorController.name == ControllerName;
        }

        internal static void DiscoverLoaded()
        {
            if (!IsMainThread) return;
            try
            {
                _nextScan = Time.realtimeSinceStartup + 1f;
                Renderers.Clear();
                foreach (SpriteRenderer renderer in Resources.FindObjectsOfTypeAll<SpriteRenderer>())
                    if (IsScoped(renderer)) Renderers.Add(renderer);
            }
            catch (Exception ex) { Plugin.Log?.LogWarning("Cask renderer discovery failed: " + ex.Message); }
        }

        private static void BeginSrp(ScriptableRenderContext context, List<Camera> cameras) { Begin(); }
        private static void EndSrp(ScriptableRenderContext context, List<Camera> cameras) { End(); }
        private static void BeginBuiltin(Camera camera) { if (GraphicsSettings.currentRenderPipeline == null) Begin(); }
        private static void EndBuiltin(Camera camera) { if (GraphicsSettings.currentRenderPipeline == null) End(); }

        // URP Render invokes BeginContextRendering before culling and EndContextRendering
        // after all cameras. Nested contexts must not restore while an outer one is active.
        private static void Begin()
        {
            if (!IsMainThread) return;
            if (_depth++ != 0) return;
            try
            {
                // Normally discovered at scene load/Addressables dispatch. A bounded fallback
                // also covers dynamically instantiated, non-Addressable roots.
                if (Time.realtimeSinceStartup >= _nextScan) DiscoverLoaded();
                foreach (SpriteRenderer renderer in Renderers)
                {
                    if (!IsScoped(renderer) || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    Sprite stock = renderer.sprite;
                    if (stock == null) continue;
                    int i = Array.IndexOf(Names, stock.name);
                    if (i < 0 || Broken[i] || !MatchesStock(stock)) continue;
                    Sprite translated = Frames[i] != null ? Frames[i] : Load(i, stock);
                    if (translated == null) continue;
                    // Register before assignment; even an exceptional setter is restored.
                    Swaps.Add(new Swap { Renderer = renderer, Original = stock, Replacement = translated });
                    renderer.sprite = translated;
                }
            }
            catch (Exception ex)
            {
                _depth = 0;
                Restore();
                Plugin.Log?.LogWarning("Cask render swap failed: " + ex.Message);
            }
        }

        private static bool MatchesStock(Sprite sprite)
        {
            Texture2D atlas = sprite.texture;
            return atlas != null && atlas.name == Atlas && atlas.width == 4096 && atlas.height == 4096 &&
                sprite.rect.width == 2048f && sprite.rect.height == 1296f &&
                sprite.pivot.x == 1024f && sprite.pivot.y == 648f && Mathf.Abs(sprite.pixelsPerUnit - Ppu) < .001f;
        }

        private static Sprite Load(int i, Sprite stock)
        {
            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                string resource = "RTLC.AmINima.RussianTranslation.cask.frame" + (i + 1) + ".png";
                byte[] png;
                using (Stream stream = typeof(ApprovedCask).Assembly.GetManifestResourceStream(resource))
                {
                    if (stream == null || !stream.CanSeek || stream.Length != Lengths[i])
                        throw new InvalidDataException("Missing Cask PNG.");
                    png = new byte[Lengths[i]];
                    int at = 0;
                    while (at < png.Length)
                    {
                        int n = stream.Read(png, at, png.Length - at);
                        if (n <= 0) throw new EndOfStreamException();
                        at += n;
                    }
                }
                using (var h = SHA256.Create())
                    if (BitConverter.ToString(h.ComputeHash(png)).Replace("-", "").ToLowerInvariant() != Hashes[i])
                        throw new InvalidDataException("Unapproved Cask payload.");
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                texture.name = "RTLC_Cask_Texture_" + (i + 1);
                texture.hideFlags = HideFlags.HideAndDontSave;
                if (!ImageConversion.LoadImage(texture, png, true) || texture.width != 2048 || texture.height != 1296)
                    throw new InvalidDataException("Cask PNG dimensions.");
                texture.filterMode = stock.texture.filterMode;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.anisoLevel = stock.texture.anisoLevel;
                sprite = Sprite.Create(texture, new Rect(0, 0, 2048, 1296),
                    new Vector2(.5f, .5f), stock.pixelsPerUnit, 0, SpriteMeshType.FullRect, stock.border, false);
                if (sprite == null) throw new InvalidDataException("Cask sprite creation failed.");
                sprite.name = "RTLC_Cask_Sprite_" + (i + 1);
                sprite.hideFlags = HideFlags.HideAndDontSave;
                Frames[i] = sprite;
                Textures[i] = texture;
                Plugin.Log?.LogInfo("Prepared approved Cask frame: " + Names[i]);
                return sprite;
            }
            catch (Exception ex)
            {
                if (sprite != null) Object.Destroy(sprite);
                if (texture != null) Object.Destroy(texture);
                Broken[i] = true;
                Plugin.Log?.LogWarning("Cask frame unavailable " + Names[i] + ": " + ex.Message);
                return null;
            }
        }

        private static void End()
        {
            if (!IsMainThread || _depth == 0) return;
            if (--_depth == 0) Restore();
        }

        private static void Restore()
        {
            // A game/callback assignment during rendering takes priority. Never rewind it.
            foreach (Swap swap in Swaps)
            {
                try
                {
                    if (swap.Renderer != null && swap.Renderer.sprite == swap.Replacement)
                        swap.Renderer.sprite = swap.Original != null ? swap.Original : null;
                }
                catch (Exception ex) { Plugin.Log?.LogWarning("Cask render restore failed: " + ex.Message); }
            }
            Swaps.Clear();
        }

        // Recovery at the next Update if the pipeline aborted without EndContextRendering.
        internal static void Recover()
        {
            if (!IsMainThread || _depth == 0) return;
            _depth = 0;
            Restore();
        }

        internal static void Shutdown()
        {
            if (!IsMainThread) return;
            RenderPipelineManager.beginContextRendering -= BeginSrp;
            RenderPipelineManager.endContextRendering -= EndSrp;
            Camera.onPreCull -= BeginBuiltin;
            Camera.onPostRender -= EndBuiltin;
            _depth = 0;
            Restore();
            Renderers.Clear();
            _mainThread = 0;
            for (int i = 0; i < Frames.Length; i++)
            {
                if (Frames[i] != null) Object.Destroy(Frames[i]);
                if (Textures[i] != null) Object.Destroy(Textures[i]);
                Frames[i] = null; Textures[i] = null; Broken[i] = false;
            }
        }
    }
}
