from pathlib import Path
import tempfile
import numpy as np
from scipy import ndimage as ndi
from PIL import Image
from PhotoMesh import prepare
from skimage.measure import marching_cubes
from CrewMeshes import Actor, hand
from ReconstructLuffy import MODEL_DIR

SHEET = MODEL_DIR/'五档路飞三视图.png'


def depth_prior(sheet,mask):
    # Project the network's 3-D occupancy into the front-view calibration frame.
    with tempfile.TemporaryDirectory(dir=MODEL_DIR) as work:
        front=Image.fromarray(np.dstack((sheet[:,:650],mask[:,:650].astype('uint8')*255)))
        left,top,right,bottom=front.getbbox()
        field=prepare(front.crop(front.getbbox()),Path(work))
        solid = field.transpose(1,2,0,3)[:,:,:,0] > np.log(25)+1
        valid=solid.any(axis=2)
        if valid.sum()<150:
            raise ValueError('TripoSR 未生成有效的角色深度')
        fz = solid.shape[-1]-1-np.argmax(solid[:,:,::-1],axis=2)
        bz = np.argmax(solid,axis=2)
        span = np.where(valid, fz-bz, 0.)
        # Retain small depth variations without overriding the aligned side silhouette.
        near=ndi.distance_transform_edt(~valid,return_distances=False,return_indices=True)
        thickness=ndi.gaussian_filter(span[tuple(near)],.88)
        mid=ndi.gaussian_filter(((fz+bz)/2)[tuple(near)],1)
        xy=np.column_stack(np.where(valid))
        def sample(x,y):
            coords=xy.min(0)[:,None,None]+np.stack([(x-left)/(right-left),(bottom-y)/(bottom-top)])*np.ptp(xy,axis=0)[:,None,None]
            def pick(data):
                return ndi.map_coordinates(data,coords,order=1,mode='nearest')
            return pick(thickness)*4.95, (pick(mid)-np.median(mid[valid]))*9.9
        return sample


def read_sheet(path=SHEET):
    sheet=np.asarray(Image.open(path).convert('RGB'))
    assert sheet.shape==(887,1774,3)
    r,g,b=sheet.astype(float).transpose(2,0,1)
    mask=g-np.maximum(r,b)<32
    return sheet,mask


def signed(mask):
    return ndi.distance_transform_edt(mask)-ndi.distance_transform_edt(~mask)


