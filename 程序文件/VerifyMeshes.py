"""Local geometry and skinning smoke tests with a synthetic T-pose."""
from pathlib import Path
import struct
import json
import sys
import numpy as np
from PIL import Image
from PhotoMesh import photo_skin,multiview,texture_volume,export,auto_bind
from ModelImport import import_model
from PhotoMesh import skin_binding, fit_skin

from PIL import ImageDraw
def person(bend=0, close=False):
    pic=Image.new('RGBA',(360,500))
    d=ImageDraw.Draw(pic)
    for i in [-1,1]:
        x=180+i*35
        d.line([(x,238),(x+i*10,355),(x+i*22,470)],'#283758',46)
        d.ellipse((x+i*27-31,459,x+i*27+31,489),'#374354')
        arm=[(180+i*55,115),(180+i*(66 if close else 82),182),(180+i*(66 if close else 140 if bend else 96),205 if bend else 253)]
        d.line(arm,'#dfaa88',29,'curve')
        a,b=arm[-1]
        d.ellipse((a-15,b-12,a+15,b+23),'#dfaa88')
        d.line(arm[:2],'#539ec7',37)
    d.rectangle((161,60,199,123),'#c69578')
    d.ellipse((145,6,215,86),'#e2b798')
    d.pieslice((142,4,218,66),180,359,'#352d35')
    for x in [166,194]:
        d.ellipse((x-4,43,x+4,49),'#302c33')
    d.arc((170,54,190,66),0,180,'#a35242',3)
    d.polygon([(122,99),(155,92),(180,109),(205,92),(238,99),(232,243),(128,243)],'#539ec7')
    return pic.crop(pic.getbbox())

def folded():
    pic=person(close=True)
    d=ImageDraw.Draw(pic)
    for sign in [-1,1]:
        d.rectangle((93+sign*66-18,179,93+sign*66+18,274),(0,0,0,0))
        e=(93+sign*66,178)
        w=(93+sign*31,218)
        d.line([e,w],'#dfaa88',29)
        d.ellipse((w[0]-15,w[1]-12,w[0]+15,w[1]+17),'#dfaa88')
        d.ellipse((e[0]-16,e[1]-17,e[0]+16,e[1]+15),'#539ec7')
    return pic

def check_prop():
    from LayeredArms import _separate_prop
    points=np.zeros((17,2))
    points[[12,11,14,13]]=[[30,30],[70,30],[30,110],[70,110]]
    rgb=np.zeros((140,112,3),dtype=np.uint8)
    mask=np.zeros(rgb.shape[:2],bool)
    mask[:,22:39]=mask[:,62:98]=True
    original=mask.copy()
    args=(mask,rgb,(points,np.ones(17)),np.array([90,30]),60,1)
    _separate_prop(*args)
    assert np.array_equal(mask,original)
    rgb[40:110,81:98]=160
    _separate_prop(*args)
    assert not mask[50:100,81:98].any() and mask[50:100,62:81].all()
    assert np.array_equal(mask[:,:40],original[:,:40])


