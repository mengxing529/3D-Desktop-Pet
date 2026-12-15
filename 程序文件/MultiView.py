"""Static, inspectable 3D model from matched front, side and rear views."""
from pathlib import Path
import argparse
import os
import subprocess
import tempfile

import numpy as np
from PIL import Image
from scipy import ndimage as ndi
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components

from PhotoMesh import PYTORCH, cutout, export

HERE=Path(__file__).resolve().parent
TAGS=('front','left','back','right')


def prepare(files,folder):
    if len(files) not in (1,3,4):
        raise ValueError('请选择一张绿幕三视图，或正面、面朝画面右侧、背面及可选的反向侧面。')
    for path in files:
        if path.stat().st_size>50*1024**2: raise ValueError('单张图片不能超过 50 MB')
        with Image.open(path) as im:
            if im.width*im.height>64000000: raise ValueError('图片分辨率过大')
    if len(files)==1:
        sheet=Image.open(files[0]).convert('RGB')
        sheet.thumbnail((4800,1800))
        rgb=np.asarray(sheet)
        r,g,b=rgb.astype('i2').transpose(2,0,1)
        mask=g-np.maximum(r,b)<32
        columns=ndi.binary_closing(mask.sum(0)>3,iterations=4)
        spans=[s for s, in ndi.find_objects(ndi.label(columns)[0])
               if s.stop-s.start>.035*sheet.width]
        if len(spans)!=3: raise ValueError('未识别到三列绿幕全身像。请分开提供三张照片。')
        sheet.putalpha(Image.fromarray(mask.astype('uint8')*255))
        pics=[sheet.crop((s.start,0,s.stop,sheet.height)) for s in spans]
    else:
        pics=[cutout(f) for f in files]
    for tag,pic in zip(TAGS,pics):
        alpha=np.asarray(pic.getchannel('A'))
        labels,num=ndi.label(alpha>96)
        if not num: raise ValueError('抠图失败，请使用透明背景 PNG。')
        keep=labels==1+np.bincount(labels.ravel())[1:].argmax()
        pic.putalpha(Image.fromarray(np.where(keep,alpha,0).astype('uint8')))
        pic=pic.crop(pic.getbbox())
        if pic.height<160 or pic.width<32 or pic.width>1.3*pic.height:
            raise ValueError('需要清楚的单人全身图，姿势和拍摄高度尽量一致。')
        pic.save(folder/(tag+'.png'))


def generate(folder):
    subprocess.run([str(PYTORCH),'-B','-X','utf8',str(HERE/'MultiViewInference.py'),str(folder)],
        env=dict(os.environ,TEMP=str(folder),TMP=str(folder)),check=True,timeout=600,
        creationflags=subprocess.CREATE_NO_WINDOW)


def geometry(folder):
    with np.load(folder/'shape.npz',allow_pickle=False) as raw:
        p,f=raw['v'].astype(float),raw['f'].astype(np.int32)
    if not np.isfinite(p).all() or f.min()<0 or f.max()>=len(p):
        raise ValueError('重建数据异常。')
    # Remove isolated floaters; never transfer their colors onto the main mesh.
    src=f.ravel()
    dst=f[:,[1,2,0]].ravel()
    graph=coo_matrix((np.ones(len(src)),(src,dst)),shape=(len(p),len(p))).tocsr()
    _,ids=connected_components(graph,directed=False)
    keep=ids==np.bincount(ids).argmax()
    if keep.mean()<.88: raise ValueError('模型主体出现大面积断裂，请检查三个角度的姿势。')
    graph=graph+graph.T
    count=np.maximum(1,np.asarray(graph.sum(axis=1)))
    for alpha in (.5,-.51,.48,-.49):
        p+=alpha*(graph@p/count-p)
    p=p[keep]
    f=(np.cumsum(keep)-1)[f[keep[f[:,0]]]].astype(np.int32)
    p-=(p.max(0)+p.min(0))*.5
    p/=np.ptp(p[:,1])
    if not .065<np.ptp(p[:,2])<.85 or not .1<np.ptp(p[:,0])<1.35:
        raise ValueError('人物厚度或宽度异常，未输出模型。')
    a,b,c=p[f].transpose(1,0,2)
    if (np.cross(b-a,c-a)*a).sum()<0: f=f[:,::-1].copy()
    return p,f


