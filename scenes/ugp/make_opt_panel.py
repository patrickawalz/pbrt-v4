import sys,subprocess,numpy as np
from PIL import Image,ImageDraw,ImageFont
sys.path.insert(0,'.')
import pfm
R='/home/claude/work/magi/src/pbrt/cmd/bin/Release/net10.0/imgtool.dll'
def srgb(a):
    a=np.clip(a,0,1); return np.where(a<=0.0031308,12.92*a,1.055*np.power(a,1/2.4)-0.055)
for n in ('conv_mesh','conv_gauss4000','conv_gauss4000opt'):
    subprocess.run(['dotnet',R,'convert','--outfile',n+'.pfm',n+'.exr'],check=True,capture_output=True)
ref=pfm.read('conv_mesh.pfm'); font=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',15); tiles=[]
for n,l,t in (('conv_mesh',['mesh reference'],'12.4 s'),('conv_gauss4000',['4000 Gaussians, no optimisation','(control)'],'31.1 s'),('conv_gauss4000opt',['4000 Gaussians, 150 its of 7.2'],'64 s incl. optimisation')):
    im=pfm.read(n+'.pfm'); p=-10*np.log10(max(np.mean((np.clip(im,0,1)-np.clip(ref,0,1))**2),1e-12))
    lines=l+['volpath mis, 64 spp, seed 3','render %s'%t,'PSNR vs mesh %.2f dB'%p]
    ti=Image.fromarray((srgb(im)*255+.5).astype(np.uint8)); o=Image.new('RGB',(ti.width,ti.height+22*5+6),'white'); o.paste(ti,(0,0)); d=ImageDraw.Draw(o)
    for k,s in enumerate(lines): d.text((4,ti.height+3+20*k),s,fill='black',font=font)
    tiles.append(o)
P=Image.new('RGB',(sum(t.width for t in tiles)+20,tiles[0].height),'white'); x=0
for t in tiles: P.paste(t,(x,0)); x+=t.width+10
P.save('ugp_panel_transmittance_opt.png')
