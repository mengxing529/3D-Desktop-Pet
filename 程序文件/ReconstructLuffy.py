"""Build a textured visual hull from the five Banpresto product photographs."""
import json
import struct
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage
from scipy.optimize import least_squares
from scipy.spatial.transform import Rotation
from skimage.measure import marching_cubes

MODEL_DIR = Path(__file__).resolve().parent.parent / '角色库' / '模型'
PHOTO_DIR = MODEL_DIR / '路飞参考图'
VIEW_FILES = ('front', 'view5', 'right', 'view2', 'back')
# Shared landmarks, in original 750px image coordinates. Hidden landmarks are omitted.
LANDMARKS = [
    # front       near-front    from left     from right    back
    [(426,42),   (384,36),     (198,30),     (642,65),     (303,36)], # high cloud tip
    [(444,98),   (398,163),    (295,163),    (519,154),   None], # cuff of overhead hand
    [(478,129),  (432,181),    (336,173),    (550,156),   None], # fingertips on forehead
    [(451,168),  (399,221),    (324,210),    (500,201),   None], # mouth
    [(433,275),  (400,317),    (324,310),    (478,332),   None], # chest scar
    [(416,345),  (398,397),    (335,373),    (463,378),   None], # belt center on front
    [(474,364),  (448,408),    (369,388),    (464,384),   None], # sash knot
    [(615,448),  (583,435),    (452,434),    (588,440),   (184,439)], # outward sash
    [(239,347),  (233,453),    (362,405),    (192,387),   (481,408)], # raised knee
    [(186,519),  (219,615),    (447,529),    (124,509),   (484,483)], # raised ankle
    [(81,493),   (133,625),    (481,511),    (49,475),    (527,488)], # toe of lifted foot
    [(187,585),  (235,667),    (442,600),    (134,546),   (476,527)], # heel of lifted foot
    [(517,568),  (523,568),    (379,576),    (558,558),   (257,552)], # lower shorts cuff
    [(410,641),  (464,626),    (243,653),    (573,640),   (304,636)], # hanging ankle
    [(416,697),  (491,673),    (260,710),    (600,693),   (301,710)], # tip of hanging sandal
    [(374,649),  (438,615),    (223,658),    (553,643),   (337,630)], # far edge of hanging sandal
    [(573,211),  (504,294),    (555,268),    (390,259),   None], # palm center
    [(625,130),  (505,235),    (585,218),    (393,188),   None], # top finger
    [(676,212),  (557,300),    (618,281),    None,        None], # fingertip
    [(647,249),  (538,335),    (603,310),    None,        None], # outer low fingertip
    [None,       None,         None,         (588,297),   (306,308)], # hat center
]
ANGLES = [0, .25, -1.20, 1.16, 3.08]


def project(points, row):
    yaw, pitch, roll, log_scale, cx, cy, perspective = row
    rotation = Rotation.from_euler('xyz', [pitch, yaw, roll]).as_matrix()
    coords = points @ rotation.T
    scale = np.exp(log_scale) / np.maximum(.55, 1 + perspective * coords[:, 2])
    return np.c_[cx + coords[:, 0] * scale, cy - coords[:, 1] * scale]


