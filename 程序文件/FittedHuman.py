"""Fit a neutral, articulated body to upright people in action poses.
Coordinates for fitting are image pixels. The output rig is Y-up in desk units.
"""
import numpy as np
from scipy import ndimage as ndi
from scipy.interpolate import PchipInterpolator
from PIL import Image
import PoseRig
from CrewMeshes import Mesh, hand
from ReconstructLuffy import write_glb


def round_prop(rgb, mask, xy, span):
    # Require a compact orange region at a wrist, not just a warm skin tone.
    r,g,b=rgb.astype(float).transpose(2,0,1)
    ids,_=ndi.label(mask & (r>120) & (r-g>49) & (r-b>63) & (g-b>-5))
    for i,(row,col) in enumerate(ndi.find_objects(ids),1):
        w,h=col.stop-col.start,row.stop-row.start
        if not (.40*span<w<1.12*span and .73<h/w<1.3): continue
        if np.mean(ids[row,col]==i)<.49: continue
        center=np.array([col.start+.5*w,row.start+.5*h])
        d=np.linalg.norm(xy[[10,9]]-center,axis=1)
        if d.min()<.92*span and abs(center[0]-xy[5:7,0].mean())>.64*span:
            return (-1 if d[0]<d[1] else 1),center,.25*(w+h)


def fit(pic, explicit=False, reconstruct=None):
    if not PoseRig.MODEL.exists() or min(pic.size)<72: return None
    xy,score=PoseRig.detect(pic)
    span=xy[5,0]-xy[6,0]
    sx,sy=xy[5:7].mean(0)
    hx,hy=xy[11:13].mean(0)
    ky=xy[13:15,1].mean()
    if (score[5:15].min()<.42 or score[0]<.35 or not .135*pic.height<span<.32*pic.height
            or abs(xy[5,1]-xy[6,1])>.32*span or abs(hx-sx)>.4*span
            or not .76*span<hy-sy<1.9*span or ky-hy<.64*span
            or xy[13,0]-xy[14,0]<.30*span or ky>pic.height-.12*span):
        return None
    rgba=np.array(pic)
    mask=rgba[:,:,3]>100
    prop=round_prop(rgba[:,:,:3],mask,xy,span)
    if not explicit and prop is None and reconstruct is None:
        # Preserve the original silhouette of simple standing poses.
        raised=xy[9:11,1].min()<sy+.52*span
        bent=np.max(np.abs(xy[13:15,0]-(xy[11:13,0]+xy[15:17,0])/2))>.25*span
        if not (raised or bent): return None
    labels,_=ndi.label(mask)
    if not (0<sx<pic.width and 0<sy<hy<ky and 0<xy[0,0]<pic.width): return None
    if not np.isfinite(xy).all() or np.any(xy[13:15,1]<=xy[11:13,1]): return None
    label=labels[int(sy),int(sx)]
    if not label: return None
    body=labels==label
    top=int(np.nonzero(body.any(1))[0][0])
    if not .57*span<sy-top<1.44*span: return None
    # Silhouette must have two trouser legs below the crotch. Skirts and
    # severely occluded poses stay on the ordinary photo reconstruction path.
    rows=np.arange(int(hy+.42*(ky-hy)),int(ky))
    if np.mean((np.diff(body[rows].astype(int),axis=1)==1).sum(1)>=2)<.45:
        return None
    ay=xy[15:17,1].mean()
    if not .42*span<ay-ky<1.85*span: return None
    partial=xy[15:17,1].max()>pic.height-2 or score[15:17].min()<.38
    if partial and prop is None and not explicit: return None
    if partial: ay=ky+(ky-hy)*.93
    height=5.92
    scale=height/(ay-top+.29*span)
    shoulder=np.clip((sy-top)*scale,1.15,1.39)
    hip=np.clip((hy-top)*scale,2.76,3.06)
    knee=hip+.51*(5.54-hip)
    width=np.clip(span*scale,1.03,1.32)
    scans=(None,None)
    if reconstruct is not None:
        from NeuralSurface import inputs
        scans=reconstruct(list(inputs(pic,body,prop,xy,span)))
    return build(pic,body,xy,score,prop,partial,span,top,shoulder,hip,knee,width,scans)