def check_arms(folder):
    check_prop()
    # Thin neural prediction. Preserve the frontal outline and the original pixels.
    pic=person()
    field=np.zeros((32,32,32,4),np.float32)
    field[16,:,:,0]=9
    raw=photo_skin(pic,field)
    fitted=photo_skin(pic,field,fitted=True)
    assert np.ptp(fitted[0][:,2])>max(20,2*np.ptp(raw[0][:,2]))
    assert np.allclose(np.ptp(fitted[0][:,:2],axis=0),np.ptp(raw[0][:,:2],axis=0),atol=.1)
    assert np.array_equal(raw[3],fitted[3])
    for bend in (False, True):
        pic = person(bend)
        skin = photo_skin(pic)
        p = skin[0]
        binding = skin_binding(skin, pic)
        assert binding is not None
        anchors, weights = binding
        assert weights.shape == (len(p), 6) and (weights.max(0) > .95).all()
        assert weights.sum(1).max() < 1.00001
        assert weights[(p[:,1]>125) | (abs(p[:,0]-p[:,0].mean())<6)].max() == 0
        assert anchors[2,0] < anchors[0,0] < anchors[3,0] < anchors[5,0]
        if bend:
            pic.save(folder/'bent.png')
    # A hand joined to the shirt must not drag the torso along.
    ImageDraw.Draw(pic).rectangle((22, 175, 285, 218), '#539ec7')
    assert skin_binding(photo_skin(pic), pic) is None
    assert fit_skin(pic)[4] is None
    touching = person(close=True)
    assert skin_binding(photo_skin(touching), touching) is None
    separated = fit_skin(touching)
    assert separated[4] is not None and 'legAnchors' in separated[4][2]
    p = separated[0]
    assert separated[4][1][abs(p[:,0]-p[:,0].mean())<6].max()==0
    assert np.array_equal(separated[3][:touching.height+8],photo_skin(touching)[3][:touching.height+8])
    touching.save(folder/'touching.png')
    marks=np.array([[38,111],[27,178],[27,248],[148,111],[159,178],[159,248]]) / touching.size
    assert fit_skin(touching,manual=marks)[4] is not None
    try:
        fit_skin(touching,manual=marks[::-1])
        raise AssertionError('Bad calibration accepted')
    except ValueError:
        pass
    waist=folded()
    result=fit_skin(waist)
    rig=result[4]
    assert rig and rig[2]['layered'] and 'faceDeltas' in rig[2]
    assert np.allclose(rig[1].sum(1).max(),1) and np.isfinite(result[0]).all()
    assert np.all((result[2]>=0)&(result[2]<=1))
    assert np.abs(rig[2]['faceDeltas']).max(0).min()>.02
    assert np.all(rig[2]['faceDeltas'][result[0][:,1]<110] == 0)
    assert np.all(rig[2]['faceDeltas'][rig[1].sum(1)>.5] == 0)
    assert not np.any(np.all(result[3][188:283,:waist.width]==[223,170,136],axis=2))
    # Verify the two finger groups independently of the hand pose in the fixture.
    from PoseRig import detail_weights, detect
    import PoseRig
    straight=person()
    points=photo_skin(straight)
    estimate=detect(straight)
    arms=skin_binding(points,straight,estimate)
    xy=np.zeros((133,2))
    score=np.zeros(133)
    for start,i in [(112,10),(91,9)]:
        xy[i]=xy[start]=estimate[0][i]
        for idx,offset in [(5,-7),(9,7)]:
            xy[start+idx:start+idx+4]=xy[i]+np.column_stack([np.full(4,offset),[6,12,18,23]])
            score[start+idx:start+idx+4]=5
    from unittest.mock import patch
    with patch.object(PoseRig,'detect',return_value=(xy,score)):
        detail=detail_weights(points[0],straight,estimate,arms[1])
        assert 'fingerWeights' in detail
        assert np.all(detail['fingerWeights'].sum(1)<=1.00001)
    waist.save(folder/'waist.png')
    export(result,folder/'waist.glb',folder,lossless=True)
    print('Straight and folded arms, occlusion guard, manual correction, face, legs OK')


def check_fitted_human():
    import FittedHuman
    from unittest.mock import patch
    pic=person(True)
    clean=FittedHuman.fit(pic,explicit=True)
    assert clean and clean[4][2]['bodyIndices']==clean[1].size
    # Cropped shins and a ball touching the left edge. Retain a separate prop
    # in the rest mesh and an independent pair of hands in the desk mesh.
    cropped=pic.crop((0,0,pic.width,400))
    ImageDraw.Draw(cropped).ellipse((0,185,60,245),'#dc6521')
    estimate=FittedHuman.PoseRig.detect(pic)
    with patch.object(FittedHuman.PoseRig,'detect',return_value=estimate):
        result=FittedHuman.fit(cropped)
    assert result is not None
    points,faces,uv,tex,(anchors,weights,extra)=result
    assert np.isfinite(points).all() and uv.min()>=0 and uv.max()<=1
    body=extra['bodyIndices']//3
    assert 0<body<len(faces)
    assert faces[:body].max()<faces[body:].min()
    assert np.all(weights[faces[body:].ravel()]==0)
    assert (extra['fingerWeights'].sum(0)>60).all()
    legs=extra['legAnchors'].reshape(2,3,3)
    assert (np.diff(legs[:,:,1],axis=1)<-.8).all()
    assert legs[0,2,1]==legs[1,2,1] and legs[0,2,0]<0<legs[1,2,0]
    assert (np.diff(anchors.reshape(2,3,3)[:,:,1],axis=1)<-.7).all()


def check_neural_surface(folder):
    import NeuralSurface as ns
    # Paired UV seams must stay coincident after transferring a wider section.
    angles=np.linspace(-np.pi/2,np.pi/2,25)
    t,y=np.meshgrid(np.r_[angles,np.pi-angles[::-1]],np.linspace(0,1,49))
    points=np.stack((.25*np.sin(t),y,.25*np.cos(t)),2).reshape(49,2,25,3)
    points=points.transpose(1,0,2,3).reshape(-1,3).copy()
    source=points*[31,25,34]
    assert ns.transfer(points,source,[0,25],[0,0],12,.04,'shirt')
    halves=points.reshape(2,49,25,3)
    assert np.allclose(halves[0,:,0],halves[1,:,-1])
    assert np.allclose(halves[0,:,-1],halves[1,:,0])
    assert points[:,2].max()>.28
    # Reject a nearly flat card even with a perfect projected outline.
    x,y=np.mgrid[0:128,0:128]
    v=np.stack((x,y,x*.005),2).reshape(-1,3)
    k=np.arange(len(v)-2)
    path=folder/'card.npz'
    np.savez(path,vertices=v,faces=np.stack((k,k+1,k+2),1))
    assert ns.read_scan(path,Image.new('RGBA',(128,128),'white'),(0,0,128,128),True) is None


