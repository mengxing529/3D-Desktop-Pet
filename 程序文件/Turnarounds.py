"""Multi-view calibration for the five full-body turnarounds, in source pixels."""
import sys
import numpy as np
from scipy import ndimage as ndi
from PIL import Image
from CrewMeshes import Actor, SOURCE, MODEL_DIR
from GearFive import read_sheet, depth_prior, signed, add_volume

# Front, profile and back center, chin, scale, arm sections (y, offset,
# radius), skin swatch, body sections (y, half width, depth, z) and leg anchors.
DATA={
 '山治': ((374,886,1397),120,159,
         [(157,67,4),(166,71,16),(182,73,18),(210,78,19),(235,84,17),
          (278,103,16),(291,109,18),(317,119,17),(354,134,17),(383,149,16),(396,154,12)],(211,418),
         [(102,16,15,0),(129,24,22,0),(156,78,39,-3),(179,72,50,-4),
          (235,63,45,3),(304,54,39,6),(408,75,55,0),(427,71,43,-4),
          (593,90,22,-13),(750,107,30,-22),(815,111,31,-25),(845,142,58,6),(869,142,58,7)],
         [(32,407),(54,589),(77,800)]),
 '索隆': ((330,880,1444),114,162,
         [(153,74,3),(163,77,16),(191,85,22),(217,99,23),(237,108,23),
          (278,132,22),(294,142,24),(313,150,27),(333,159,26),(349,166,17),(377,181,13),(409,199,12)],(150,363),
         [(96,25,24,0),(139,57,37,0),(163,94,47,-4),(228,80,56,0),(278,78,49,0),
          (328,97,59,0),(399,105,64,1),(548,142,87,-6),(727,170,111,-10),
          (750,165,35,-10),(811,137,28,-20),(851,168,55,11),(875,168,56,11)],
         [(51,388),(80,617),(100,808)]),
 '娜美': ((367,894,1407),123,153,
         [(167,60,4),(173,61,10),(193,65,15),(222,74,17),(235,78,12),
          (271,97,11),(288,107,13),(300,113,15),(336,133,12),(369,152,10),(384,159,10)],(487,312),
         [(106,14,15,0),(151,16,18,0),(166,61,27,0),(192,62,39,0),
          (217,60,52,11),(250,46,37,4),(267,36,30,4),(293,36,29,4),(330,56,39,1),
          (394,78,47,-2),(438,77,34,-5),(581,73,19,-7),(618,84,26,-18),
          (785,83,13,-28),(834,100,41,-2),(866,100,54,-1)],
         [(36,386),(46,576),(62,781)]),
 '罗宾': ((330,887,1435),123,152,
         [(150,52,3),(162,60,14),(181,69,16),(215,79,19),(239,93,17),
          (275,113,17),(295,123,16),(309,130,14),(337,144,12),(380,160,10),(392,161,10)],(445,291),
         [(105,17,20,0),(141,19,21,0),(158,63,41,0),(187,67,47,3),(226,61,53,13),
          (265,45,36,10),(317,49,38,7),(337,57,47,7),(396,74,48,5),(472,72,45,6),
          (577,66,22,-1),(629,81,25,-13),(762,90,17,-19),(805,98,25,-18),(853,109,48,3),(872,109,45,3)],
         [(36,390),(47,577),(72,770)]),
 '乔巴': ((349,880,1423),470,133,
         [(459,65,3),(469,69,17),(490,83,23),(528,130,21),(542,146,19),
          (555,161,20),(576,179,20),(602,201,17)],(332,563),
         [(427,50,64,0),(461,64,67,0),(502,96,83,1),(550,112,99,6),(611,126,113,4),
          (666,127,99,9),(737,97,49,14),(755,90,12,3),(776,108,19,-3),(816,127,44,11)],
         [(51,697),(62,739),(68,765)])
}


