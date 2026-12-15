"""Bind the calibrated multiview sample, in millimetres per metre of height."""
import json, struct
from pathlib import Path
import numpy as np
from scipy.ndimage import gaussian_filter1d
from scipy.spatial.transform import Rotation
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
import ModelPreview as preview

HERE=Path(__file__).resolve().parent
OUT=HERE.parent/'预览/多视重建'
SOURCE=OUT/'娜美.glb'
TARGET=OUT/'娜美·动作.glb'
names=['Hips','Spine','Head']
parents=[-1,0,1]
joints=[[0,54,18],[0,158,22],[0,363,3]]
sides=[(-1,3),(1,15)]
for s,b in sides:
    prefix='Right' if s<0 else 'Left'
    names.extend(prefix+k for k in ('Arm','ForeArm','Hand','Thumb','Index','Middle','Ring','Little',
                                     'Thigh','Shin','Foot','Hair'))
    parents.extend([1,b,b+1]+[b+2]*5+[0,b+8,b+9,1])
    joints.extend([[s*x,y,z] for x,y,z in [
        (85,299,0),(149,176,-35),(201,59,-60),
        (192,42,-64),(198,35,-66),(207,35,-66),(216,35,-66),(224,37,-66),
        (45,53,21),(64,-197,9),(73,-430,-13),(60,370,-47)]])
J=np.array(joints,dtype=float)
P=np.array(parents)
offset=J-J[P]
offset[0]=J[0]


def ramp(v):
    t=np.clip(v,0,1)
    return t*t*(3-2*t)


def bind(p,f):
    # Weld only for the solve. Duplicate UV vertices receive identical weights.
    pts,idx=np.unique(p,axis=0,return_inverse=True)
    idx=idx.ravel()
    x,y,z=pts.T*1000
    a=abs(x)
    weights=np.zeros((len(x),len(J)),np.float32)
    def paint(i,w):
        weights[:]*=(1-w[:,None])
        weights[:,i]+=w
    weights[:,0]=1
    paint(1,ramp((y-81)/145))
    paint(2,ramp((y-328)/49))
    tri=idx[f]
    # Isolate both sleeves from dangling locks by mesh connectivity.
    arm_tri=tri[((a>74)&(y<271)&(y>-40))[tri].all(1)]
    _,component=connected_components(coo_matrix((np.ones(arm_tri.size),
        (arm_tri.ravel(),arm_tri[:,[1,2,0]].ravel())),shape=(len(x),)*2),directed=False)
    for s,b in sides:
        side=x*s>0
        hair=side*(z<-37)*(a>21)*ramp((386-y)/37)*ramp((y-149)/34)
        paint(b+11,hair)
        limb=component==component[np.argmax(s*x)]
        sleeve=side*ramp((329-y)/48)*ramp((a-55)/39)*ramp((z+54)/23)
        arm=np.where(y<271,limb,sleeve)
        paint(b,arm)
        paint(b+1,arm*ramp((176-y+.49*(a-149)+29)/58))
        paint(b+2,arm*ramp((75-y)/30))
        # Separate five digit branches below the knuckles. Coordinates are
        # from NamiHands, before the wrist depth offset.
        u,v=a*.842,421-y*.842
        centers=np.stack([160+.24*(v-395),175+.49*(v-407),184+.37*(v-407),
                          192+.38*(v-407),198.5+.58*(v-404)])
        finger=np.abs(centers-u).argmin(0)
        for j in range(5):
            paint(b+3+j,side*(a>161)*(v<442)*(finger==j)*ramp((v-(382 if j==0 else 390))/11))
        leg=side*(a<130)*ramp((84-y)/93)*ramp((a+12-y*.22)/28)
        paint(b+8,leg)
        paint(b+9,side*ramp((-157-y)/78))
        paint(b+10,side*ramp((-405-y)/48))
    edges=coo_matrix((np.ones(f.size,np.float32),(tri.ravel(),tri[:,[1,2,0]].ravel())),
                     shape=(len(x),len(x))).tocsr()
    norm=edges.sum(1).A
    # Diffuse along the surface, never between adjacent fingers or thighs.
    rate=np.where((a>165)&(y<73)&(y>-40),.09,.73).astype('f')[:,None]
    for _ in range(28):
        weights+=rate*(edges@weights/norm-weights)
    ids=np.argsort(-weights,axis=1)[:,:4]
    w=np.take_along_axis(weights,ids,axis=1)
    w/=w.sum(1,keepdims=True)
    assert np.allclose(w.sum(1),1) and np.all(np.isfinite(w))
    assert len(np.unique(ids[:,0]))==len(J)
    return ids[idx].astype('u1'),w[idx]