def check(folder):
    check_arms(folder)
    check_fitted_human()
    check_neural_surface(folder)
    y,x=np.mgrid[:240,:240]
    front=(((x-120)**2+(y-24)**2<22**2) | ((abs(y-61)<11)&(abs(x-120)<109))
           | ((abs(x-120)<28)&(y>37)&(y<140)) | ((abs(abs(x-120)-16)<10)&(y>137)&(y<234)))
    side=(((x-120)**2+(y-24)**2<22**2) | ((abs(x-120)<19)&(y>37)&(y<140))
          | ((abs(x-120)<11)&(y>137)&(y<234)))
    def fixture(mask):
        pic=np.zeros((240,240,4),dtype=np.uint8)
        pic[mask]=[63,157,221,255]
        return Image.fromarray(pic)
    original=fixture(front)
    skin=photo_skin(original)
    assert np.array_equal(skin[3][8:248][front],np.asarray(original)[front,:3])
    binding=auto_bind(skin[0])
    assert binding is not None
    export((*skin,binding),folder/'arms.skin.glb',folder,lossless=True)
    p,f,photos=multiview([original,fixture(side),original])
    result=texture_volume(p,f,photos)
    arms=auto_bind(result[0])
    assert arms is not None and (arms[1].max(0)>.5).all()
    pose=folder/'pose.glb'
    export((*result,arms),pose,folder)
    # The unskinned glTF import path should be able to infer the same T-pose.
    from PhotoMesh import main
    inferred=folder/'inferred.glb'
    main('model',inferred,[pose])
    blob=inferred.read_bytes()
    length=struct.unpack_from('<I',blob,12)[0]
    assert 'armWeights' in json.loads(blob[20:20+length]).get('extras',{})
    raw=pose.read_bytes()
    n=struct.unpack_from('<I',raw,12)[0]
    doc=json.loads(raw[20:20+n])
    buf=bytearray(raw[n+28:])
    def add_accessor(array,kind):
        b=array.tobytes()
        doc['bufferViews'].append(dict(buffer=0,byteOffset=len(buf),byteLength=len(b)))
        buf.extend(b)
        doc['accessors'].append(dict(bufferView=len(doc['bufferViews'])-1,componentType=kind,count=len(array),type='VEC4'))
        return len(doc['accessors'])-1
    # Create a standards-based VRM humanoid binding and round-trip through the public importer.
    attrs=doc['meshes'][0]['primitives'][0]['attributes']
    mix=arms[1]
    mix=np.column_stack([1-mix.sum(1),mix])
    # Split the right hand of this fixture into two separately weighted digits.
    digit=mix[:,3].copy()
    mix[:,3]=0
    z=result[0][:,2]-np.median(result[0][:,2])
    mix=np.column_stack([mix,digit*(z>0),digit*(z<=0)])
    indices=np.argsort(-mix,axis=1)[:,:4]
    attrs['JOINTS_0']=add_accessor(indices.astype('<u2'),5123)
    attrs['WEIGHTS_0']=add_accessor(np.take_along_axis(mix,indices,axis=1).astype('<f4'),5126)
    anchors=np.array(doc.pop('extras')['armAnchors']).reshape(6,3)
    doc['nodes'][0]['skin']=0
    doc['nodes'].append(dict(name='torso',children=list(range(2,8))))
    doc['nodes'].extend(dict(translation=a.tolist()) for a in anchors)
    doc['scenes'][0]['nodes'].append(1)
    doc['nodes'][4]['children']=[8,9]
    doc['nodes'].extend([dict(name='index'),dict(name='middle')])
    doc['skins']=[dict(joints=list(range(1,10)))]
    names=[s+j for s in ('right','left') for j in ('UpperArm','LowerArm','Hand')]
    names+=['rightIndexProximal','rightMiddleProximal']
    doc['extensions']={'VRMC_vrm':{'humanoid':{'humanBones':{k:{'node':i+2} for i,k in enumerate(names)}}}}
    doc['buffers'][0]['byteLength']=len(buf)
    data=json.dumps(doc).encode()
    data+=b' '*(-len(data)%4)
    test=folder/'pose.vrm'
    test.write_bytes(struct.pack('<4sIIII',b'glTF',2,28+len(data)+len(buf),len(data),0x4e4f534a)
                     +data+struct.pack('<II',len(buf),0x004e4942)+buf)
    converted=import_model(test)
    assert converted[4] is not None and np.allclose(converted[4][0],anchors)
    assert np.isfinite(converted[0]).all()
    assert (converted[4][2]['fingerWeights'].max(0)>.8).all()
    export(converted,folder/'rig.glb',folder)
    print('Three-view mesh, auto-binding, mesh import, VRM arms OK',len(f))

if __name__=='__main__':
    check(Path(sys.argv[1]))