def mesh(a, mask, prior, spec):
    (cx,cz,bx),chin,unit,_,_,sections,_=spec
    small=a.name=='乔巴'
    # Separate the head so the side chart ends at the neck.
    for is_head in (True,False):
        step=3 if small or not is_head else 1.6
        width=(291 if small else 57) if is_head else max(k[1] for k in sections)+8
        depth=(201 if small else 76) if is_head else 142
        top,end=(4,chin+7) if is_head else (sections[0][0]-5,881)
        axes=np.arange(cx-width,cx+width,step),np.arange(top,end,step),np.arange(-depth,depth,step)
        x,y,z=axes
        X,Y=np.meshgrid(x,y,indexing='ij')
        seg=mask[Y.astype(int),X.astype(int)]
        dx=np.abs(X-cx)
        inferred,mid=prior(X,Y)
        if is_head:
            seg &= (Y<chin)&((Y<chin-18)|(dx<(62 if small else 36)))
            if a.name=='娜美': seg &= (Y<95)|(dx<35)
            if small:
                ref=np.interp(Y,[80,145,292,326,378,469],[133,145,137,196,122,87])
                radius=np.where(dx>ref+6,22,ref*.98)
            else:
                radius=np.interp(Y,[15,43,79,99,chin],[38,49,52,48,33])
            center=np.clip(mid,-23,23)*.2+np.maximum(Y-(chin-45),0)*.42
            radius=radius*.84+.16*np.clip(inferred,.67*radius,1.2*radius)
            if small:
                center=np.interp(Y,[80,310,380,440,469],[-14,-3,16,37,71])
                radius=np.maximum(radius,np.interp(Y,[80,310,368,405,440,470],[132,155,146,139,113,52])*(dx<125))
            else:
                center+=np.maximum(0,Y-75)*.24
                radius*=1.12
            r=radius*np.sqrt(np.minimum(1,ndi.distance_transform_edt(seg)/(28 if small else 15)))
        else:
            sy,sw,sr,sz=np.asarray(sections).T
            seg &= (Y>=sy[0])&(Y<=sy[-1])&(dx<=np.interp(Y,sy,sw))
            if a.name=='罗宾':
                # The legs are in front of the red cloak in the source.
                legY=[480,535,570,602,635,690]
                centerline=np.interp(Y,legY,[46,49,48,52,58,62])
                thickness=np.interp(Y,legY,[24,18,15,20,20,15])
                seg &= (Y<482)|(Y>707)|(np.abs(dx-centerline)<thickness)
            radius=np.interp(Y,sy,sr)
            if small:
                radius*=.76
            center=np.interp(Y,sy,sz)+np.clip(mid-np.interp(Y,sy,sz),-23,23)*.19
            ref=np.maximum(6,ndi.maximum_filter1d(ndi.distance_transform_edt(seg),size=len(x)*2,axis=0,mode='constant'))
            factor=np.clip(ndi.distance_transform_edt(seg)/ref,0,1)
            r=(.76*radius+.24*np.clip(inferred,.6*radius,1.34*radius))*np.sqrt(1-(1-factor)**2)
            if not small:
                gain=np.interp(Y,[100,180,330,420,580,760,824,875],
                               [1.06,1.16,1.18,1.12,1.16,1.15,1.03,1])
                if a.name=='索隆':
                    gain=np.interp(Y,[100,200,310,410,720,810],[1.05,1.18,1.14,1.06,1,1.06])
                r*=gain
                if a.name=="娜美":
                    r*=1-.1*np.exp(-((Y-215)/19)**2)
        d=np.minimum(signed(seg)[:,:,None],r[:,:,None]-np.abs(z-center[:,:,None]))
        if is_head:
            side=mask[y.astype(int)[:,None],(z+cz).astype(int)[None,:]]
            silhouette=signed(side)[None,:,:]
            if small:
                silhouette=np.where((dx>135)[:,:,None],100,silhouette)
            d=np.minimum(d,silhouette)
        def uv(x,y,z,chart):
            rear=bx-(x-cx)
            if not is_head:
                # Move grazing projections in from the contour. This prevents
                # dark outlines and the green matte stretching onto side faces.
                distance=ndi.distance_transform_edt(seg)
                gx,gy=np.gradient(ndi.gaussian_filter(distance,1.0))
                coords=[(x-X[0,0])/step,(y-Y[0,0])/step]
                shift=ndi.map_coordinates(gx,coords,order=1,mode='nearest')
                x=x+np.clip(shift,-1,1)*step*1.4
                rear=bx-(x-cx)
                if a.name=='罗宾':
                    rear=np.where(y<635,bx+(rear-bx)*.9,rear)
                    leg=(y>486)&(y<670)
                    x=np.where(leg,cx+np.sign(x-cx)*np.interp(y,legY,[46,49,48,52,58,62]),x)
            return np.c_[np.choose(chart,[x,rear,cz+z]),y]
        def profile(x,y,z):
            if is_head:
                return (np.abs(x-cx)>24)&(z>-32)&(z<17)&(not small)
            return (y>816)&(abs(z)<25)
        add_volume(a,d,axes,uv,profile)
        if is_head:
            a.head_end=len(a.vertices)
            vx,vy,vz=np.asarray(a.vertices).T
            a.profile_uv=np.c_[cz+vz,vy]/a.size


