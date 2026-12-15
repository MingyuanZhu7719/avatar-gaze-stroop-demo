"""Bake static diffuse lighting offline. Uses Blender 4.5, NumPy, SciPy and rectpack.

The binary mesh has a single material pass. Broad faces use a lightmap, small
geometry stores the baked illumination in vertices. Oak and floor detail tile
in a separate UV set. No Blender or path tracing is required on either Vive PC.
"""
import argparse
import math
import shutil
import struct
import sys
from pathlib import Path

import bpy
import numpy as np
from scipy.ndimage import gaussian_filter
from mathutils import Vector
import rectpack

sys.path.insert(0, str(Path(__file__).resolve().parent))
from studio_geometry import create

OUT = Path(__file__).resolve().parents[2] / 'Assets/Stroop/Unity/Resources/Studio/Room'


def rgb(text):
    return np.array([int(text[i:i+2], 16) / 255 for i in (0, 2, 4)])


def xyz(v):
    return v[0], v[2], v[1]


def packed(faces, size):
    # Island coordinates include a duplicate texel border on all four sides.
    density = size / 34
    pad = 6
    while True:
        p = rectpack.newPacker(pack_algo=rectpack.SkylineBl, rotation=False, sort_algo=rectpack.SORT_AREA)
        p.add_bin(size, size)
        for i, f in enumerate(faces):
            p.add_rect(max(3, math.ceil(f.width * density)) + 2*pad,
                       max(3, math.ceil(f.height * density)) + 2*pad, i)
        p.pack()
        if len(p.rect_list()) == len(faces):
            break
        density *= .94
        assert density > 5
    for _, x, y, w, h, i in p.rect_list():
        x0, y0 = x + pad + .5, y + pad + .5
        x1, y1 = x + w - pad - .5, y + h - pad - .5
        faces[i].packed = np.array([(x0, y0), (x1, y0), (x1, y1), (x0, y1)]) / size
    print('Lightmap', size, round(density, 1), 'pixels/m', len(faces), 'islands', flush=True)


def mesh(name, faces, img):
    matlist = list(dict.fromkeys(f.shade for f in faces))
    vertices, polygons, uvs = [], [], []
    for f in faces:
        start = len(vertices)
        vertices.extend([xyz(k) for k in f.points])
        # Reflection of the forward and up axes changes handedness.
        polygons.append(tuple(reversed(range(start, len(vertices)))))
        if f.mapped:
            uvs.extend(f.packed[::-1, :])
    data = bpy.data.meshes.new(name)
    data.from_pydata(vertices, [], polygons)
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    if uvs:
        uv = data.uv_layers.new(name='Baked')
        uv.data.foreach_set("uv", np.asarray(uvs, dtype=np.float32).ravel())
    else:
        data.color_attributes.new(name='GI', type='FLOAT_COLOR', domain='CORNER')
        data.color_attributes.active_color_index = 0
    for shade in matlist:
        material = bpy.data.materials.new(shade.color)
        material.use_nodes = True
        nt = material.node_tree
        color = rgb(shade.color)**2.2
        if shade.kind == 4:
            color *= 1.6
            s=nt.nodes.new('ShaderNodeEmission')
            s.inputs[0].default_value = (*color, 1.)
        else:
            s=nt.nodes.new('ShaderNodeBsdfDiffuse')
            s.inputs[0].default_value = (*color, 1.)
        nt.links.new(s.outputs[0], nt.nodes['Material Output'].inputs[0])
        target = nt.nodes.new('ShaderNodeTexImage')
        target.image = img
        nt.nodes.active = target
        data.materials.append(material)
    indices = {m: i for i,m in enumerate(matlist)}
    for poly, f in zip(data.polygons, faces):
        poly.material_index = indices[f.shade]
    data.update()
    return obj


