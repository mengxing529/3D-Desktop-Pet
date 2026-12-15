"""Optional hand landmarks measured on the 403 x 843 Nami front view."""
import numpy as np
from scipy.ndimage import gaussian_filter
from skimage.measure import marching_cubes


def border(f):
    edges=np.concatenate([f[:,[i,(i+1)%3]] for i in range(3)])
    _,inv,n=np.unique(np.sort(edges,1),axis=0,return_inverse=True,return_counts=True)
    return edges[n[inv.ravel()]==1]


def loop(edges):
    links=dict(edges)
    order=[edges[0,0]]
    while order[-1] in links:
        order.append(links.pop(order[-1]))
    if order.pop()!=order[0] or len(order)!=len(edges):
        raise ValueError('手腕轮廓与标定不匹配。')
    return np.asarray(order)


def connect(p,a,b):
    # Walk the two wrist rings in the same direction, joining unequal
    # vertex counts in order of distance along the circumference.
    b=b[::-1]
    b=np.roll(b,-np.linalg.norm(p[b]-p[a[0]],axis=1).argmin())
    def arc(ids):
        length=np.linalg.norm(p[np.roll(ids,-1)]-p[ids],axis=1).cumsum()
        return length/length[-1]
    u,v=arc(a),arc(b)
    a,b=np.r_[a,a[0]],np.r_[b,b[0]]
    i=j=0
    faces=[]
    while i<len(u) or j<len(v):
        if j==len(v) or (i<len(u) and u[i]<=v[j]):
            faces.append((a[i+1],a[i],b[j]))
            i+=1
        else:
            faces.append((a[i],b[j],b[j+1]))
            j+=1
    return faces


def hand():
    # Coordinates are relative to the image centre. Depth and finger
    # curvature are estimates, since fingers overlap in profile.
    step=.65
    x,y,z=np.mgrid[147:214:step,379:442:step,-7:33:step]
    t=y-379
    field=4*(1-((x-171-.40*t)/(16.0-.16*t))**2-
             ((z-12)/np.maximum(3,9.5-.19*t))**2-(np.maximum(y-389,0)/9)**2)
    digits=[
        [(161,384,12,5),(160,395,15,3.9),(164,410,17,3)],
        [(166.5,391,12,4.3),(175,407,14,3.1),(185,428,17,2.6)],
        [(174,391,11,4.3),(184,407,12,3.0),(193.5,433,15,2.55)],
        [(182,391,11,4.1),(192,407,11,2.8),(200.3,429,13,2.05)],
        [(188,389,11,3.6),(198.5,404,11,2.45),(205.5,416,13,1.95)]]
    for line in digits:
        for start,end in zip(line,line[1:]):
            a,b,c,r=start
            dx,dy,dz,dr=np.subtract(end,start)
            u=np.clip(((x-a)*dx+(y-b)*dy+(z-c)*dz)/(dx*dx+dy*dy+dz*dz),0,1)
            distance=np.sqrt((x-a-u*dx)**2+(y-b-u*dy)**2+(z-c-u*dz)**2)
            field=np.maximum(field,r+u*dr-distance)
    p,f,_,_=marching_cubes(gaussian_filter(field,.85),0,spacing=(step,)*3,
                            allow_degenerate=False)
    return p+[147,379,-7],f


def refine(p,f):
    p=p*[842,-842,842]+[0,421,0]
    x,y,z=p.T
    arm=abs(x)>120
    f=f[~(arm&(y>376))[f].any(1)]
    edges=border(f)
    t=np.clip((y-357)/19,0,1)*arm
    z[:]=12+(z-12)*(1-.46*t*t*(3-2*t))
    palm,faces=hand()
    for sign in (-1,1):
        wrist=loop(edges[x[edges[:,0]]*sign>120])
        if not 45<len(wrist)<90 or np.max(abs(x[wrist]*sign-170))>22:
            raise ValueError('手腕位置与娜美三视图不匹配。')
        q=palm*[sign,1,1]
        # The image Y axis is inverted, so we need inward winding here.
        a,b,c=(q-q.mean(0))[faces].transpose(1,0,2)
        part=(faces[:,::-1] if (np.cross(b-a,c-a)*a).sum()>0 else faces)+len(p)
        p=np.vstack((p,q))
        ring=loop(border(part))
        f=np.vstack((f,part,connect(p,wrist,ring)))
    if len(border(f)): raise ValueError('手腕没有闭合。')
    # Smooth just the wrist transition, pinning the bracelet and fingers.
    weight=np.clip((12-abs(p[:,1]-375))/7,0,1)*(abs(p[:,0])>120)
    rows,cols=f.ravel(),f[:,[1,2,0]].ravel()
    active=weight[rows]>0
    rows,cols=rows[active],cols[active]
    ids,rows=np.unique(rows,return_inverse=True)
    rate=weight[ids,None]*.48
    count=np.bincount(rows)[:,None]
    for _ in range(12):
        total=np.zeros_like(p[ids])
        np.add.at(total,rows,p[cols])
        p[ids]+=rate*(total/count-p[ids])
    ids,tri=np.unique(f,return_inverse=True)
    return (p[ids]-[0,421,0])/[842,-842,842],tri.reshape(-1,3).astype('i4')