def build(pic,mask,xy,score,prop,partial,span,top,shoulder,hip,knee,width,scans=(None,None)):
    sx,sy=xy[5:7].mean(0)
    hx,hy=xy[11:13].mean(0)
    a=Mesh()
    a.unit=1.
    # Pad source colours into transparent pixels for bilinear and mip filtering.
    raw=np.asarray(pic)[:,:,:3]
    nearest=ndi.distance_transform_edt(~mask,return_distances=False,return_indices=True)
    tex=raw[tuple(nearest)].copy()
    if prop:
        _,center,radius=prop
        yy,xx=np.ogrid[:pic.height,:pic.width]
        ball=(xx-center[0])**2+(yy-center[1])**2<radius**2
        tex[ball]=raw[ball]
    # Extra UV strip for hidden surfaces, fingertips and the sole.
    tex=np.pad(tex,((0,256),(0,max(0,576-pic.width)),(0,0)),mode='edge')
    def swatch(i,color):
        tex[-32:,32*i:32*(i+1)]=color
        return (32*i+16,tex.shape[0]-16)
    def sample(point):
        x,y=np.rint(point).astype(int).clip([0,0],np.array(pic.size)-1)
        return np.median(tex[max(0,y-3):y+4,max(0,x-3):x+4],axis=(0,1))
    def material(cx,cy,dx,dy):
        box=np.array([cx-dx,cy-dy,cx+dx,cy+dy]).astype(int).clip(0)
        patch=tex[box[1]:box[3],box[0]:box[2]]
        return np.median(patch,axis=(0,1)) if patch.size else sample((cx,cy))
    cloth=material(sx,sy+.36*span,.24*span,.23*span)
    hair=material(xy[1:3,0].mean(),top+.14*span,.165*span,.076*span)
    skin=sample(xy[0]+[.035*span,.04*span])
    if skin.max()<64: skin=sample(xy[0])
    shoe=cloth if partial else sample(xy[15]+[0,.12*span])
    cloth_uv=swatch(0,cloth)
    skin_uv=swatch(2,skin)
    shoe_uv=swatch(3,shoe)
    sole_uv=swatch(4,np.minimum(shoe*.57,95))
    def loft(rows,paint,bone=-1,sides=36,fold=0):
        # Smooth cross sections with consistent winding at both UV seams.
        data=np.asarray(rows)
        levels=np.unique(np.r_[data[:,0],np.arange(data[0,0],data[-1,0],.025)])
        cx,rx,cz,rz=PchipInterpolator(data[:,0],data[:,1:])(levels).T[:,:,None]
        for rear in (False,True):
            t=np.linspace(-np.pi/2,np.pi/2,sides//2+1)
            if rear: t=np.pi-t[::-1]
            u,v=np.sin(t),np.cos(t)
            v[[0,-1]]=0
            ripples=1+fold*np.sin(5*t+levels[:,None]*16)*np.cos(levels[:,None]*5)
            x=cx+rx*u*ripples
            z=cz+rz*v*ripples
            y=np.broadcast_to(levels[:,None],x.shape)
            uv=paint(x,y,z,rear) if callable(paint) else paint
            a.grid(np.stack((x,y,z),-1),uv,bone)

    # Fit the visible contour to an oval cranium and tapered jaw.
    chin=min(sy-span*.12,xy[0,1]+.25*span)
    if chin<=top+.38*span: return None
    face_h=np.clip(shoulder-.37,.81,.919)
    ys=np.arange(top,int(chin)+1)
    head_rows=[]
    for y in ys:
        cols=np.flatnonzero(mask[y] & (abs(np.arange(pic.width)-xy[0,0])<.61*span))
        if len(cols)<3: continue
        head_rows.append((y,cols[0],cols[-1]))
    if len(head_rows)<max(26,.85*len(ys)): return None
    line,left,right=np.asarray(head_rows).T
    mid=ndi.gaussian_filter1d((left+right)*.5,max(1,span*.025))
    size=ndi.gaussian_filter1d((right-left)*.5,max(1,span*.018))
    ratio=face_h/(chin-top)
    axis=np.median(mid)
    profile=np.clip((abs(xy[0,0]-axis)/span-.11)/.14,0,1)
    rings=[]
    for j in np.unique(np.linspace(0,len(line)-1,52).astype(int)):
        h=(line[j]-top)*ratio
        f=h/face_h
        taper=np.interp(f,[0,.08,.52,.71,.86,.96,1],[.05,.69,1,.91,.78,.52,.24])
        radius=min(size[j]*ratio,.421*taper)
        depth=np.interp(f,[0,.04,.12,.24,.40,.55,.68,.78,.90,.98,1],[0,.14,.262,.347,.385,.383,.359,.305,.236,.123,.046])
        center=np.interp(f,[0,.5,.68,.78,.90,.98,1],[-.046,-.036,-.013,.03,.081,.157,.18])
        rings.append([h,(mid[j]-axis)*ratio*.45,radius,center,depth])
    rings[0][2]=rings[0][4]=.001
    rings.append([face_h+.006,0,.003,.17,.003])
    # Estimate a hair cap using highlight and shade values from the crown.
    T,S=np.mgrid[0:192,0:192]/191
    highlights=material(axis-.12*span,top+.115*span,.068*span,.05*span)
    furrow=S+.07*(T-.45)**2*np.sign(S-.5)
    sheen=.83+.17*np.sin(3.14*T)+.044*np.sin(72*furrow)+.029*np.cos(112*furrow)
    crown=hair*sheen[:,:,None]+(highlights-hair)*np.exp(-((T-.19)/.14)**2)[:,:,None]
    # Carry both temple colours into the hairline using angular coordinates.
    # Spanning the full UV width at each latitude avoids a straight seam.
    edge_y=np.clip(top+(T*191-3)/185*(chin-top),line[0],chin-1)
    edge_x=np.interp(edge_y,line,mid)+np.sign(S-.5)*.91*np.interp(edge_y,line,size)
    temple=np.stack([ndi.map_coordinates(tex[:,:,i],[edge_y,edge_x],order=1,mode='nearest')
                     for i in range(3)],-1)
    blend=np.clip((abs(S-.5)-.325)/.143,0,1)
    blend=np.maximum(blend,np.clip((.16-T)*6,0,1))
    # A profile can put an eye directly on a silhouette edge. Do not
    # propagate that edge onto the back of the head.
    blend*=1-profile*np.clip((T-.31)*7,0,1)
    tex[pic.height:pic.height+192,:192]=np.clip(crown+(temple-crown)*blend[:,:,None],0,255)
    def face(x,y,z,rear):
        if rear:
            angle=np.linspace(1,0,x.shape[1])
            return np.stack(np.broadcast_arrays(3+185*angle,pic.height+3+185*y/face_h),-1)
        src_y=np.clip(y/ratio+top,line[0],chin-1)
        x0=np.interp(src_y,line,mid)
        radius=np.interp(y,*np.array(rings)[:,[0,2]].T)
        extent=np.interp(src_y,line,size)
        k=(x-(x0-axis)*ratio*.45)/np.maximum(.005,radius)
        k=np.clip(k,-1,1)
        # Keep a profile's eyes and lips off the extreme grazing angle.
        k+=profile*.19*(2*np.arcsin(k)/np.pi-k)
        k+=np.sign(xy[0,0]-axis)*profile*.24*(1-k*k)
        src_x=x0+k*np.minimum(.97*extent,radius/ratio*1.02)
        src_x=np.clip(src_x,np.interp(src_y,line,left)+1,np.interp(src_y,line,right)-1)
        # A restrained nasal ridge keeps profile depth without stretching the eyes.
        z+=.062*(1-k*k)*np.exp(-((src_x-xy[0,0])/(.052*span))**2-((src_y-xy[0,1])/(.077*span))**2)
        return np.stack((src_x,src_y),-1)
    head_sides=84
    loft(rings,face,sides=head_sides)
    end_head=len(a.vertices)
    # Bake the foreshortened cheek in angular space. Ease into skin, then
    # the hair cap before the last visible column can stretch to the ear.
    if profile>.45:
        front_count=end_head//2
        columns=head_sides//2+1
        uv_rows=np.asarray(a.uv[:front_count]).reshape(-1,columns,2)
        latitudes=np.asarray(a.vertices[:front_count:columns])[:,1]/face_h
        iy=np.interp((T*191-3)/185,latitudes,np.arange(len(latitudes)))
        ix=(S*191-3)/185*(columns-1)
        src=[ndi.map_coordinates(channel,[iy,ix],order=1,mode='nearest')
             for channel in uv_rows.transpose(2,0,1)[::-1]]
        cheek=np.stack([ndi.map_coordinates(tex[:,:,i],src,order=1,mode='nearest')
                        for i in range(3)],-1).astype(float)
        side=(S-.5)*2*np.sign(xy[0,0]-axis)
        fade=np.clip((side-.51)/.15,0,1)*np.clip((T-.31)*10,0,1)
        cheek+=(skin-cheek)*fade[:,:,None]
        cap=np.clip((abs(S-.5)*2-.69+.14*np.cos(T*4))/.25,0,1)
        tex[pic.height:pic.height+192,384:576]=cheek+(crown-cheek)*cap[:,:,None]
    body_scan,bust=scans
    neural_head=None
    if bust is not None:
        from NeuralSurface import head_mesh
        neural_head=head_mesh(bust,top,chin,face_h,pic.height,line,mid,size,profile)
        if neural_head is not None:
            vertices,faces,source_uv,head_uv=neural_head
            end_head=len(vertices)
            a.vertices=list(vertices)
            a.faces=list(faces)
            a.uv=list(source_uv)
            a.bones=[-1]*end_head
            a.digits=[-1]*end_head
    loft([(face_h-.226,0,.19,0,.202),(face_h-.024,0,.168,0,.19),
          (face_h+.08,0,.195,0,.204),(shoulder+.05,0,.218,0,.22)],cloth_uv)
    # Project the shirt and waistband along the torso centreline.
    # Synthesize a back chart from mirrored side panels; exclude logos and
    # pendants in the centre. Carry the shoulder fabric through the neckline.
    v_shirt=sy+T*(hy-sy)
    u_shirt=sx+T*(hx-sx)+(S-.5)*span
    coords=[np.maximum(v_shirt,sy-.02*span),u_shirt]
    shirt_back=np.stack([ndi.map_coordinates(tex[:,:,i],coords,order=1,mode='nearest') for i in range(3)],-1)
    w=np.clip((np.abs(S-.5)-.20)/.096,0,1)*np.clip((.494-abs(S-.5))/.034,0,1)
    w=np.maximum(w,np.clip((T-.834)/.073,0,1))
    tex[pic.height:pic.height+192,192:384]=cloth+(shirt_back-cloth)*w[:,:,None]
    def shirt(x,y,z,rear):
        v=np.interp(y,[shoulder-.27,shoulder,hip],[sy-.27*span,sy,hy])
        u=np.interp(v,[sy,hy],[sx,hx])+x*span/width
        if rear:
            # Continue both straps over the shoulders without reflecting the pendant.
            v=pic.height+np.clip((v-sy)/(hy-sy)*191,3,188)
            u=192+np.clip((x/width+.5)*191,2,189)
        return np.stack((u,v),-1)
    shirt_begin=len(a.vertices)
    loft([(shoulder-.27,0,.18,0,.18),(shoulder-.16,0,.36*width,0,.225),
          (shoulder,0,.50*width,0,.31),(shoulder+.28,0,.515*width,.012,.352),
          (hip-.59,0,.44*width,0,.307),(hip-.29,0,.49*width,0,.332),
          (hip-.10,0,.494*width,0,.34),(hip+.015,0,.453*width,0,.30)],shirt,sides=52,fold=.017)
    shirt_end=len(a.vertices)
    def waist(x,y,z,rear):
        v=hy+(y-hip)*span/width
        u=hx+x*.86*span/width
        return np.stack((u,v),-1)
    loft([(hip-.078,0,.433*width,0,.303),(hip+.045,0,.482*width,0,.342),
          (hip+.18,0,.49*width,-.012,.36),(hip+.32,0,.44*width,-.01,.31),
          (hip+.41,0,.045,0,.048)],waist,sides=44)

    legs=[]
    leg_ranges=[]
    anchors=[]
    for i,side in enumerate((-1,1)):
        h,k,b=xy[[12-i,14-i,16-i]]
        if partial: b=np.array([k[0],k[1]+(k[1]-h[1])*.93])
        def pants(x,y,z,rear):
            # Track the visible leg between hip and shoe, sampling only its
            # own connected horizontal run when the feet cross.
            v=np.interp(y,[hip,knee,5.54],[h[1],k[1],b[1]-.085*span])
            v=np.clip(v,hy,pic.height-3)
            c=np.interp(v,[h[1],k[1],b[1]],[h[0],k[0],b[0]])
            radius=np.interp(y,[hip,knee,5.54],[.23,.18,.12])*span
            center=np.interp(y,[hip,knee,5.54],[.23*width,.352,.44])*side
            u=c+(x-center)*span/width*.82
            u=np.clip(u,c-radius,c+radius)
            return np.stack((u,v),-1)
        leg=[(hip+.04,.23*width,.17,0,.19),(hip+.23,.236*width,.249*width,0,.31),
             (hip+.46,.26*width,.236*width,.006,.292),(knee-.22,.334,.215,.018,.225),
             (knee,.352,.202,.024,.20),(knee+.11,.357,.187,.008,.191),
             (knee+.34,.38,.196,-.023,.206),(5.24,.42,.155,-.024,.161),
             (5.50,.44,.147,-.014,.157),(5.56,.44,.12,-.014,.126)]
        begin=len(a.vertices)
        loft([(y,s*side,r,z,d) for y,s,r,z,d in leg],pants,fold=.025)
        leg_ranges.append((begin,len(a.vertices),h,k,b))
        legs.extend([[side*width*.23,hip,0],[side*.352,knee,.024],[side*.44,5.54,-.014]])
        def boot(rows,uv):
            loft([(y,side*(.44+z*.19),r,z,d) for y,r,z,d in rows],uv,sides=32)
        boot([(5.48,.113,-.014,.131),(5.62,.153,0,.186),(5.72,.167,.095,.298),
              (5.79,.181,.13,.353),(5.865,.177,.13,.354)],shoe_uv)
        boot([(5.839,.176,.13,.351),(5.853,.186,.13,.36),(5.908,.185,.13,.359),
              (5.92,.16,.13,.344),(5.92+.001,0,.13,0)],sole_uv)
        # Bind the new A-pose, never the flexed limbs in the camera image.
        k=3*i
        root=.474*width
        elbow=root+.303
        wrist=elbow+.264
        anchors.extend([[side*root,shoulder,0],[side*elbow,shoulder+.874,0],
                        [side*wrist,shoulder+1.718,.025]])
        s,e,w=xy[[6-i,8-i,10-i]]
        def sleeve(x,y,z,rear):
            along=np.clip((y-shoulder)/1.718,.34,.72)
            xx=np.interp(along,[0,.51,1],[s[0],e[0],w[0]])
            yy=np.interp(along,[0,.51,1],[s[1],e[1],w[1]])
            center_x=np.interp((y-shoulder)/1.718,[0,.51,1],[root,elbow,wrist])*side
            xx+=side*.035*span+(x-center_x)*span*.14
            return np.stack((xx,yy),-1)
        rows=[(-.132,root-.045,.022),(-.08,root,.141),(.052,root+.04,.194),
              (.27,root+.115,.178),(.61,elbow-.09,.155),(.87,elbow,.145),
              (1.04,elbow+.065,.153),(1.46,wrist-.083,.127),(1.66,wrist-.013,.114),
              (1.72,wrist,.11),(1.739,wrist,.07)]
        loft([(shoulder+y,side*c,r,max(0,y-.87)*.029,r) for y,c,r in rows],sleeve,k,28,.022)
        hand(a,k,side,side*wrist,shoulder+1.718,np.arctan2(side*.264,.844),skin_uv,.025)
    body_indices=3*len(a.faces)
    if prop:
        side,center,radius=prop
        bx=side*(width*.474+.567+.39)
        by=shoulder+1.825
        def ball_uv(x,y):
            return np.stack((center[0]+(x-bx)*radius/.39,
                             center[1]+(np.broadcast_to(y,x.shape)-by)*radius/.39),-1)
        a.form([(by-.376*np.cos(t),bx-.376*np.sin(t),bx+.376*np.sin(t),.376*np.sin(t),.028)
                for t in np.linspace(0,np.pi,29)],ball_uv,ball_uv,sides=48)

    uv=np.asarray(a.uv)
    points=np.asarray(a.vertices)
    if body_scan is not None or bust is not None:
        from NeuralSurface import transfer
        regions=['head'] if neural_head is not None else []
        if transfer(points[shirt_begin:shirt_end],body_scan,[sy-.21*span,hy],[sx,hx],
                    .54*span,width/span,'shirt'):
            regions.append('shirt')
        for begin,stop,h,k,b in leg_ranges:
            if transfer(points[begin:stop],body_scan,[h[1],k[1],b[1]],[h[0],k[0],b[0]],
                        .237*span,width/span,'leg'):
                regions.append('leg')
        if regions:
            print('Hunyuan surface:',*regions,flush=True)
    points[:,1]*=-1
    anchors=np.array(anchors)*[1,-1,1]
    bones=np.asarray(a.bones)
    weights=(bones[:,None]==np.arange(6)).astype(float)
    for j in (0,3):
        arm=bones==j
        amount=np.clip((shoulder+points[arm,1]+1.048)/.348,0,1)
        amount=amount**2*(3-2*amount)
        weights[arm,j]=amount
        weights[arm,j+1]=1-amount
    extra=dict(deskAvatar=True,layered=True,legAnchors=np.asarray(legs)*[1,-1,1],
               bodyIndices=body_indices,fingerWeights=(np.asarray(a.digits)[:,None]==np.arange(2)).astype(float))
    # Estimate face controls in source UV coordinates only on the front skull.
    if PoseRig.WHOLE_BODY.exists():
        ext=np.maximum(5,np.rint(np.array(pic.size)*144/max(pic.size)))
        front=uv[:end_head]/pic.size
        projected=np.column_stack((front[:,0]*ext[0]+.5,(1-front[:,1])*ext[1]+.5,points[:end_head,2]))
        controls=PoseRig.detail_weights(projected,pic,(xy,score),weights[:end_head])
        if 'faceDeltas' in controls:
            delta=np.zeros((len(points),4))
            delta[:end_head]=controls['faceDeltas']*ratio*pic.height/ext[1]
            extra['faceDeltas']=np.clip(delta,-.10,.10)
    if neural_head is not None:
        uv[:end_head]=head_uv
    elif profile>.45:
        # Keep the original UVs until the landmark weights have been sampled.
        uv[:front_count,0]=np.tile(np.linspace(387,572,columns),len(latitudes))
        uv[:front_count,1]=pic.height+3+185*np.repeat(latitudes,columns)
    uv=uv/[tex.shape[1],tex.shape[0]]
    assert np.isfinite(points).all() and np.isfinite(uv).all()
    assert np.allclose(weights.sum(1)[bones>=0],1)
    return points,np.asarray(a.faces),np.clip(uv,0,1),tex,(anchors,weights,extra)


def save(result,output,folder):
    p,f,uv,tex,rig=result
    texture=folder/'fitted.png'
    Image.fromarray(tex).save(texture)
    write_glb(p,f,uv,texture,output,rig)
    print("Fitted human",flush=True)
