"""Exercise the actual production ApprovedDrawings.cs with small non-graphical Unity stubs."""
import subprocess,tempfile,shutil,json
from pathlib import Path
r=Path(__file__).resolve().parents[1]
src=r/'src/RTLC.AmINima.RussianTranslation/ApprovedDrawings.cs'
pack=r/'localization/Textures/ApprovedDrawings/approved-drawings.bc3'
cs=r'''
using System; using System.Threading; using UnityEngine; using RTLC.AmINima.RussianTranslation;
namespace UnityEngine.Experimental.Rendering { public enum GraphicsFormat { RGBA_DXT5_SRGB, Wrong } }
namespace UnityEngine.Rendering { [Flags] public enum CopyTextureSupport { None=0, Basic=1 } }
namespace UnityEngine {
 using Experimental.Rendering; using Rendering;
 public class Object {public bool destroyed;public static void Destroy(Object v){v.destroyed=true;}}
 public enum HideFlags {None,HideAndDontSave} public enum TextureFormat {DXT5,DXT1}
 public class Texture2D : Object {
  public string name;public int width,height,mipmapCount=1;public HideFlags hideFlags;public bool isReadable; public byte[] raw;
  public TextureFormat format=TextureFormat.DXT5;public GraphicsFormat graphicsFormat=GraphicsFormat.RGBA_DXT5_SRGB;
  public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear){width=w;height=h;format=f;if(mip||linear)throw new Exception();}
  public void LoadRawTextureData(byte[] data){raw=data;if(raw.Length!=1120000)throw new Exception("size");}
  public void Apply(bool mip,bool noCPU){if(mip||!noCPU)throw new Exception();isReadable=false;}
 }
 public static class Graphics {public static int count;public static Texture2D lastDonor;
  public static void CopyTexture(Texture2D a,Texture2D b){if(a==b||a.raw==null||a.destroyed||a.isReadable||a.graphicsFormat!=b.graphicsFormat)throw new Exception();count++;lastDonor=a;}
 }
 public static class SystemInfo {public static CopyTextureSupport copyTextureSupport=CopyTextureSupport.Basic;}
}
namespace RTLC.AmINima.RussianTranslation {public static class Plugin{public static Logger Log=new Logger();}public class Logger{public int warnings;public void LogInfo(string t){} public void LogWarning(string t){warnings++;}}}
class Check {
 static Texture2D Stock(string n){return new Texture2D(1400,800,TextureFormat.DXT5,false,false){name=n};}
 static void Assert(bool b,string tag){if(!b)throw new Exception(tag);}
 static void Try(Texture2D t,bool reserved,bool changed){int c=Graphics.count;bool applied;Assert(ApprovedDrawings.TryApply(t,out applied)==reserved,"reserved");Assert(applied==changed&&Graphics.count==c+(changed?1:0),"copy");}
 public static void Main(string[] args){
  string[] names={"BestFriendTest_PetRock","BestFriendTest_Swimteam","EmotionTest_Disgust_Waste_Filth"};Texture2D a=Stock(names[0]);
  ApprovedDrawings.Initialize(true);Try(a,false,false);ApprovedDrawings.Initialize(false);
  Try(Stock("BedRoomDesk"),false,false); Try(Stock("BestFriendTest_PetRock_copy"),false,false);Try(null,false,false);
  Texture2D b=Stock(names[1]);b.width--;Try(b,true,false);b.width++;b.height--;Try(b,true,false);b.height++;b.isReadable=true;Try(b,true,false);b.isReadable=false;b.format=TextureFormat.DXT1;Try(b,true,false);b.format=TextureFormat.DXT5;b.mipmapCount++;Try(b,true,false);b.mipmapCount--;b.graphicsFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.Wrong;Try(b,true,false);
  SystemInfo.copyTextureSupport=UnityEngine.Rendering.CopyTextureSupport.None;Try(a,true,false);SystemInfo.copyTextureSupport=UnityEngine.Rendering.CopyTextureSupport.Basic;
  var th=new Thread(()=>Try(a,false,false));th.Start();th.Join();
  if(args.Length>0){Try(a,true,false);Try(a,true,false);Assert(Plugin.Log.warnings==1,"corrupt file not disabled");}
  else {Try(a,true,true);Try(a,true,false);var old=Graphics.lastDonor;Try(Stock(names[0]),true,true);Assert(old==Graphics.lastDonor,"recreated identical donor");Try(Stock(names[1]),true,true);Try(Stock(names[2]),true,true);ApprovedDrawings.Shutdown();Assert(old.destroyed,"shutdown donor");Try(a,false,false);Assert(Plugin.Log.warnings==0,"warnings");}
  Console.WriteLine("PASS production loader "+(args.Length>0?"corrupt resource": "3 exact textures / correct transfer / late instance / retry guard / caller-thread / parameters / developer mode / shutdown"));
 }}
'''
dot=Path(shutil.which('dotnet'));csc=dot.parent/'sdk/11.0.101/Roslyn/bincore/csc.dll'
refs=sorted((dot.parent/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
runtime=sorted((dot.parent/'shared/Microsoft.NETCore.App').glob('8.*'))[-1].name
with tempfile.TemporaryDirectory() as d:
 p=Path(d);probe=p/'Probe.cs';probe.write_text(cs,encoding='utf-8')
 for corrupt in (False,True):
  res=pack
  if corrupt:
   res=p/'bad.bc3';b=bytearray(pack.read_bytes());b[0]^=1;res.write_bytes(b)
  dll=p/'Test.dll'
  subprocess.run([dot,csc,'/nologo','/nostdlib+','/target:exe',f'/out:{dll}',*[f'/reference:{z}' for z in refs.glob('*.dll')],f'/resource:{res},RTLC.AmINima.RussianTranslation.approved-drawings.bc3',src,probe],check=True)
  dll.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':runtime}}}))
  subprocess.run([dot,dll]+(['corrupt'] if corrupt else []),check=True)
