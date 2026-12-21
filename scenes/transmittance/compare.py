# python compare.py : error against the reference and equal-time efficiency (vs ratio) of each estimator, per case
import OpenEXR, numpy as np
def load(p): return np.asarray(OpenEXR.File(p).channels()['RGB'].pixels, dtype=np.float64)
times = {}
for line in open('times.txt'):
    a = line.split()
    if len(a) == 2: times[a[0]] = float(a[1])
for case in ['grey_thin', 'grey_dense', 'rgb_dense']:
    ref = load('grid_%s_reference.exr' % case)
    base = None
    print(case, 'reference mean %.4f' % ref.mean())
    for est in ['ratio', 'raymarching', 'pseriescmf', 'pseriescumulative']:
        n = 'grid_%s_%s' % (case, est)
        im = load(n + '.exr')
        rmse = np.sqrt(np.mean((im - ref) ** 2))
        v = rmse * rmse * times[n]
        if est == 'ratio': base = v
        print('  %-18s rmse %.4f  time %6.1fs  mean %.4f  efficiency vs ratio %.2f' % (est, rmse, times[n], im.mean(), base / v))
