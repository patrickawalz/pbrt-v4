import numpy as np
from PIL import Image, ImageDraw, ImageFont
def rd(f):
    d=open(f,'rb').read(); p=d.split(b'\n',3); w,h=map(int,p[1].split()); return np.frombuffer(p[3],dtype='<f4')[:w*h*3].reshape(h,w,3)[::-1]
t={}
for l in open('times.txt'):
    if 'seconds=' in l:
        n,s,x=l.split(); t[n]=(int(s.split('=')[1]),float(x.split('=')[1]))
runs=[('gpis_adaptive','GPIS, adaptive step'),('gpis_fixed_0.1','GPIS, fixed step 0.1 length scales'),('scgpis_16','SC GPIS, 16 impulses'),('scgpis_64','SC GPIS, 64 impulses'),('scgpis_64_fixed','SC GPIS, 64 impulses, fixed step')]
f=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',12)
tiles=[]
for n,title in runs:
    im=rd(n+'.pfm'); spp,sec=t[n]
    ldr=(np.clip(im*2,0,1)**(1/2.2)*255).astype(np.uint8)
    pic=Image.fromarray(ldr).resize((ldr.shape[1]*3,ldr.shape[0]*3),Image.NEAREST)
    bar=Image.new('RGB',(pic.width,84),(24,24,24)); d=ImageDraw.Draw(bar)
    d.text((6,4),title,font=f,fill=(255,255,255))
    d.text((6,22),'volpath, independent sampler, seed 4',font=f,fill=(220,220,220))
    d.text((6,40),f'{spp} spp, render time {sec:.0f} s',font=f,fill=(220,220,220))
    d.text((6,58),f'mean {im.mean():.5f}, object region {im[21:71,35:95].mean():.5f}',font=f,fill=(220,220,220))
    o=Image.new('RGB',(pic.width,pic.height+84)); o.paste(pic,(0,0)); o.paste(bar,(0,pic.height)); o.save(n+'_labelled.png'); tiles.append(o)
w=tiles[0].width
panel=Image.new('RGB',((w+8)*3,tiles[0].height*2+8),(0,0,0))
for i,o in enumerate(tiles): panel.paste(o,((i%3)*(w+8),(i//3)*(o.height+8)))
panel.save('gpisunified_panel.png')
