import sys,numpy as np
sys.path.insert(0,'/home/claude/work/magi/scenes/ugp'); import pfm
for n in sys.argv[1:]:
    a=pfm.read(n+'.pfm') if False else None