def rot(x=0,y=0,z=0):
    return Rotation.from_euler('YXZ',[y,x,z],degrees=True).as_matrix()


def unit(v):
    return v/np.linalg.norm(v)


def aim(a,b):
    v=np.cross(unit(a),unit(b))
    x,y,z=v
    k=np.array([[0,-z,y],[z,0,-x],[-y,x,0]])
    return np.eye(3)+k+k@k/(1+unit(a)@unit(b))


def reach(R,b,delta,pole):
    # Two-link solve. Clamp the reach instead of stretching either bone.
    l,h=np.linalg.norm(offset[b+1:b+3],axis=1)
    axis=unit(delta)
    d=np.clip(np.linalg.norm(delta),abs(l-h)+.1,l+h-.2)
    normal=unit(pole-axis*(axis@pole))
    along=(d*d+l*l-h*h)/(2*d)
    mid=axis*along+normal*np.sqrt(max(0,l*l-along*along))
    R[b]=aim(offset[b+1],mid)
    R[b+1]=aim(offset[b+2],d*axis-mid)
    return d


def local(R,root):
    q=Rotation.from_matrix(np.concatenate((R[:1],R[P[1:]].transpose(0,2,1)@R[1:]))).as_quat()
    return np.r_[root/1000,q.flatten()]


def forward(pose):
    R=Rotation.from_quat(pose[3:].reshape(-1,4)).as_matrix()
    pos=np.empty_like(J)
    pos[0]=pose[:3]*1000
    for i in range(1,len(J)):
        pos[i]=pos[P[i]]+R[P[i]]@offset[i]
        R[i]=R[P[i]]@R[i]
    return pos,R


def capture(row,walk,phase):
    R=np.tile(np.eye(3),(len(J),1,1))
    root=J[0]+[row[2]*(440 if walk else 96),0,0]
    R[0]=rot(0,row[4]*.68,row[5]*.52)
    R[1]=rot(row[8]*.74,row[6]*.85,row[7]*.72)
    R[2]=rot(row[10]*.55,row[9]*.65,row[7]*.31)
    goals=[]
    for s,b in sides:
        j=11 if s<0 else 22
        upper,lower=row[j+3:j+6],row[j:j+3]-row[j+3:j+6]
        # Leave room beside the hips for the long hair and bracelet.
        R[b]=aim(offset[b+1],[s*.128,upper[1],upper[2]+.035])
        R[b+1]=aim(offset[b+2],[s*.034,lower[1],lower[2]+.015])
        R[b+2]=R[b+1]@rot(-6,12*s,0)
        for k in range(5):
            R[b+3+k]=R[b+2]@rot(9 if k else 3)
        R[b+11]=R[1]@rot(3.8*np.sin(phase-.5) if walk else 1.4*np.sin(phase),0,s*1.5)
        hip=R[0]@offset[b+8]
        z,lift,pitch=row[j+7:j+10]
        pitch=np.clip(pitch*.70,-21,35) if walk else 0
        R[b+10]=rot(pitch)
        # Roll about the heel/toe and correct the pelvis before solving both knees.
        pivot=np.array([0,-70,81 if pitch>0 else -24])
        target=J[b+10]+[0,0,0]
        if walk:
            target+=np.array([-s*24,325*lift,325*z])+pivot-R[b+10]@pivot
        reach_len=sum(np.linalg.norm(offset[b+9:b+11],axis=1))-(4 if walk else .35)
        lateral=(target-root-hip)[[0,2]]
        max_y=target[1]+np.sqrt(reach_len**2-lateral@lateral)-hip[1]
        goals.append((s,b,target,hip,max_y))
    root[1]=min(J[0,1]+row[3]*320,min(g[-1] for g in goals))
    for s,b,target,hip,_ in goals:
        reach(R,b+8,target-root-hip,[s*.09,0,1])
    return local(R,root)


def recorded():
    with (HERE/'动捕/motion.bin').open('rb') as stream:
        def take():
            n=struct.unpack('<I',stream.read(4))[0]
            return np.fromfile(stream,'<f4',n*33).reshape(n,33)
        walk,idle=take(),take()
    # Match two heel strikes on the straight section of CMU 141_25.
    def loop(data,start,n,fade,walking):
        rows=data[start:start+n+1].astype(float)
        a=ramp(np.linspace(0,1,fade+1))[:,None]
        rows[-fade-1:]=(1-a)*rows[-fade-1:]+a*data[start-fade:start+1]
        if walking:
            # Soften transitions at the baked foot locks before solving IK.
            rows[:-1]=gaussian_filter1d(rows[:-1],1.05,axis=0,mode='wrap')
            support=rows[:,[19,30]].min(1)
            rows[:,[19,30]]-=support[:,None]
            rows[-1]=rows[0]
        return np.array([capture(row,walking,i*2*np.pi/n) for i,row in enumerate(rows)])
    return loop(idle,36,180,30,False),loop(walk,21,32,5,True)


