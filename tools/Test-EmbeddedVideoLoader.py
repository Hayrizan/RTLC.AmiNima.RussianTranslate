"""Offline branch tests of the exact production embedded bundle loader. No Unity/game launch."""
import subprocess, sys, tempfile, shutil
from pathlib import Path
import json

root = Path(__file__).resolve().parents[1]
src = (root / "src/RTLC.AmINima.RussianTranslation/Plugin.cs").read_text(encoding="utf-8")
start = src.index("        private static void LoadEmbeddedVideoBundle()")
end = src.index("        private static string NormalizeAssetName(", start)
method = src[start:end]
stub = r'''
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
internal static class Plugin {
    public static Logger Log = new Logger();
}
internal class Logger {
    public int success, failure;
    public void LogInfo(string message){ success++; }
    public void LogWarning(string message){ failure++; }
}
internal class VideoClip {
    public string name;
    public VideoClip(string n){name=n;}
}
internal class AssetBundle {
    public static string mode;
    public static int reads, unloaded;
    public static bool attempted;
    public static VideoClip[] valid = new[]{new VideoClip("Dream_Intro"), new VideoClip("Dream_1_FossilLife"), new VideoClip("Dream_2_HomeJudgement"), new VideoClip("Dream_3_EscapeMartyr")};
    public static AssetBundle LoadFromMemory(byte[] bytes){
        reads++;
        if(Encoding.ASCII.GetString(bytes)!="RTLC_TEST_ONLY") throw new Exception("bad bytes");
        if(mode=="engine-error") throw new Exception("engine error");
        if(mode=="null-bundle") return null;
        return new AssetBundle();
    }
    public T[] LoadAllAssets<T>() {
        attempted=true;
        VideoClip[] clips;
        switch(mode){
          case "bad-count": clips=new[]{valid[0], valid[1], valid[2]}; break;
          case "duplicate": clips=new[]{valid[0], valid[1], valid[2], valid[0]}; break;
          case "bad-name": clips=new[]{valid[0], valid[1], valid[2], new VideoClip("Other")}; break;
          case "null-clip": clips=new[]{valid[0], valid[1], valid[2], null}; break;
          case "null-clips": return null;
          case "asset-error": throw new Exception("asset load error");
          default: clips=valid; break;
        }
        return (T[])(object)clips;
    }
    public void Unload(bool all){ if(!all) throw new Exception("wrong unload"); unloaded++; }
}
internal static class BundleBridge {
    private const string EmbeddedVideoBundleName="RTLC.AmINima.RussianTranslation.rtlc-video.bundle";
    private static readonly Dictionary<string,VideoClip> Videos=new Dictionary<string,VideoClip>(StringComparer.OrdinalIgnoreCase);
    private static AssetBundle _videoBundle;
'''
tail = r'''
    public static void Check(string mode,bool resourcePresent){
        AssetBundle.mode=mode; AssetBundle.reads=0; AssetBundle.unloaded=0; AssetBundle.attempted=false; Plugin.Log=new Logger(); Videos.Clear(); _videoBundle=null;
        LoadEmbeddedVideoBundle();
        bool success=mode=="ok" && resourcePresent;
        bool created=resourcePresent && mode!="null-bundle" && mode!="engine-error";
        if(success){
            if(Videos.Count!=4 || _videoBundle==null || AssetBundle.unloaded!=0 || Plugin.Log.success!=1 || Plugin.Log.failure!=0)
               throw new Exception("valid resource rejected");
        }else if(Videos.Count!=0 || _videoBundle!=null || AssetBundle.unloaded!=(created?1:0) || Plugin.Log.success!=0 || Plugin.Log.failure!=1){
            throw new Exception("failure did not fail closed: "+mode);
        }
        if(AssetBundle.reads!=(resourcePresent?1:0))
            throw new Exception("unexpected stream load");
        Console.WriteLine("PASS "+mode+(resourcePresent?"":" (missing resource)"));
    }
    public static void Main(string[] args){
        bool present=args.Length==0;
        foreach(string mode in present?new[]{"ok","bad-count","duplicate","bad-name","null-clip","null-clips","asset-error","engine-error","null-bundle"}:new[]{"ok"})
           Check(mode,present);
    }
}
'''
dotnet = shutil.which("dotnet")
if not dotnet:
    raise RuntimeError("dotnet not found")
sdk = Path(dotnet).parent / "sdk/11.0.101/Roslyn/bincore/csc.dll"
refpack = Path(dotnet).parent / "packs/Microsoft.NETCore.App.Ref"
ref = sorted(refpack.glob("8.*/ref/net8.0"))[-1]
runtime = sorted((Path(dotnet).parent / "shared/Microsoft.NETCore.App").glob("8.*"))[-1].name
with tempfile.TemporaryDirectory(prefix="RTLC-Nima-LoaderTest-") as d:
    p=Path(d)
    source=p/"Test.cs"; source.write_text(stub+method+tail, encoding="utf-8")
    bundle=p/"test.bin"; bundle.write_bytes(b"RTLC_TEST_ONLY")
    for mode in ("present","missing"):
        dst=p/f"{mode}.dll"
        cmd=[dotnet,str(sdk),"/nologo","/nostdlib+","/target:exe",f"/out:{dst}",*[f"/reference:{file}" for file in ref.glob("*.dll")]]
        if mode=="present": cmd.append(f"/resource:{bundle},RTLC.AmINima.RussianTranslation.rtlc-video.bundle")
        cmd.append(str(source))
        subprocess.run(cmd, check=True)
        dst.with_suffix(".runtimeconfig.json").write_text(json.dumps({"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":runtime}}}))
        subprocess.run([dotnet,str(dst),*["missing" for _ in range(mode=="missing")]],check=True)
