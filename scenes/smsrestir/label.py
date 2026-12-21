import numpy as np, sys
from PIL import Image, ImageDraw, ImageFont
def rd(f):
    d=open(f,'rb').read(); p=d.split(b'\n',3); w,h=map(int,p[1].split())
    return np.frombuffer(p[3],dtype='<f4')[:w*h*3].reshape(h,w,3)[::-1]
ref=rd('reference_plain_sms.pfm')
times={}
for l in open('times.txt'):
    if 'seconds=' in l:
        n,s,t=l.split(); times[n]=(int(s.split('=')[1]),float(t.split('=')[1]))
runs=[('control_plain_sms','plain SMS'),('partition_prior','partition 16x16 + prior'),('partition_restir','partition + ReSTIR (GRIS)'),('reference_plain_sms','reference plain SMS')]
font=ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf',13)
scale=3
tiles=[]
for n,title in runs:
    img=rd(n+'.pfm'); spp,t=times[n]
    rmse=float(np.sqrt(np.mean((img-ref)**2))) if n!='reference_plain_sms' else 0.0
    mean=float(img.mean())
    ldr=(np.clip(img*1.6,0,1)**(1/2.2)*255).astype(np.uint8)
    im=Image.fromarray(ldr).resize((ldr.shape[1]*2, ldr.shape[0]*2), Image.NEAREST)
    bar=Image.new('RGB',(im.width,86),(24,24,24)); d=ImageDraw.Draw(bar)
    d.text((6,4),title,font=font,fill=(255,255,255))
    d.text((6,22),f'integralvolpath, independent sampler, seed 1',font=font,fill=(220,220,220))
    d.text((6,40),f'{spp} spp, render time {t:.0f} s',font=font,fill=(220,220,220))
    d.text((6,58),f'mean {mean:.5f}'+('' if n.startswith('reference') else f', RMSE vs reference {rmse:.5f}'),font=font,fill=(220,220,220))
    out=Image.new('RGB',(im.width,im.height+86)); out.paste(im,(0,0)); out.paste(bar,(0,im.height))
    out.save(n+'_labelled.png'); tiles.append(out)
    print(n,spp,t,mean,rmse)
panel=Image.new('RGB',(sum(t.width for t in tiles[:3])+20,tiles[0].height),(0,0,0))
x=0
for t in tiles[:3]:
    panel.paste(t,(x,0)); x+=t.width+10
panel.save('smsrestir_panel.png')
