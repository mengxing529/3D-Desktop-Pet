"""Photo textured cat/dog head and a weighted, estimated four-limb body."""
import sys
import numpy as np
from scipy import ndimage
from PIL import Image
from PoseRig import MODEL, detect
from ReconstructLuffy import write_glb


def classify(pic):
    # ImageNet dog and domestic cat classes. Keep ambiguous images on the original path.
    model=MODEL.with_name('classifier.onnx')
    if not model.is_file() or model.stat().st_size<10000000:
        return None
    sys.path.insert(0,str(MODEL.parent/'runtime'))
    import onnxruntime as ort
    opts=ort.SessionOptions()
    opts.intra_op_num_threads=3
    net=ort.InferenceSession(str(model),opts,providers=['CPUExecutionProvider'])
    image=np.array(pic.resize((224,224)).convert('RGBA'),dtype='f')
    alpha=image[:,:,3:]/255
    rgb=(image[:,:,:3]*alpha+128*(1-alpha))/255
    x=((rgb-[.485,.456,.406])/[.229,.224,.225]).transpose(2,0,1)[None].astype('f')
    out=net.run(None,{net.get_inputs()[0].name:x})[0].ravel()
    prob=np.exp(out-out.max())
    prob/=prob.sum()
    dog=prob[151:269].sum()
    cat=prob[281:286].sum()
    if max(dog,cat)<.32:
        return None
    return 'cat' if cat>dog else 'dog'


def identify(pic,forced=False):
    model=MODEL.with_name('animal.onnx')
    if not model.exists(): return None
    kind=classify(pic)
    if not kind and not forced: return None
    p,confidence=detect(pic,model)
    eyes=p[:2]
    gap=np.linalg.norm(eyes[0]-eyes[1])
    if (confidence[:2].min()<.50 or confidence[2]<.35 or gap<max(7,pic.width*.055)
        or abs(eyes[0,1]-eyes[1,1])>.55*gap or abs(p[2,0]-eyes[:,0].mean())>.71*gap
        or not ((p[:3]>=0)&(p[:3]<pic.size)).all()):
        return None
    return kind or 'dog',p


