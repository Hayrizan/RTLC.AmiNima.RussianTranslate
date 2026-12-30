"""Copy approved Cask PNGs into transparent full-canvas sprites, verified from current stock mesh/atlas. No game writes."""
from pathlib import Path
import argparse,hashlib,io,json,math
from PIL import Image
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
import numpy as np
ROOT=Path(__file__).resolve().parents[1]
MEDIA=ROOT/"localization/Textures/ApprovedCask"
APPROVED={
 "Cask_Frame__5.1":("c0f5a788681f1d68fd9cc5d775ca623ecd232f9a312b4e9d28a0fe9e6b41982c", -5008817711652690113),
 "Cask_Frame__5.2":("a0535813a452857af5546543ef6b1204f81992632b8866ed07fb6c484c3efec1", -7529568946015692897),
 "Cask_Frame__5.3":("352e6b7dfb372b9e3db744075cf911e4d7a40858b489de364d2c10a0520bddd2", -5178866360462222595),
}
def sha(b):return hashlib.sha256(b).hexdigest()
def save(p,data):
 if p.exists():assert p.read_bytes()==data, str(p)
 else:p.write_bytes(data)
def main(game):
 bundle=game/"Am I Nima_Data/StreamingAssets/aa/StandaloneWindows64/endings_assets_all_48290cf5535a328140f610d3800962fb.bundle"
 assert sha(bundle.read_bytes())=="0939b30b30da5d37116b6397d3a690ecf0fa4b410d00bfbcce780a711a4471b2"
 env=UnityPy.load(str(bundle)); objs={o.path_id:o for o in env.objects}
 clip=objs[-4889020732242629201].read(); assert clip.m_Name=="state 2"
 cliprefs=[v.m_PathID for v in clip.m_ClipBindingConstant.pptrCurveMapping]
 manifest=[]
 for i,(name,(h,pid)) in enumerate(APPROVED.items(),1):
  source=MEDIA/(name+".png");assert sha(source.read_bytes())==h
  sprite=objs[pid].read();assert sprite.m_Name==name and cliprefs[7+i]==pid
  atlas=sprite.m_SpriteAtlas.read();d=next(v for k,v in atlas.m_RenderDataMap if k==sprite.m_RenderDataKey)
  tex=d.texture.read()
  assert tex.m_Name=="sactx-5-4096x4096-DXT5|BC3-Cask Ending Frames-b7aea1df"
  assert sha(tex.get_image_data())=="173b57505c0f4813d150020fb92dcfae532b7dee7c517e27d054d5e6b9344bc9"
  assert (sprite.m_Rect.width,sprite.m_Rect.height,sprite.m_Pivot.x,sprite.m_Pivot.y)==(2048,1296,.5,.5)
  im=Image.open(source);assert im.mode=="RGBA" and im.size==sprite.image.size
  m=MeshHandler(sprite.m_RD,sprite.object_reader.version);m.process()
  xy=np.array(m.m_Vertices)[:,:2]; minpos=xy.min(axis=0)*sprite.m_PixelsToUnits
  origin=minpos+np.array((sprite.m_Rect.width/2,sprite.m_Rect.height/2))
  print(name, origin, [d.textureRectOffset.x,d.textureRectOffset.y],flush=True)
  assert np.max(np.abs(origin-[d.textureRectOffset.x,d.textureRectOffset.y]))<.25
  x,y=map(round,origin);box=(x,1296-y-im.height,x+im.width,1296-y)
  assert box[0]>=0 and box[1]>=0 and box[2]<=2048 and box[3]<=1296
  canvas=Image.new("RGBA",(2048,1296));canvas.paste(im,box[:2]);assert canvas.crop(box).tobytes()==im.tobytes()
  ref=np.array(canvas);assert np.count_nonzero(ref[:,:,3])==np.count_nonzero(np.array(im)[:,:,3])
  out=io.BytesIO();canvas.save(out,format="PNG",compress_level=9);data=out.getvalue()
  p=MEDIA/(f"frame{i}.png");save(p,data)
  manifest.append(dict(name=name,png_sha256=h,canvas=p.name,canvas_sha256=sha(data),canvas_rgba_sha256=sha(canvas.tobytes()),canvas_bytes=len(data),sprite_pid=pid,clip_pptr_index=7+i,mesh_offset=list(origin),rounded_offset=[x,y],max_offset_error_px=float(np.max(np.abs(origin-[x,y]))),top_left=list(box[:2]),size=list(im.size),ppu=sprite.m_PixelsToUnits,full_canvas=[2048,1296],pivot=[0.5,0.5],packed_settings=d.settingsRaw))
 save(MEDIA/"manifest.json",(json.dumps(manifest,indent=2)+"\n").encode())
 print(json.dumps(manifest,indent=2))
if __name__=="__main__":
 p=argparse.ArgumentParser(description=__doc__);p.add_argument("--game",required=True,type=Path);main(p.parse_args().game)
