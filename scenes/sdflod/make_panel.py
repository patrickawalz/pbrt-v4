import sys; sys.path.insert(0,'../ugp'); import pfm, numpy as np
from PIL import Image, ImageDraw, ImageFont
T={"ref":26.9,"box":19.7,"paperP_blend":19.9,"paperC_blend":183.8,"lod":44.9,"warp0":33.8,"warp1":39.7,"lowonly":8.6,"ref_hard2":15.6,"box_hard2":20.5,"paperP_hard2":13.7,"ref_hard":23.1,"box_hard":15.1,"paperP_hard":12.5}
L={"ref":"reference, blend tree, no proxies","box":"box proxy (earlier)","paperP_blend":"paper placement (P; box proxy below blends)","paperC_blend":"paper proxy C below blends (opt-in, dr=2r)","lod":"LOD node (r=4.3, dr=1.2)","warp0":"normal warp, 0 steps","warp1":"normal warp, 1 step","lowonly":"low detail alone (no warp)","ref_hard2":"reference, all hard unions","box_hard2":"box proxy, all hard unions","paperP_hard2":"paper proxy P, all hard unions","ref_hard":"reference, hard tree of blended clusters","box_hard":"box proxy, same","paperP_hard":"paper placement, same"}
ORDER=["ref","box","paperP_blend","paperC_blend","lod","warp0","warp1","lowonly","ref_hard2","box_hard2","paperP_hard2","ref_hard","box_hard","paperP_hard"]
def rd(n):
    r=pfm.read('%s.pfm'%n); a=np.asarray(r[0] if isinstance(r,tuple) else r,dtype=float)
    return a
refs={"":rd("ref"),"2":rd("ref_hard2"),"h":rd("ref_hard")}
font=ImageFont.load_default(size=13)
tiles=[]
for n in ORDER:
    a=rd(n); b=refs["2"] if n.endswith("hard2") else (refs["h"] if n.endswith("_hard") else refs[""])
    im=np.clip(a,0,1)**(1/2.2); im=(im*255+0.5).astype(np.uint8)
    h,w=im.shape[:2]
    bar=Image.new("RGB",(w,46),(20,20,20)); d=ImageDraw.Draw(bar)
    d.text((4,3),L[n],fill=(255,255,255),font=font)
    d.text((4,24),"volpath indep. 16 spp seed 4  %.1f s  mean %.4f"%(T[n],a.mean()),fill=(255,230,140),font=font)
    t=Image.new("RGB",(w,h+46)); t.paste(Image.fromarray(im),(0,0)); t.paste(bar,(0,h)); tiles.append(t)
    print(n,"mean",a.mean(),"max|d vs ref|",np.abs(a-b).max(),"mean|d|",np.abs(a-b).mean())
w,h=tiles[0].size; cols=4; rows=(len(tiles)+cols-1)//cols
P=Image.new("RGB",(cols*w,rows*h))
for i,t in enumerate(tiles): P.paste(t,((i%cols)*w,(i//cols)*h))
P.save("panel_sdflod.png")
