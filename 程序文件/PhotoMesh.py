"""Convert a local image or three aligned views into a textured desktop pet."""
import os
import sys
import subprocess
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image, ImageOps
from scipy import ndimage
from skimage.measure import marching_cubes
from ReconstructLuffy import write_glb
import PoseRig
from PoseRig import bind_photo

HERE = Path(__file__).resolve().parent
AI = HERE.parent / "角色库" / "TripoSR"
_config = HERE / "python.local.txt"
_paths = _config.read_text(encoding="utf-8-sig").splitlines() if _config.exists() else []
PYTORCH = Path(_paths[1] if len(_paths)>1 else sys.executable)


def cutout(source, portrait=False):
    pic = ImageOps.exif_transpose(Image.open(source)).convert("RGBA")
    if pic.width*pic.height > 64000000:
        raise ValueError("图片过大，请选择较小尺寸。")
    pic.thumbnail((1300,1300))
    if pic.getchannel('A').getextrema()[0] > 245:
        sys.path.insert(0, str(AI/"runtime"))
        import onnxruntime as ort
        session = ort.InferenceSession(str(AI/("portrait.onnx" if portrait else "foreground.onnx")),
                                       providers=["CPUExecutionProvider"])
        size = 512 if portrait else 1024
        rgb = np.asarray(pic.convert('RGB').resize((size,size)), dtype=np.float32)
        x = ((rgb/255-.5)*(2 if portrait else 1)).transpose(2,0,1)[None]
        pred = session.run([session.get_outputs()[0].name],{session.get_inputs()[0].name:x})[0].squeeze()
        if pred.max() < .15:
            raise ValueError("未识别到独立主体，请使用透明背景图片。")
        mask = Image.fromarray(np.clip(pred*255,0,255).astype('uint8')).resize(pic.size)
        pic.putalpha(mask)
    bounds = pic.getchannel('A').point(lambda a: 255 if a>85 else 0).getbbox()
    if not bounds:
        raise ValueError("无法识别主体轮廓。")
    return pic.crop(bounds)