# Coordinates of the input surface, relative to the standing figure.
# The character's right hand (negative X) takes the mouse.
def work(key=(60,188),press=0,mouse=(-152,188),click=0,hover=18):
    R=np.tile(np.eye(3),(len(J),1,1))
    shift=(key[0]-80)/104
    R[1]=rot(5+(key[1]-190)*.03,2.5*shift,-1.9*shift)
    R[2]=rot(9+press,(key[0]-65)*.072,-shift)
    chest=J[0]+R[0]@offset[1]
    for s,b in sides:
        typing=s==1
        shoulder=chest+R[1]@offset[b]
        x,z=key if typing else mouse
        # Rotate the palm down, allowing the forearm to follow the target.
        yaw=np.clip((x-shoulder[0])*.20,-25,22)
        hand=rot(-93 if typing else -108,yaw)@rot(z=-23*s)
        R[b+2]=hand
        for k in range(5):
            angle=([1,16,1,-1,-2][k] if typing else [1,11,6,8,10][k])
            if not typing and ((click==1 and k==1) or (click==2 and k==2)):
                angle+=7
            R[b+3+k]=hand@rot(angle)
        # Rest finger tip of index digit in the calibrated mesh.
        tip=np.array([s*221,-10,-76])
        index=b+4
        digit=R[index] if typing else hand@rot(11)
        relative=hand@offset[index]+digit@(tip-J[index])
        target=np.array([x,109+(1-press)*hover,z]) if typing else np.array([x+6,125,z+14])
        wrist=target-relative
        reach(R,b,wrist-shoulder,[s*.98,-1,-.78])
        R[b+11]=rot(4+shift*s,0,s-2*shift)
    return local(R,J[0])


DEMO_KEYS=[(88,174),(168,190),(72,174),(56,206),(88,158),
           (88,190),(136,206),(40,190),(40,190),(40,206)]


def demo(t):
    a=2*np.pi*t
    i=int(t*10)%10
    mix=ramp((t*10%1-.18)/.64)
    key=np.array(DEMO_KEYS[i])*(1-mix)+np.array(DEMO_KEYS[(i+1)%10])*mix
    return work(key,(.5+.5*np.cos(10*a))**3,
                (-154+27*np.cos(3*a),186+20*np.sin(2*a)),
                1 if .30<t<.36 else 2 if .70<t<.76 else 0)


def desktop(doc,buf,actions):
    # Bake the same IK solver against the real PetDesk layout. Keep the
    # desktop asset self-contained, independent of Python and preview files.
    with (HERE/'动捕/motion.bin').open('rb') as stream:
        for _ in range(3):
            count=struct.unpack('<I',stream.read(4))[0]
            rows=np.fromfile(stream,'<f4',count*33).reshape(count,33)
    wave=[]
    for row in rows:
        pos,R=forward(capture(row,False,0))
        R[3]=aim(offset[4],row[14:17])
        R[4]=aim(offset[5],row[11:14]-row[14:17])
        lift=ramp((row[12]+.45)/.65)
        R[5]=rot(z=lift*row[17]*27)@R[4]
        R[6:11]=R[5]
        wave.append(local(R,pos[0]))
    keys=[work((x,z),down,hover=39) for down in range(2) for z in range(158,223,16)
          for x in range(-40,185,16)]
    mouse=[work(mouse=(x,z),click=button) for button in range(3)
           for z in range(158,223,16) for x in range(-152,-71,16)]
    tracks=np.vstack((actions['Idle'],actions['Walk'],wave,keys,mouse))
    assert tracks.shape==(181+33+75+150+90,111)
    block=np.concatenate([(J/1000).ravel(),tracks.ravel()]).astype('<f4').tobytes()
    doc['extras']={'deskAvatar':True,'namiMotionV1':len(doc['bufferViews'])}
    doc['bufferViews'].append({'buffer':0,'byteOffset':len(buf),'byteLength':len(block)})
    buf.extend(block)
    doc['buffers'][0]['byteLength']=len(buf)
    target=HERE.parent/'角色库/模型/娜美 · 多视动捕.skin.glb'
    temp=target.with_suffix('.tmp')
    temp.write_bytes(pack(doc,buf))
    temp.replace(target)


