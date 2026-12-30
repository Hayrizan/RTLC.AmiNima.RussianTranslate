"""Build the 89 approved, opaque ending frames as a seekable stock-format BC1 pack.
Requires local UnityPy, Pillow, numpy, texture2ddecoder. Does not use the Unity Editor or modify game files.
"""
import argparse, hashlib, io, json, math, sys
from pathlib import Path
import numpy as np
from PIL import Image
import UnityPy
import texture2ddecoder

ROOT=Path(__file__).resolve().parents[1]
MEDIA=ROOT/"localization/Textures/ApprovedEndings"
PACK="rtlc-approved-textures.pack"
INDEX="ApprovedEndingTextures.Index.cs"
EXPECTED_BUNDLE="endings_assets_all_48290cf5535a328140f610d3800962fb.bundle"

def sha(blob):
    return hashlib.sha256(blob).hexdigest()

def decode(raw,w,h):
    # Unity raw BC1 is bottom-up; the decoded PIL image is restored to source orientation.
    return Image.frombytes("RGBA",(w,h),texture2ddecoder.decode_bc1(raw,w,h),"raw","BGRA").transpose(Image.Transpose.FLIP_TOP_BOTTOM)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game",required=True,type=Path)
    parser.add_argument("--out",required=True,type=Path)
    args=parser.parse_args()
    out=args.out.resolve()
    if not out.is_relative_to(ROOT/"audit") or out.exists():
        raise ValueError("Use a new output directory under this project's audit folder.")
    groups={"BLEACH":(34,2048,1152),"OhWhale":(55,1920,1080)}
    files={}
    for group,(count,w,h) in groups.items():
        paths=sorted((MEDIA/group).glob("*.png"),key=lambda p:p.stem)
        if len(paths)!=count: raise ValueError(f"{group}: expected {count} PNGs")
        for p in paths:
            if p.stem in files: raise ValueError("Duplicate approved name")
            files[p.stem]=(group,p,w,h)
    if set(MEDIA.rglob("*.png"))!={item[1] for item in files.values()}: raise ValueError("Unexpected PNG under approved directory")
    bundle=args.game/"Am I Nima_Data/StreamingAssets/aa/StandaloneWindows64"/EXPECTED_BUNDLE
    env=UnityPy.load(str(bundle))
    originals={}
    for obj in env.objects:
        if obj.type.name!="Texture2D":continue
        texture=obj.read()
        if texture.m_Name not in files:continue
        if texture.m_Name in originals: raise ValueError("Duplicate name in expected endings bundle")
        originals[texture.m_Name]=(obj.path_id,texture)
    if set(originals)!=set(files): raise ValueError("Game mapping mismatch")
    out.mkdir(parents=True)
    records=[]
    offset=0
    digest=hashlib.sha256()
    with (out/PACK).open("xb") as pack:
        for name,(group,p,w,h) in sorted(files.items()):
            # Exact stock BC1 single-mip sRGB geometry, opaque image only.
            pathid,stock=originals[name]
            if (stock.m_Width,stock.m_Height,stock.m_TextureFormat,stock.m_IsReadable,stock.m_MipCount,stock.m_ColorSpace)!=(w,h,10,False,1,1):
                raise ValueError(f"Stock metadata mismatch: {name}")
            im=Image.open(p).convert("RGBA")
            if im.size!=(w,h) or im.getchannel("A").getextrema()!=(255,255): raise ValueError(f"Invalid source image {name}")
            ref=np.array(im)
            # Pillow's DDS writer yields a stock-format DXT1/BC1 payload. Encode bottom-up for Unity.
            raw_dds=io.BytesIO()
            im.convert("RGB").transpose(Image.Transpose.FLIP_TOP_BOTTOM).save(raw_dds,format="DDS",pixel_format="DXT1")
            dds=raw_dds.getvalue()
            byte_count=w*h//2
            if len(dds)!=128+byte_count or dds[84:88]!=b"DXT1": raise ValueError("Invalid DDS payload")
            raw=dds[128:]
            stock_raw=bytes(stock.get_image_data())
            if len(stock_raw)!=byte_count: raise ValueError("Unexpected BC1 stock resource size")
            stock_pixels=np.array(decode(stock_raw,w,h))
            if not np.array_equal(stock_pixels,np.array(stock.image.convert("RGBA"))):
                raise ValueError("Stock decoder orientation mismatch")
            # Preserve the exact stock blocks wherever the approved source reproduces all 16
            # decoded pixels. A block touching any edited pixel is always encoded from approved PNG.
            same_pixels=np.all(ref==stock_pixels,axis=2)[::-1]
            mask=same_pixels.reshape(h//4,4,w//4,4).all(axis=(1,3)).reshape(-1)
            blocks=np.frombuffer(raw,dtype=np.uint8).reshape(-1,8).copy()
            blocks[mask]=np.frombuffer(stock_raw,dtype=np.uint8).reshape(-1,8)[mask]
            raw=blocks.tobytes()
            decoded=np.array(decode(raw,w,h))
            if not np.all(decoded[:,:,3]==255): raise ValueError(f"BC1 alpha regression: {name}")
            diff=decoded[:,:,:3].astype(np.float32)-ref[:,:,:3].astype(np.float32)
            mae=float(np.abs(diff).mean())
            mse=float(np.mean(diff*diff))
            psnr=float(20*math.log10(255/math.sqrt(mse))) if mse else None
            if mae>5 or (psnr is not None and psnr<32): raise ValueError(f"BC1 quality below minimum: {name} MAE={mae}, PSNR={psnr}")
            pack.write(raw);digest.update(raw)
            row={"name":name,"group":group,"file":p.relative_to(MEDIA).as_posix(),"width":w,"height":h,"path_id":str(pathid),"source_sha256":sha(p.read_bytes()),"stock_bc1_sha256":sha(stock_raw),"offset":offset,"bytes":len(raw),"sha256":sha(raw),"unchanged_stock_blocks":int(mask.sum()),"total_blocks":int(mask.size),"mae":round(mae,4),"psnr_db":None if psnr is None else round(psnr,4)}
            records.append(row);offset+=len(raw)
            print(f"{name} {w}x{h} PSNR={psnr:.2f} MAE={mae:.3f} original blocks {mask.sum()}/{mask.size}",flush=True)
    manifest={"format":"raw-dxt1-bc1-srgb-one-mip-bottom-up","stock_bundle":EXPECTED_BUNDLE,"count":89,"bytes":offset,"sha256":digest.hexdigest(),"textures":records}
    (out/"approved-textures-manifest.json").write_text(json.dumps(manifest,indent=2)+"\n",encoding="utf-8")
    lines=["// Generated by tools/Build-ApprovedEndingsPack.py. Do not edit by hand.","namespace RTLC.AmINima.RussianTranslation","{","    internal static partial class ApprovedEndingTextures","    {",f'        private const string PackSha256 = "{digest.hexdigest()}";',f"        private const long PackLength = {offset}L;","        private static Entry[] CreateIndex()","        {","            return new Entry[]","            {"]
    for row in records:
        lines.append('                new Entry("'+row["name"]+'", '+str(row["width"])+', '+str(row["height"])+', '+str(row["offset"])+'L, '+str(row["bytes"])+'),')
    lines+=["            };","        }","    }","}"]
    (out/INDEX).write_text("\n".join(lines)+"\n",encoding="utf-8")
    print(f"PASS pack {offset} B SHA {digest.hexdigest()}, all 89 validated")

if __name__=="__main__":
    try: main()
    except (OSError,ValueError) as exc: sys.exit(f"ERROR: {exc}")