def write_mesh(faces, filename):
    a = []
    indexes = []
    for f in faces:
        offset = len(a)
        color = rgb(f.shade.color)
        for i, (pos, normal, uv) in enumerate(zip(f.points, f.normals, f.uv)):
            uv2 = f.packed[i] if f.mapped else (-1., -1.)
            light = np.ones(3) if f.mapped or f.shade.kind == 4 else f.light[i]
            a.append((*pos, *normal, *uv, *uv2, *color, f.shade.kind, *light))
        for i in range(1,len(f.points)-1):
            indexes += [offset,offset+i+1,offset+i]
    array=np.array(a, dtype='<f4')
    assert len(a)<65536 and np.isfinite(array).all()
    with (OUT/filename).open('wb') as file:
        file.write(struct.pack('<4sII',b'SEM1',len(a),len(indexes)))
        file.write(array.tobytes())
        file.write(np.array(indexes,dtype='<u2').tobytes())
    print('Exported vertices',len(a),'triangles',len(indexes)//3,flush=True)


def setup(samples):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = samples
    scene.cycles.sample_clamp_indirect = 5
    scene.cycles.max_bounces = 4
    scene.cycles.diffuse_bounces = 3
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = True
    scene.render.bake.margin = 5
    scene.render.bake.margin_type = 'EXTEND'
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.color_depth = '8'
    pref = bpy.context.preferences.addons['cycles'].preferences
    for backend in ['OPTIX','CUDA']:
        try:
            pref.compute_device_type = backend
            pref.refresh_devices()
            for d in pref.devices:
                d.use=d.type == backend
            if any(d.use for d in pref.devices):
                scene.cycles.device = 'GPU'
                break
        except TypeError:
            continue
    print('Baking with',scene.cycles.device,flush=True)
    scene.world = bpy.data.worlds.new('North daylight')
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes['Background']
    bg.inputs[0].default_value = (.69,.84,1,1)
    bg.inputs[1].default_value = .42
    return scene


def light(scene, position, target, width, height, energy, color):
    data = bpy.data.lights.new('Architectural illumination', 'AREA' if width else 'SUN')
    obj = bpy.data.objects.new('Fixture',data)
    scene.collection.objects.link(obj)
    data.energy = energy
    data.color = rgb(color)**2.2
    if width:
        data.shape = 'RECTANGLE'
        data.size = width
        data.size_y = height
    else:
        data.angle = .071
    obj.location = Vector(xyz(position))
    obj.rotation_euler = (Vector(xyz(target))-obj.location).to_track_quat('-Z', 'Y').to_euler()


def bake(obj, target):
    bpy.ops.object.select_all(action='DESELECT')
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.context.view_layer.update()
    print('Baking', target, flush=True)
    ans = bpy.ops.object.bake(type='DIFFUSE',pass_filter={'DIRECT','INDIRECT'},target=target,
                              margin=5,margin_type='EXTEND',use_clear=True)
    assert ans == {'FINISHED'}


def panorama(textures):
    scene = setup(1)
    env = scene.world.node_tree
    node=env.nodes.new('ShaderNodeTexEnvironment')
    node.image = bpy.data.images.load(str(textures/'lago_disola.hdr'))
    env.links.new(node.outputs[0],env.nodes['Background'].inputs[0])
    env.nodes['Background'].inputs[1].default_value = 1.15
    scene.view_settings.view_transform='AgX'
    scene.view_settings.look='AgX - Medium High Contrast'
    cam=bpy.data.cameras.new('Daylight')
    cam.type='PANO'
    cam.panorama_type='EQUIRECTANGULAR'
    scene.camera=bpy.data.objects.new('Daylight',cam)
    scene.collection.objects.link(scene.camera)
    # Render just the window-facing 180 x 90 degrees of the 8K HDRI. This
    # preserves the texel density of the peaks in a single 4K runtime asset.
    cam.longitude_min,cam.longitude_max=-math.pi/2,math.pi/2
    cam.latitude_min,cam.latitude_max=-math.pi/4,math.pi/4
    scene.camera.rotation_euler=(math.pi/2,0,-math.tau*.45)
    scene.render.resolution_x=4096
    scene.render.resolution_y=2048
    scene.render.resolution_percentage=100
    scene.cycles.use_denoising=False
    scene.render.image_settings.file_format='JPEG'
    scene.render.image_settings.quality=92
    scene.render.filepath=str(OUT/'SnowPeaks.jpg')
    bpy.ops.render.render(write_still=True)


def main(args):
    OUT.mkdir(parents=True,exist_ok=True)
    for tex in ('wood_floor.jpg','oak_veneer_01.jpg'):
        shutil.copyfile(args.textures/tex,OUT/tex)
    if args.sky:
        panorama(args.textures)
    if args.size == 0:
        return
    scene = setup(args.samples)
    faces, lights = create()
    large = [f for f in faces if f.mapped]
    small = [f for f in faces if not f.mapped]
    packed(large,args.size)
    img=bpy.data.images.new('Lighting',width=args.size,height=args.size,alpha=False,float_buffer=True)
    broad=mesh('Shell',large,img)
    detail=mesh('Furniture',small,img)
    for a in lights:
        light(scene,*a)
    light(scene,(-5,3.36,-1.80),(0,.05,.1),0,0,3.1,'ffeacb')
    bake(broad,'IMAGE_TEXTURES')
    # Bake gain is inverted in the shader, allowing three stops of headroom.
    scene.view_settings.exposure=-3.
    # Integrate indirect light over a small footprint within each padded UV
    # island. This smooths Monte Carlo noise without filtering the wood texture.
    buffer=np.empty((args.size,args.size,4),dtype='f')
    img.pixels.foreach_get(buffer.ravel())
    for f in large:
        x,y=(f.packed[0]*args.size).astype(int)
        endx,endy=(f.packed[2]*args.size).astype(int)+1
        values=buffer[y:endy,x:endx,:3]
        np.clip(values,0,7.9,out=values)
        gaussian_filter(values,sigma=(1.44,1.44,0),mode='nearest',output=values,truncate=3)
        buffer[y-5:endy+5,x-5:endx+5,:3]=np.pad(values,((5,5),(5,5),(0,0)),mode='edge')
    img.pixels.foreach_set(buffer.ravel())
    img.update()
    img.save_render(str(OUT/'Irradiance.png'),scene=scene)
    bake(detail,'VERTEX_COLORS')
    colors=detail.data.color_attributes['GI'].data
    rgb_values=[]
    for poly, f in zip(detail.data.polygons, small):
        f.light=np.array([colors[k].color[:3] for k in reversed(list(poly.loop_indices))])
        rgb_values.extend(f.light)
    print('Irradiance percentiles',np.percentile(rgb_values,[10,50,90,99]),flush=True)
    write_mesh([f for f in faces if not f.board], 'Studio.bytes')
    write_mesh([f for f in faces if f.board], 'Board.bytes')


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('textures',type=Path)
    parser.add_argument('--size',type=int,default=3072)
    parser.add_argument('--samples',type=int,default=320)
    parser.add_argument('--sky',action='store_true')
    main(parser.parse_args())
