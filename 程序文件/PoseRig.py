"""Fit the shared mouse/keyboard arm chains to a cropped, front-facing subject."""
from pathlib import Path
import sys

import numpy as np
from PIL import Image

MODEL = Path(__file__).resolve().parent.parent / '角色库' / 'TripoSR' / 'rtmpose.onnx'


WHOLE_BODY=MODEL.with_name('rtmw.onnx')


def detect(pic, model=MODEL):
    """RTMPose-M SimCC, COCO order. Return image coordinates and confidence."""
    sys.path.insert(0, str(MODEL.parent / 'runtime'))
    import onnxruntime as ort
    opt = ort.SessionOptions()
    opt.intra_op_num_threads = 4
    opt.log_severity_level = 3
    net = ort.InferenceSession(str(model), opt, providers=['CPUExecutionProvider'])
    h,w = net.get_inputs()[0].shape[-2:]
    scale = min(w / pic.width, h / pic.height) / 1.25
    size = np.maximum(1, np.rint(np.array(pic.size) * scale).astype(int))
    offset = ([w, h] - size) // 2
    canvas = Image.new('RGB', (w, h), (128, 128, 128))
    body = pic.resize(tuple(size), Image.Resampling.LANCZOS)
    canvas.paste(body, tuple(offset), body)
    x = (np.asarray(canvas) - [123.675, 116.28, 103.53]) / [58.395, 57.12, 57.375]
    sx, sy = net.run(None, {net.get_inputs()[0].name: x.transpose(2, 0, 1)[None].astype('f')})
    xy = np.column_stack([sx[0].argmax(1), sy[0].argmax(1)]) / 2
    return (xy - offset) * pic.size / size, np.minimum(sx[0].max(1), sy[0].max(1))


def arm_weights(points, faces, joints):
    """Isolate each arm by connectivity outside the shoulder, then blend at joints."""
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components

    # Weld the UV seams before checking whether a hand connects to the waist.
    p, inverse = np.unique(points, axis=0, return_inverse=True)
    inverse = inverse.ravel()
    tri = inverse[np.asarray(faces).reshape(-1, 3)]
    edges = tri[:, [0, 1, 2]].ravel(), tri[:, [1, 2, 0]].ravel()
    graph = coo_matrix((np.ones(tri.size), edges), shape=(len(p), len(p))).tocsr()
    graph = graph + graph.T
    graph.data.fill(1)
    graph = graph.multiply(1 / graph.sum(axis=1).A.clip(min=1)).tocsr()
    anchors = []
    weights = np.zeros((len(p), 6))
    span = joints[3, 0] - joints[0, 0]
    for i, side in [(0, -1), (3, 1)]:
        s, e, w = joints[i:i+3]
        upper, lower = e - s, w - e
        # Cutting near each shoulder must free the wrist from the torso.
        delta = (p[:, :2] - s) / span
        outside = np.linalg.norm(delta, axis=1) > .64
        _, ids = connected_components(graph[outside][:, outside], directed=False)
        dist = np.linalg.norm(p[:, :2] - w, axis=1)
        tip = dist.argmin()
        if not outside[tip] or dist[tip] > .14 * span:
            return None
        labels = np.full(len(p), -1)
        labels[outside] = ids
        arm = labels == labels[tip]
        if arm.sum() < 30 or np.min(side * delta[arm, 0]) < -.29:
            return None
        # Smoothly connect the upper sleeve to the shoulder. Vertices outside
        # the cut remain pinned to their component, even close to the hip.
        axis = [side, .09 * upper[1] / np.linalg.norm(upper)]
        mask = np.clip(.44 + 3.8 * (delta @ axis), 0, 1)
        mask[outside] = arm[outside]
        for _ in range(12):
            mask = .5 * (mask + graph @ mask)
        mask[mask < .005] = 0
        for a in [s, e, w]:
            local = np.linalg.norm(p[:, :2] - a, axis=1) < span * .105
            if not local.any():
                return None
            z = p[local, 2]
            anchors.append([*a, (z.min() + z.max()) / 2])
        bisector = upper / np.linalg.norm(upper) + lower / np.linalg.norm(lower)
        fore = np.clip(.5 + (p[:, :2] - e) @ bisector / (.42 * span), 0, 1)
        hand = np.clip(.5 + (p[:, :2] - w) @ lower / (.26 * span * np.linalg.norm(lower)), 0, 1)
        hand = np.minimum(hand, fore)
        weights[:, i:i+3] = np.column_stack([1-fore, fore-hand, hand]) * mask[:, None]
    if weights.sum(1).max() > 1.01 or weights.max(0).min() < .45:
        return None
    weights /= weights.sum(1, keepdims=True).clip(min=1)
    return np.array(anchors), weights[inverse]


