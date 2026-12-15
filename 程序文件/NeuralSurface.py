"""Project local Hunyuan geometry into the shoulder and leg rig's coordinates."""
import os
from pathlib import Path
import subprocess

import numpy as np
from PIL import Image
from scipy import ndimage as ndi

HERE=Path(__file__).resolve().parent
WEIGHTS=HERE.parent/'角色库'/'Hunyuan3D-2mini'/'hunyuan3d-dit-v2-mini'/'model.fp16.safetensors'


def inputs(pic,body,prop,xy,span):
    # Remove matte noise and keep the ball out of the skeleton.
    mask=body.copy()
    if prop:
        _,(cx,cy),radius=prop
        y,x=np.ogrid[:pic.height,:pic.width]
        mask[(x-cx)**2+(y-cy)**2<(radius*1.015)**2]=False
        labels,_=ndi.label(mask)
        mask=labels==np.bincount(labels.ravel())[1:].argmax()+1
    # Include the shoulders. A tight crop can be reconstructed as a flat card.
    sx,sy=xy[5:7].mean(0)
    head=mask.copy()
    head[int(sy+.21*span):]=False
    head[:,abs(np.arange(pic.width)-sx)>.64*span]=False
    for region in (mask,head):
        image=pic.copy()
        image.putalpha(Image.fromarray(np.where(region,np.asarray(pic)[:,:,3],0).astype('uint8')))
        bounds=image.getbbox()
        if not bounds: return
        yield image.crop(bounds),np.array(bounds)


def infer(folder,sources,python):
    if len(sources)!=2 or any(min(image.size)<8 for image,_ in sources):
        raise ValueError('无法分离头部和躯干')
    if not WEIGHTS.exists() or WEIGHTS.stat().st_size!=3819958234:
        raise ValueError('未找到完整的混元 Mini 权重')
    paths=[]
    for i,(image,_) in enumerate(sources):
        path=folder/f'scan{i}.png'
        image.save(path)
        paths.append(path)
    result=subprocess.run([str(python),'-B','-X','utf8',str(HERE/'HunyuanInference.py'),*paths],
        timeout=300,capture_output=True,encoding='utf-8',errors='replace',
        env=dict(os.environ,TEMP=str(folder),TMP=str(folder)),creationflags=subprocess.CREATE_NO_WINDOW)
    if result.returncode:
        raise ValueError(result.stderr.strip().splitlines()[-1][:160] if result.stderr else '混元进程未完成')
    print(result.stdout.strip(),flush=True)
    return tuple(read_scan(p.with_suffix('.npz'),*src,bust=i==1)
                 for i,(p,src) in enumerate(zip(paths,sources)))


def read_scan(path,image,bounds,bust=False):
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components
    with np.load(path,allow_pickle=False) as mesh:
        v=mesh['vertices'].astype(float)
        f=mesh['faces']
    # Discard floating triangles before scaling to the photographic silhouette.
    edges=coo_matrix((np.ones(f.size,np.uint8),(f.ravel(),f[:,[1,2,0]].ravel())),
                     shape=(len(v),len(v)))
    _,ids=connected_components(edges,directed=False)
    main=ids==np.bincount(ids).argmax()
    if bust:
        f=(np.cumsum(main)-1)[f[main[f[:,0]]]]
    v=v[main]
    if len(v)<500 or not np.isfinite(v).all() or np.ptp(v,axis=0).min()<.025:
        raise ValueError('重建表面不完整')
    w,h=image.size
    ref=np.asarray(image.getchannel('A').resize((128,128)))>100
    best=0
    for sign in (1,-1):
        points=v*[sign,-1,sign]
        size=np.ptp(points,axis=0)
        uv=(points[:,:2]-points[:,:2].min(0))/size[:2]
        silhouette=np.zeros_like(ref)
        x,y=np.rint(uv*127).astype(int).T
        silhouette[y,x]=True
        silhouette=ndi.binary_closing(silhouette,iterations=2)
        overlap=(ref & silhouette).sum()/(ref | silhouette).sum()
        if overlap>best:
            best=overlap
            z=(points[:,2]-np.median(points[:,2]))*h/size[1]
            surface=np.column_stack((uv*[w-1,h-1]+bounds[:2],z))
    print('Scan overlap:',round(best,3),flush=True)
    thickness=np.ptp(v[:,2])/np.ptp(v[:,1])
    if best<(.68 if bust else .50) or not ((.27 if bust else .09)<thickness<1.25):
        return None
    if bust:
        # Reverse the marching-cubes winding for the Y-up export.
        return surface,f[:,::-1]
    return surface


