using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Video;

internal sealed class RTLCVideoImport : AssetPostprocessor
{
    private void OnPreprocessAsset()
    {
        if (!assetPath.StartsWith("Assets/Video/", StringComparison.Ordinal) ||
            !(assetImporter is VideoClipImporter importer)) return;
        var settings = importer.defaultTargetSettings;
        settings.enableTranscoding = false;
        importer.defaultTargetSettings = settings;
        importer.SetTargetSettings("Standalone", settings);
    }
}
public static class BuildRTLCVideoBundle
{
    public static void Run()
    {
        var paths = AssetDatabase.GetAllAssetPaths().Where(x => x.StartsWith("Assets/Video/", StringComparison.Ordinal)
            && x.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (paths.Length != 4) throw new InvalidOperationException("Expected 4 localized VP8 clips.");
        foreach (var path in paths)
        {
            var v = AssetDatabase.LoadAssetAtPath<VideoClip>(path);
            if (v == null || v.frameCount == 0) throw new InvalidOperationException("Failed to import: "+path);
            Debug.Log("RTLC_CLIP " + v.name + " " + v.width + "x" + v.height + " " + v.frameRate + " " + v.frameCount + " " + v.audioTrackCount);
        }
        Directory.CreateDirectory("RTLCOutput");
        var build = new AssetBundleBuild { assetBundleName = "rtlc-video.bundle", assetNames = paths };
        if (BuildPipeline.BuildAssetBundles("RTLCOutput", new[]{build}, BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64)==null)
            throw new InvalidOperationException("Video bundle build failed.");
        Debug.Log("RTLC_VIDEO_BUNDLE_DONE");
    }
    public static void Probe()
    {
        Debug.Log("RTLC_VIDEO_EDITOR_PROBE " + typeof(VideoClipImporter).FullName + " " + Application.unityVersion);
    }
}
