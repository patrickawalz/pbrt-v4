import sys,subprocess,glob; sys.path.insert(0,'../../ugp'); import pfm, numpy as np
def a(n):
    r=pfm.read(n+'.pfm'); return np.asarray(r[0] if isinstance(r,tuple) else r,dtype=float)
def conv():
    for f in glob.glob('*.exr'):
        subprocess.run(['dotnet','../../../src/pbrt/cmd/bin/Release/net10.0/imgtool.dll','convert','--outfile',f[:-4]+'.pfm',f],capture_output=True)
def ratio(prefA,prefB,seeds,label):
    A=[a("%s_%d"%(prefA,s)).mean() for s in seeds]; B=[a("%s_%d"%(prefB,s)).mean() for s in seeds]
    print(label,"%.5f +- %.5f  vs  %.5f +- %.5f   %.2f%%"%(np.mean(A),np.std(A,ddof=1)/np.sqrt(len(A)),np.mean(B),np.std(B,ddof=1)/np.sqrt(len(B)),100*(np.mean(B)/np.mean(A)-1)))
if __name__=="__main__":
    conv(); ratio("m_volpath","m_bdpt",(1,2,3),"mini absorbing slab")
