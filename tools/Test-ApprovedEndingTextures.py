"""Offline branch and lifecycle tests for the actual approved BC1 texture loader; no Unity launch."""
from pathlib import Path
import tempfile, subprocess, shutil, sys, json

root=Path(__file__).resolve().parents[1]
src=root/"src/RTLC.AmINima.RussianTranslation"
candidate=root/"audit/release-20261230/approved-endings-219"
manifest=json.loads((root/"localization/Textures/ApprovedEndings/manifest.json").read_text())
rows=manifest["textures"]
snippets="\n".join(f'TestOne("{r["name"]}", {r["width"]}, {r["height"]}, {i+1});' for i,r in enumerate(rows))
stub=r'''
using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using RTLC.AmINima.RussianTranslation;
using UnityEngine;
namespace UnityEngine.Experimental.Rendering { public enum GraphicsFormat { RGBA_DXT1_SRGB, Wrong } }
namespace UnityEngine.Rendering { [Flags] public enum CopyTextureSupport { None=0, Basic=1 } }
namespace UnityEngine
{
    using UnityEngine.Experimental.Rendering;
    using UnityEngine.Rendering;
    public class Object {public bool destroyed; public static void Destroy(Object ob){ob.destroyed=true;}}
    public enum TextureFormat { DXT1, RGBA32 }
    public class Texture2D : Object {
        public static int SourcesCreated=0;
        public string name;
        public int width,height,mipmapCount=1,Id;
        public TextureFormat format=TextureFormat.DXT1;
        public GraphicsFormat graphicsFormat=GraphicsFormat.RGBA_DXT1_SRGB;
        public bool isReadable;
        public bool transferred;
        public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear){
            width=w;height=h;format=f;isReadable=true;SourcesCreated++;
            if(mip||linear) throw new Exception("wrong source construction");
        }
        public Texture2D(string n,int w,int h,int id) {name=n;width=w;height=h;Id=id;}
        public int GetInstanceID()=>Id;
        public void LoadRawTextureData(byte[] data) {if(data.Length!=width*height/2)throw new Exception("wrong raw length");}
        public void Apply(bool mip,bool noCPU) {if(mip||!noCPU)throw new Exception("wrong upload");isReadable=false;}
    }
    public static class Graphics {
        public static int Copies;
        public static void CopyTexture(Texture2D src,Texture2D dst){
            if(src.isReadable||dst.isReadable||src.graphicsFormat!=dst.graphicsFormat||src.width!=dst.width||src.height!=dst.height||src.mipmapCount!=dst.mipmapCount)throw new Exception("incompatible copy");
            dst.transferred=true;Copies++;
        }
    }
    public static class SystemInfo {public static CopyTextureSupport copyTextureSupport=CopyTextureSupport.Basic;}
    public static class Time { public static float realtimeSinceStartup; }
    public static class Resources {
        public static Texture2D[] loaded = new Texture2D[0];
        public static int Scans;
        public static T[] FindObjectsOfTypeAll<T>() {Scans++; return (T[])(object)loaded;}
    }
}
namespace RTLC.AmINima.RussianTranslation {
    public static class Plugin {public static Logger Log=new Logger();}
    public class Logger {public int Warnings,Infos; public void LogInfo(string s){Infos++;} public void LogWarning(string s){Warnings++;}}
}
public static class Probe {
    private static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
    private static void TestOne(string name,int w,int h,int id){
        var texture=new Texture2D(name,w,h,id);
        int before=Graphics.Copies,created=Texture2D.SourcesCreated;
        Require(ApprovedEndingTextures.Handles(texture),"unknown "+name);
        Require(ApprovedEndingTextures.Apply(texture)&&texture.transferred,"failed "+name);
        Require(Graphics.Copies==before+1 && Texture2D.SourcesCreated==created+1,"not lazy/on-demand "+name);
        Require(!ApprovedEndingTextures.Apply(texture)&&Graphics.Copies==before+1,"repeat copy "+name);
    }
    public static void Main(string[] args) {
        string pack=args[0], invalid=args[1];
        ApprovedEndingTextures.Initialize(invalid,false);
        Require(!ApprovedEndingTextures.Handles(new Texture2D("0_1.8_closed",2048,1152,1)),"invalid pack registered");
        ApprovedEndingTextures.Initialize(pack,true);
        Require(!ApprovedEndingTextures.Handles(new Texture2D("0_1.8_closed",2048,1152,1)),"developer override ignored");
        ApprovedEndingTextures.Initialize(pack,false);
        Require(Texture2D.SourcesCreated==0 && Graphics.Copies==0,"eager upload");
        /* TEST_ROWS */
        Require(Graphics.Copies==89 && Texture2D.SourcesCreated==89,"expected all 89 unique");
        // Distinct same-name original reuses cache; recycled ID may not skip fresh original.
        var duplicate=new Texture2D("0_1.8_closed",2048,1152,1);
        Require(ApprovedEndingTextures.Apply(duplicate)&&Graphics.Copies==90&&Texture2D.SourcesCreated==89,"ID reuse/cache");
        var wrong = new Texture2D("0_1.8_closed",1024,1152,1000);
        Require(!ApprovedEndingTextures.Apply(wrong),"wrong dimensions");
        wrong.width=2048; wrong.format=TextureFormat.RGBA32;
        Require(!ApprovedEndingTextures.Apply(wrong),"wrong format");
        wrong.format=TextureFormat.DXT1; wrong.graphicsFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.Wrong;
        Require(!ApprovedEndingTextures.Apply(wrong),"wrong color space");
        wrong.graphicsFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.RGBA_DXT1_SRGB;wrong.mipmapCount=2;
        Require(!ApprovedEndingTextures.Apply(wrong),"wrong mip count");
        wrong.mipmapCount=1;wrong.isReadable=true;
        Require(!ApprovedEndingTextures.Apply(wrong),"unexpected readable original");
        Require(!ApprovedEndingTextures.Handles(new Texture2D("AssimilationStab_0036",1920,1080,1100)),"unapproved neighboring frame");
        Require(!ApprovedEndingTextures.Handles(new Texture2D("0_1",2048,1152,1101)),"dotted key truncated");
        ApprovedEndingTextures.SetHookActive(true); int scans=Resources.Scans;
        for(int i=0;i<100;i++) ApprovedEndingTextures.Pump();
        Require(Resources.Scans==scans,"normal-path periodic scans");
        var late=new Texture2D("AssimilationStab_0000",1920,1080,2000);
        Resources.loaded = new[]{late};
        ApprovedEndingTextures.BeforeAddressableCallback();
        Require(late.transferred && Resources.Scans==scans+1,"late callback");
        var background=new Texture2D("AssimilationStab_0001",1920,1080,2001);
        Resources.loaded = new[]{background};
        var thread=new Thread(ApprovedEndingTextures.BeforeAddressableCallback); thread.Start();thread.Join();
        Require(!background.transferred,"worker-thread Unity scan");
        ApprovedEndingTextures.Pump();
        Require(background.transferred,"pending main-thread scan");
        ApprovedEndingTextures.SetHookActive(false); scans=Resources.Scans;
        Time.realtimeSinceStartup=1;
        for(int i=0;i<100;i++) ApprovedEndingTextures.Pump();
        Require(Resources.Scans==scans+1,"fallback repeated scans");
        Time.realtimeSinceStartup=2.1f; ApprovedEndingTextures.Pump();
        Require(Resources.Scans==scans+2,"fallback did not retry");
        ApprovedEndingTextures.Shutdown();
        Require(!ApprovedEndingTextures.Handles(late),"shutdown");
        Console.WriteLine("PASS 89 exact names, lazy uploads, no duplicate copies, ID reuse, format / geometry / mip / color / readability fail closed, unapproved and dotted name guards, unopened developer pack, corrupt pack, late event, main-thread defer, throttle, shutdown.");
    }
}
'''
dotnet=shutil.which("dotnet")
sdk=Path(dotnet).parent/"sdk/11.0.101/Roslyn/bincore/csc.dll"
ref=sorted((Path(dotnet).parent/"packs/Microsoft.NETCore.App.Ref").glob("8.*/ref/net8.0"))[-1]
runtime=sorted((Path(dotnet).parent/"shared/Microsoft.NETCore.App").glob("8.*"))[-1].name
with tempfile.TemporaryDirectory(prefix="RTLC-ApprovedTextureTests-") as d:
    p=Path(d); invalid=p/"invalid";invalid.mkdir();(invalid/"rtlc-approved-textures.pack").write_bytes(b"bad")
    test=p/"Test.cs";test.write_text(stub.replace("/* TEST_ROWS */",snippets),encoding="utf-8")
    dll=p/"Probe.dll"
    subprocess.run([dotnet,str(sdk),"/nologo","/nostdlib+","/target:exe",f"/out:{dll}",*[f"/reference:{file}" for file in ref.glob("*.dll")],str(src/"ApprovedEndingTextures.cs"),str(src/"ApprovedEndingTextures.Index.cs"),str(test)],check=True)
    dll.with_suffix(".runtimeconfig.json").write_text(json.dumps({"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":runtime}}}))
    subprocess.run([dotnet,str(dll),str(candidate),str(invalid)],check=True)