def head_mesh(scan,top,chin,height,atlas_y,line,mid,size,profile):
    """Retain the generated facial and hair geometry above the collar."""
    v,f=scan
    rel=(v[:,1]-top)/(chin-top)
    f=f[(rel[f]<=1.035).all(1)]
    if len(f)<1000: return None
    ids,index=np.unique(f.ravel(),return_inverse=True)
    p=v[ids].copy()
    # Merge subpixel triangles for the always-on desktop renderer.
    _,group=np.unique(np.rint(p*72/(chin-top)),axis=0,return_inverse=True)
    group=group.ravel()
    count=np.bincount(group)
    p=np.stack([np.bincount(group,weights=c)/count for c in p.T],1)
    f=group[index].reshape(-1,3)
    f=f[(f!=f[:,[1,2,0]]).all(1)]
    if len(f)<500: return None
    from scipy.sparse import coo_matrix
    adj=coo_matrix((np.ones(f.size),(f.ravel(),f[:,[1,2,0]].ravel())),
                   shape=(len(p),len(p))).tocsr()
    adj=adj+adj.T
    deg=np.asarray(adj.sum(axis=1))
    for _ in range(2):
        p+=.44*(adj@p-deg*p)/np.maximum(1,deg)
    x,y,z=p.T
    lat=np.clip((y-top)/(chin-top),0,1)
    if not (.51<np.ptp(z)/(chin-top)<1.6 and .53<np.ptp(x)/(chin-top)<1.65):
        return None
    # Align each latitude to the observed contour without flattening its depth.
    rows=np.rint(lat*64).astype(int)
    lo=np.full(65,np.inf)
    hi=-lo
    np.minimum.at(lo,rows,x)
    np.maximum.at(hi,rows,x)
    ok=np.flatnonzero(hi>lo)
    if len(ok)<50: return None
    def smooth(values):
        return ndi.gaussian_filter1d(np.interp(np.arange(65),ok,values[ok]),1.35)[rows]
    left,right=smooth(lo),smooth(hi)
    center=(right+left)*.5
    r=(right-left)*.5
    u=np.clip((x-center)/np.maximum(.5,r),-1,1)
    v0=np.clip(y,line[0],line[-1])
    px=np.interp(v0,line,mid)+.96*u*np.interp(v0,line,size)
    z=(z-(z.min()+z.max())*.5)*np.clip(.82/np.ptp(z),.72*height/(chin-top),1.19*height/(chin-top))
    # Fold the cut inside the overlapping collar.
    tuck=np.clip((lat-.84)/.16,0,1)**2
    x=(x-np.median(center))*min(.823/np.ptp(x),height/(chin-top))
    p=np.stack((x*(1-.79*tuck),lat*height,z*(1-.79*tuck)+.034*tuck),1)
    back=(p[f,2].mean(1)<0)
    keys,tri=np.unique(f+back[:,None]*len(p),return_inverse=True)
    j=keys%len(p)
    rear=keys>=len(p)
    uv=np.stack((px[j],v0[j]),1)
    uv[rear,0]=3+185*(.5+.5*u[j[rear]])
    uv[rear,1]=atlas_y+3+185*lat[j[rear]]
    actual=uv.copy()
    if profile>.45:
        angle=np.arctan2(x,np.maximum(z,.001))
        actual[~rear,0]=387+185*(.5+angle[j[~rear]]/np.pi)
        actual[~rear,1]=atlas_y+3+185*lat[j[~rear]]
    return p[j],tri.reshape(-1,3),uv,actual


