"""Run production ApprovedCask.cs against non-graphical lifecycle stubs. No Unity/game launch."""
import subprocess,tempfile,shutil,json
from pathlib import Path
r=Path(__file__).resolve().parents[1]
src=r/'src/RTLC.AmINima.RussianTranslation/ApprovedCask.cs'
pack=r/'localization/Textures/ApprovedCask'
cs=r'''
using System; using System.Collections.Generic; using UnityEngine; using UnityEngine.Rendering; using RTLC.AmINima.RussianTranslation;
namespace UnityEngine.Rendering {
 public struct ScriptableRenderContext{}
 public static class GraphicsSettings {public static object currentRenderPipeline=new object();}
 public static class RenderPipelineManager {
  public static event Action<ScriptableRenderContext,List<Camera>> beginContextRendering,endContextRendering;
  public static void Begin(){beginContextRendering?.Invoke(new ScriptableRenderContext(),new List<Camera>{new Camera(),new Camera()});}
  public static void End(){endContextRendering?.Invoke(new ScriptableRenderContext(),new List<Camera>());}
 }}
namespace UnityEngine {
 public class Object {public bool destroyed;public string name;public HideFlags hideFlags;public static void Destroy(Object v){v.destroyed=true;}}
 public enum HideFlags {None,HideAndDontSave} public enum TextureFormat {RGBA32} public enum SpriteDrawMode {Simple,Sliced}
 public enum SpriteMeshType {FullRect} public enum TextureWrapMode {Clamp} public enum FilterMode {Bilinear}
 public class Texture2D : Object {
  public static int Created;
  public int width,height,anisoLevel;public FilterMode filterMode;public TextureWrapMode wrapMode;
  public Texture2D(int w,int h,TextureFormat f,bool mip,bool linear){width=w;height=h;Created++;if(mip||linear)throw new Exception();}
 }
 public struct Vector2 {public float x,y; public Vector2(float xx,float yy){x=xx;y=yy;}}
 public struct Vector4 {}
 public struct Rect {public float width,height; public Rect(float x,float y,float w,float h){width=w;height=h;}}
 public class Sprite : Object {public Texture2D texture; public Rect rect;public Vector2 pivot;public float pixelsPerUnit;public Vector4 border;
  public static Sprite Create(Texture2D t,Rect r,Vector2 p,float ppu,int e,SpriteMeshType m,Vector4 border,bool physics){
   if(r.width!=2048||r.height!=1296||p.x!=.5f||p.y!=.5f||physics||m!=SpriteMeshType.FullRect)throw new Exception("geometry");
   return new Sprite{texture=t,rect=r,pivot=new Vector2(p.x*r.width,p.y*r.height),pixelsPerUnit=ppu,border=border};
  }}
 public static class ImageConversion {public static bool LoadImage(Texture2D t,byte[] b,bool noCPU){if(!noCPU||b[1]!=0x50)throw new Exception("png");t.width=2048;t.height=1296;return true;}}
 public struct Scene {public bool isLoaded; public bool IsValid()=>isLoaded;}
 public class GameObject:Object {public Scene scene=new Scene{isLoaded=true};public bool activeInHierarchy=true;public Transform transform;}
 public class Transform:Object {public Transform parent;public Animator animator;public T GetComponent<T>() where T:class{return animator as T;}}
 public class Animator:Object {public RuntimeAnimatorController runtimeAnimatorController;}
 public class RuntimeAnimatorController:Object {}
 public class SpriteRenderer:Object {public GameObject gameObject;public Transform transform=>gameObject.transform;public SpriteDrawMode drawMode;public bool enabled=true;public Sprite sprite;}
 public static class Resources {public static SpriteRenderer[] Loaded=new SpriteRenderer[0];public static T[] FindObjectsOfTypeAll<T>(){return (T[])(object)Loaded;}}
 public static class Mathf {public static float Abs(float x)=>Math.Abs(x);}
 public static class Time{public static float realtimeSinceStartup;}
 public class Camera:Object{public static event Action<Camera> onPreCull,onPostRender; public static void Begin(){onPreCull?.Invoke(new Camera());}public static void End(){onPostRender?.Invoke(new Camera());}}
}
namespace RTLC.AmINima.RussianTranslation {public static class Plugin{public static Logger Log=new Logger();}public class Logger{public int warnings;public void LogInfo(string t){} public void LogWarning(string t){warnings++;}}}
class Check {
 static int n;
 static void Assert(bool b,string tag){n++;if(!b)throw new Exception(tag);}
 static Sprite Make(string name="Cask_Frame__5.1",string atlas="sactx-5-4096x4096-DXT5|BC3-Cask Ending Frames-b7aea1df") {
  return new Sprite {name=name,texture=new Texture2D(4096,4096,TextureFormat.RGBA32,false,false){name=atlas},rect=new Rect(0,0,2048,1296),pivot=new Vector2(1024,648),pixelsPerUnit=42.0706672668457f};
 }
 static SpriteRenderer Render(Sprite stock,string objectName="Fullscreen Sprite Front 1",string rootName="2_Cask Of Amonti-Nima(Clone)",string controllerName="Cask Of Amonti-Nima"){
  return new SpriteRenderer {sprite=stock,gameObject=new GameObject{name=objectName,transform=new Transform {parent=new Transform{name=rootName,animator=new Animator{runtimeAnimatorController=new RuntimeAnimatorController{name=controllerName}}}}}};
 }
 public static void Main(string[] args){
  var first=Make();var second=Make("Cask_Frame__5.2");var third=Make("Cask_Frame__5.3");var neighbor=Make("Cask_Frame__4_Hands");
  var controlled=Render(first);var bg=Render(second,"Fullscreen Sprite BG");var irrelevant=Render(first,"Black BG");
  var impostor=Render(first,rootName:"Unrelated");var wrongController=Render(first,controllerName:"Other");
  var wrongTex=Render(Make(atlas:"Other"));var wrongGeometry=Render(Make());wrongGeometry.sprite.pixelsPerUnit=23;
  var disabled=Render(first,"Fullscreen Sprite Front 2");disabled.enabled=false;
  var wrongMode=Render(first,"Fullscreen Sprite Front 2");wrongMode.drawMode=SpriteDrawMode.Sliced;
  Resources.Loaded=new[]{controlled,bg,irrelevant,impostor,wrongController,wrongTex,wrongGeometry,disabled,wrongMode};
  ApprovedCask.Initialize(true);RenderPipelineManager.Begin();Assert(controlled.sprite==first,"developer no patch");RenderPipelineManager.End();
  ApprovedCask.Initialize(false);int created=Texture2D.Created;
  RenderPipelineManager.Begin();
  if(args.Length==1){Assert(controlled.sprite==first,"bad data should not change stock");Assert(Plugin.Log.warnings==1,"bad data warning");RenderPipelineManager.End();RenderPipelineManager.Begin();Assert(Plugin.Log.warnings==1,"no retry invalid data");RenderPipelineManager.End();Console.WriteLine("PASS corrupt resource");return;}
  Assert(controlled.sprite!=first&&controlled.sprite.name=="RTLC_Cask_Sprite_1","first replaced");
  var prepared=controlled.sprite;Assert(bg.sprite.name=="RTLC_Cask_Sprite_2","bg replaced");
  Assert(irrelevant.sprite==first&&impostor.sprite==first&&wrongController.sprite==first&&wrongTex.sprite.name=="Cask_Frame__5.1"&&wrongGeometry.sprite.pixelsPerUnit==23&&disabled.sprite==first&&wrongMode.sprite==first,"scope guards");
  Camera.Begin();Camera.End();Assert(controlled.sprite==prepared,"built-in callbacks ignored under URP");
  RenderPipelineManager.Begin();RenderPipelineManager.End();Assert(controlled.sprite==prepared,"nested render context");
  RenderPipelineManager.End();Assert(controlled.sprite==first&&bg.sprite==second,"all cameras complete, restore original");
  controlled.sprite=third;RenderPipelineManager.Begin();Assert(controlled.sprite.name=="RTLC_Cask_Sprite_3","next Animator native frame");
  controlled.sprite=neighbor;RenderPipelineManager.End();Assert(controlled.sprite==neighbor,"do not rewind legitimate callback assignment");
  RenderPipelineManager.Begin();Assert(controlled.sprite==neighbor,"neighbor untouched");RenderPipelineManager.End();
  Assert(Texture2D.Created==created+3,"only 3 textures on demand");
  controlled.sprite=first;RenderPipelineManager.Begin();Assert(controlled.sprite==prepared,"reuse exact donor");ApprovedCask.Recover();Assert(controlled.sprite==first,"restore aborted context");RenderPipelineManager.End();
  GraphicsSettings.currentRenderPipeline=null;Camera.Begin();Camera.Begin();Camera.End();Assert(controlled.sprite==prepared,"nested builtin");Camera.End();Assert(controlled.sprite==first,"builtin restore");
  var late=Render(third,"Fullscreen Sprite Front 3");Resources.Loaded=new[]{late};Time.realtimeSinceStartup=2;Camera.Begin();Assert(late.sprite.name=="RTLC_Cask_Sprite_3","late fallback discovery");Camera.End();Assert(late.sprite==third,"late restore");
  Camera.Begin();ApprovedCask.Shutdown();Assert(late.sprite==third&&prepared.destroyed&&prepared.texture.destroyed,"shutdown restore then destroy");
  Camera.Begin();Assert(late.sprite==third,"unsubscribed");Camera.End();Assert(Plugin.Log.warnings==0,"warnings");
  Console.WriteLine("PASS "+n+" lifecycle/geometry/scope assertions");
 }}
'''
dot=Path(shutil.which('dotnet'));csc=dot.parent/'sdk/11.0.101/Roslyn/bincore/csc.dll'
refs=sorted((dot.parent/'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
runtime=sorted((dot.parent/'shared/Microsoft.NETCore.App').glob('8.*'))[-1].name
with tempfile.TemporaryDirectory() as d:
 p=Path(d);probe=p/'Probe.cs';probe.write_text(cs,encoding='utf-8')
 for corrupt in (False,True):
  paths=[pack/f'frame{i}.png' for i in range(1,4)]
  if corrupt:
   res=p/'bad.png';b=bytearray(paths[0].read_bytes());b[-1]^=1;res.write_bytes(b);paths[0]=res
  dll=p/'Test.dll'
  subprocess.run([dot,csc,'/nologo','/nostdlib+','/target:exe',f'/out:{dll}',*[f'/reference:{z}' for z in refs.glob('*.dll')],*[f'/resource:{res},RTLC.AmINima.RussianTranslation.cask.frame{i}.png' for i,res in enumerate(paths,1)],src,probe],check=True)
  dll.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net8.0','framework':{'name':'Microsoft.NETCore.App','version':runtime}}}))
  subprocess.run([dot,dll]+(['corrupt'] if corrupt else []),check=True)