def calibrate():
    by_view = [np.array([i for i, cells in enumerate(LANDMARKS) if cells[v] is not None])
               for v in range(len(VIEW_FILES))]
    observed = [np.array([LANDMARKS[i][v] for i in ids]) for v, ids in enumerate(by_view)]
    start_cameras = np.array([[yaw, 0, 0, np.log(290), 375, 375, .045] for yaw in ANGLES])
    start_points = np.array([[(cells[0][0]-375)/290, (375-cells[0][1])/290, 0]
                             if cells[0] else [0, .2, -.28] for cells in LANDMARKS])
    fixed_front = start_cameras[0]
    # Keep the first camera facing the scene. Depth is inferred from the other views.
    def unpack(vector):
        return np.vstack([fixed_front, vector[:28].reshape(4, 7)]), vector[28:].reshape(-1, 3)

    def residual(vector):
        cameras, points = unpack(vector)
        result = [((project(points[ids], camera)-xy)/5).ravel()
                  for ids, xy, camera in zip(by_view, observed, cameras)]
        # Weak priors keep the solution close to a turntable, with small elevation and camera roll.
        result += [(cameras[1:, 0]-np.array(ANGLES[1:]))*2,
                   cameras[1:, 1]*5, cameras[1:, 2]*4, (cameras[1:, 6]-.045)*45, (cameras[1:,3]-np.log(262))*16, (cameras[1:,4]-375)/24,
                   np.array([points[:, 2].mean()*20])]
        return np.concatenate(result)

    initial = np.r_[start_cameras[1:].ravel(), start_points.ravel()]
    lo = np.r_[np.tile([-5, -.6, -.6, 5.22, 120, 160, 0], 4), np.tile([-1.9,-1.9,-1.9], len(LANDMARKS))]
    hi = np.r_[np.tile([5, .6, .6, 6.25, 670, 660, .13], 4), np.tile([1.9,1.9,1.9], len(LANDMARKS))]
    fit = least_squares(residual, initial, bounds=(lo, hi), loss='soft_l1', f_scale=2, max_nfev=240)
    cameras, points = unpack(fit.x)
    for name, ids, xy, cam in zip(VIEW_FILES, by_view, observed, cameras):
        errors = np.linalg.norm(project(points[ids], cam)-xy, axis=1)
        print(name, np.round(cam,2), 'median error', round(np.median(errors),1),
              'outliers', [(int(i), round(e)) for i,e in zip(ids,errors) if e>20], flush=True)
    return cameras


def masks_and_photos():
    masks, photos = [], []
    for i, name in enumerate(VIEW_FILES):
        image = np.asarray(Image.open(PHOTO_DIR / (name + '.jpg')).convert('RGB'))
        pixels = image.astype(np.float32)
        if i == 0:
            mask = np.min(pixels, axis=2)<234
            mask[718:] = False
        else:
            # The studio backdrop varies slowly across the picture. Interpolate it from the borders.
            left = np.median(pixels[:, :27], axis=1)
            right = np.median(pixels[:, -27:], axis=1)
            u = np.linspace(0, 1, image.shape[1])
            base = (1-u)[None,:,None]*left[:,None,:] + u[None,:,None]*right[:,None,:]
            delta = pixels - base
            mask = (np.max(delta,axis=2)>32) | ((pixels[:,:,0]-pixels[:,:,2]>19) & (np.max(delta,axis=2)>9))
        if i == 4:
            mask[540:,390:] = False
            mask[550:615,300:] = False
            mask[610:,350:] = False
            mask[550:, :200] = False
            mask[640:, :254] = False
        mask = ndimage.binary_opening(mask, iterations=1)
        mask = ndimage.binary_closing(mask, iterations=3)
        components, _ = ndimage.label(mask)
        areas = np.bincount(components.ravel())
        areas[0] = 0
        mask = areas[components] >= 175
        holes, _ = ndimage.label(~mask)
        sizes = np.bincount(holes.ravel())
        mask |= (holes > 0) & (sizes[holes] < 220)
        photos.append(image)
        masks.append(mask)
    return masks, photos


def signed_distance(mask):
    return ndimage.distance_transform_edt(mask) - ndimage.distance_transform_edt(~mask)


