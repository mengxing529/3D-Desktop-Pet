"""Separate a visible forearm crossing the waist into its own skinned 3D volume."""
import numpy as np
from PIL import Image
from scipy import ndimage


def _segment(x,y,a,b):
    v=b-a
    t=((x-a[0])*v[0]+(y-a[1])*v[1])/(v@v)
    u=t.clip(0,1)
    return np.hypot(x-a[0]-u*v[0],y-a[1]-u*v[1]),t


def _separate_prop(torso,source,estimate,wrist,span,side):
    """Clip an object touching the outer thigh only with a matching pair of trouser legs."""
    if estimate is None or estimate[1][11:15].min()<.55:
        return
    hips,knees=estimate[0][[12,11]],estimate[0][[14,13]]
    if np.any(knees[:,1]-hips[:,1]<span) or (hips[1,0]-hips[0,0])<.38*span:
        return
    j=int(side>0)
    if abs(wrist[1]-hips[j,1])>.36*span or (wrist[0]-hips[j,0])*side<.29*span:
        return
    # Require a contrasting strip directly under the wrist. Preserve skirts, wide
    # trousers and different coloured legs when there is no trustworthy reference.
    rows=np.arange(max(0,int(wrist[1]+.14*span)),min(len(torso),int(knees[j,1]+.26*span)))
    if not len(rows): return
    centers=np.array([np.interp(rows,[a[1],b[1]],[a[0],b[0]]) for a,b in zip(hips,knees)]).round().astype(int)
    if centers.min()<0 or centers.max()>=torso.shape[1]: return
    colors=source[rows,centers,:3].astype(float)
    valid=torso[rows,centers].all(0) & (np.linalg.norm(colors[0]-colors[1],axis=1)<45)
    if valid.mean()<.75: return
    offset=(np.arange(torso.shape[1])-centers[j,:,None])*side
    contrast=np.linalg.norm(source[rows,:,:3]-colors[j,:,None,:],axis=2)
    strip=torso[rows] & valid[:,None] & (offset>.143*span) & (contrast>49)
    contact=strip & (abs(np.arange(torso.shape[1])-wrist[0])<.11*span)
    if contact.any(1).mean()<.48: return
    # The object can overlap the leg. Trace its inner seam after verifying its outer edge.
    seam=torso[rows] & (offset>.063*span) & (contrast>48)
    edge=np.min(np.where(seam & strip.any(1)[:,None],offset,np.inf),axis=1)
    edge=ndimage.median_filter(edge,size=5)
    torso[rows] &= (offset<edge[:,None]) | (edge[:,None]>.34*span)