def accessories(a,spec):
    (cx,cz,bx)=spec[0]
    def reverse(x,y):
        return np.stack([bx-(x-cx),np.broadcast_to(y,x.shape)],-1)
    if a.name=='罗宾':
        # The mantle is an independent curved shell behind the waist and legs.
        ys=np.array([143,166,205,255,315,380,444,530,620,637,665])[:,None]
        xs=np.array([20,61,78,83,91,115,132,146,151,148,145])[:,None]*np.linspace(-1,1,37)
        y=np.broadcast_to(ys,xs.shape).copy()
        y[-2]=607+np.abs(xs[-2]/148)**4*21
        y[-1]=621+np.abs(xs[-1]/145)**5*43
        z=-np.interp(y,[143,238,403,665],[39,73,82,124])+np.square(xs/148)*46
        x=xs+cx
        a.grid(np.stack([x,y,z],-1)[:,::-1],reverse(x,y)[:,::-1])
        inner=np.stack([x,y,z+3],-1)
        a.grid(inner[:,4:-4],(324,564))
        for edge in (slice(0,5),slice(-5,None)):
            a.grid(inner[:,edge],np.stack([x,y],-1)[:,edge])
    elif a.name=='娜美':
        for s in (-1,1):
            rows=[]
            for y,off,w,z in [(94,32,4,-17),(125,48,14,-23),(164,64,20,-30),
                              (215,68,16,-40),(253,58,11,-46),(287,63,2,-48)]:
                center=cx+s*off
                rows.append((y,center-w,center+w,w,z))
            a.form(rows,reverse,(317,144))
    elif a.name=='乔巴':
        a.oval(cx,557,-86,71,74,37,(1399,575))
        a.form([(487,297,404,15,-108),(504,284,418,26,-112),
                (556,279,421,26,-112),(603,289,407,19,-110),(630,326,372,6,-104)],
               reverse,(1399,575))


def arms(a,spec):
    from GearFive import hand
    (cx,_,bx),_,u,sections,skin,_body,_legs=spec
    for i,s in enumerate((-1,1)):
        k=3*i
        y0,x0,_=sections[2]
        j=4 if a.name=='乔巴' else 6
        ye,xe,r=sections[j]
        yw,xw,rw=sections[-1]
        wrist=cx+s*xw
        a.anchors.extend([(cx+s*x0,y0,0),(cx+s*xe,ye,1),(wrist,yw,3)])
        def reverse(x,y):
            return np.stack([bx-(x-cx),np.broadcast_to(y,x.shape)],-1)
        for rows,bone in [(sections[:j+1]+[(ye+r*.65,xe,4)],k),
                          ([(ye-r*.73,xe,4)]+sections[j:]+[(yw+5,xw,4)],k+1)]:
            loft=[(y,cx+s*x-w,cx+s*x+w,w*1.08,3 if y>ye else 0) for y,x,w in rows]
            if a.name=='乔巴':
                def fur(x,y):
                    yy=np.minimum(y,565)
                    xx=cx+(x-cx)-s*np.maximum(y-565,0)*.77
                    return np.stack([xx,np.broadcast_to(yy,x.shape)],-1)
                a.form(loft,skin,fur,bone=bone,sides=18)
            else:
                a.form(loft,reverse,bone=bone,sides=22,inset=.19)
        if a.name=='乔巴':
            start=len(a.vertices)
            a.oval(wrist,yw+.048*u,3,.131*u,.127*u,.092*u,skin,k+2)
            for digit in (0,1):
                a.oval(wrist+(digit*2-1)*s*.065*u,yw+.152*u,3,.068*u,.091*u,.061*u,
                       (147,593),k+2,digit)
            angle=np.arctan2(s*(xw-xe),yw-ye)
            for v in a.vertices[start:]:
                dx,dy=v[0]-wrist,v[1]-yw
                v[0]=wrist+np.cos(angle)*dx+np.sin(angle)*dy
                v[1]=yw-np.sin(angle)*dx+np.cos(angle)*dy
        else:
            hand(a,k,s,wrist,yw,np.arctan2(s*(xw-xe),yw-ye),skin)


def build(name):
    spec=DATA[name]
    (cx,_,_),chin,u,armspec,skin,_,leg=spec
    sheet,mask=read_sheet(MODEL_DIR/(name+'三视图.png'))
    rgb=sheet.astype(float)
    # Mint hair on the Zoro sheet would be cut away by a uniform green threshold.
    green=rgb[:,:,1]-np.maximum(rgb[:,:,0],rgb[:,:,2])
    mask=green<39
    if name=='索隆':
        mask[:125]=green[:125]<110
    prior=depth_prior(sheet,mask)
    with Image.open(next(SOURCE.glob(name+'.*'))) as pic:
        source_size=pic.size
    a=Actor(name,source_size,850,armspec[2][0],cx-armspec[2][1],cx+armspec[2][1],20,skin)
    a.unit=u
    a.size=sheet.shape[1],sheet.shape[0]
    nearest=ndi.distance_transform_edt(~ndi.binary_erosion(mask,iterations=3),return_distances=False,return_indices=True)
    a.atlas=Image.fromarray(sheet[tuple(nearest)])
    mesh(a,mask,prior,spec)
    first=len(a.vertices)
    accessories(a,spec)
    start=len(a.vertices)
    if name=='娜美': a.sway=(first,start,94,287)
    if name=='罗宾': a.sway=(first,start,175,665)
    if name=='索隆': a.sway=(a.head_end,first,414,735)
    arms(a,spec)
    if name=='乔巴':
        for vertex in a.vertices[start:]:
            vertex[2]+=57
        a.anchors=[(x,y,z+57) for x,y,z in a.anchors]
    a.legs=np.array([[cx+s*x,y,0] for s in (-1,1) for x,y in leg],float)
    return a


if __name__=='__main__':
    for name in sys.argv[1:] or DATA:
        build(name).save()