def hull(cameras, masks):
    # Intersect silhouettes in real 3D. Small tolerance compensates for calibration and segmentation.
    step = .018
    axes = [np.arange(-1.30, 1.30, step), np.arange(-1.31, 1.40, step), np.arange(-1.68, 1.65, step)]
    fields = [signed_distance(mask) for mask in masks]
    density = np.empty(tuple(len(axis) for axis in axes), dtype=np.float32)
    y, z = np.meshgrid(axes[1], axes[2], indexing='ij')
    points = np.c_[np.zeros(y.size), y.ravel(), z.ravel()]
    for i, x in enumerate(axes[0]):
        points[:,0] = x
        distances = []
        for camera, field in zip(cameras, fields):
            uv = project(points, camera)
            distances.append(ndimage.map_coordinates(field, uv[:, ::-1].T, order=1, mode='constant', cval=-80))
        distances = np.asarray(distances)
        # The extended hand is occluded in the back photograph. Use the four visible views there.
        hand = (points[:,0] > .34) & (points[:,1] > .34) & (points[:,1] < 1.00) & (points[:,2] < -.17)
        distances[4,hand] = np.maximum(distances[4,hand], 0)
        # Preserve the spaces between the fingers in the high-contrast frontal shot.
        stack = np.sort(distances, axis=0)
        field = np.minimum(stack[0]+24, .64*stack[1] + .36*stack[0] + 9)
        density[i] = np.minimum(field, distances[0]+2).reshape(y.shape)
    # Approximate limb axes from the triangulated landmarks. Without these bounds
    # the silhouettes create false bridges from the raised knee to the other leg.
    axes_3d = [
        ((.20,.50,.42),(.25,.87,.54),.344),  # head
        ((-.24,.61,.82),(.59,.63,.80),.202),  # cloud
        ((-.13,.87,.91),(.46,1.05,.91),.205),
        ((.16,.18,.48),(.20,.52,.49),.378),   # jacket and hat
        ((-.20,.31,.53),(.62,.30,.52),.22),
        ((.42,.57,.29),(.62,.52,-.40),.093), # extended sleeve
        ((.57,.53,-.50),(.86,.58,-.54),.188),
        ((.82,.48,-.54),(.84,.76,-.54),.114),
        ((-.18,.52,.34),(-.13,.80,.30),.151),
        ((-.13,.80,.30),(.28,1.02,.30),.14),
        ((.09,.04,.22),(.36,-.34,.26),.32),  # shorts
        ((.40,-.25,.26),(.49,-.63,.35),.246),
        ((.30,.00,.25),(.79,-.20,.24),.177), # sash
        ((.47,-.63,.37),(.43,-.92,.51),.119),
        ((.43,-.92,.51),(.14,-.98,.71),.111),
        ((.11,-.88,.73),(.15,-1.17,.79),.123),
        ((.08,-.11,.16),(-.38,-.04,-.42),.259),
        ((-.38,-.04,-.42),(-.54,.07,-.56),.178),
        ((-.54,.07,-.56),(-.61,-.51,-1.01),.122),
        ((-.61,-.58,-1.01),(-.84,-.43,-1.27),.181),
    ]
    spine = np.full(density.shape, -1, dtype=np.float32)
    for start,end,radius in axes_3d:
        low = np.minimum(start,end) - radius - .08
        high = np.maximum(start,end) + radius + .08
        region = tuple(slice(*np.searchsorted(axis, [a,b])) for axis,a,b in zip(axes,low,high))
        delta = np.subtract(end,start)
        grid = np.ix_(*[a[r] for a,r in zip(axes,region)])
        offset = [component-c for component,c in zip(grid,start)]
        fraction = np.clip(sum(t*d for t,d in zip(offset,delta)) / (delta@delta),0,1)
        d = np.sqrt(sum((t-d*fraction)**2 for t,d in zip(offset,delta)))
        spine[region] = np.maximum(spine[region],radius-d)
    density = np.minimum(density,spine*230)
    density[[0,-1],:,:] = -40
    density[:,[0,-1],:] = -40
    density[:,:,[0,-1]] = -40
    density = ndimage.gaussian_filter(np.clip(density,-26,26), 1.05)
    components, _ = ndimage.label(density > 0)
    largest = np.bincount(components.ravel())[1:].argmax()+1
    density[(density>0) & (components!=largest)] = -1
    vertices, triangles, _, _ = marching_cubes(density, level=0, spacing=(step,)*3, allow_degenerate=False)
    return vertices + [axis[0] for axis in axes], triangles