def add_volume(a, distance, axes, uv_for, profile=None):
    verts,faces,_,_=marching_cubes(ndi.gaussian_filter(distance,.55),0,allow_degenerate=False)
    verts=np.array([np.interp(v,np.arange(len(ax)),ax) for v,ax in zip(verts.T,axes)]).T
    # The skin is evaluated every frame. Merge local cells before splitting UV islands.
    cell = 3.55 if not a.vertices and a.name!='乔巴' else 3.85
    _,index=np.unique(np.round(verts/cell).astype(int),axis=0,return_inverse=True)
    index=index.ravel()
    verts=np.array([np.bincount(index,c)/np.bincount(index) for c in verts.T]).T
    faces=index[faces]
    faces=faces[np.all(faces!=np.roll(faces,1,axis=1),axis=1)]
    # Fair the welded surface before UV splitting, without shrinking the silhouette.
    src,dst=faces.ravel(),np.roll(faces,1,axis=1).ravel()
    count=np.maximum(1,np.bincount(src,minlength=len(verts)))
    for gain in (.48,-.49,.42,-.44):
        avg=np.column_stack([np.bincount(src,c[dst],minlength=len(verts))/count for c in verts.T])
        verts+=gain*(avg-verts)
    pts=verts[faces]
    normals=np.cross(pts[:,1]-pts[:,0],pts[:,2]-pts[:,0])
    if (normals*(pts.mean(1)-verts.mean(0))).sum()>0:
        faces=faces[:,::-1]
        normals=-normals
    chart=(normals[:,2]>0).astype(int)
    if profile is not None:
        lateral=profile(*pts.mean(1).T)
        chart[lateral]=2
    ids,tri=np.unique(faces+chart[:,None]*len(verts),return_inverse=True)
    xyz=verts[ids%len(verts)]
    uv=uv_for(*xyz.T,ids//len(verts))
    a.faces.extend(tri.reshape(-1,3)+len(a.vertices))
    a.vertices.extend(xyz)
    a.uv.extend(uv)
    a.bones.extend([-1]*len(xyz))
    a.digits.extend([-1]*len(xyz))


def head(a, mask, prior):
    # Use the signed-distance intersection only for the thick crown of hair.
    axes=np.arange(268,470,2.),np.arange(1,190,2.),np.arange(-116,93,2.)
    x,y,z=axes
    X,Y=np.meshgrid(x,y,indexing='ij')
    front=mask[Y.astype(int),X.astype(int)] & ((Y<158)|(np.abs(X-369)<37)) & (Y<177)
    side=mask[(y[:,None]+2).astype(int),(z[None,:]+888).astype(int)] & (y[:,None]<178)
    fd=signed(front)[:,:,None]
    sd=signed(side)[None,:,:]
    depth,center=prior(X,Y)
    radius=np.interp(Y,[10,50,100,120,149,178],[40,72,74,64,55,38])
    radius=.78*radius+.22*depth.clip(28,85)
    bulge=np.sqrt(np.clip(ndi.distance_transform_edt(front)/34,0,1))
    half=(radius*(.24+.76*bulge))[:,:,None]
    middle=(-5+np.clip(center,-21,21)*.23+np.clip((Y-100)*.49,0,32))[:,:,None]
    d=np.minimum(np.minimum(fd,sd),half-abs(z-middle))
    # Clip the fringe around the forehead. The chin and ears have their own
    # continuous surfaces, so the skull cannot carry stray eyes into profile.
    fringe=102+24*np.exp(-((np.abs(X-369)-35)/9)**2)-15*np.exp(-((X-371)/14)**2)
    cut=fringe[:,:,None]+np.clip((32-z)*1.7,0,49)[None,None,:]
    d=np.minimum(d,np.minimum(cut,154)-Y[:,:,None])
    def profile(x,y,z):
        return (z<29)&(z>-51)&(abs(x-369)>33)&(y<105)
    def uv(x,y,z,chart):
        u=np.choose(chart,[x,1401-(x-369)*.965,888+z])
        v=np.choose(chart,[y,10+(y-10)*.96,y+2])
        # Keep the exposed underside of the curls clear of skin and eyebrows.
        shade=(chart==0)&(y>fringe_at(x)) | ((chart==1)&(y>147))
        return np.c_[np.where(shade,383,u),np.where(shade,77,v)]
    def fringe_at(x):
        return np.interp(x,X[:,0],fringe[:,0])-4
    add_volume(a,d,axes,uv,profile)
    face(a)


def face(a):
    # The smile and eyes wrap around one skin. Do not cross-fade a second
    # pair of eyes from the side view as the camera passes the cheekbone.
    def project(x,y,z,rear):
        if rear:
            u=np.full_like(x,248)
            v=np.full_like(y,847)
        else:
            # Bend the outer edges of the smile around the cheek. The front-facing
            # landmarks stay put, with a shallower UV slope towards each temple.
            dx=x-369
            band=np.clip((y-137)/9,0,1)*np.clip((171-y)/11,0,1)
            u=369+dx*(1-.21*band*(dx/40)**2)
            v=y
        return np.stack((u,v),-1)
    def sculpt(x,y,z,t):
        def relief(cx,cy,w,h):
            return np.exp(-((abs(x-369)-cx)/w)**2-((y-cy)/h)**2)
        depth=10*relief(0,139,5,6)+4*relief(0,132,4,12)
        depth+=3*relief(23,116,11,5)-2.8*relief(21,128,10,7)+3*relief(23,143,12,6)
        return x,y,z+np.maximum(0,np.cos(t))*depth
    rings(a,[(74,369,23,10,28),(90,369,37,10,43),(109,369,41,10,47),
             (128,369,41,10,46),(143,369,40,11,43),(154,369,37,15,38),
             (166,369,28,22,29),(173,369,16,27,19),(177,369,0,31,0)],project,sculpt,64)
    for s in (-1,1):
        def ear(x,y,z,rear):
            return np.stack((369+s*44+(x-369-43*s)*.9,y),-1)
        rings(a,[(132,369+s*43,0,5,0),(138,369+s*44,8,12,9),
                 (149,369+s*43,7,12,9),(158,369+s*39,0,9,0)],ear,sides=20)


def rings(a, rows, paint, shape=None, sides=48):
    # Continuous sections from the front and profile landmarks. Duplicate
    # just the UV edge, keeping the normals welded around the whole section.
    from scipy.interpolate import PchipInterpolator
    data=np.asarray(rows,float)
    levels=np.unique(np.r_[data[:,0],np.arange(data[0,0],data[-1,0],4)])
    cx,rx,cz,rz=PchipInterpolator(data[:,0],data[:,1:])(levels).T[:,:,None]
    for rear in (False,True):
        theta=np.linspace(-np.pi/2,np.pi/2,sides//2+1)[None,:]
        if rear: theta=np.pi-theta[:,::-1]
        assert np.all(np.diff(theta)>0)
        sine,cosine=np.sin(theta),np.cos(theta)
        cosine[:,[0,-1]]=0
        x,y,z=np.broadcast_arrays(cx+rx*sine,levels[:,None],cz+rz*cosine)
        if shape: x,y,z=shape(x,y,z,theta)
        uv=paint(x,y,z,rear)
        a.grid(np.stack((x,y,z),-1),uv)


def body(a):
    # Build chest, pelvis, legs and feet independently of the accessory silhouettes.
    def paint(x,y,z,rear):
        u=1402-(x-369)*.98 if rear else x
        return np.stack((u,y),-1)
    def muscle(x,y,z,t):
        def bell(cx,cy,w,h):
            return np.exp(-((np.abs(x-369)-cx)/w)**2-((y-cy)/h)**2)
        relief=11*bell(31,253,25,21)+5*bell(44,292,12,35)
        relief+=sum(5.4*bell(15,cy,13,11) for cy in (300,323,347))
        relief-=3*bell(0,311,3,59)
        z=z+relief*np.maximum(0,np.cos(t))**.6-6*bell(33,250,29,46)*np.maximum(0,-np.cos(t))
        return x,y,z
    rings(a,[(149,369,14,1,15),(170,369,20,0,23),(192,369,21,-1,25),
             (201,369,37,-2,32),(212,369,65,-3,43),(225,369,74,-4,54),
             (250,369,71,-2,58),(271,369,65,-2,55),(298,369,56,1,48),
             (330,369,51,3,44),(350,369,51,4,44),(382,369,58,3,47),
             (398,369,57,2,42)],paint,muscle,64)

    def belt(x,y,z,t):
        return x,y,z+np.cos(t)*2.7*np.sin((y+.14*(x-369))*.34)
    rings(a,[(366,369,52,2,44),(375,369,61,2,51),(391,369,68,2,56),
             (413,369,76,1,60),(425,369,72,1,54)],paint,belt)
    def shorts(x,y,z,rear):
        # The tied sash covers the right leg in the source. Use the opposite
        # trouser panel beneath it, so cloth can lift clear of the moving thigh.
        offset=x-369
        if y.max()>500:
            # Only the outer leg needs mirrored cloth. Do not interpolate across
            # two atlas islands in the middle of a triangle.
            offset=-np.abs(offset)*.94
        u=1402-offset if rear else 369+offset
        return np.stack((u,y),-1)
    rings(a,[(408,369,65,0,49),(430,369,77,-2,60),(450,369,79,-4,62),
             (465,369,63,-5,55),(480,369,26,-4,32),(484,369,0,-3,0)],shorts)
    for s in (-1,1):
        def segment(rows,material,modifier=None):
            rings(a,[(y,369+s*c,r,z,d) for y,c,r,z,d in rows],material,modifier,36)
        def folds(x,y,z,t):
            ridge=3.7*np.sin(6*t+s*y*.044)*np.sin(np.clip((y-445)/134,0,1)*np.pi)
            return x+ridge*np.sin(t),y,z+ridge*np.cos(t)
        segment([(423,42,25,0,37),(451,43,39,-2,57),(472,49,44,-2,59),
                 (492,58,44,-3,59),(526,72,45,-4,56),(553,79,47,-4,54),
                 (576,80,46,-4,49),(594,80,38,-4,38)],shorts,folds)
        def fleece(x,y,z,t):
            puff=3*np.cos(11*t)+1.5*np.sin(17*t)
            return x+puff*np.sin(t),y-.16*s*(x-369-s*80)+1.7*np.cos(9*t),z+puff*np.cos(t)
        segment([(565,80,42,-4,43),(571,80,51,-4,52),(586,80,54,-4,56),
                 (600,80,49,-4,51),(606,80,39,-4,40),(608,80,20,-4,20)],paint,fleece)
        def skin(x,y,z,rear):
            # Use the middle of the same shin on both sides. Sampling its
            # outline projects a continuous ink line down the side of a leg.
            v=y.clip(617,785)
            u=369+s*np.interp(v,[617,660,695,750,785],[81,91,99,109,115])
            return np.stack((u+.33*(x-u),v),-1)
        segment([(586,80,22,0,23),(612,81,22,1,25),(637,86,24,-4,29),
                 (659,91,23,-12,28),(699,99,18,-19,22),(745,109,13,-24,16),
                 (774,114,14,-24,16),(790,115,17,-24,20),(816,116,16,-21,21),
                 (838,116,13,-19,14)],skin)
        sandal(a,s)


def sandal(a,s):
    # Longitudinal sole, instep and toes. Turn the foot outward around the ankle.
    start=len(a.vertices)
    skin=(248,847)
    straw=(218,863)
    strap=(212,822)
    ang=np.linspace(0,2*np.pi,37)
    for rows,tex in [([(0,0),(1,32),(3,40),(9,41),(13,39),(14,0)],straw),
                     ([(0,0),(1,29),(5,34),(15,33),(23,28),(32,22),(42,17),(49,12),(53,0)],skin)]:
        h,r=np.array(rows).T[:,:,None]
        sole=tex==straw
        z=(6 if sole else -2-.46*h)+r*(1.77 if sole else 1.60)*np.sin(ang)
        x=r*np.cos(ang)*(1+.15*np.sin(ang))
        a.grid(np.stack(np.broadcast_arrays(x,(872 if sole else 859)-h,z),-1),tex)
    # Exposed rim of the woven sole.
    rim=np.linspace(0,2*np.pi,49)
    a.grid(np.stack(np.broadcast_arrays(41.2*np.cos(rim)*(1+.15*np.sin(rim)),
        np.array([[861],[863]]),6+73*np.sin(rim)),-1),(200,859))
    for j in range(5):
        r=9.6-j*1.12
        a.oval(-24+j*13,858-r*.88,50-j*2.8,r*.91,r,16-j*1.3,skin)
    for side in (-1,1):
        a.cord([(side*34,858,-13,5),(side*32,841,0,5),
                (side*22,832,18,5),(-10+side*8,835,37,5),(-16,850,53,4)],strap)
    for p in a.vertices[start:]:
        x,z=p[0],p[2]+24
        p[0]=369+s*(115+.94*x+.34*z)
        p[2]=.94*z-.34*x-24


def sash(a):
    # Free end of the belt, an actual pleated strip wrapped around the right hip.
    for back in (False,True):
        t=np.linspace(0,1,30)[:,None]
        v=np.linspace(0,1,17)[None,:]
        x=416+21*t+v*(23+47*t)
        y=370+t*(162+8*np.sin(4*v)-8*v)+8*v
        z=53+31*t-32*v+7*np.sin(12*v+1.6*t)+(-3 if back else 0)
        u=422+14*t+v*(12+40*t)
        a.grid(np.stack((x,y,z),-1),np.stack((u,y.clip(385,513)),-1))


def curls(a):
    # Flame locks curve out of the scalp in depth. Leave the face open.
    for sign in (-1,1):
        def lock(nodes,tex):
            a.cord([(369+sign*x,y,z,r) for x,y,z,r in nodes],tex,12)
        ivory=(373,68)
        shade=(383,77)
        lock([(36,70,28,9),(49,76,38,14),(54,94,35,12),
              (66,97,30,8),(74,87,22,5),(71,79,16,0)],ivory)
        lock([(40,102,6,12),(56,106,12,17),(62,119,7,9),
              (76,124,3,7),(86,113,-1,0)],shade)
        lock([(29,48,6,11),(43,47,-1,17),(58,56,-11,11),
              (72,49,-20,7),(67,34,-27,0)],ivory)
        lock([(36,98,-29,12),(53,88,-40,17),(51,73,-55,13),
              (59,60,-69,8),(72,60,-74,0)],ivory)
        lock([(8,120,-53,13),(25,115,-66,19),(41,126,-76,12),
              (52,132,-79,7),(66,125,-84,0)],shade)
    a.cord([(372,60,-5,13),(367,45,-22,20),(380,31,-32,14),
            (390,29,-47,9),(397,34,-57,6),(394,44,-63,0)],(373,68),14)


def straw_hat(a):
    # Radial surface of revolution. Project the red band and weave from the rear view.
    r=np.array([0,36,46,49,51,52,54,72,81,84,83,77,50,0])[:,None]
    h=np.array([-128,-124,-116,-107,-93,-85,-82,-82,-79,-75,-69,-60,-49,-41])[:,None]
    angle=np.linspace(0,2*np.pi,49)
    x,y=r*np.cos(angle),r*np.sin(angle)
    uv=np.stack([1402-.96*x,245+.96*y],axis=-1)
    pos=np.stack([369+x,247+y,h+9-.06*y],axis=-1)
    a.grid(pos[:4],uv[:4])
    a.grid(pos[3:6],(808,242))
    a.grid(pos[5:],uv[5:])


def arms(a):
    # Measured upper arm, forearm and palm in the A pose. UVs sample the same
    # horizontal section on both sides of the turnaround.
    for i,s in enumerate((-1,1)):
        k=3*i
        def pos(dx): return 369+s*dx
        shoulder,elbow,wrist=pos(69),pos(121),pos(167)
        a.anchors.extend([(shoulder,233,0),(elbow,319,1),(wrist,418,3)])
        def back(x,y):
            return np.stack([1398-(x-369)*.99,np.broadcast_to(y,x.shape)],-1)
        def limb(rows,bone):
            a.form([(y,pos(c)-r,pos(c)+r,r*1.14,z) for y,c,r,z in rows],back,bone=bone,inset=.22,sides=24)
        limb([(211,63,3,0),(216,66,15,0),(225,69,20,0),(240,71,23,0),
              (255,75,21,0),(280,88,22,0),(304,107,17,1),(317,119,15,1),
              (322,123,16,1),(333,130,18,2),
              (350,138,18,2),(372,148,15,2),(403,162,11,3),(418,167,11,3),
              (424,168,6,3)],k)
        hand(a,k,s,wrist,418,np.arctan2(s*46,99),(345,346))


def smoke(a):
    pearl=(373,68)
    for s in (-1,1):
        def wisp(seq):
            a.cord([(369+s*x,y,z,r) for x,y,z,r in seq],pearl,12)
        wisp([(45,154,-28,4),(91,158,-40,12),(118,175,-31,16),
              (134,188,-8,14),(139,214,15,10),(124,238,47,6),
              (101,253,65,7),(85,278,78,11),(87,297,79,14),
              (108,317,71,10),(142,323,58,5),(166,343,52,3),(161,364,54,0)])
        wisp([(92,285,76,7),(84,311,79,8),(97,324,77,5),(113,318,74,0)])
        wisp([(106,178,-29,7),(119,160,-25,9),(139,157,-21,4),(140,146,-20,0)])


def build():
    sheet,mask=read_sheet()
    prior=depth_prior(sheet,mask)
    a=Actor('五档路飞',(1024,574),862,233,300,438,22,(345,346))
    a.size=(sheet.shape[1],sheet.shape[0])
    a.unit=152.
    # Bake a bleed border around the UV islands, keeping the original sheet unchanged.
    nearest=ndi.distance_transform_edt(~ndi.binary_erosion(mask,iterations=3),return_distances=False,return_indices=True)
    a.atlas=Image.fromarray(sheet[tuple(nearest)])
    head(a,mask,prior)
    a.head_end=len(a.vertices)
    # A continuous facial UV chart is used for both material inputs.
    a.profile_uv=np.array(a.uv)/a.size
    curls(a)
    hair_end=len(a.vertices)
    pivot=np.array([369,164,0])
    for point in a.vertices:
        point[:]=pivot+(point-pivot)*1.06
    body(a)
    arms(a)
    hat=len(a.vertices)
    straw_hat(a)
    belt=len(a.vertices)
    sash(a)
    start=len(a.vertices)
    a.parts=[a.head_end,hair_end,hat,belt,start]
    assert all(j>i for i,j in zip(a.parts,a.parts[1:]))
    smoke(a)
    a.sway=(start,len(a.vertices),154,345)
    a.legs=np.array([[369+s*dx,y,z] for s in (-1,1)
                     for dx,y,z in [(48,451,0),(80,601,0),(113,784,-23)]],float)
    return a


if __name__=='__main__':
    build().save()