def prepare(pic, folder):
    pic.thumbnail((435,435))
    image = Image.new('RGB',(512,512),(128,128,128))
    image.paste(pic,((512-pic.width)//2,(512-pic.height)//2),pic)
    image.save(folder/'input.png')
    result=subprocess.run([str(PYTORCH),'-B','-X','utf8',str(HERE/'TripoInference.py'),
                    str(folder/'input.png'), str(folder/'field.npy')],timeout=300,
                   capture_output=True,text=True,encoding="utf-8",creationflags=subprocess.CREATE_NO_WINDOW,
                   env=dict(os.environ,CUDA_CACHE_PATH=str(AI/'CUDAcache')))
    if result.returncode:
        raise ValueError(result.stderr.strip().splitlines()[-1] if result.stderr else "推理进程未完成。")
    print(result.stdout.strip(),flush=True)
    return np.load(folder/'field.npy',allow_pickle=False)


def surface(field):
    density = field[:,:,:,0] - (np.log(25)+1)
    density[[0,-1],:,:] = density[:,[0,-1],:] = density[:,:,[0,-1]] = -5
    comp,count = ndimage.label(density>0)
    if not count:
        raise ValueError('没有生成可用网格，请更换清晰全身图。')
    sizes = np.bincount(comp.ravel())
    if max(sizes[1:])<500:
        raise ValueError('主体太小，请换一张全身清晰的照片。')
    density[(comp!=0) & (sizes[comp] < max(80,max(sizes[1:])*.006))] = -2
    points,faces,_,_=marching_cubes(density,0,allow_degenerate=False)
    rgb = np.stack([ndimage.map_coordinates(field[:,:,:,i],points.T,order=1) for i in (1,2,3)],1)
    return points, faces, np.clip(rgb*255,0,255).astype('uint8')

def multiview(images):
    # Canonical frame: X points to the viewer's right, Y up, Z toward the front.
    n = 164
    imgs = []
    for image in images:
        image.thumbnail((480,480))
        frame = Image.new('RGBA',(512,512))
        frame.paste(image,((512-image.width)//2,(512-image.height)//2))
        imgs.append(np.array(frame))
    fields = []
    for img in imgs:
        mask = img[:,:,3]>115
        fields.append(ndimage.distance_transform_edt(mask)-ndimage.distance_transform_edt(~mask))
    x,y,z = np.mgrid[0:n,0:n,0:n].astype(np.float32)*(511/(n-1))
    density = np.minimum.reduce([ndimage.map_coordinates(mask,[511-y,column],order=1)
                                 for mask,column in zip(fields,[x,z,511-x])])
    if np.max(density)<3:
        raise ValueError("三视图轮廓没有对齐，请选择同一姿势的全身照。")
    p,f,_,_=marching_cubes(ndimage.gaussian_filter(density,1.1),0,allow_degenerate=False)
    p *= 511/(n-1)
    return p,f,imgs


def texture_volume(p,faces,source,front=None):
    # Split UVs at projection changes and pad every island with nearby surface color.
    pts = p[faces]
    norm = np.cross(pts[:,1]-pts[:,0],pts[:,2]-pts[:,0])
    if np.sum(norm*(pts.mean(1)-p.mean(0))) < 0:
        faces=faces[:,::-1]
        norm*=-1
    if isinstance(source,list):
        side = np.abs(norm[:,0])>np.abs(norm[:,2])*1.4
        charts = np.where(side,1,np.where(norm[:,2]>0,0,2))
        count, tile, cols = 3,512,3
    else:
        dominant = np.argmax(abs(norm),axis=1)
        axis_value = norm[np.arange(len(norm)),dominant]
        section = (pts.mean(1)[np.arange(len(norm)),dominant]*4/152).astype(int).clip(0,3)
        charts = 8*dominant+4*(axis_value>0)+section
        count,tile,cols = 24,244,6
    if front is not None:
        # Restore visible photographic detail on the front. The network predicts the other sides.
        projected=(p[:,:2]-p[:,:2].min(0))/np.ptp(p[:,:2],axis=0)
        projected[:,1]=1-projected[:,1]
        projected*=np.array(front.size)-1
        pixels=np.rint(projected).astype(int)
        depth=np.full((front.height,front.width),-1.)
        np.maximum.at(depth,(pixels[:,1],pixels[:,0]),p[:,2])
        depth=ndimage.maximum_filter(depth,size=13)
        alpha=np.array(front.getchannel('A'))>168
        visible=alpha[pixels[:,1],pixels[:,0]] & (p[:,2]>=depth[pixels[:,1],pixels[:,0]]-4)
        charts[(norm[:,2]>.26*np.linalg.norm(norm,axis=1)) & visible[faces].all(1)]=count
    ids,index = np.unique(faces + len(p)*charts[:,None],return_inverse=True)
    points = p[ids%len(p)]
    uv=np.zeros((len(points),2))
    atlas = np.zeros(((count//cols)*tile,cols*tile,3),np.uint8)
    for i in range(count):
        sel = ids//len(p)==i
        if not sel.any():
            continue
        ox,oy=i%cols*tile,i//cols*tile
        if isinstance(source,list):
            x,y,z=points[sel].T
            coords=np.c_[[x,z,511-x][i],511-y]
            mask=source[i][:,:,3]>148
            nearest=ndimage.distance_transform_edt(~mask,return_distances=False,return_indices=True)
            paint=source[i][tuple(nearest)][:,:,:3]
        else:
            coords=points[sel][:,[a for a in range(3) if a!=i//8]]*((tile-6)/152)+3
            x,y=np.rint(coords).astype(int).T
            colors=source[ids[sel]%len(p)]
            pix=np.full((tile,tile),-1)
            pix[y,x]=np.arange(len(colors))
            nearest=ndimage.distance_transform_edt(pix<0,return_distances=False,return_indices=True)
            paint=ndimage.gaussian_filter(colors[pix[tuple(nearest)]],(.6,.6,0))
        atlas[oy:oy+tile,ox:ox+tile]=paint
        uv[sel]=(coords+[ox+.5,oy+.5])/[atlas.shape[1],atlas.shape[0]]
    if front is not None:
        sel=ids//len(p)==count
        pad=ndimage.distance_transform_edt(~alpha,return_distances=False,return_indices=True)
        image=np.array(front.convert('RGB'))[tuple(pad)]
        width=atlas.shape[1]
        y=atlas.shape[0]
        atlas=np.pad(atlas,((0,front.height),(0,0),(0,0)),mode='edge')
        atlas[y:,:front.width]=image
        uv[:,1]*=y/atlas.shape[0]
        uv[sel]=(projected[ids[sel]%len(p)]+[.5,y+.5])/[width,atlas.shape[0]]
    return points,index.reshape(-1),uv,atlas


def auto_bind(points):
    # Only bind nearly frontal T/A poses with both arms clear of the body.
    low=points.min(0)
    high=points.max(0)
    span=high-low
    if span[1]<1e-6 or span[2]>.6*span[1] or span[0]>1.4*span[1]:
        return None
    p=(points-(low+high)/2)/span[1]
    upper=p[(p[:,1]>.04)&(p[:,1]<.36)]
    if len(upper)<150:
        return None
    joints=[]
    weights=np.zeros((len(p),6))
    for i,side in enumerate([-1,1]):
        edge=upper[:,0]*side
        reach=np.percentile(edge,99)
        if reach<.295: return None
        tips=upper[edge>reach-.038]
        tip=np.median(tips,axis=0)
        shoulder=np.array([side*.112,.294,np.median(upper[:,2])])
        elbow=(tip+shoulder)/2
        for anchor in [shoulder,elbow]:
            band=upper[np.abs(upper[:,0]-anchor[0])<.035]
            if len(band)<6: return None
            anchor[1:]=np.median(band[:,1:],axis=0)
        wrist=elbow+.74*(tip-elbow)
        joints.extend([shoulder,elbow,wrist])
        t=(side*p[:,0]-.105)/(reach-.105)
        expected=np.interp(t,[0,.5,1],[shoulder[1],elbow[1],tip[1]])
        mask=np.clip((t+.09)*6,0,1)*np.clip((.119-abs(p[:,1]-expected))/.05,0,1)
        if np.sum(mask>.5)<70: return None
        fore=np.clip((t-.38)*5,0,1)
        hand=np.clip((t-.77)*7,0,1)
        weights[:,i*3:i*3+3]=np.stack([1-fore,fore-hand,hand],1)*mask[:,None]
    return np.array(joints)*(high[1]-low[1])+(low+high)/2,weights


def photo_skin(pic, field=None, split=None, *, fitted=False):
    """Keep the photograph in orthographic projection, using neural depth only for shape and rear."""
    if min(pic.size)<8:
        raise ValueError('主体尺寸过小，请换一张清晰的图片。')
    pic.thumbnail((1536,1536))
    rgba=np.asarray(pic)
    alpha=rgba[:,:,3]>90
    if not alpha.any():
        raise ValueError('图片中没有可见主体。')
    # Work in x-right, y-up coordinates with a one-cell outside border.
    w,h=pic.size
    scale=144/max(w,h)
    nx,ny=max(5,round(w*scale)),max(5,round(h*scale))
    inside=np.asarray(pic.getchannel('A').resize((nx,ny),Image.Resampling.LANCZOS))[::-1].T>100
    if not inside.any():
        raise ValueError('无法提取主体轮廓。')
    inside=np.pad(inside,1)
    seam = PoseRig.arm_seams(inside, split, pic) if split is not None else None
    if split is not None and seam is None:
        return None
    distance=ndimage.distance_transform_edt(inside)-ndimage.distance_transform_edt(~inside)
    radius=np.sqrt(np.maximum(distance,0)*min(nx,ny)*.16)
    center=np.zeros_like(distance)
    front=np.array(rgba[:,:,:3])
    if not alpha.all():
        pad=ndimage.distance_transform_edt(~alpha,return_distances=False,return_indices=True)
        front[~alpha]=front[tuple(pad[:,~alpha])]
    back=ndimage.gaussian_filter(front,(max(h/40,1),max(w/40,1),0))
    if field is not None:
        solid=field[:,:,:,0]>(np.log(25)+1)
        valid=solid.any(0)
        if valid.sum()>100:
            x,y=np.where(valid)
            lo=np.stack([x.min(),y.min()])
            hi=np.stack([x.max(),y.max()])
            pick=ndimage.distance_transform_edt(~valid,return_distances=False,return_indices=True)
            first=solid.argmax(0)
            last=len(solid)-1-solid[::-1].argmax(0)
            coords=np.mgrid[0:nx+2,0:ny+2].astype(float)
            coords=lo[:,None,None]+(coords-1)*((hi-lo)/[nx-1,ny-1])[:,None,None]
            def sample(data):
                return ndimage.map_coordinates(data[tuple(pick)].astype(float),coords,order=1,mode='nearest')
            z0,z1=sample(first),sample(last)
            factor=144/max(hi-lo)
            center=ndimage.gaussian_filter((z1+z0-152)*factor*.5,2).clip(-30,30)
            half=ndimage.gaussian_filter((z1-z0)*factor*.5,1.15)
            ratio=np.clip((distance-.25)/6,0,1)**.48
            radius=(.2*radius+.8*half)*ratio
            rear=field[first,*np.indices(valid.shape),1:]
            back=np.stack([sample(rear[:,:,c]) for c in range(3)],2)[1:-1,1:-1].transpose(1,0,2)[::-1]
            back=np.clip(back*255,0,255).astype('uint8')
    if fitted:
        # Bound thin depth estimates by a rounded cross section within the silhouette.
        d=np.maximum(distance,0)
        half_width=ndimage.maximum_filter1d(d,size=11,axis=0)
        floor=.76*np.sqrt(d*(2*half_width-d))
        radius=np.maximum(radius,np.minimum(floor,ny*.13))
    radius=np.clip(radius,1.6,50)
    z=np.arange(-83,84,dtype=np.float32)
    density=np.minimum(distance[:,:,None],radius[:,:,None]-np.abs(z-center[:,:,None]))
    p,f,_,_=marching_cubes(density,0,allow_degenerate=False)
    p[:,2]-=83
    if seam is not None:
        # Leave a subpixel gap so the touching surfaces stay distinct when welded.
        x,y = p[:,:2].T
        left = np.floor(x).astype(int)
        row = np.rint(y).astype(int)
        edge = x-left > .01
        x[edge & seam[left,row]] -= .47
        x[edge & seam[left+1,row]] += .47
    pts=p[f]
    normal=np.cross(pts[:,1]-pts[:,0],pts[:,2]-pts[:,0])
    if np.sum(normal*(pts.mean(1)-p.mean(0)))<0:
        f=f[:,::-1]
        normal=-normal
    mid=ndimage.map_coordinates(center,pts.mean(1)[:,:2].T,order=1)
    rear=(normal[:,2]<0)&(pts.mean(1)[:,2]<mid)
    unique,index=np.unique(f+len(p)*rear[:,None],return_inverse=True)
    pts=p[unique%len(p)]
    uv=((pts[:,:2]-.5)/[nx,ny]).clip(0,1)
    uv[:,1]=1-uv[:,1]
    # Separate the two charts so texture filtering never pulls a color from the opposite side.
    back=np.asarray(Image.fromarray(back).resize((w,h)))
    atlas=np.vstack([np.pad(a,((8,8),(0,0),(0,0)),mode='edge') for a in (front,back)])
    uv[:,1]=(uv[:,1]*h+8+(unique//len(p))*(h+16))/len(atlas)
    return pts,index.ravel(),uv,atlas


def skin_binding(result, pic, estimate=None):
    mask = np.asarray(pic.getchannel('A')) > 100
    if mask.mean() > .83:
        return None
    def silhouette(points):
        span = mask.mean(axis=1)
        if (pic.height > pic.width*.88 and span[:max(1,len(span)//8)].mean() < .53
                and span[len(span)//2:].mean() < .6 and mask.mean() < .62):
            return auto_bind(points)
    return bind_photo(*result[:2], pic, silhouette, estimate)


def fit_skin(pic, field=None, manual=None):
    from functools import partial
    build = partial(photo_skin, fitted=True)
    result = build(pic, field)
    uv = manual
    estimate = PoseRig.detect(pic) if PoseRig.MODEL.exists() else None
    if manual is None:
        rig = skin_binding(result, pic, estimate)
        if estimate is not None:
            uv = PoseRig.arm_uv(pic, estimate)
    else:
        if uv.shape != (6,2) or not np.isfinite(uv).all() or (uv<0).any() or (uv>1).any():
            raise ValueError("请在图片内依次标出六个关节。")
        rig = PoseRig.fit_arms(*result[:2], uv)
    if rig is None and uv is not None and np.all((uv >= 0) & (uv <= 1)):
        separated = build(pic, field, uv)
        if separated is not None:
            rig = PoseRig.fit_arms(*separated[:2], uv)
            if rig is not None:
                result = separated
        if rig is None:
            from LayeredArms import layered_skin
            layered = layered_skin(pic, field, uv, build, estimate)
            if layered is not None:
                result,rig=layered[:4],layered[4]
    if rig is None and manual is not None:
        raise ValueError("未能分离双臂。请检查左右顺序和关节位置，或换用双手可见的照片。原皮肤已保留。")
    if rig is not None:
        extra = rig[2] if len(rig)>2 else {}
        legs = PoseRig.leg_anchors(result[0],pic,estimate)
        if legs is not None:
            extra['legAnchors']=legs
        extra.update(PoseRig.detail_weights(result[0],pic,estimate,rig[1]))
        rig=(*rig[:2],extra)
    elif estimate is not None:
        score=estimate[1]
        if score[5:7].min()<.34 or score[11:13].mean()<.32:
            print("Pose: partial",flush=True)
        elif score[7:11].min()<.34:
            print("Pose: wrists",flush=True)
        else:
            print("Pose: overlap",flush=True)
    return (*result,rig)


def build_skin(mode, source, output, folder, manual=None):
    if Path(source).stat().st_size>50*1024*1024:
        raise ValueError("请使用小于 50 MB 的图片。")
    with Image.open(source) as image:
        if image.width*image.height>64000000:
            raise ValueError("图片分辨率过大。")
        if mode in ('skin_raw','manual'):
            pic=ImageOps.exif_transpose(image).convert('RGBA')
            pic.thumbnail((1536,1536))
        else:
            pic=cutout(source)
    if mode in ('skin','portrait'):
        from FittedHuman import fit, save
        def reconstruct(sources):
            from NeuralSurface import infer
            try:
                return infer(folder,sources,PYTORCH)
            except (OSError,subprocess.SubprocessError,ValueError) as exc:
                print('Shape fallback:',exc,flush=True)
                return None,None
        fitted=fit(pic,explicit=mode=='portrait',reconstruct=reconstruct)
        if fitted is not None:
            return save(fitted,Path(output),folder)
    try:
        field=prepare(pic.copy(),folder)
    except (OSError,subprocess.SubprocessError,ValueError):
        print("Silhouette depth fallback",flush=True)
        field=None
    if mode in ('skin','animal'):
        import AnimalRig
        animal=AnimalRig.identify(pic,mode=='animal')
        if animal:
            return AnimalRig.build(pic,animal,field,folder,Path(output))
        if mode=='animal':
            raise ValueError("未定位到双眼和鼻子，请选择单只猫或狗的清晰正面照。")
    result = photo_skin(pic,field) if mode=='skin_raw' else fit_skin(pic,field,manual)
    export(result,Path(output),folder,lossless=True)


def export(result,out,folder,lossless=False):
    points,index,uv,atlas = result[:4]
    rig = result[4] if len(result)>4 else None
    if not 3 <= len(points) <= 800000 or not len(index) or not np.isfinite(points).all():
        raise ValueError('网格体积过大或数据无效。')
    center=(points.min(0)+points.max(0))*.5
    scale=max(np.ptp(points,axis=0))
    if scale<1e-6 or not np.isfinite(uv).all():
        raise ValueError('网格尺寸或纹理坐标无效。')
    if rig is not None:
        extras = dict(rig[2]) if len(rig)>2 else {}
        if 'faceDeltas' in extras:
            extras['faceDeltas']=extras['faceDeltas']/scale
        if 'legAnchors' in extras:
            extras['legAnchors']=(extras['legAnchors']-center)/scale
        rig=((rig[0]-center)/scale,rig[1],extras)
    points = (points-center)/scale
    texture=folder/('color.png' if lossless else 'color.jpg')
    Image.fromarray(atlas).save(texture,**({} if lossless else dict(quality=97,subsampling=0)))
    write_glb(points,index,uv,texture,out,rig)


def main(mode,output,files):
    with tempfile.TemporaryDirectory(dir=Path(output).parent) as tmp:
        temp=Path(tmp)
        if mode=='pose_preview':
            if Path(files[0]).stat().st_size > 50*1024*1024:
                raise ValueError("图片须小于 50 MB。")
            return cutout(files[0]).save(output,format="PNG")
        if mode=='manual':
            return build_skin(mode,files[0],output,temp,np.loadtxt(files[1],encoding='utf-8'))
        if mode in ('skin','skin_raw','animal','portrait'):
            return build_skin(mode,files[0],output,temp)
        if mode=='model':
            from ModelImport import import_model
            result=import_model(files[0])
        elif mode=='views':
            images = [cutout(f) for f in files]
            photo = images[0]
            result=texture_volume(*multiview(images))
        else:
            photo=cutout(files[0])
            field=prepare(photo.copy(),temp)
            p,f,c=surface(field)
            result=texture_volume(p[:,[1,2,0]],f,c,photo)
        if mode=='views':
            result=(*result[:4],bind_photo(*result[:2],photo,auto_bind))
        elif mode=='model' and result[4] is None:
            result=(*result[:4],auto_bind(result[0]))
        export(result,Path(output),temp)


if __name__=='__main__':
    try:
        main(sys.argv[1],sys.argv[2],sys.argv[3:])
    except Exception as exc:
        print(str(exc)[:260],file=sys.stderr)
        sys.exit(1)