def transfer(points,scan,source_y,source_x,half_width,scale,part):
    """Sample the scan along the same rings as the rig, removing the input pose.

    The angular coordinate keeps the back distinct from the chest and gives
    both sides of a UV seam exactly the same displacement.
    """
    from scipy.spatial import cKDTree
    if scan is None:
        return False
    x,y,z=scan.T
    start,end=source_y[0],source_y[-1]
    mask=(y>=start)&(y<=end)&(abs(x-np.interp(y,source_y,source_x))<half_width)
    if mask.sum()<300:
        return False
    x,y,z=x[mask],y[mask],z[mask]
    # The depth centre may move considerably in a leaning or running pose.
    bins=np.linspace(start,end,48)
    sections=[]
    for h in bins:
        keep=abs(y-h)<(end-start)*.024
        if keep.sum()<10: continue
        lo,hi=np.percentile(np.stack((x[keep],z[keep])),[2,98],axis=1)
        sections.append((h,*((hi+lo)*.5)))
    if len(sections)<25: return False
    h,cx,cz=np.asarray(sections).T
    dx=x-np.interp(y,h,ndi.gaussian_filter1d(cx,3))
    dz=z-np.interp(y,h,ndi.gaussian_filter1d(cz,4))
    angle=np.arctan2(dx,dz)
    radius=np.hypot(dx,dz)*scale
    p=np.asarray(points)
    levels,rows=np.unique(p[:,1],return_inverse=True)
    rows=rows.reshape(-1)
    q=p[:,[0,2]]
    lo=np.full((len(levels),2),np.inf)
    hi=-lo
    np.minimum.at(lo,rows,q)
    np.maximum.at(hi,rows,q)
    offset=q-(hi+lo)[rows]*.5
    theta=np.arctan2(offset[:,0],offset[:,1])
    original=np.linalg.norm(offset,axis=1)
    # Use source joint positions for the bend, not the lengths of the new legs.
    target_y=np.interp(p[:,1],np.linspace(levels[0],levels[-1],len(source_y)),source_y)
    def coordinates(height,t):
        return np.column_stack(((height-start)*scale,.33*np.sin(t),.33*np.cos(t)))
    dist,idx=cKDTree(coordinates(y,angle)).query(coordinates(target_y,theta),k=9)
    weights=1/(.000025+dist**2)
    predicted=(radius[idx]*weights).sum(1)/weights.sum(1)
    confidence=np.clip(1-(dist[:,0]/.105)**2,0,1)
    fraction=(p[:,1]-levels[0])/np.ptp(levels)
    edge=np.clip(np.minimum(fraction,1-fraction)*10,0,1)
    gain,limit={'shirt':(.74,.108),'leg':(.56,.068)}[part]
    delta=np.clip(predicted-original,-limit,limit)*gain*confidence*edge
    # Blur offsets around the closed rings, excluding the duplicate seam
    # vertices. Keep the photographed face width as the projection constraint.
    halves=delta.reshape(2,len(levels),-1)
    joined=np.concatenate((halves[0,:,:-1],halves[1,:,:-1]),axis=1)
    smooth=ndi.gaussian_filter(joined,(2.1,1.4),
                               mode=('nearest','wrap'))
    n=halves.shape[2]-1
    delta=np.vstack((smooth[:,:n+1],np.c_[smooth[:,n:],smooth[:,0]])).ravel()*edge
    shift=offset*(delta/np.maximum(original,.02))[:,None]
    shift[:,0]*=.44
    p[:,[0,2]]=q+shift
    return bool(np.any(abs(delta)>.001))
