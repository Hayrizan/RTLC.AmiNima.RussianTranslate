"""Build the 8 exact approved scene images against Steam 1.0.24 textures with no game writes.
Use lossless RGBA where stock RGBA32; otherwise minimum-error native BC1/3 and retain all stock alpha/unchanged blocks.
"""
from pathlib import Path
import argparse,hashlib,io,json
from PIL import Image
import UnityPy,texture2ddecoder,etcpak,numpy as np
ROOT=Path(__file__).resolve().parents[1]
MEDIA=ROOT/"localization/Textures/ApprovedScenes"
# exact signed source files from 2026-12-30 15:55 user acceptance (not stale editing-folder manifest).
APPROVED={
 "Basement_Closet_Toys":("0b94780f4e04130710256e06234155e6f121e2e08f2011eaf328d8dbbd0e917f",97,1524,10),
 "Basement_Corkboard":("9b0762eb18952b566c09f07e54556906fb566deefb72f4ec2880be02589c72d1",650,3396,10),
 "BasementExploration copy":("8a0bac1e2c31dfed2b17d8f93366a2b3f248d67ea5d2a9040e24555c3bf9d3d1",890,4165,10),
 "Bathroom_2_MirrorOpen":("6e08df8a131fc95b89601c42e08f8c7ba670744dfde37472429ad80a91539fb4",140,1642,10),
 "Bunker_BoardCloseup_Right":("662f40e24b56898ddc637f59a4dd8aa8addeef297095c278babf935c8932c7c6",356,2419,12),
 "Bunker_Cans":("e20d99ea350ef46ab028fbb1ef2cf5275153599aa131fea6b8f6c42e9842315f",735,3666,12),
 "calendar":("b23e437b229bea0fc5cda9a9ab228b410d90eef1b290415c1625a53f229938d6",675,3474,4),
 "insidelocker_Night":("12d920deb615a6261248fff1d5d7d16e61ebd2f8787926a2740dcdac344a2425",644,3370,10),
}
def sha(b):return hashlib.sha256(b).hexdigest()
def save(p,data):
 if p.exists():assert p.read_bytes()==data, str(p)
 else:p.write_bytes(data)
def decode(raw,w,h,fmt):
 if fmt==4:return np.asarray(Image.frombytes("RGBA",(w,h),raw).transpose(Image.Transpose.FLIP_TOP_BOTTOM))
 fn=texture2ddecoder.decode_bc1 if fmt==10 else texture2ddecoder.decode_bc3
 return np.asarray(Image.frombytes("RGBA",(w,h),fn(raw,w,h),"raw","BGRA").transpose(Image.Transpose.FLIP_TOP_BOTTOM))
