"""Read embedded glTF 2 meshes. External buffers, scripts and remote images are never loaded."""
import json
import struct
import re
from pathlib import Path
from io import BytesIO

import numpy as np
from PIL import Image
from scipy.spatial.transform import Rotation


def import_model(filename):
    path=Path(filename)
    if path.stat().st_size>128*1024*1024:
        raise ValueError('模型请控制在 128 MB 以内。')
    raw=path.read_bytes()
    tag,version,size,n,kind=struct.unpack_from('<4sIII4s',raw)
    if (tag,version,size,kind)!=(b'glTF',2,len(raw),b'JSON') or n>16*1024*1024:
        raise ValueError('请选择带内嵌贴图的 GLB 或 VRM 1.0 文件。')
    doc=json.loads(raw[20:20+n])
    length,kind=struct.unpack_from('<I4s',raw,20+n)
    if kind!=b'BIN\0' or n+28+length!=len(raw):
        raise ValueError('不支持外置模型数据。')
    data=memoryview(raw)[28+n:]
    def view(idx):
        item=doc['bufferViews'][idx]
        start,sz=item.get('byteOffset',0),item['byteLength']
        if item.get('buffer',0)!=0 or min(start,sz)<0 or start+sz>length:
            raise ValueError('模型缓冲区越界。')
        return data[start:start+sz],item.get('byteStride')
    def read(idx):
        a=doc['accessors'][idx]
        dtype=np.dtype({5120:'i1',5121:'u1',5122:'<i2',5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']])
        cols={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4,'MAT4':16}[a['type']]
        blob,stride=view(a['bufferView'])
        if a['count']>3000000 or 'sparse' in a:
            raise ValueError('不支持稀疏或超大网格。')
        values=np.ndarray((a['count'],cols),dtype,blob,a.get('byteOffset',0),
                          (stride or cols*dtype.itemsize,dtype.itemsize))
        if a.get('normalized') and dtype.kind in 'iu':
            return np.maximum(-1,values.astype(np.float32)/np.iinfo(dtype).max)
        return values

    nodes=doc['nodes']
    world={}
    parents={}
    def visit(i,parent):
        if i in world:
            raise ValueError('模型节点存在重复引用。')
        node=nodes[i]
        if 'matrix' in node:
            mat=np.array(node['matrix']).reshape(4,4).T
        else:
            mat=np.eye(4)
            mat[:3,:3]=Rotation.from_quat(node.get('rotation',[0,0,0,1])).as_matrix()*node.get('scale',[1,1,1])
            mat[:3,3]=node.get('translation',[0,0,0])
        world[i]=parent@mat
        for j in node.get('children',[]):
            parents[j]=i
            visit(j,world[i])
    for root in doc['scenes'][doc.get('scene',0)]['nodes']:
        visit(root,np.eye(4))
    ext=doc.get('extensions',{})
    bones={b['bone']:b['node'] for b in ext.get('VRM',{}).get('humanoid',{}).get('humanBones',[])}
    bones.update({name:b['node'] for name,b in ext.get('VRMC_vrm',{}).get('humanoid',{}).get('humanBones',{}).items()})
    arm_names=[s+j for s in ('right','left') for j in ('UpperArm','LowerArm','Hand')]
    for i,node in enumerate(nodes):
        name=re.sub('[^a-z]','',node.get('name','').lower()).replace('mixamorig','')
        for key in arm_names:
            if name in (key.lower(),key.lower().replace('lowerarm','forearm').replace('upperarm','arm')):
                bones.setdefault(key,i)
    arms=[bones.get(key) for key in arm_names]
    anchors=np.array([world[i][:3,3] for i in arms]) if all(i in world for i in arms) else None
    digits={}
    for name,node in bones.items():
        for j,digit in enumerate(('Index','Middle')):
            if name.startswith(('right'+digit,'left'+digit)):
                digits[node]=j+1
    for i,node in enumerate(nodes):
        name=node.get('name','').lower()
        if 'handindex' in name or 'handmiddle' in name:
            digits.setdefault(i,1 if 'handindex' in name else 2)
    def finger_code(i):
        while i not in digits and i not in arms and i in parents:
            i=parents[i]
        return digits.get(i,0)
    def arm_code(i):
        while i not in arms and i in parents:
            i=parents[i]
        return arms.index(i)+1 if i in arms else 0
    parts=[]
    mats={}
    total=0
    for i,mat in world.items():
        node=nodes[i]
        if 'mesh' not in node: continue
        skin=doc['skins'][node['skin']] if 'skin' in node else None
        for part in doc['meshes'][node['mesh']]['primitives']:
            if part.get('mode',4)!=4: continue
            attrs=part['attributes']
            if 'POSITION' not in attrs or 'KHR_draco_mesh_compression' in part.get('extensions',{}):
                raise ValueError('请导出未使用 Draco 压缩的 GLB。')
            xyz=read(attrs['POSITION'])
            total+=len(xyz)
            if total>800000: raise ValueError('顶点过多，请先简化模型。')
            coords=xyz@mat[:3,:3].T+mat[:3,3]
            tex=read(attrs['TEXCOORD_0']) if 'TEXCOORD_0' in attrs else np.zeros((len(xyz),2))+.5
            tri=read(part['indices']).reshape(-1,3) if 'indices' in part else np.arange(len(xyz)).reshape(-1,3)
            if tri.min()<0 or tri.max()>=len(xyz): raise ValueError('面索引越界。')
            if np.linalg.det(mat[:3,:3])<0: tri=tri[:,::-1]
            weights=np.zeros((len(xyz),8),np.float32)
            if anchors is not None and skin and 'JOINTS_0' in attrs and 'WEIGHTS_0' in attrs:
                joint_ids=read(attrs['JOINTS_0'])
                codes=np.array([arm_code(j) for j in skin['joints']])[joint_ids]
                mix=read(attrs['WEIGHTS_0'])
                for k in range(6):
                    weights[:,k]=np.sum(mix*(codes==k+1),axis=1)
                weights/=np.maximum(1,weights.sum(1,keepdims=True))
                if digits:
                    digits_at=np.array([finger_code(j) for j in skin['joints']])[joint_ids]
                    for k in range(2):
                        weights[:,6+k]=np.sum(mix*(digits_at==k+1),axis=1)
            mid=part.get('material',-1)
            mats.setdefault(mid,len(mats))
            parts.append((coords,tri,tex,mats[mid],weights))
    if not parts or len(mats)>100:
        raise ValueError('模型为空或材质超过 100 种。')
    cols=int(np.ceil(np.sqrt(len(mats))))
    tile=min(1536,3072//cols)
    atlas=np.zeros((tile*cols,tile*cols,3),np.uint8)
    for mid,k in mats.items():
        pbr=doc['materials'][mid].get('pbrMetallicRoughness',{}) if mid>=0 else {}
        color=np.array(pbr.get('baseColorFactor',[1,1,1,1])[:3])**(1/2.2)
        if 'baseColorTexture' in pbr:
            img=doc['textures'][pbr['baseColorTexture']['index']]['source']
            if 'bufferView' not in doc['images'][img]:
                raise ValueError('需要内嵌纹理。')
            blob,_=view(doc['images'][img]['bufferView'])
            picture=Image.open(BytesIO(blob))
            if picture.width*picture.height>24000000: raise ValueError('纹理过大。')
            pixels=np.asarray(picture.convert('RGB').resize((tile,tile)))
        else:
            pixels=235
        y,x=k//cols*tile,k%cols*tile
        atlas[y:y+tile,x:x+tile]=np.clip(pixels*color,0,255)
    pos,faces,uv,w=[],[],[],[]
    offset=0
    for pts,tri,tex,k,weights in parts:
        pos.append(pts)
        faces.append(tri.astype(np.int64)+offset)
        uv.append((tex.clip(0,1)*(tile-2)+1+[k%cols*tile,k//cols*tile])/(cols*tile))
        w.append(weights)
        offset+=len(pts)
    p=np.concatenate(pos)
    weights=np.concatenate(w)
    rig=None
    if anchors is not None and (weights[:,:6].max(0)>.3).all():
        if anchors[0,0]>anchors[3,0]:
            anchors[:,[0,2]]*=-1
            p[:,[0,2]]*=-1
        rig=(anchors,weights[:,:6])
        if (weights[:,6:].max(0)>.25).all():
            rig+=({"fingerWeights":weights[:,6:]},)
    return p,np.concatenate(faces).ravel(),np.concatenate(uv),atlas,rig
