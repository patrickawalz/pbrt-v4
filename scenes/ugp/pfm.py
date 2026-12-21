import numpy as np, sys
def read(path):
    with open(path,'rb') as f:
        t=f.readline().strip(); w,h=map(int,f.readline().split()); s=float(f.readline())
        d=np.frombuffer(f.read(),dtype='<f4' if s<0 else '>f4').reshape(h,w,3 if t==b'PF' else 1)
    return d[::-1]
