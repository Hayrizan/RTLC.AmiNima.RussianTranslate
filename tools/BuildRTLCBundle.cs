using System;
using System.IO;
using System.Linq;
using UnityEditor;
public static class BuildRTLCBundle
{
    public static void Run()
    {
        var paths = AssetDatabase.GetAllAssetPaths().Where(p =>
            p.StartsWith("Assets/RTLCData/") || p.StartsWith("Assets/Textures/") ||
            p == "Assets/Text/translations.txt")
            .Where(p => !AssetDatabase.IsValidFolder(p)).ToArray();
        foreach (string path in paths.Where(p => p.StartsWith("Assets/Textures/")))
        {
            if (AssetImporter.GetAtPath(path) is TextureImporter texture &&
                (texture.npotScale != TextureImporterNPOTScale.None ||
                 texture.textureCompression != TextureImporterCompression.Uncompressed))
            {
                texture.npotScale = TextureImporterNPOTScale.None;
                texture.textureCompression = TextureImporterCompression.Uncompressed;
                texture.SaveAndReimport();
            }
        }

        Directory.CreateDirectory("RTLCOutput");
        var bundle = new AssetBundleBuild { assetBundleName = "rtlc.bundle", assetNames = paths };
        if (BuildPipeline.BuildAssetBundles("RTLCOutput", new[] {bundle},
            BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64) == null)
            throw new Exception("Bundle build failed");
    }
}
