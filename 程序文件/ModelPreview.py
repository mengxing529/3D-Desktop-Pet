"""Offline, orthographic turntable of the exported GLB. No source photos required."""
from pathlib import Path
import base64
import html
import io
import json
import struct
import subprocess
import numpy as np
from numba import njit
from PIL import Image


def normals(p,f):
    _,weld=np.unique(p,axis=0,return_inverse=True)
    weld=weld.ravel()
    a,b,c=p[f].transpose(1,0,2)
    face=np.cross(b-a,c-a)
    n=np.zeros_like(p)
    for j in range(3):
        np.add.at(n,weld[f[:,j]],face)
    n=n[weld]
    return n/np.maximum(1e-12,np.linalg.norm(n,axis=1,keepdims=True))


@njit
def raster(xyz,f,width,height):
    depth=np.full((height,width),-10.,np.float32)
    ids=np.full((height,width),-1,np.int32)
    bary=np.zeros((height,width,2),np.float32)
    for i in range(len(f)):
        a,b,c=f[i]
        x0,y0,z0=xyz[a]
        x1,y1,z1=xyz[b]
        x2,y2,z2=xyz[c]
        det=(x1-x0)*(y2-y0)-(x2-x0)*(y1-y0)
        if abs(det)<1e-9: continue
        for y in range(max(0,int(np.ceil(min(y0,y1,y2)))),min(height,int(np.floor(max(y0,y1,y2)))+1)):
            for x in range(max(0,int(np.ceil(min(x0,x1,x2)))),min(width,int(np.floor(max(x0,x1,x2)))+1)):
                u=((x-x0)*(y2-y0)-(y-y0)*(x2-x0))/det
                v=((x1-x0)*(y-y0)-(y1-y0)*(x-x0))/det
                if u<-.000001 or v<-.000001 or u+v>1.000001: continue
                z=z0+(z1-z0)*u+(z2-z0)*v
                if z>depth[y,x]:
                    ids[y,x]=i
                    depth[y,x]=z
                    bary[y,x,0]=u
                    bary[y,x,1]=v
    return depth,ids,bary


def load_glb(path):
    raw=path.read_bytes()
    magic,version,length,n,kind=struct.unpack_from('<4sIII4s',raw)
    if (magic,version,length,kind)!=(b'glTF',2,len(raw),b'JSON'):
        raise ValueError('不是有效的 GLB。')
    doc=json.loads(raw[20:20+n])
    def view(i):
        item=doc['bufferViews'][i]
        start=28+n+item.get('byteOffset',0)
        return raw[start:start+item['byteLength']]
    p=np.frombuffer(view(0),'<f4').reshape(-1,3)
    uv=np.frombuffer(view(1),'<f4').reshape(-1,2)
    f=np.frombuffer(view(2),'<u4').reshape(-1,3)
    texture=np.asarray(Image.open(io.BytesIO(view(3))).convert('RGB'))
    if f.max()>=len(p) or len(uv)!=len(p) or not np.isfinite(p).all() or not np.isfinite(uv).all():
        raise ValueError('网格或纹理坐标无效。')
    return p,f,uv,texture,normals(p,f)


@njit
def shade(frame,ids,bary,f,uv,texture,n,plain):
    h,w=texture.shape[:2]
    for y in range(ids.shape[0]):
        for x in range(ids.shape[1]):
            if ids[y,x]<0: continue
            a,b,c=f[ids[y,x]]
            j,k=bary[y,x]
            i=1-j-k
            nx=i*n[a,0]+j*n[b,0]+k*n[c,0]
            ny=i*n[a,1]+j*n[b,1]+k*n[c,1]
            nz=i*n[a,2]+j*n[b,2]+k*n[c,2]
            light=max(0.,-.43*nx+.62*ny+.65*nz)
            rim=max(0.,.81*nx+.41*ny-.32*nz)**3
            u=max(0.,min(w-1.001,(i*uv[a,0]+j*uv[b,0]+k*uv[c,0])*w-.5))
            v=max(0.,min(h-1.001,(i*uv[a,1]+j*uv[b,1]+k*uv[c,1])*h-.5))
            ix,iy=int(u),int(v)
            u-=ix
            v-=iy
            for ch in range(3):
                color=(1-v)*((1-u)*texture[iy,ix,ch]+u*texture[iy,ix+1,ch])+v*((1-u)*texture[iy+1,ix,ch]+u*texture[iy+1,ix+1,ch])
                if plain:
                    value=(202+ch*8)*(.36+.66*light)+rim*75
                else:
                    value=color*(.78+.27*light)+(18+ch*12)*rim
                frame[y,x,ch]=min(255.,value)


def render(model,angle,size=(600,960),plain=False,zoom=1):
    p,f,uv,texture,n=model
    w,h=size
    s,c=np.sin(angle),np.cos(angle)
    rotation=np.array([[c,0,-s],[0,1,0],[s,0,c]],np.float32)
    xyz=p@rotation
    scale=h*.9*zoom
    xyz[:,:2]*=[scale,-scale]
    xyz[:,:2]+=[w*.5,h*.5+(zoom-1)*h*.40]
    depth,ids,bary=raster(xyz,f,w,h)
    y,x=np.ogrid[-.5:.5:h*1j,-.5:.5:w*1j]
    glow=np.exp(-3*x*x-3*(y+.10)**2)
    shadow=np.exp(-x*x/(.034+.07*c*c)-((y-.449)/.012)**2)
    frame=np.uint8([14,21,35]+glow[:,:,None]*[31,42,51]-shadow[:,:,None]*[15,20,22])
    shade(frame,ids,bary,f,uv,texture,n@rotation,plain)
    return Image.fromarray(frame)


def viewer(path,player=''):
    template=Path(__file__).with_name('InspectModel.html').read_text(encoding='utf-8')
    normals=load_glb(path)[4]
    encoded=lambda data:base64.b64encode(data).decode('ascii')
    page=template.replace('/* motion-player */',player).replace('__GLB__',encoded(path.read_bytes())).replace(
        '__NORMALS__',encoded(np.rint(normals*127).astype('i1').tobytes()))
    path.with_suffix('.html').write_text(page.replace('__TITLE__',html.escape(path.stem)),encoding='utf-8')


def previews(path,ffmpeg):
    model=load_glb(path)
    sheet=Image.new('RGB',(4*480,900))
    for j in range(4):
        frame=render(model,j*np.pi/2,(960,1800))
        sheet.paste(frame.resize((480,900),Image.Resampling.LANCZOS),(j*480,0))
    sheet.save(path.with_name(path.stem+'·四面.png'))
    video=path.with_suffix('.mp4')
    cmd=[str(ffmpeg),'-loglevel','error','-y','-f','rawvideo','-pix_fmt','rgb24',
         '-s','1080x1728','-r','24','-i','-','-vf','scale=720:1152:flags=lanczos',
         '-pix_fmt','yuv420p','-c:v','libx264','-crf','16','-movflags','+faststart',str(video)]
    with subprocess.Popen(cmd,stdin=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW) as proc:
        for j in range(240):
            proc.stdin.write(render(model,j*np.pi/120,(1080,1728)).tobytes())
        proc.stdin.close()
        if proc.wait(): raise RuntimeError('旋转预览编码失败')