def pack(doc,buf):
    raw=json.dumps(doc,separators=(',',':')).encode()
    raw+=b' '*(-len(raw)%4)
    blob=struct.pack('<4sIII4s',b'glTF',2,len(raw)+len(buf)+28,len(raw),b'JSON')+raw
    return blob+struct.pack('<I4s',len(buf),b'BIN\0')+buf


def build():
    import hashlib
    source=SOURCE.read_bytes()
    if hashlib.sha256(source).hexdigest()!='1891a7bbf7924144724db7b6b846c83e0c0f22c7f0f7c4a884a7966a145d4147':
        raise ValueError('输入网格与当前娜美标定不符。')
    p,f,uv,atlas,n=preview.load_glb(SOURCE)
    ids,w=bind(p,f)
    length=struct.unpack_from('<I',source,12)[0]
    doc=json.loads(source[20:20+length])
    buf=bytearray(source[28+length:])
    def add(values,kind,vertex=False):
        data=np.ascontiguousarray(values)
        view={'buffer':0,'byteOffset':len(buf),'byteLength':data.nbytes}
        if vertex: view['target']=34962
        entry={'bufferView':len(doc['bufferViews']),'componentType':5121 if data.dtype==np.uint8 else 5126,
               'count':len(data),'type':kind}
        if kind=='SCALAR':
            entry.update(min=[float(data.min())],max=[float(data.max())])
        doc['bufferViews'].append(view)
        doc['accessors'].append(entry)
        buf.extend(data.tobytes())
        buf.extend(bytes(-len(buf)%4))
        return len(doc['accessors'])-1
    prim=doc['meshes'][0]['primitives'][0]
    prim['attributes'].update(JOINTS_0=add(ids,'VEC4',True),WEIGHTS_0=add(w.astype('<f4'),'VEC4',True),
                              NORMAL=add(n.astype('<f4'),'VEC3',True))
    doc['asset']['generator']='Desktop Pet / Nami multiview rig'
    doc['nodes'][0].update(name='Nami',skin=0)
    doc['scenes'][0]['nodes'].append(1)
    for i,name in enumerate(names):
        node={'name':name,'translation':(offset[i]/1000).tolist()}
        children=(np.flatnonzero(P==i)+1).tolist()
        if children: node['children']=children
        doc['nodes'].append(node)
    inverse=np.tile(np.eye(4,dtype='<f4'),(len(J),1,1))
    inverse[:,3,:3]=-J/1000
    doc['skins']=[{'joints':list(range(1,len(J)+1)),'skeleton':1,'inverseBindMatrices':add(inverse,'MAT4')}]
    idle,walk=recorded()
    actions={'Idle':idle,'Walk':walk,'Work':np.array([demo(i/120) for i in range(121)])}
    doc['animations']=[]
    for name,frames in actions.items():
        assert np.allclose(frames[0],frames[-1],atol=1e-6)
        times=add(np.arange(len(frames),dtype='<f4')/30,'SCALAR')
        clip={'name':name,'channels':[],'samplers':[]}
        for i,track in enumerate(np.split(frames,np.arange(3,frames.shape[1],4),axis=1)):
            if i:
                # Make adjacent quaternions use the same hemisphere.
                signs=np.where((track[:-1]*track[1:]).sum(1)<0,-1,1)
                track=track*np.r_[1,signs.cumprod()][:,None]
            dest=add(track.astype('<f4'),'VEC4' if i else 'VEC3')
            clip['samplers'].append({'input':times,'output':dest})
            clip['channels'].append({'sampler':i,'target':{'node':max(1,i),'path':'rotation' if i else 'translation'}})
        doc['animations'].append(clip)
    doc['buffers'][0]['byteLength']=len(buf)
    TARGET.write_bytes(pack(doc,buf))
    desktop(doc,buf,actions)
    print('Bound',len(p),'vertices to',len(J),'joints')
    return actions,ids,w


def viewer():
    # Pose samples for live retargeting. The page interpolates each arm
    # independently using the same solver as the GLB Work clip.
    keyboard=[work((x,z),down) for down in range(2) for z in range(158,223,16)
              for x in range(-24,185,16)]
    mouse=[work(mouse=(x,z),click=button) for button in range(3)
           for z in range(158,223,16) for x in range(-184,-119,16)]
    data={'key':np.round(keyboard,6).tolist(),'mouse':np.round(mouse,6).tolist(),'demo':DEMO_KEYS,
          'parent':P.tolist(),'joints':(J/1000).tolist()}
    script=(HERE/'MotionPlayer.js').read_text(encoding='utf8')
    preview.viewer(TARGET,script.replace('__RIG__',json.dumps(data,separators=(',',':'))))


if __name__=='__main__':
    build()
    viewer()