def write_glb(vertices, indices, uv, texture_path, filename, rig=None):
    buffer = bytearray()
    views = []
    def add(value, target=None):
        raw = value if isinstance(value, bytes) else np.ascontiguousarray(value).tobytes()
        result = {'buffer':0, 'byteOffset':len(buffer), 'byteLength':len(raw)}
        if target: result['target'] = target
        views.append(result)
        buffer.extend(raw)
        buffer.extend(b'\0' * (-len(buffer)%4))
        return len(views)-1
    vertices = vertices.astype('<f4')
    v, t, e = add(vertices,34962), add(uv.astype('<f4'),34962), add(indices.astype('<u4'),34963)
    image = add(texture_path.read_bytes())
    doc = {
        'asset': {'version':'2.0','generator':'Photo visual hull'},
        'scene':0,'scenes':[{'nodes':[0]}],'nodes':[{'mesh':0}],
        'meshes':[{'primitives':[{'attributes':{'POSITION':0,'TEXCOORD_0':1},'indices':2,'material':0}]}],
        'accessors':[
            {'bufferView':v,'componentType':5126,'type':'VEC3','count':len(vertices),
             'min':vertices.min(0).tolist(),'max':vertices.max(0).tolist()},
            {'bufferView':t,'componentType':5126,'type':'VEC2','count':len(vertices)},
            {'bufferView':e,'componentType':5125,'type':'SCALAR','count':indices.size}],
        'images':[{'bufferView':image,'mimeType':'image/png' if texture_path.suffix=='.png' else 'image/jpeg'}], 'textures':[{'source':0}],
        'materials':[{'doubleSided':True,'pbrMetallicRoughness':{'baseColorTexture':{'index':0},'metallicFactor':0},
                      'extensions':{'KHR_materials_unlit':{}}}],
        'extensionsUsed':['KHR_materials_unlit'],
        'buffers':[{'byteLength':len(buffer)}], 'bufferViews':views
    }
    if rig is not None:
        anchors, weights = rig[:2]
        view = add(np.rint(weights.clip(0,1)*255).astype('uint8'))
        doc['extras'] = {'armAnchors':anchors.reshape(-1).tolist(),'armWeights':view}
        if len(rig)>2:
            extra = rig[2]
            if extra.get('animal') in ('dog','cat'):
                doc['extras']['animal']=extra['animal']
            if extra.get('deskAvatar'):
                doc['extras']['deskAvatar'] = True
            if 'bodyIndices' in extra:
                doc['extras']['bodyIndices']=extra['bodyIndices']
            if 'parts' in extra:
                doc['extras']['attachmentBounds']=extra['parts']
            if 'sway' in extra:
                doc['extras']['swayStart']=extra['sway'][0]
                doc['extras']['swayWeights']=add(extra['sway'][1])
            if 'profileUV' in extra:
                doc['extras']['profileUV']=add(extra['profileUV'].astype('<f4'))
            if extra.get('layered'):
                doc['extras']['layered']=True
            if 'faceDeltas' in extra:
                doc['extras']['faceDeltas']=add(extra['faceDeltas'].astype('<f4'))
            if 'fingerWeights' in extra:
                doc['extras']['fingerWeights'] = add(np.rint(extra['fingerWeights'].clip(0,1)*255).astype('uint8'))
            if 'legAnchors' in extra:
                doc['extras']['legAnchors'] = extra['legAnchors'].reshape(-1).tolist()
        doc['buffers'][0]['byteLength'] = len(buffer)
    encoded = json.dumps(doc, separators=(',',':')).encode()
    encoded += b' ' * (-len(encoded)%4)
    filename.write_bytes(struct.pack('<4sII',b'glTF',2,28+len(encoded)+len(buffer)) +
                         struct.pack('<I4s',len(encoded),b'JSON')+encoded+
                         struct.pack('<I4s',len(buffer),b'BIN\0')+buffer)


