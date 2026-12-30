"""Pack three signed-off drawings against the installed Steam game, with zero game writes.
Pillow, numpy, UnityPy and texture2ddecoder are required. Keeps unaffected BC3 alpha and RGB blocks verbatim."""
import argparse,hashlib,io,json,struct
from pathlib import Path
import numpy as np
from PIL import Image
import UnityPy,texture2ddecoder,etcpak

ROOT=Path(__file__).resolve().parents[1]
MEDIA=ROOT/"localization/Textures/ApprovedDrawings"
APPROVED={
 "BestFriendTest_PetRock":("081ffd81653dce161e09599925e0c8b560a8cf7ad0d601023ce018f5473eddfc",216),
 "BestFriendTest_Swimteam":("7012c64d821fc0e84a6ab0fd05479af0919ae4fefd7cc6e4a9fb364871aa907f",180),
 "EmotionTest_Disgust_Waste_Filth":("3c3410886c8d92e0e83e5eeea79ccf68482b199c63a826b289c38e906dc948ce",292),
}
def sha(data): return hashlib.sha256(data).hexdigest()
def decode(raw): return np.asarray(Image.frombytes("RGBA",(1400,800),texture2ddecoder.decode_bc3(raw,1400,800),"raw","BGRA").transpose(Image.Transpose.FLIP_TOP_BOTTOM))
def sameblocks(same):return same[::-1].reshape(200,4,350,4).all(axis=(1,3)).ravel()
def pack(game):
 path=game/"Am I Nima_Data"/"data.unity3d"
 gamehash=sha(path.read_bytes())
 if gamehash!="18046a4f07de35d912e1841314fe12215807c77f10ecbd47a1acdad5f0666ef5": raise ValueError("Unverified stock build")
 env=UnityPy.load(str(path)); assets={f.name:f for f in env.assets}
 level=assets["level2"]; shared=assets["sharedassets2.assets"]
 ctrl=level.objects[9187]; raw=ctrl.get_raw_data()
 assert ctrl.type.name=="MonoBehaviour" and len(raw)==656
 res=bytearray();rows=[]
 for name,(expected,ptrpos) in sorted(APPROVED.items()):
  src=MEDIA/(name+".png"); assert sha(src.read_bytes())==expected
  ext,spid=struct.unpack_from("<iq",raw,ptrpos)
  assert level.externals[ext-1].path=="sharedassets2.assets"
  sp=shared.objects[spid].read()
  assert sp.m_Name==name and sp.m_RD.texture.m_FileID==0 and not sp.m_SpriteAtlas.m_PathID
  assert (sp.m_Rect.x,sp.m_Rect.y,sp.m_Rect.width,sp.m_Rect.height)==(0,0,1400,800)
  txid=sp.m_RD.texture.m_PathID; tex=shared.objects[txid].read()
  assert (tex.m_Name,tex.m_Width,tex.m_Height,tex.m_TextureFormat,tex.m_MipCount,tex.m_ColorSpace,tex.m_IsReadable)==(name,1400,800,12,1,1,False)
  stock=bytes(tex.get_image_data()); assert len(stock)==1120000
  i=Image.open(src); assert i.mode=="RGBA" and i.size==(1400,800)
  ref=np.asarray(i);orig=decode(stock);assert np.array_equal(orig,np.asarray(tex.image.convert("RGBA")))
  dds=io.BytesIO(); i.transpose(Image.Transpose.FLIP_TOP_BOTTOM).save(dds,format="DDS",pixel_format="DXT5"); dds=dds.getvalue()
  assert len(dds)==1120128 and dds[84:88]==b"DXT5"
  payload=np.frombuffer(dds[128:],dtype=np.uint8).reshape(-1,16).copy()
  old=np.frombuffer(stock,dtype=np.uint8).reshape(-1,16)
  az=sameblocks(ref[:,:,3]==orig[:,:,3]);rgb=sameblocks((ref[:,:,:3]==orig[:,:,:3]).all(axis=2))
  # Per-block best of the known encoders and stock. Alpha and RGB are separable in BC3.
  # Measure displayed RGB error (squared, alpha-weighted); strict improvements only.
  def errors(blocks):
   d=decode(blocks.tobytes())[:,:,:3].astype(np.int32)-ref[:,:,:3].astype(np.int32)
   e=(d*d).sum(axis=2)*ref[:,:,3].astype(np.int64)
   return e[::-1].reshape(200,4,350,4).sum(axis=(1,3)).ravel()
  best=errors(payload)
  alt_raw=etcpak.compress_bc3(i.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes(),1400,800)
  for alt in (np.frombuffer(alt_raw,dtype=np.uint8).reshape(-1,16),old):
   error=errors(alt);win=error<best
   payload[win,8:]=alt[win,8:];best=np.minimum(best,error)
  payload[az,:8]=old[az,:8];payload[rgb,8:]=old[rgb,8:]; data=payload.tobytes()
  got=decode(data);err=got.astype(np.float32)-ref
  # Colors on fully transparent pixels do not contribute to a displayed image.
  visible=ref[:,:,3]>0
  mae=float(np.abs(err[visible,:3]).mean());mse=float(np.square(err[visible,:3]).mean())
  psnr=None if mse==0 else float(10*np.log10(255**2/mse))
  amax=int(np.abs(err[:,:,3]).max())
  assert mae<5 and (psnr is None or psnr>=32)
  rows.append(dict(name=name,png_sha256=expected,showDrawing={180:12,216:15,292:23}[ptrpos],controller=9187,ptr_offset=ptrpos,sprite=spid,texture=txid,stock_sha256=sha(stock),payload_sha256=sha(data),resource_offset=len(res),bytes=len(data),preserved_color_blocks=int(rgb.sum()),preserved_alpha_blocks=int(az.sum()),total_blocks=int(az.size),visible_rgb_mae=mae,visible_rgb_psnr_db=psnr,alpha_max_error=amax,alpha_mae=float(np.abs(err[:,:,3]).mean()),png_alpha_equal_to_stock=bool(np.all(ref[:,:,3]==orig[:,:,3]))))
  res+=data
 return bytes(res),dict(stock_file_sha256=gamehash,stock_format="BC3/DXT5 sRGB, 1400x800, 1 mip, non-readable",sha256=sha(res),bytes=len(res),drawings=rows)
if __name__=="__main__":
 p=argparse.ArgumentParser(description=__doc__);p.add_argument("--game",required=True,type=Path);p.add_argument("--out",required=True,type=Path);a=p.parse_args()
 out=a.out.resolve();assert out.is_relative_to(ROOT/"audit") or out==MEDIA
 out.mkdir(parents=True,exist_ok=True)
 data,report=pack(a.game)
 for path,blob in ((out/"approved-drawings.bc3",data),(out/"manifest.json",(json.dumps(report,indent=2)+"\n").encode())):
  if path.exists():assert path.read_bytes()==blob, f"Existing output mismatch: {path}"
  else:path.write_bytes(blob)
 print(json.dumps(report,indent=2))
