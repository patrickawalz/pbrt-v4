import cv2, numpy as np, sys
times={}
for l in open('times.txt'):
    n,t=l.split(); times[n]=int(t)
labels={'fm_sdf_control':'sdf (ray marched, control)','fm_sdf_carrera':'fieldmesh carrera, res 40, 20 outer','fm_sdf_odc':'fieldmesh odc, res 40',
'fm_scgpis_control':'scgpis (control)','fm_scgpis_carrera':'fieldmesh carrera, res 48, 20 outer','fm_scgpis_odc':'fieldmesh odc, res 48',
'fm_gpis_carrera':'fieldmesh gpis carrera, res 48','fm_gpis_odc':'fieldmesh gpis odc, res 48'}
def lab(n):
    im=cv2.imread(n+'.png'); im=cv2.resize(im,None,fx=2,fy=2,interpolation=cv2.INTER_CUBIC); h,w=im.shape[:2]
    bar=np.full((84,w,3),255,np.uint8)
    for i,t in enumerate([labels[n],'volpath, 64 spp, seed 4, independent sampler','render time %d s (mesh extraction included)'%times[n]]):
        cv2.putText(bar,t,(6,22+26*i),cv2.FONT_HERSHEY_SIMPLEX,0.5,(0,0,0),1,cv2.LINE_AA)
    out=np.vstack([im,bar]); cv2.imwrite(n+'_labelled.png',out); return out
rows=[]
for g in (['fm_sdf_control','fm_sdf_carrera','fm_sdf_odc'],['fm_scgpis_control','fm_scgpis_carrera','fm_scgpis_odc'],['fm_gpis_carrera','fm_gpis_odc']):
    ims=[lab(n) for n in g if n in times]
    if ims:
        while len(ims)<3: ims.append(np.full_like(ims[0],255))
        rows.append(np.hstack(ims))
cv2.imwrite('fieldmesh_panel.png',np.vstack(rows))