def arm_uv(pic, estimate):
    xy, score = estimate
    if score[5:11].min() < .34 or score[11:13].mean() < .32:
        return None
    return xy[[6, 8, 10, 5, 7, 9]] / pic.size


def bind_photo(points, faces, pic, fallback, estimate=None):
    if MODEL.exists():
        estimate = detect(pic) if estimate is None else estimate
        if estimate[1][5:11].max() >= .38:
            return fit_arms(points, faces, arm_uv(pic, estimate))
    return fallback(points)


def fit_arms(points, faces, uv):
    if uv is None or uv.shape != (6,2) or not np.isfinite(uv).all():
        return None
    uv = uv.copy()
    if np.any((uv < -.02) | (uv > 1.02)):
        return None
    uv[:, 1] = 1 - uv[:, 1]
    joints = points[:, :2].min(0) + uv * np.ptp(points[:, :2], axis=0)
    span = joints[3, 0] - joints[0, 0]
    if not .105 < span / np.ptp(points[:, 1]) < .47 or abs(joints[3, 1]-joints[0, 1]) > .42 * span:
        return None
    for i, side in [(0, -1), (3, 1)]:
        s, e, w = joints[i:i+3]
        lengths = np.linalg.norm([e-s, w-e], axis=1) / span
        if lengths.min() < .22 or lengths.max() > 1.55 or (w[0]-s[0])*side < -.15 * span:
            return None
    return arm_weights(points, faces, joints)


def arm_seams(inside, uv, pic):
    """Trace the inner sleeve boundary only for arms hanging beside the trunk."""
    from PIL import ImageDraw
    grid = np.array(inside.shape) - 2
    xy = uv * grid + .5
    span = xy[3, 0] - xy[0, 0]
    if span < 12 or span > grid[1] * .47:
        return None
    rgb = np.asarray(pic.resize(tuple(grid)), dtype=float)
    contrast = np.linalg.norm(np.diff(rgb,axis=1),axis=2)
    seam = Image.new('1', tuple(grid + 2))
    draw = ImageDraw.Draw(seam)
    for i, side in [(0,-1), (3,1)]:
        s, e, w = xy[i:i+3]
        if min(e[1]-s[1], w[1]-e[1]) < .22*span:
            continue
        if max(abs(e[0]-s[0]),abs(w[0]-s[0])) > .56*span or (w[0]-s[0])*side < -.09*span:
            continue
        # Stay inside the torso side of the sleeve and end below the fingertips.
        rows = np.arange(round(s[1]+.35*span), min(grid[1]+1,round(w[1]+.39*span)))
        cols = np.interp(rows, [s[1],e[1],w[1]], [s[0],e[0],w[0]]) - side*.165*span
        # Follow a nearby colour edge instead of taking part of the shirt along.
        for j,y in enumerate(rows):
            if y > w[1]+.18*span:
                continue
            dist=np.abs(np.arange(contrast.shape[1])+1.5-cols[j])
            strength=contrast[y-1]-12*dist
            strength[dist>.10*span]=0
            edge=strength.argmax()
            if strength[edge]>44:
                cols[j]=edge+1.5+side*.38
        cols[1:-1]=np.median([cols[:-2],cols[1:-1],cols[2:]],axis=0)
        # Curve around the palm if the fingertips meet a trouser leg.
        cols += side*np.maximum(0,rows-w[1]-.22*span)*1.55
        previous = None
        for x,y in zip(cols, rows):
            x,y = round(x),int(y)
            x = min(grid[0]+1, max(0,x))
            draw.line([(previous if previous is not None else x,y),(x,y)], fill=1)
            if y > w[1]+.23*span and not inside[x,grid[1]+1-y]:
                break
            previous = x
    cut = np.asarray(seam)[::-1].T & inside
    if not cut.any():
        return None
    inside[cut] = False
    return cut