def texture_mesh(vertices, triangles, cameras, masks, photos):
    faces = vertices[triangles]
    vectors = np.cross(faces[:,1]-faces[:,0], faces[:,2]-faces[:,0])
    if np.sum(vectors * faces.mean(axis=1)) < 0:
        triangles = triangles[:, ::-1]
        vectors *= -1
    centers = vertices[triangles].mean(1)
    normals = vectors / np.maximum(1e-8,np.linalg.norm(vectors,axis=1,keepdims=True))
    weights, charts = [], []
    for i,(camera,mask,photo) in enumerate(zip(cameras,masks,photos)):
        rotation = Rotation.from_euler('xyz',[camera[1],camera[0],camera[2]]).as_matrix()
        direction = -rotation[2]
        uv = project(vertices,camera)
        rounded = np.rint(uv).astype(int).clip(0,749)
        z_buffer = np.full(mask.shape,-10.0)
        np.maximum.at(z_buffer, (rounded[:,1],rounded[:,0]), vertices@direction)
        locations = np.rint(project(centers,camera)).astype(int).clip(0,749)
        visible = ndimage.maximum_filter(z_buffer, size=9)[locations[:,1],locations[:,0]]
        occlusion = np.maximum(0, visible-centers@direction-.031)
        distance_map = signed_distance(mask)
        distance = distance_map[locations[:,1],locations[:,0]]
        # Give visible front and rear surfaces a coherent photographic projection.
        facing = normals@direction
        score = 1.7*facing - 10*occlusion - np.maximum(0,-distance)/7
        primary = (i in (0,4)) & (facing > .25) & (occlusion < .14) & (distance >= -4)
        if i in (0,4): score += 2.20 * primary
        palm = (centers[:,2]<-.25) & (centers[:,1]>.26)
        if i in (1,3,4): score[palm] -= 3
        if i == 0: score[palm] += 1
        if i in (2,3):
            score[(centers[:,2] > .04) & (centers[:,1] > .21) & (facing > .52)] += 1
        if i == 4:
            score[(centers[:,2] > .5) & (centers[:,1] > .16) & (facing > .0)] += 1.9
        if i == 4: score[centers[:,2]<-.33] -= 1.45
        # In the oblique shots the raised sandal hides part of the other leg.
        x,y,z = centers.T
        u,v = locations.T
        if i == 2:
            score[(z > -.2) & (v > 390) & (v < 620) & (u > 368)] -= 12
            score[(z > .23) & (x < .05) & (v < 245) & (u > 278)] -= 6
            score[(z < -.16) & (y > .3) & (u < 504)] += 4
        if i == 0:
            score[(z > .22) & (x < .04) & (y > .25)] += 1.7
            score[(x > .1) & (y > .7) & (z < .54) & (facing > 0)] += 3
        if i == 4:
            score[(z < -.1) & (y < -.10)] -= 3
        if i == 3:
            score[(x < -.53) & (z < -.40) & (y < .02)] += .5
        # Use the clear outer flank for the calf instead of the partially obscured inner view.
        calf = (y < .09) & (z < -.61) & (x < -.45)
        if i == 3: score[calf & (normals[:,2] > -.34)] += 7
        if i == 0: score[calf & (normals[:,2] <= -.34)] += 5
        if i == 2:
            score[(z < -.57) & (x < -.4)] -= 4
            score[(z < -.29) & (y > .34) & (u >= 498)] += 4
        if i == 0:
            score[(y > .28) & (z < -.25) & (facing > .15)] += 4
            score[(y > .38) & (x < .45) & (z < .47) & (facing > .08)] += 2.7
        weights.append(score)
        safe = distance_map > 3
        _, nearest = ndimage.distance_transform_edt(~safe, return_indices=True)
        padded = photo[nearest[0],nearest[1]]
        charts.append(padded)
    weights = np.stack(weights,axis=1)
    # Smooth patch assignments over neighboring triangles, while retaining sharp silhouettes.
    for _ in range(3):
        accumulated = np.zeros((len(vertices),len(cameras)))
        hits = np.zeros(len(vertices))
        for j in range(3):
            np.add.at(accumulated, triangles[:,j], weights)
            np.add.at(hits, triangles[:,j], 1)
        smoothed = accumulated / np.maximum(1,hits[:,None])
        weights = .62*weights + .38*smoothed[triangles].mean(axis=1)
    # Use continuous image charts; tiny per-face texture tiles bleed at desktop scale.
    camera_ids = np.argmax(weights,axis=1)
    unique, index = np.unique(triangles[:,::-1] + len(vertices)*camera_ids[:,None], return_inverse=True)
    points = vertices[unique % len(vertices)].copy()
    uv = np.empty((len(points),2))
    atlas = np.zeros((1500,2250,3),dtype=np.uint8)
    for i,camera in enumerate(cameras):
        x,y = 750*(i%3),750*(i//3)
        atlas[y:y+750,x:x+750] = charts[i]
        ids = unique//len(vertices)==i
        uv[ids] = (project(points[ids],camera).clip(2,747)+[x+.5,y+.5])/[2250,1500]
    # Compensate the excess depth of the silhouette envelope.
    points[:,2] *= -.83
    atlas_path = MODEL_DIR / '路飞贴图.jpg'
    Image.fromarray(atlas).save(atlas_path,quality=96,subsampling=0)
    return (points, index.reshape(-1), uv), atlas_path


def main():
    cameras = calibrate()
    masks, photos = masks_and_photos()
    vertices, triangles = hull(cameras,masks)
    print(f'{len(vertices)} vertices / {len(triangles)} triangles', flush=True)
    (position, index, uv), atlas = texture_mesh(vertices,triangles,cameras,masks,photos)
    write_glb(position,index,uv,atlas,MODEL_DIR / '五档路飞.glb')


if __name__ == '__main__':
    main()
