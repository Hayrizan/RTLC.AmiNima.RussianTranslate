"""Run production scene loader against non-graphical Unity stubs."""
import subprocess,tempfile,shutil,json
from pathlib import Path
r=Path(__file__).resolve().parents[1]
src=r/'src/RTLC.AmINima.RussianTranslation/ApprovedScenes.cs'
idx=r/'src/RTLC.AmINima.RussianTranslation/ApprovedScenes.Index.cs'
pack=r/'localization/Textures/ApprovedScenes/approved-scenes.raw'
rows=json.loads((pack.parent/'manifest.json').read_text())["textures"]
snips="\n".join(f'ApplyOne("{row["name"]}", {row["width"]}, {row["height"]}, TextureFormat.'+{4:"RGBA32",10:"DXT1",12:"DXT5"}[row["format"]]+');' for row in rows)
cs=r'''
using System; using System.Threading; using UnityEngine; using UnityEngine.Rendering; using UnityEngine.Experimental.Rendering; using RTLC.AmINima.RussianTranslation;
namespace UnityEngine.Experimental.Rendering { public enum GraphicsFormat { RGBA_DXT5_SRGB, RGBA_DXT1_SRGB, R8G8B8A8_SRGB, Wrong } }
namespace UnityEngine.Rendering { [Flags] public enum CopyTextureSupport { None=0, Basic=1 } }
namespace UnityEngine {
 using Experimental.Rendering; using Rendering;
 public class Object {public bool destroyed;public static void Destroy(Object v){v.destroyed=true;}}
 public enum HideFlags {None,HideAndDontSave} public enum TextureFormat {DXT5,DXT1,RGBA32}
 public class Texture2D : Object {
  public string name;public int width,height,mipmapCount=1;public HideFlags hideFlags;public bool isReadable; public byte[] raw;
  public TextureFormat format;public GraphicsFormat graphicsFormat;
  public static int Sources;public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear){width=w;height=h;format=f;if(mip||linear)throw new Exception();graphicsFormat=f==TextureFormat.DXT5?GraphicsFormat.RGBA_DXT5_SRGB:f==TextureFormat.DXT1?GraphicsFormat.RGBA_DXT1_SRGB:GraphicsFormat.R8G8B8A8_SRGB;Sources++;}
  public void LoadRawTextureData(byte[] data){raw=data;int len=format==TextureFormat.RGBA32?width*height*4:format==TextureFormat.DXT1?width*height/2:width*height;if(raw.Length!=len)throw new Exception("size");}
  public void Apply(bool mip,bool noCPU){if(mip||!noCPU)throw new Exception();isReadable=false;}
 }
 public static class Graphics {public static int count;public static Texture2D lastDonor;
  public static void CopyTexture(Texture2D a,Texture2D b){if(a==b||a.raw==null||a.destroyed||a.isReadable||a.graphicsFormat!=b.graphicsFormat||a.width!=b.width||a.height!=b.height||a.format!=b.format)throw new Exception();count++;lastDonor=a;}
 }
 public static class SystemInfo {public static CopyTextureSupport copyTextureSupport=CopyTextureSupport.Basic;}
 public static class Resources {public static int Scans;public static Texture2D[] loaded=new Texture2D[0];public static T[] FindObjectsOfTypeAll<T>(){Scans++;return (T[])(object)loaded;}}
 public static class Time{public static float realtimeSinceStartup;}
}
namespace RTLC.AmINima.RussianTranslation {public static class Plugin{public static Logger Log=new Logger();}public class Logger{public int warnings;public void LogInfo(string t){} public void LogWarning(string t){warnings++;}}}
class Check {
 static int n;
 static Texture2D Stock(string s,int w=2048,int h=1152,TextureFormat f=TextureFormat.DXT1){return new Texture2D(w,h,f,false,false){name=s};}
 static void Assert(bool b,string tag){n++;if(!b)throw new Exception(tag);}
 static void Try(Texture2D t,bool reserved,bool changed){int c=Graphics.count;bool applied;Assert(ApprovedScenes.TryApply(t,out applied)==reserved,"reserved");Assert(applied==changed&&Graphics.count==c+(changed?1:0),"copy");}
 static void ApplyOne(string name,int w,int h,TextureFormat f){
  var a=Stock(name,w,h,f);Try(a,true,true);var donor=Graphics.lastDonor;Try(a,true,false);Try(Stock(name,w,h,f),true,true);Assert(donor==Graphics.lastDonor,"reused donor");
 }
 public static void Main(string[] args){
  string name="BasementExploration copy";var first=Stock(name);ApprovedScenes.Initialize(true);Try(first,false,false);ApprovedScenes.Initialize(false);
  Try(Stock("Unapproved"),false,false);Try(Stock("BasementExploration"),false,false);
  Try(Stock("sactx-3-4096x4096-DXT5|BC3-Outlines All-38fa281b",4096,4096,TextureFormat.DXT5),false,false);
  Try(Stock("calendar",2048,1152,TextureFormat.DXT5),true,false);Try(null,false,false);
  var wrong=Stock(name);wrong.width--;Try(wrong,true,false);wrong.width++;wrong.height--;Try(wrong,true,false);wrong.height++;
  wrong.mipmapCount=2;Try(wrong,true,false);wrong.mipmapCount=1;wrong.isReadable=true;Try(wrong,true,false);wrong.isReadable=false;wrong.graphicsFormat=GraphicsFormat.Wrong;Try(wrong,true,false);wrong.graphicsFormat=GraphicsFormat.RGBA_DXT1_SRGB;wrong.format=TextureFormat.DXT5;Try(wrong,true,false);wrong.format=TextureFormat.DXT1;
  SystemInfo.copyTextureSupport=CopyTextureSupport.None;Try(first,true,false);SystemInfo.copyTextureSupport=CopyTextureSupport.Basic;
  ApprovedScenes.SetHookActive(true); int scans=Resources.Scans;
  for(int i=0;i<100;i++) ApprovedScenes.Pump();Assert(Resources.Scans==scans,"normal path no polling");
  if(args.Length>0){Try(first,true,false);Try(first,true,false);Assert(Plugin.Log.warnings==1,"corrupt disabled");Console.WriteLine("PASS corrupt resource");return;}
  /* APPLY_ROWS */
  Assert(Graphics.count==16,"8 originals plus duplicates");
  var bg=Stock(name);Resources.loaded=new[]{bg};var thread=new Thread(ApprovedScenes.RefreshLoaded);thread.Start();thread.Join();Assert(Graphics.count==16,"worker defers");
  ApprovedScenes.Pump();Assert(Graphics.count==17&&Resources.Scans==scans+1,"pending main-thread refresh");
  Resources.loaded=new[]{Stock(name)};ApprovedScenes.RefreshLoaded();Assert(Graphics.count==18,"addressable refresh");
  ApprovedScenes.SetHookActive(false);scans=Resources.Scans;Time.realtimeSinceStartup=1;
  for(int i=0;i<100;i++) ApprovedScenes.Pump();Assert(Resources.Scans==scans+1,"one fallback scan");
  Time.realtimeSinceStartup=2.1f;ApprovedScenes.Pump();Assert(Resources.Scans==scans+2,"next fallback interval");
  var donor=Graphics.lastDonor;ApprovedScenes.Shutdown();Assert(donor.destroyed,"shutdown donor");Try(first,false,false);
  Assert(Plugin.Log.warnings==0,"warnings");Console.WriteLine("PASS "+n+" native format, identity, all exact names, duplicates, outline/calendar mismatch, corruption, thread, refresh, throttle and shutdown assertions");
 }}
'''.replace("/* APPLY_ROWS */",snips)
dot=Path(shutil.which('dotnet'));csc=dot.parent/'sdk/11.0.101/Roslyn/bincore/csc.dll'
refs=sorted((dot.parent/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
runtime=sorted((dot.parent/'shared/Microsoft.NETCore.App').glob('8.*'))[-1].name
with tempfile.TemporaryDirectory() as d:
 p=Path(d);probe=p/'Probe.cs';probe.write_text(cs,encoding='utf-8')
 for corrupt in (False,True):
  res=pack
  if corrupt:
   res=p/'bad.raw';b=bytearray(pack.read_bytes());b[0]^=1;res.write_bytes(b)
  dll=p/'Test.dll'
  subprocess.run([dot,csc,'/nologo','/nostdlib+','/target:exe',f'/out:{dll}',*[f'/reference:{z}' for z in refs.glob('*.dll')],f'/resource:{res},RTLC.AmINima.RussianTranslation.approved-scenes.raw',src,idx,probe],check=True)
  dll.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':runtime}}}))
  subprocess.run([dot,dll]+(['corrupt'] if corrupt else []),check=True)