def blocks(x,h,w): return x[::-1].reshape(h//4,4,w//4,4)
def encode(src,stock,w,h,fmt):
 ref=np.array(src); orig=decode(stock,w,h,fmt)
 if fmt==4:return src.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes(),int(np.all(ref==orig,axis=2).sum()),w*h
 bcsize=8 if fmt==10 else 16
 encoded=io.BytesIO()
 flip=src.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
 flip.save(encoded,format="DDS",pixel_format="DXT1" if fmt==10 else "DXT5")
 dds=encoded.getvalue();assert len(dds)==128+w*h//16*bcsize and dds[84:88] in (b"DXT1",b"DXT5")
 old=np.frombuffer(stock,dtype=np.uint8).reshape(-1,bcsize)
 initial=np.frombuffer(dds[128:],dtype=np.uint8).reshape(-1,bcsize)
 etc=(etcpak.compress_bc1 if fmt==10 else etcpak.compress_bc3)(flip.tobytes(),w,h)
 alternative=np.frombuffer(etc,dtype=np.uint8).reshape(-1,bcsize)
 # Choose only strict improvement. For 100% opaque BC1, do not allow any alpha mistakes.
 def errors(b):
  d=decode(b.tobytes(),w,h,fmt).astype(np.int32);e=d[:,:,:3]-ref[:,:,:3]
  error=blocks((e*e).sum(axis=2)*ref[:,:,3].astype(np.int64),h,w).sum(axis=(1,3)).ravel()
  if fmt==10:
   bad=(d[:,:,3]!=255);error[blocks(bad,h,w).any(axis=(1,3)).ravel()]+=10**12
  return error
 best=errors(old);out=old.copy()
 lane=0 if fmt==10 else 8
 for alt in (initial,alternative):
  err=errors(alt); win=err<best;out[win,lane:]=alt[win,lane:];best=np.minimum(best,err)
 # Stock BC3 alpha lanes are exact for all approved inputs.
 if fmt==12:assert np.array_equal(out[:,:8],old[:,:8])
 eq=blocks(np.all(ref[:,:,:3]==orig[:,:,:3],axis=2),h,w).all(axis=(1,3)).ravel()
 assert np.array_equal(out[eq],old[eq])
 return out.tobytes(),int(eq.sum()),len(eq)
def main(game):
 data=game/"Am I Nima_Data/data.unity3d";assert sha(data.read_bytes())=="18046a4f07de35d912e1841314fe12215807c77f10ecbd47a1acdad5f0666ef5"
 env=UnityPy.load(str(data));a=next(a for a in env.assets if a.name=="sharedassets2.assets")
 # Verify duplicates and the stock mapping across every shipped asset bundle; exact name alone never silently maps different art.
 assets={}
 for path in [data,*sorted((data.parent/"StreamingAssets/aa/StandaloneWindows64").glob("*.bundle"))]:
  x=env if path==data else UnityPy.load(str(path))
  for ob in x.objects:
   if ob.type.name!="Texture2D":continue
   name=ob.peek_name()
   if name not in APPROVED:continue
   t=ob.read(); key=(name, path.name,ob.assets_file.name,ob.path_id)
   assets[key]=(t.m_Width,t.m_Height,t.m_TextureFormat,t.m_MipCount,t.m_IsReadable,t.m_ColorSpace,sha(t.get_image_data()))
 rows=[];payload=bytearray()
 for name,(expected,tid,sid,fmt) in sorted(APPROVED.items()):
  source=MEDIA/(name+".png");assert sha(source.read_bytes())==expected
  src=Image.open(source).convert("RGBA")
  t=a.objects[tid].read();s=a.objects[sid].read()
  w,h=src.size;raw=bytes(t.get_image_data())
  assert (t.m_Name,t.m_Width,t.m_Height,t.m_TextureFormat,t.m_MipCount,t.m_IsReadable,t.m_ColorSpace)==(name,w,h,fmt,1,False,1)
  assert (s.m_Name,s.m_SpriteAtlas.m_PathID,s.m_RD.texture.m_PathID,s.m_Rect.width,s.m_Rect.height)==(name,0,tid,w,h)
  routes=[]
  for key,facts in assets.items():
   if key[0]!=name:continue
   assert facts==(w,h,fmt,1,False,1,sha(raw)), (key,facts)
   routes.append(dict(bundle=key[1],assetsfile=key[2],texture_id=key[3],stock_sha256=facts[-1]))
  assert len(routes)==(1 if name=="insidelocker_Night" else 2), routes
  orig=decode(raw,w,h,fmt);ref=np.array(src)
  assert np.array_equal(orig,np.array(t.image.convert("RGBA")))
  assert np.array_equal(orig[:,:,3],ref[:,:,3]),name
  blob,kept,total=encode(src,raw,w,h,fmt);assert len(blob)==len(raw)
  got=decode(blob,w,h,fmt);assert np.array_equal(got[:,:,3],ref[:,:,3])
  cropped=got[:,:,3]>0;diff=got[:,:,:3].astype(np.float32)-ref[:,:,:3]
  mae=float(np.abs(diff[cropped]).mean());mse=float(np.square(diff[cropped]).mean())
  psnr=None if mse==0 else float(10*np.log10(255**2/mse))
  assert mae<5 and (psnr is None or psnr>=32), (name,mae,psnr)
  if fmt==4:assert np.array_equal(got,ref)
  row=dict(name=name,png_sha256=expected,width=w,height=h,format=fmt,sprite_id=sid,texture_id=tid,routes=routes,offset=len(payload),bytes=len(blob),sha256=sha(blob),preserved_unchanged=kept,total=total,metric_unit="pixels" if fmt==4 else "blocks",rgb_mae=mae,rgb_psnr_db=psnr,alpha_exact=True)
  rows.append(row);payload.extend(blob)
  print(name,w,h,fmt,"PSNR",psnr,"MAE",mae,flush=True)
 assert sum(len(r["routes"]) for r in rows)==15
 pack=bytes(payload);report=dict(sha256=sha(pack),bytes=len(pack),count=len(rows),textures=rows)
 save(MEDIA/"approved-scenes.raw",pack);save(MEDIA/"manifest.json",(json.dumps(report,indent=2)+"\n").encode())
 index=["// Generated by Build-ApprovedScenes.py.","namespace RTLC.AmINima.RussianTranslation {", "    internal static partial class ApprovedScenes {","        private const long PackLength = "+str(len(pack))+"L;","        private static Entry[] CreateIndex() { return new Entry[] {"]
 for r in rows:
  fmt={10:"TextureFormat.DXT1, GraphicsFormat.RGBA_DXT1_SRGB",12:"TextureFormat.DXT5, GraphicsFormat.RGBA_DXT5_SRGB",4:"TextureFormat.RGBA32, GraphicsFormat.R8G8B8A8_SRGB"}[r["format"]]
  index.append('            new Entry("'+r["name"]+'", '+str(r["width"])+', '+str(r["height"])+', '+fmt+', '+str(r["offset"])+'L, '+str(r["bytes"])+', "'+r["sha256"]+'"),')
 index.extend(["        }; }","    }","}"])
 index.insert(1,"using UnityEngine;\nusing UnityEngine.Experimental.Rendering;")
 save(MEDIA/"ApprovedScenes.Index.cs",("\n".join(index)+"\n").encode())
 print("PASS",json.dumps({k:v for k,v in report.items() if k!="textures"}))
if __name__=="__main__":
 p=argparse.ArgumentParser(description=__doc__);p.add_argument("--game",required=True,type=Path);main(p.parse_args().game)