def align_rows(projected,target):
    """Match silhouette intervals, so each arm and leg samples its own texture."""
    h,w=target.shape
    x=np.arange(w)
    flow=np.zeros((h,w),np.float32)
    def runs(row):
        bounds=np.flatnonzero(np.diff(np.r_[False,row,False])).reshape(-1,2)
        return bounds[np.ptp(bounds,axis=1)>=3]
    projected,target=[ndi.binary_closing(m,structure=np.ones((1,7))) for m in (projected,target)]
    for y in range(h):
        a,b=runs(projected[y]),runs(target[y])
        if not len(a) or not len(b): continue
        # Match each projected limb to its nearest interval, even if a hand
        # covers the hip in one view and is behind it in another.
        cost=np.abs(a[:,None]-b[None,:]).sum(2)
        dest=b[cost.argmin(1)]
        good=(cost.min(1)<.08*h)&(np.ptp(dest,axis=1)<np.ptp(a,axis=1)*2)
        a,dest=a[good],dest[good]
        if not len(a): continue
        inset=np.minimum(3,np.ptp(dest,axis=1)*.13)
        delta=(dest-a+inset[:,None]*[1,-1]).ravel()
        flow[y]=np.interp(x,a.ravel(),delta)
    return ndi.gaussian_filter(flow,(max(2,h*.009),4))


def fit_arm_depth(p,side):
    """Track a separate forearm outline only when it consistently clears the hip."""
    mask=np.asarray(side.getchannel('A'))>135
    h,w=mask.shape
    x,y,z=p.T
    v=.5-y
    samples=[]
    for t in np.arange(.325,.477,.006):
        row=ndi.binary_closing(mask[round(t*h)],iterations=3)
        spans=np.flatnonzero(np.diff(np.r_[False,row,False])).reshape(-1,2)
        spans=spans[np.ptp(spans,axis=1)>.012*h]
        if len(spans)!=2: continue
        arm,body=sorted(spans,key=np.ptp)
        if np.ptp(arm)>.52*np.ptp(body): continue
        actual=(np.abs(v-t)<.005)&(np.abs(x)>.125)
        if not actual.any(): continue
        target=z.min()+np.ptp(z)*arm.mean()/w
        samples.append((t,target-np.median(z[actual])))
    if len(samples)<12: return
    rows,shift=np.array(samples).T
    if np.ptp(rows)<.08 or np.std(shift)>.05: return
    # Carry the entire hand with the wrist. Anchor the displacement at the
    # shoulder so the elbow has no sudden change in slope.
    t=rows-.204
    slope=np.clip(t@shift/(t@t),-.38,.38)
    offset=slope*np.clip(v-.204,0,.315)
    weight=np.clip((abs(x)-.091)/.025,0,1)*np.clip((v-.207)/.075,0,1)
    weight*=np.clip((.625-v)/.06,0,1)
    weight*=np.clip((z+.048)/.025,0,1)
    p[:,2]+=offset*weight**2*(3-2*weight)


def calibrate_nami(tile,k):
    # The inked jaw line in each drawing lands at a slightly different
    # height. Leave the silhouette to the mesh and retain the mouth.
    h,w=tile.shape[:2]
    y,x=np.ogrid[:h,:w]
    v=y/h
    if k in (0,2):
        # Reduce foreshortened outlines pulled across the forearms.
        u=abs(x-w*.5)/h
        band=(u>.117)&(v>.26)&(v<.492)
        bracelet=(v>.402)&(v<.438)&((x>w*.5) if k==0 else (x<w*.5))
        skin=(tile[:,:,0]>218)&(tile[:,:,1]>177)&(tile[:,:,2]>148)
        if (band&skin).any():
            _,idx=ndi.distance_transform_edt(~(skin&band),return_indices=True)
            smooth=ndi.gaussian_filter(tile[tuple(idx)],(6,4,0))
            blend=(band&~bracelet)[:,:,None]*np.clip((v-.26)*55,0,1)[:,:,None]
            tile[:]=tile*(1-blend)+smooth*blend
    if k==0:
        u=abs(x-w*.5)/h
        jaw=(u<.035)&(v>.11-.59*u)&(v<.125-.60*u)
    elif k in (1,3):
        u=(x if k==1 else w-1-x)/w
        jaw=(u>.67)&(v>.101)&(v<.125)
    else:
        return
    skin=(tile[:,:,0]>217)&(tile[:,:,1]>170)&(tile[:,:,2]>145)
    _,nearest=ndi.distance_transform_edt(~(skin&jaw),return_indices=True)
    if np.any(skin&jaw):
        fill=ndi.gaussian_filter(tile[tuple(nearest)],(2,2,0))
        tile[jaw]=fill[jaw]


