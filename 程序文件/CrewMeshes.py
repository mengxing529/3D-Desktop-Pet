"""Calibrated meshes for the six supplied frames. UVs refer to original image pixels."""
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
import numpy as np
from PIL import Image
from scipy.interpolate import PchipInterpolator
from scipy import ndimage as ndi
from ReconstructLuffy import write_glb, MODEL_DIR

SOURCE = MODEL_DIR.parent / '图片' / '海贼王全身图'


class Mesh:
    def __init__(self):
        self.vertices, self.faces, self.uv, self.bones, self.digits = [], [], [], [], []

    def grid(self, xyz, uv, bone=-1, digit=-1):
        rows, cols = xyz.shape[:2]
        idx = np.arange((rows-1)*(cols-1)).reshape(rows-1, cols-1)
        idx = idx + np.arange(rows-1)[:, None] + len(self.vertices)
        for tri in ((0, cols, 1), (1, cols, cols+1)):
            self.faces.extend(idx.ravel()[:,None] + tri)
        self.vertices.extend(xyz.reshape(-1,3))
        self.uv.extend(np.broadcast_to(uv, xyz.shape[:2]+(2,)).reshape(-1,2).copy())
        self.bones.extend([bone]*(rows*cols))
        self.digits.extend([digit]*(rows*cols))

    def form(self, rows, back, front=None, bone=-1, digit=-1, sides=24, inset=.027):
        # Horizontal elliptical sections (y, left, right, depth radius, z).
        # Split the rear UV seam so the face never projects through the head.
        data = np.array([(*row,0) if len(row)==4 else row for row in rows],float)
        for rear in (False, True):
            a = np.linspace(-np.pi/2, np.pi/2, sides//2+1)
            if rear: a = np.pi-a[::-1]
            y,l,r,d,z = data.T[:,:,None]
            x = (l+r)/2 + (r-l)*np.sin(a)/2
            xyz = np.stack(np.broadcast_arrays(x, y, z+d*np.cos(a)),axis=-1)
            tex = back if rear else front
            if tex is None:
                uv = xyz[:,:,:2].copy()
                uv[:,:,0] = (1-inset)*x + inset*(l+r)/2
            elif callable(tex):
                uv = tex(x, y)
            else:
                uv = tex
            self.grid(xyz,uv,bone,digit)
            # Close the end of every loft, including the hidden shoulder sockets.
            for n in (0,-1):
                if data[n,3] <= 0: continue
                cap = xyz[n].copy()
                cap[:,0], cap[:,2] = np.mean(data[n,1:3]),data[n,4]
                rim = xyz[n]
                pair = np.stack([cap,rim] if n==0 else [rim,cap])
                rimuv = np.broadcast_to(uv, xyz.shape[:2]+(2,))[n]
                self.grid(pair, np.stack([np.broadcast_to(rimuv[len(rimuv)//2],rimuv.shape),rimuv]),bone,digit)

    def oval(self, x,y,z,w,h,d,tex,bone=-1,digit=-1,project=False):
        rows = [(y-h*np.cos(a),x-w*np.sin(a),x+w*np.sin(a),d*np.sin(a),z)
                for a in np.linspace(0,np.pi,9)]
        self.form(rows,tex,None if project else tex,bone,digit,16)

    def cord(self, points, tex, sides=10):
        # Sweep a tapered round profile along antlers, locks, ribbons and smoke.
        p = np.array(points,float)
        if len(p)>3:
            t = np.arange(len(p))
            p = PchipInterpolator(t,p)(np.linspace(0,t[-1],len(p)*3))
        path = p[:,:3]
        tangent = np.gradient(path,axis=0)
        tangent /= np.linalg.norm(tangent,axis=1)[:,None]
        across = np.cross(tangent,[0,0,1])
        across /= np.maximum(.000001,np.linalg.norm(across,axis=1)[:,None])
        normal = np.cross(across,tangent)
        a = np.linspace(0,2*np.pi,sides+1)[:,None]
        ring = across[:,None,:]*np.cos(a)+normal[:,None,:]*np.sin(a)
        self.grid(path[:,None,:]+p[:,3,None,None]*ring,tex)


def hand(a,k,s,wrist,wy,angle,skin,z0=3):
    u=a.unit
    # Finger spacing is calibrated to the keyboard contact pads, in world units.
    begin=len(a.vertices)
    a.oval(wrist,wy+.058*u,z0,.111*u,.126*u,.061*u,skin,k+2)
    a.oval(wrist-s*.105*u,wy+.098*u,z0+.014*u,.04*u,.084*u,.041*u,skin,k+2)
    for j,(dx,ln) in enumerate([(-.059,.25),(.026,.258),(.076,.238),(.12,.20)]):
        xx=wrist+s*dx*u
        width=(.029,.027,.024,.021)[j]
        # Taper three phalanges and leave the two outer fingers relaxed on the palm.
        rows=[]
        for t,r,z in [(.083,.87,0),(.128,1,-.007),(.162,.92,-.004),(.186,.95,.003),
                      (ln-.012,.76,.016),(ln-.004,.54,.018),(ln,.09,.019)]:
            c=xx-s*dx*u*.21*max(0,1-(t-.083)/.077)
            rows.append((wy+u*t,c-u*r*width,c+u*r*width,u*r*width,z0+u*z))
        a.form(rows,skin,skin,k+2,j,sides=12)
    # Align the local palm with the forearm so a 3-D rotation places it palm down.

    for v in a.vertices[begin:]:
        dx,dy=v[0]-wrist,v[1]-wy
        v[0]=wrist+np.cos(angle)*dx+np.sin(angle)*dy
        v[1]=wy-np.sin(angle)*dx+np.cos(angle)*dy


class Actor(Mesh):
    def __init__(self, name, size, height, shoulder_y, left, right, radius, skin):
        self.name = name
        self.source, = SOURCE.glob(name + '.*')
        with Image.open(self.source) as pic:
            assert pic.size == size, f'{name}: expected original {size} frame'
        super().__init__()
        self.size = size
        self.shoulders = left, right
        self.y, self.r, self.skin = shoulder_y, radius, skin
        self.unit = height / (3.2 if name == '乔巴' else 4.55)
        self.anchors = []
        self.atlas = self.legs = self.profile_uv = self.sway = None

    def stitch(self, xyz, uv):
        # Split UVs share a welded rest position. Bake matching edge colours
        # into both charts, with a narrow falloff away from the cut.
        atlas=np.asarray(self.atlas).copy()
        pixels=np.rint(uv).astype(int).clip([0,0],np.array(self.size)-1)
        _,idx,n=np.unique(np.round(xyz,4),axis=0,return_inverse=True,return_counts=True)
        idx=idx.ravel()
        many=n[idx]>1
        x,y=pixels[many].T
        groups=idx[many]
        rgb=atlas[y,x].astype(float)
        avg=np.column_stack([np.bincount(groups,c,minlength=len(n))/n for c in rgb.T])
        delta=avg[groups]-rgb
        edge=np.zeros(atlas.shape[:2],bool)
        cuts=(np.abs(delta).max(axis=1)>1)&(n[groups]<=4)
        edge[y[cuts],x[cuts]]=True
        if edge.any():
            correction=np.zeros(atlas.shape,np.float32)
            correction[y[cuts],x[cuts]]=np.clip(delta[cuts],-70,70)
            dist,nearest=ndi.distance_transform_edt(~edge,return_indices=True)
            correction=correction[tuple(nearest)]*np.clip(1-dist[:,:,None]/5,0,1)
            atlas=np.clip(atlas+ndi.gaussian_filter(correction,(.85,.85,0)),0,255).astype('uint8')
        self.atlas=Image.fromarray(atlas)

    def save(self):
        xyz = np.array(self.vertices)
        uv = np.array(self.uv)
        if self.atlas is not None:
            self.stitch(xyz[self.head_end:],uv[self.head_end:])
        uv=uv/self.size
        anchors = np.array(self.anchors,float)
        # Source space points down. The runtime uses a right-handed, Y-up rig.
        scale = np.array([1,-1,1])/self.unit
        xyz *= scale
        anchors *= scale
        weights = (np.array(self.bones)[:,None] == np.arange(6)).astype(float)
        if self.legs is not None:
            # Smooth the elbow inside a narrow sleeve around the joint. Keep
            # fingertips rigid for accurate keyboard and mouse contacts.
            for k in (0,3):
                axis=anchors[k+2]-anchors[k]
                axis/=np.linalg.norm(axis)
                # Both overlapping cuffs use the same longitudinal skinning field.
                fraction=np.clip(.5+(xyz-anchors[k+1])@axis/.32,0,1)
                blend=fraction*fraction*(3-2*fraction)
                arm=weights[:,k:k+2].sum(axis=1)>0
                weights[arm,k]=1-blend[arm]
                weights[arm,k+1]=blend[arm]
                shoulder=np.clip(.76+(xyz-anchors[k])@axis/.28,.24,1)
                weights[arm,k]*=shoulder[arm]
        fingers = (np.array(self.digits)[:,None] == np.arange(2)).astype(float)
        assert np.isfinite(xyz).all() and uv.min()>=0 and uv.max()<=1
        assert anchors.shape==(6,3) and np.all(weights.sum(axis=0)>30)
        assert np.all(fingers.sum(axis=0)>30) and np.ptp(xyz[:,2])>.25
        key = sha256(self.source.read_bytes()).hexdigest()[:16].upper()
        dst = MODEL_DIR / f'{self.name} · 双手互动 · 主体-{key}.skin.glb'
        with TemporaryDirectory(dir=MODEL_DIR) as tmp:
            tex = self.source
            extras = dict(fingerWeights=fingers,deskAvatar=True)
            if hasattr(self,'parts'):
                extras['parts']=self.parts
            if self.sway:
                start,end,root,tip=self.sway
                t=np.clip((-xyz[start:end,1]*self.unit-root)/(tip-root),0,1)
                if self.name=='索隆':
                    t*=np.clip((787+xyz[start:end,1]*self.unit)/42,0,1)
                extras['sway']=[start,np.rint(t*t*(3-2*t)*255).astype('uint8')]
            if self.legs is not None:
                extras['legAnchors']=self.legs*scale
            if self.profile_uv is not None:
                extras['profileUV']=self.profile_uv
            if self.atlas is not None:
                tex=Path(tmp)/'atlas.png'
                self.atlas.save(tex)
            elif tex.suffix=='.webp':
                tex = Path(tmp)/'texture.png'
                with Image.open(self.source) as pic: pic.save(tex)
            pending = Path(tmp)/'mesh.glb'
            write_glb(xyz,np.array(self.faces),uv,tex,pending,
                      (anchors,weights,extras))
            pending.replace(dst)
        print(self.name,len(xyz),len(self.faces),dst.stat().st_size)



if __name__ == '__main__':
    import GearFive
    import Turnarounds
    GearFive.build().save()
    for name in Turnarounds.DATA:
        Turnarounds.build(name).save()
