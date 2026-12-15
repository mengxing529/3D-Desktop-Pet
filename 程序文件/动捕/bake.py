"""Bake the CMU 141 BVH takes into normalized motion tracks for the WPF runtime."""
from pathlib import Path
import hashlib
import struct
import numpy as np
from scipy.spatial.transform import Rotation
from scipy.ndimage import gaussian_filter1d

ROOT = Path(__file__).resolve().parent
def read(take):
    source = (ROOT / f'{take}.bvh').read_bytes()
    header, frames = source.decode('ascii').split('MOTION')
    lines = frames.strip().splitlines()
    assert float(lines[1].split()[-1]) == .0083333
    values = np.loadtxt(lines[2:])[1:]  # discard calibration T pose
    assert np.isfinite(values).all() and len(values)+1 == int(lines[0].split()[-1])
    pos, rot, stack = {}, {}, []
    col = 0
    for line in header.splitlines():
        item = line.split()
        if not item: continue
        if item[0] in ('ROOT','JOINT','End'): name = item[1]
        elif item[0] == '{': stack.append(name)
        elif item[0] == '}': stack.pop()
        elif item[0] == 'OFFSET': offset = np.array(item[1:],float)
        elif item[0] == 'CHANNELS':
            count = int(item[1])
            order = ''.join(axis[0] for axis in item[-3:])
            col += count
            local = Rotation.from_euler(order,values[:,col-3:col],degrees=True)
            if count == 6:
                rot[name] = local
                pos[name] = values[:,:3] + offset
            else:
                parent = stack[-2]
                pos[name] = pos[parent] + rot[parent].apply(offset)
                rot[name] = rot[parent]*local
    assert col == values.shape[1]
    print(take, len(values), hashlib.sha256(source).hexdigest()[:16])
    return pos,rot

def angles(v):
    return np.degrees(np.unwrap(np.arctan2(-v[:,2],v[:,0])))

# Heel strike to toe-off in the decimated CMU 141_25 take, measured from
# plateaus in the two feet's world coordinates. Leave the pivot steps free.
STANCE = (((21,28),(37,44),(53,60),(90,97),(107,114),(123,130),(139,144)),
          ((12,20),(29,36),(45,52),(62,69),(82,89),(98,106),(114,122),(131,138)))

def lock_feet(data):
    frame=np.arange(len(data))
    # Keep a constant heading on straight sections, easing through the recorded turn.
    data[:,1]=np.clip(data[:,1]/.82,-1,1)
    for side,intervals in enumerate(STANCE):
        j=18+11*side
        for start,end in intervals:
            mid=(start+end)//2
            w=np.clip(np.minimum(frame-start+3,end-frame+3)/4,0,1)
            w=w*w*(3-2*w)
            heading=data[mid,1]
            z=(data[mid,0]-data[:,0])*4.8*heading
            data[:,j]+=w*(z-data[:,j])
            data[:,j+1:j+3]*=1-w[:,None]
    return data

def bake(take):
    p,r = read(take)
    walk = take=='141_25'
    shoulder = p['LeftArm']-p['RightArm']
    yaw = angles(shoulder)
    body = gaussian_filter1d(yaw,20) if walk else np.full_like(yaw,yaw.mean())
    local = Rotation.from_euler('y',-body,degrees=True)
    hip = p['Hips']
    # Remove global travel but retain side-to-side weight transfer.
    baseline = gaussian_filter1d(hip,19,axis=0) if walk else hip.mean(0)
    lateral = local.apply(hip-baseline)[:,0]
    pelvis = (local*r['Hips']).as_euler('YXZ',degrees=True)
    head = (local*r['Head']).as_euler('YXZ',degrees=True)
    shoulderRoll = np.degrees(np.arctan2(shoulder[:,1],np.hypot(shoulder[:,0],shoulder[:,2])))
    spine = local.apply((p['LeftArm']+p['RightArm'])/2-hip)
    lean = np.degrees(np.arctan2(spine[:,2],spine[:,1]))
    path = gaussian_filter1d(hip[:,0],4)
    path -= np.linspace(path[0],path[-1],len(path))
    path = np.clip(path/max(.001,path.max()),0,1)
    def centered(x,limit):
        return np.clip(x-np.median(x),-limit,limit)
    tracks = [path,np.sin(np.radians(body)),centered(lateral,2)/15,
              centered(hip[:,1],1.5)/15,centered(pelvis[:,0],16),centered(pelvis[:,2],9),
              centered(yaw-body,16),centered(shoulderRoll,10),centered(lean,14),
              centered(head[:,0],32),centered(head[:,1],21)]
    for side in ['Right','Left']:
        def diff(j,k):
            return local.apply(p[side+j]-p[side+k])
        upper = diff('ForeArm','Arm')
        lower = diff('Hand','ForeArm')
        length = np.linalg.norm(upper[0])+np.linalg.norm(lower[0])
        wrist = (upper+lower)/length
        palm = diff('HandIndex1','Hand')
        palm /= np.linalg.norm(palm,axis=1)[:,None]
        foot = p[side+'Foot']
        ankle = local.apply(foot-hip)
        knee = local.apply(p[side+'Leg']-hip)
        toe = diff('ToeBase','Foot')
        pitch = -np.degrees(np.arctan2(toe[:,1],toe[:,2]))
        height = np.maximum(0,foot[:,1]-np.percentile(foot[:,1],35))
        tracks.extend([*wrist.T,*(upper/length).T,palm[:,0],centered(ankle[:,2],8)/15,
                       height/15,centered(pitch,45),centered(knee[:,2],6)/15])
    # Four 120 Hz input samples per output frame. Filter before decimation.
    data = gaussian_filter1d(np.column_stack(tracks),1.8,axis=0)[::4]
    assert data.shape[1]==33 and np.isfinite(data).all()
    if walk: data=lock_feet(data)
    return data.astype('<f4')

if __name__ == '__main__':
    with (ROOT/'motion.bin').open('wb') as f:
        for take in ['141_25','139_02','141_16','141_13']:
            data = bake(take)
            f.write(struct.pack('<I',len(data)))
            f.write(data.tobytes())