def texture(folder,nami_detail=False):
    from ModelPreview import raster,normals
    p,f=geometry(folder)
    images=[Image.open(folder/(t+'.png')).convert('RGBA') for t in TAGS
            if (folder/(t+'.png')).exists()]
    if nami_detail:
        from NamiHands import refine
        if images[0].size!=(403,843): raise ValueError('手部标定仅适用于娜美三视图。')
        p,f=refine(p,f)
    if len(images)==3:
        images.append(images[1].transpose(Image.Transpose.FLIP_LEFT_RIGHT))
    rest_z=p[:,2].copy()
    fit_arm_depth(p,images[1])
    n=normals(p,f)
    coords=[]
    scores=[]
    # Four image charts share one atlas. Match each view at the same height.
    h=1024
    w=max(16,max(round(pic.width*h/pic.height) for pic in images))+20
    atlas=np.zeros((h+16,w*4,3),np.uint8)
    x,y,z=p.T
    hair_chart=None
    for k,(u,depth) in enumerate(((x,z),(z,-x),(-x,-z),(-z,x))):
        pic=images[k]
        width=round(pic.width*h/pic.height)
        rgba=np.asarray(pic.resize((width,h),Image.Resampling.LANCZOS))
        mask=rgba[:,:,3]>135
        U=(u-u.min())*(width-1)/np.ptp(u)
        V=(y.max()-y)*(h-1)
        surface,_,_=raster(np.c_[U,V,depth],f,width,h)
        seen=surface>-9
        overlap=(seen&mask).sum()/(seen|mask).sum()
        print(TAGS[k],'silhouette IoU',round(overlap,3))
        if overlap<.35: raise ValueError('轮廓不一致，请检查角度、全身比例和姿势。')
        flow=align_rows(seen,mask)
        uv=np.array([V,U])
        offset=ndi.map_coordinates(flow,uv,order=1,mode='nearest')
        U=np.clip(U+offset,0,width-1)
        # Limit the contribution of a camera when the surface is hidden.
        visible=ndi.maximum_filter(surface,size=3)
        occluded=np.maximum(0,ndi.map_coordinates(visible,uv,order=1,mode='nearest')-depth-.008)
        safe=ndi.distance_transform_edt(mask)>max(2,2.5*h/pic.height)
        dist,near=ndi.distance_transform_edt(~safe,return_indices=True)
        miss=ndi.map_coordinates(dist,[V,U],order=1,mode='nearest')
        facing=(n[:,2],-n[:,0],-n[:,2],n[:,0])[k]
        score=facing-np.minimum(2.,occluded*32)-np.minimum(1.,miss/20)
        if k%2==0:
            score+=.37+.20*(V<.17*h)
        else:
            # Arms in a profile frequently overlap the torso or both hands.
            # Use the unoccluded front/rear charts on the outstretched parts.
            separate=(abs(x)>.108)&(V>.235*h)&(V<.55*h)
            score[separate]-=3
            score[(V>.30*h)&(V<.57*h)]-=.38
        scores.append(score)
        tile=rgba[tuple(near)][:,:,:3]
        if nami_detail: calibrate_nami(tile,k)
        if k%2==0:
            # An ink line between fingers can span the palm if a fine gap
            # is missing from the geometry. Limit closing to the hand bands.
            yy,xx=np.ogrid[:h,:width]
            narrow=(yy>.445*h)&(yy<.55*h)&(abs(xx-width*.5)>.145*h)
            detail=tile[narrow]
            if len(detail):
                soft=ndi.gaussian_filter(ndi.grey_closing(tile,size=(12,12,1)),(3,3,0))
                tile[narrow]=.96*soft[narrow]+.04*detail
        if k==2:
            # If a distinct hair color continues behind the shoulders, reserve
            # its own padded chart. Sleeves must not project through the hair.
            crown=tile[:65][safe[:65]]
            if len(crown):
                tone=np.median(crown,axis=0)
                match=(np.linalg.norm(tile-tone,axis=2)<68)&safe
                if np.ptp(tone)>55 and match[150:280].mean()>.055:
                    distance,nearest=ndi.distance_transform_edt(~match,return_indices=True)
                    extended=tile[tuple(nearest)].astype(float)
                    soften=np.clip(distance/9,0,1)[:,:,None]
                    hair_chart=(extended*(1-soften)+ndi.gaussian_filter(extended,(12,6,0))*soften).astype('uint8')
        atlas[:,k*w:(k+1)*w]=np.pad(tile,((8,8),(10,w-width-10),(0,0)),mode='edge')
        coords.append(np.c_[U+k*w+10.5,V+8.5])
    score=np.stack(scores,1)
    # Suppress isolated chart changes on tiny triangles and grazing angles.
    for _ in range(3):
        avg=score[f].mean(1)
        total=np.zeros_like(score)
        for j in range(3): np.add.at(total,f[:,j],avg)
        score=.25*score+.75*total/np.maximum(1,np.bincount(f.ravel(),minlength=len(p)))[:,None]
    chart=score[f].mean(1).argmax(1)
    if hair_chart is not None:
        a,b,_=p[f].mean(1).T
        c=rest_z[f].mean(1)
        behind=(b<.409)&(b>.165)&(c<-.035)&(abs(a)>.021)&(abs(a)<.14)
        chart[behind]=4
        atlas=np.concatenate([atlas,np.pad(hair_chart,((8,8),(10,w-hair_chart.shape[1]-10),(0,0)),mode='edge')],1)
        coords.append(coords[2]+[2*w,0])
    if nami_detail:
        # The two scarf tails lift off the shorts. A mirrored profile
        # projects blank cloth on their undersides and red on the hip.
        px,py,pz=(p*[842,-842,842]+[0,421,-421*(z.max()+z.min())]).T
        a,b,c=np.column_stack([px,py,pz])[f].mean(1).T
        hip=(a>56)&(a<100)&(b>329)&(b<377)&(c<59)
        tails=(a<100)&(b>321)&(b<399)&((a>79)|((a>35)&(c>61)))
        for select,center in [(hip,(225,355)),(tails,(253,342))]:
            chart[select]=len(coords)
            local=np.c_[px+.4*pz-75,py-360]*.075
            coords.append((local+center)*h/843+[10.5,8.5])
    key,tri=np.unique(f+chart[:,None]*len(p),return_inverse=True)
    idx=key%len(p)
    uv=np.stack(coords)[key//len(p),idx]/[atlas.shape[1],atlas.shape[0]]
    print('Chart faces',np.bincount(chart),'Depth/height',round(np.ptp(z),3))
    return p[idx],tri.reshape(-1,3),uv,atlas


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('files',type=Path,nargs='+')
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--nami-detail',action='store_true',help='仅用于本项目娜美三视图的手部、下颌和服装校准')
    args=parser.parse_args()
    out=args.output.resolve()
    if out.suffix.lower()!='.glb' or out.exists() or out.with_suffix('.html').exists():
        parser.error('请指定尚未使用的 .glb 和 .html 文件名。')
    if args.nami_detail and (len(args.files)!=1 or args.files[0].resolve()!=(HERE.parent/'角色库/模型/娜美三视图.png').resolve()):
        parser.error('手部标定仅适用于项目中的娜美三视图。')
    out.parent.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
        folder=Path(tmp)
        prepare(args.files,folder)
        generate(folder)
        export(texture(folder,args.nami_detail),folder/'model.glb',folder,lossless=True)
        (folder/'model.glb').rename(out)
    from ModelPreview import viewer
    viewer(out)


if __name__=='__main__':
    main()