def leg_anchors(points, pic, estimate):
    if estimate is None:
        return None
    xy, score = estimate
    if score[11:17].min() < .38:
        return None
    uv = xy[[12,14,16,11,13,15]] / pic.size
    if np.any((uv < 0) | (uv > 1)) or (uv[3:,0]-uv[:3,0]).min() < .06:
        return None
    uv[:,1] = 1-uv[:,1]
    if np.any(np.diff(uv[:,1].reshape(2,3),axis=1) > -.09):
        return None
    xy = points[:,:2].min(0) + uv * np.ptp(points[:,:2],axis=0)
    joints=[]
    for a in xy:
        local=np.linalg.norm(points[:,:2]-a,axis=1) < .026*np.ptp(points[:,1])
        if not local.any():
            return None
        z=points[local,2]
        joints.append([*a,(z.min()+z.max())/2])
    return np.array(joints)


def detail_weights(points, pic, estimate, weights):
    """Bake RTMW face and finger controls once, in the same space as the arm mesh."""
    if estimate is None or not WHOLE_BODY.exists() or estimate[1][5:7].min()<.35:
        return {}
    xy,score=detect(pic,WHOLE_BODY)
    if len(xy)!=133 or not np.isfinite(xy).all():
        return {}
    ext=np.maximum(5,np.rint(np.array(pic.size)*144/max(pic.size)))
    uv=xy/pic.size
    uv[:,1]=1-uv[:,1]
    xy=uv*ext+.5
    extras={}
    # The two six-point eye contours and outer lip contour are COCO-WholeBody landmarks.
    left,right=xy[59:65].mean(0),xy[65:71].mean(0)
    mouth=(xy[71]+xy[77])*.5
    span=right[0]-left[0]
    eye=(left+right)/2
    if (4<span<.21*ext[1] and abs(left[1]-right[1])<.32*span and
            .3*span<eye[1]-mouth[1]<1.55*span and abs(eye[0]-mouth[0])<.4*span and
            score[59:78].min()>2.0 and eye[1]>xy[5:7,1].max()):
        x,y,z=points.T
        region=(abs(x-eye[0])<1.2*span)&(abs(y-eye[1])<1.45*span)&(weights.sum(1)<.02)
        if region.sum()>60:
            front=region & (z>np.median(z[region]))
            ids=np.where(front)[0]
            face=np.zeros((len(points),4),np.float32)
            for a,b in (left,right):
                u,v=(x[ids]-a)/span,(y[ids]-b)/span
                lid=np.exp(-((u/.338)**4+(v/.226)**4))
                face[ids,0]-=v*span*lid*.91
                face[ids,3]+=span*.115*np.exp(-((u/.36)**2+((v-.32)/.17)**2))*np.clip(-u*np.sign(a-eye[0])*4,-1,1)
            u,v=(x[ids]-mouth[0])/span,(y[ids]-mouth[1])/span
            lips=np.exp(-((u/.54)**4+(v/.35)**2))
            face[ids,1]=span*.135*lips*np.clip((abs(u)-.08)*3,-.25,1)
            face[ids,2]=span*.19*lips*np.tanh(v*5)
            if (np.abs(face).max(0)[:3]>.04).all():
                extras['faceDeltas']=face
    digits=np.zeros((len(points),2))
    for start,hand in [(112,2),(91,5)]:
        tips=xy[start+np.array([8,12])]
        if (score[start+5:start+13].min()<1.9 or np.linalg.norm(tips[0]-tips[1])<1.35
                or np.linalg.norm(xy[start]-xy[9 if start==91 else 10])>.06*ext[1]):
            continue
        ids=np.where(weights[:,hand]>.20)[0]
        if not len(ids):
            continue
        distances=[]
        for offset in [5,9]:
            path=xy[start+offset:start+offset+4]
            distances.append(np.min(np.linalg.norm(points[ids,None,:2]-path,axis=2),axis=1))
        d=np.column_stack(distances)
        if (d.min(0)>2).any():
            continue
        mix=np.exp(-.55*(d-d.min(1,keepdims=True))**2)
        digits[ids]=mix/mix.sum(1,keepdims=True)*weights[ids,hand,None]
    if (digits.max(0)>.58).all():
        extras['fingerWeights']=digits
    return extras