def layered_skin(pic, field, uv, photo_skin, estimate=None):
    # Keep the subject’s hands clear of the face and each other.
    joints=uv*np.array(pic.size)
    span=joints[3,0]-joints[0,0]
    if not .13*pic.height < span < .44*pic.height:
        return None
    middle=(joints[3,0]+joints[0,0])/2
    if (joints[5,0]-joints[2,0]) < .34*span:
        return None
    source=np.asarray(pic)
    mask=source[:,:,3]>100
    y,x=np.ogrid[:pic.height,:pic.width]
    layers=[]
    torso=mask.copy()
    fill=np.zeros_like(mask)
    folded=False
    sleeves={}
    folded_area=np.zeros_like(mask)
    for i,side in [(0,-1),(3,1)]:
        s,e,w=joints[i:i+3]
        lengths=np.linalg.norm([e-s,w-e],axis=1)/span
        if (lengths.min()<.30 or lengths.max()>1.3 or e[1]-s[1]<.25*span
                or (e[0]-middle)*side<.42*span or (w[0]-middle)*side<.11*span
                or w[1]-s[1]<-.08*span or w[1]-s[1]>2.04*span):
            return None
        angle=(e-s)@(w-e)/(np.linalg.norm(e-s)*np.linalg.norm(w-e))
        folded |= (w[0]-s[0])*side < -.10*span or angle<.48
        tip=w+.21*span*(w-e)/np.linalg.norm(w-e)
        upper,t=_segment(x,y,s,e)
        lower,u=_segment(x,y,e,tip)
        capsule=(upper < span*.18) | (lower < span*.146)
        region=mask & capsule
        if region.sum()<.69*capsule.sum() or mask[upper<.06*span].mean()<=.76:
            return None
        # Preserve patterned fabric, but exclude strong torso colours along a bare arm.
        sample=source[mask & (lower<span*.055) & (u>.48) & (u<.85),:3]
        if len(sample)>5:
            color=np.median(sample,0)
            if np.median(np.linalg.norm(sample-color,axis=1))<24:
                like=np.linalg.norm(source[:,:,:3]-color,axis=2)<52
                region=(region & ((u<.23) | (lower<span*.062) | (upper<span*.124) | like)) | (
                    mask & like & (lower<span*.191) & (u>.25))
        if angle<-.38:
            # A raised forearm can cover its own sleeve. Split into two volumes;
            # a single bisector cannot distinguish elbow from shoulder here.
            sleeves[i]=mask & (upper<span*.157)
            region=mask & (lower<span*.146)
        layers.append(region)
        # Keep shoulder overlap to cover the seam as the upper arm swivels.
        under=mask & (t>.23) & ((upper<.245*span) | (lower<.249*span))
        outside=(x-middle)*side > .49*span
        torso[under & outside]=False
        fill |= under & ~outside
        if i in sleeves:
            # The upturned hand often extends above the shoulder overlap.
            # Restore the shirt underneath, leaving the face and neck untouched.
            hidden=((lower<.25*span) | (np.hypot(x-w[0],y-w[1]+.19*span)<.357*span)) & (y>s[1]-.16*span)
            folded_area |= hidden & ~outside & ((x-middle)*side>.19*span)
            fill |= mask & hidden & ~outside
            torso[mask & hidden & outside & (t>.18)]=False
    if not folded or np.any(layers[0]&layers[1]) or (mask & ~fill).sum()<200:
        return None
    if sleeves:
        for i,side in [(0,-1),(3,1)]:
            if i not in sleeves:
                _separate_prop(torso,source,estimate,joints[i+2],span,side)
    # Remove leftover flecks at the contour, without discarding connected clothing.
    pieces,count=ndimage.label(torso)
    if count>1:
        sizes=np.bincount(pieces.ravel())
        if sleeves:
            # Loose objects below the released hand should not float beside a leg.
            torso &= pieces==1+sizes[1:].argmax()
        else:
            torso &= sizes[pieces] > .008*span**2
        fill &= torso
    # Sample nearby unobstructed fabric for areas revealed when the hands move.
    body=source.copy()
    body[~torso,3]=0
    fill &= torso
    if fill.any():
        clean=torso & ~ndimage.binary_dilation(fill,iterations=max(2,int(span*.035)))
        if not clean.any():
            return None
        closest=ndimage.distance_transform_edt(~clean,return_distances=False,return_indices=True)
        body[fill,:3]=source[tuple(closest[:,fill])][:,:3]
        if folded_area.any():
            # Match the opposite lapel at the same height before extending cloth to the seam.
            yr,xr=np.nonzero(folded_area & fill)
            other=np.rint(2*middle-xr).astype(int)
            ok=(other>=0) & (other<pic.width)
            yr,xr,other=yr[ok],xr[ok],other[ok]
            ok=clean[yr,other]
            body[yr[ok],xr[ok],:3]=source[yr[ok],other[ok],:3]
    core=photo_skin(Image.fromarray(body),field)
    p,f,tex,atlas=core
    extent=np.maximum(5,np.rint(np.array(pic.size)*144/max(pic.size)))
    xy=uv.copy()
    xy[:,1]=1-xy[:,1]
    xy=xy*extent+.5
    anchors=[]
    weights=[np.zeros((len(p),6))]
    points=[p]
    faces=[f]
    textures=[tex]
    charts=[atlas]
    for n,region in enumerate(layers):
        arm=source.copy()
        arm[~region,3]=0
        part,idx,coords,paint=photo_skin(Image.fromarray(arm))
        start=3*n
        s,e,w=xy[start:start+3]
        local=np.linalg.norm(p[:,:2]-s,axis=1)<span*.16*extent[1]/pic.height
        if not local.any():
            return None
        # Upper arm meets the shoulder. The forearm sits in front of the torso.
        z=np.percentile(p[local,2],65)
        reach=np.linalg.norm(e-s)
        front=np.percentile(p[:,2],97)
        da,ta=_segment(*part[:,:2].T,s,e)
        db,tb=_segment(*part[:,:2].T,e,w)
        dist=np.where(da<db,ta.clip(0,1),1+tb.clip(0,1))
        part[:,2]*=.66
        part[:,2]+=np.interp(dist,[0,1,2],[z,z+.14*reach,front+.16*reach])
        anchors.extend([[*s,z],[*e,z+.14*reach],[*w,front+.16*reach]])
        mix=np.zeros((len(part),6))
        axis=(e-s)/reach+(w-e)/np.linalg.norm(w-e)
        if start in sleeves:
            sleeve=source.copy()
            sleeve[~sleeves[start],3]=0
            # Exclude the raised hand from the upper sleeve texture.
            clean=sleeves[start] & ~ndimage.binary_dilation(region,iterations=max(1,int(span*.035)))
            if clean.sum()>span**2*.04:
                near=ndimage.distance_transform_edt(~clean,return_distances=False,return_indices=True)
                overlap=sleeves[start] & ~clean
                sleeve[overlap,:3]=source[tuple(near[:,overlap])][:,:3]
            cap,tri,uvcap,cloth=photo_skin(Image.fromarray(sleeve))
            _,along=_segment(*cap[:,:2].T,s,e)
            cap[:,2]=cap[:,2]*.64+z+.14*reach*along.clip(0,1)
            blend=np.zeros((len(cap),6))
            blend[:,start]=1
            weights.append(blend)
            faces.append(tri+sum(map(len,points)))
            points.append(cap)
            textures.append(uvcap)
            charts.append(cloth)
            part[:,2]+=(1+tb.clip(0,1)-dist)*max(0,front+.02*reach-z)
            fore=np.ones(len(part))
        else:
            fore=(.5+(part[:,:2]-e)@axis/(.55*reach)).clip(0,1)
        hand=np.minimum(fore,((tb-.78)/.38).clip(0,1))
        mix[:,start:start+3]=np.column_stack([1-fore,fore-hand,hand])
        if mix.max(0)[start+int(start in sleeves):start+3].min()<.48:
            return None
        weights.append(mix)
        faces.append(idx+sum(map(len,points)))
        points.append(part)
        textures.append(coords)
        charts.append(paint)
    # Pack horizontally or vertically according to the image aspect ratio.
    axis=int(pic.height>=pic.width)
    for i,coords in enumerate(textures):
        coords[:,1-axis]=(coords[:,1-axis]+i)/len(textures)
    rig=(np.asarray(anchors),np.vstack(weights),{'layered':True})
    return np.vstack(points),np.concatenate(faces),np.vstack(textures),np.concatenate(charts,axis=axis),rig
