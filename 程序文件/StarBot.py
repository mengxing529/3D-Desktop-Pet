"""Build the original Starbell robot using the desktop skin format."""
from pathlib import Path
import tempfile
import numpy as np
from PIL import Image
from ReconstructLuffy import write_glb

def create(path):
    points,faces,uv,weights,arms,legs=[],[],[],[],[],[]
    palette=['#13243d','#eaf5ff','#2bd6cc','#ffd260','#075179','#ff936b']
    def shell(center,radii,color,bone=-1):
        base=len(points)
        for i,t in enumerate(np.linspace(0,np.pi,17)):
            for j,s in enumerate(np.arange(24)*np.pi/12):
                xyz=np.array([np.sin(t)*np.sin(s),np.cos(t),np.sin(t)*np.cos(s)])
                points.append(center+xyz*radii)
                uv.append([(color+.5)/len(palette),.5])
                weights.append([int(k==bone) for k in range(6)])
                if i:
                    a=base+24*(i-1)+j
                    b=base+24*(i-1)+(j+1)%24
                    if i>1: faces.append([a,a+24,b])
                    if i<16: faces.append([b,a+24,b+24])
    shell([0,.69,0],[.75,.59,.54],1)
    shell([0,.70,.36],[.675,.45,.26],0)
    shell([0,1.30,0],[.035,.15,.035],0)
    shell([0,1.46,0],[.11,.11,.11],3)
    shell([0,-.43,0],[.52,.69,.405],4)
    shell([0,-.40,.10],[.46,.57,.38],1)
    shell([0,-.34,.465],[.17,.17,.042],0)
    shell([0,-.34,.5],[.115,.115,.03],3)
    shell([0,.565,.62],[.065,.026,.018],2)
    for s,k in [(-1,0),(1,3)]:
        shell([s*.253,.75,.603],[.063,.125,.038],2)
        shell([s*.401,.60,.565],[.067,.03,.024],5)
        shell([s*.72,.69,0],[.128,.247,.224],2)
        shell([s*.827,.69,0],[.043,.137,.123],0)
        x=s*.626
        arms.extend([[x,-.09,0],[x,-.9,0],[x,-1.67,0]])
        shell([x,-.09,0],[.196,.19,.184],2,k)
        shell([x,-.48,0],[.125,.43,.125],0,k)
        shell([x,-.9,0],[.17,.17,.17],3,k+1)
        shell([x,-1.275,0],[.154,.399,.154],1,k+1)
        shell([x,-1.67,0],[.184,.174,.199],0,k+2)
        for dx in [-.09,0,.09]:
            shell([x+dx,-1.76,.124],[.056,.082,.14],2,k+2)
        x=s*.256
        legs.extend([[x,-.91,0],[x,-1.54,0],[x,-2.15,0]])
        shell([x,-1.23,0],[.18,.39,.18],0)
        shell([x,-1.74,0],[.182,.396,.175],1)
        shell([x,-1.57,.14],[.14,.14,.072],2)
        shell([x,-2.155,.08],[.232,.164,.346],4)
        shell([x,-2.25,.1],[.24,.076,.35],2)
    extra=dict(deskAvatar=True,layered=True,bodyIndices=len(faces)*3,legAnchors=np.array(legs))
    with tempfile.TemporaryDirectory(dir=path.parent) as tmp:
        tex=Path(tmp)/'shell.png'
        atlas=Image.new('RGB',(128*len(palette),128))
        for i,c in enumerate(palette):atlas.paste(c,(128*i,0,128*i+128,128))
        atlas.save(tex)
        write_glb(np.array(points),np.array(faces),np.array(uv),tex,path,(np.array(arms),np.array(weights),extra))

if __name__=='__main__':
    dest=Path(__file__).resolve().parents[1]/'角色库/模型/星铃.skin.glb'
    dest.parent.mkdir(parents=True,exist_ok=True)
    if dest.exists():raise FileExistsError(dest)
    create(dest)