def build(pic,detected,field,folder,output):
    kind,marks=detected
    cat=kind=='cat'
    w,h=pic.size
    eye=marks[:2].mean(0)
    gap=np.linalg.norm(marks[0]-marks[1])
    nose=marks[2]
    # Estimate an elliptical face boundary. Ray-cast to the cutout to keep the ears.
    rx=min(gap*1.38,max(eye[0],w-eye[0]))
    y0=max(0,eye[1]-gap*1.39)
    y1=min(h-1,max(eye[1]+gap*(1.15 if cat else 1.57),nose[1]+gap*.65))
    if gap>.32*w and h<gap*3.45: y1=h-1
    center=np.array([eye[0],(y0+y1)/2])
    radius=np.array([rx,(y1-y0)/2])
    mask=np.asarray(pic)[:,:,3]>82
    angles=np.linspace(0,2*np.pi,105)
    dirs=np.stack([np.cos(angles),np.sin(angles)],1)*radius
    ts=np.linspace(.18,1.30,150)
    rays=center+ts[:,None,None]*dirs
    valid=((rays>=0)&(rays<[w,y1+1])).all(2)
    xx,yy=rays.clip(0,[w-1,h-1]).astype(int).transpose(2,0,1)
    extent=np.where(valid & mask[yy,xx],ts[:,None],0).max(0)
    # A close-up can run into the rectangular frame. Round only the clipped arcs.
    if gap>.30*w or y1>=h-1:
        limit=1+.08*np.maximum(0,-np.sin(angles))+.035*np.cos(angles*2)**2
        extent=np.minimum(extent,limit)
    extent=ndimage.gaussian_filter1d(extent,1.08,mode='wrap')
    if extent.min()<.21: raise ValueError('动物轮廓不完整，请换一张正面、双眼清楚的猫狗照。')
    edge=dirs*(extent*.982)[:,None]
    size=min(2.12/np.ptp(edge[:,0]),2.08/np.ptp(edge[:,1]))
    top=.18+size*edge[:,1].max()
    head_center=np.array([0,top,.005])
    points=[]; coords=[]; faces=[]; weights=[]; movement=[]; eyelids=[]
    def grid(xyz,uv,bone=-1,wag=0,blink=0,back=False):
        rows,cols=xyz.shape[:2]
        k=np.arange(rows*cols).reshape(rows,cols)[:-1,:-1].ravel()+sum(map(len,points))
        triangles=np.stack([k,k+cols,k+1,k+1,k+cols,k+cols+1],1).reshape(-1,3)
        faces.append((triangles if back else triangles[:,::-1]).ravel())
        points.append(xyz.reshape(-1,3))
        coords.append(np.broadcast_to(uv,xyz.shape[:2]+(2,)).reshape(-1,2))
        wt=np.zeros((rows*cols,6))
        if bone>=0: wt[:,bone]=1
        weights.append(wt)
        movement.append(np.broadcast_to(wag,xyz.shape[:2]).ravel())
        eyelids.append(np.broadcast_to(blink,xyz.shape[:2]).ravel())

    # Pick low contrast patches of coat near either cheek for hidden surfaces.
    rgb=np.asarray(pic)[:,:,:3].astype(float)
    patches=[]
    for side in [-1,1]:
        target=eye+gap*np.array([side*.82,.57])
        y,x=np.ogrid[:h,:w]
        d=ndimage.distance_transform_edt(mask)
        score=np.hypot(x-target[0],y-target[1])+np.maximum(0,gap*.16-d)*3
        score+=np.maximum(0,45-rgb.mean(2))*.007*gap
        v,u=np.unravel_index(score.argmin(),score.shape)
        patches.append(np.array([u/w,v/h]))
    def coat(u,v,side):
        return patches[int(side>0)]+np.stack(np.broadcast_arrays(u*.088*gap/w,v*.112*gap/h),-1)

    r=np.linspace(0,np.pi/2,37)[:,None]
    xy=edge[None]*np.sin(r)[:,:,None]
    pixel=center+xy
    u,v=pixel.transpose(2,0,1)
    dist=((u-nose[0])/(gap*.52))**2+((v-nose[1])/(gap*.42))**2
    depth=.69+(.14 if cat else .32)*np.exp(-dist)
    if field is not None:
        solid=field[:,:,:,0]>np.log(25)+1
        valid=solid.any(0)
        if valid.sum()>100:
            ix,iy=np.nonzero(valid)
            z=(len(solid)-1-solid[::-1].argmax(0)).astype(float)
            z=ndimage.gaussian_filter(z,2)
            detail=ndimage.map_coordinates(z,[ix.min()+u/w*np.ptp(ix),iy.max()-v/h*np.ptp(iy)],order=1)
            depth+=np.clip((detail-np.median(detail))*.0025,-.08,.08)
    blink=np.zeros_like(u)
    for ex,ey in marks[:2]:
        blink+=(v-ey)*size*np.exp(-((u-ex)/(.147*gap))**4-((v-ey)/(.135*gap))**4)
    front=np.stack((xy[:,:,0]*size,-xy[:,:,1]*size,np.cos(r)*depth),2)
    grid(front+head_center,pixel/[w,h],blink=blink)
    rear=front.copy()
    rear[:,:,2]=-.73*np.cos(r)
    # Unwrap the rear hemisphere as a polar chart. Extend the photographed rim
    # into the estimated coat so the join stays continuous from the side.
    theta=np.linspace(0,1,529)[None,:]
    phi=np.linspace(0,1,192)[:,None]
    border=np.stack([np.interp(theta*2*np.pi,angles,row) for row in edge.T],-1)
    rim=center+border*(.92+.08*phi[:,:,None])
    def texel(q):
        return np.stack([ndimage.map_coordinates(rgb[:,:,i],[q[:,:,1]-.5,q[:,:,0]-.5],
                         order=1,mode='nearest') for i in range(3)],-1)
    hair=coat(np.cos(theta*2*np.pi)*phi,-np.sin(theta*2*np.pi)*phi,-1)
    weight=np.clip((phi-.62)/.37,0,1)[:,:,None]
    weight=weight**2*(3-2*weight)
    chart=texel(rim)*weight+texel(hair*[w,h])*(1-weight)
    grid(rear+head_center,np.stack(np.broadcast_arrays(angles/(2*np.pi),r/(np.pi/2)),2),back=True)

    def oval(c,rad,side=1,bone=-1,patch=None):
        count=48 if rad[0]>.26 else 24
        a=np.linspace(0,2*np.pi,count+1)[None,:]
        b=np.linspace(-np.pi/2,np.pi/2,count//2+1)[:,None]
        x,y,z=np.broadcast_arrays(np.cos(b)*np.sin(a),np.sin(b),np.cos(b)*np.cos(a))
        grid(np.stack([x,y,z],2)*rad+c,coat(x,-y,side) if patch is None else patch,bone)

    def tube(path,width,side,bone=-1,tail=False):
        tangent=np.gradient(path,axis=0)
        tangent/=np.linalg.norm(tangent,axis=1,keepdims=True)
        n=np.cross(tangent,[0,0,1] if tail else [1,0,0])
        n/=np.maximum(.0001,np.linalg.norm(n,axis=1,keepdims=True))
        b=np.cross(tangent,n)
        a=np.linspace(0,2*np.pi,25)[None,:,None]
        xyz=path[:,None]+width[:,None,None]*(n[:,None]*np.sin(a)+b[:,None]*np.cos(a))
        t=np.linspace(0,1,len(path))[:,None]
        grid(xyz,coat(np.sin(a[:,:,0]),2*t-1,side),bone,t*t if tail else 0)

    oval([0,-.28,-.12],[.69,.97,.58],-1)
    oval([0,.30,-.10],[.54,.44,.44],-1)
    joints=[]; legs=[]
    for i,side in enumerate([-1,1]):
        leg=np.array([[side*.43,-.49,-.28],[side*.57,-.89,.0],[side*.55,-1.22,.10]])
        legs.extend(leg)
        oval(leg[1],[.277,.43,.38],-1)
        oval(leg[2]+[0,0,.12],[.23,.142,.32],side)
        for dx in [-.11,0,.11]:
            oval(leg[2]+[dx,-.024,.34],[.092,.11,.14],side)
        arm=np.array([[side*.485,.285,0],[side*.603,-.42,-.115],[side*.51,-1.07,.24]])
        joints.extend(arm)
        for j in range(2):
            start,end=arm[j:j+2]
            path=np.linspace(start,end,12)
            width=np.linspace(.234 if j==0 else .18,.181 if j==0 else .136,len(path))
            width+=.014*np.sin(np.linspace(0,np.pi,len(path)))
            tube(path,width,-1,3*i+j)
            oval(start,[width[0]]*3,-1,3*i+j)
        paw=3*i+2
        axis=arm[2]-arm[1]
        axis/=np.linalg.norm(axis)
        oval(arm[2]+axis*.042,[.166,.135,.137],side,paw)
        for dx in [-.113,-.038,.038,.113]:
            oval(arm[2]+axis*(.18-abs(dx)*.32)+[dx,0,0],[.062,.098,.089],side,paw)
    t=np.linspace(0,1,40)
    tail=np.stack([.37+1.07*np.sin(1.88*t),-.83-.24*np.sin(4*t)+t**2*(1.33 if cat else .94),-.20-.44*t],1)
    tube(tail,(.13 if cat else .17)*(1-.42*t)*np.sqrt(1-t**14),-1,tail=True)
    controls=np.zeros((sum(map(len,points)),4))
    controls[:,0]=np.concatenate(eyelids).clip(-.115,.115)
    sway=np.rint(255*np.concatenate(movement)).astype('uint8')
    rig=(np.array(joints),np.vstack(weights),dict(animal=kind,deskAvatar=True,legAnchors=np.array(legs),
         faceDeltas=controls,sway=(len(sway)-len(movement[-1]),sway[-len(movement[-1]):])))
    texture=folder/'animal.png'
    width=max(w,chart.shape[1])
    height=h+chart.shape[0]+16
    for i,uv in enumerate(coords):
        if i==1: coords[i]=(uv*[chart.shape[1]-1,chart.shape[0]-1]+[.5,h+16.5])/[width,height]
        else: coords[i]=uv*[w/width,h/height]
    atlas=np.vstack([np.pad(rgb,((0,8),(0,width-w),(0,0)),mode='edge'),
                     np.pad(chart,((8,0),(0,width-chart.shape[1]),(0,0)),mode='edge')])
    Image.fromarray(atlas.clip(0,255).astype('uint8')).save(texture)
    write_glb(np.vstack(points),np.concatenate(faces),np.vstack(coords).clip(0,1),texture,output,rig)
    print('Animal:',kind,flush=True)
