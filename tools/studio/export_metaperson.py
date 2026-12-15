"""Prepare the offline MetaPerson 5 meshes, using Blender 4.5 bpy and NumPy.

Run with the RenderingSample directory of the pinned upstream Built-In project.
Use one neutral identity in every condition and on both machines. Do not include
the example project's cameras, behaviours, networking, credentials or plug-ins.
"""
import argparse
import shutil
import struct
from pathlib import Path

import bpy
import numpy as np

OUT = Path(__file__).resolve().parents[2] / 'Assets/Stroop/Unity/Resources/Studio/Person'
# The segment numbers are also used as material slots in StudioPerson.
PARTS = [
    ('AvatarBody', 'AvatarBodyMale', 'Skin'),
    ('outfit_bottom', 'pants_SEVAN', 'Trousers'),
    ('outfit_shoes', 'sneakers_SEVAN', 'Shoes'),
    ('outfit_top', None, 'Shirt'),
    ('AvatarHead', 'AvatarHeadMale', 'Face'),
    ('haircut', 'HairCard1', 'Hair'),
    ('AvatarLeftEyeball', 'AvatarEyes', 'Eyes'),
    ('AvatarRightEyeball', 'AvatarEyes', 'Eyes'),
    ('AvatarTeethUpper', 'AvatarTeeth', 'Teeth'),
    ('AvatarTeethLower', 'AvatarTeeth', 'Teeth'),
]


def load(path, anim=False):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(path), use_anim=anim)
    bpy.context.view_layer.update()


def stance(root):
    # Only bake an idle stance. Head, eyes and neck always belong to the
    # incoming experiment pose. Never play an animation over those signals.
    load(root / 'Animations/metaperson2.0_male_idle.fbx', True)
    bpy.context.scene.frame_set(42)
    rotations = {obj.name: obj.matrix_world.to_quaternion()
                 for obj in bpy.data.objects if obj.type == 'EMPTY'}
    load(root / 'Models/model5/model.fbx')
    rig = bpy.data.objects['AvatarRoot']
    for bone in rig.pose.bones:
        if not bone.name.startswith(('Left', 'Right')) or 'Eye' in bone.name:
            continue
        if bone.name not in rotations:
            continue
        target = rotations[bone.name].to_matrix().to_4x4()
        target.translation = rig.matrix_world @ bone.head
        bone.matrix = rig.matrix_world.inverted() @ target
        bpy.context.view_layer.update()
    return rig


def unity(v):
    return (-v[0], v[2], -v[1])


def mesh(segment, obj, graph):
    evaluated = obj.evaluated_get(graph)
    data = evaluated.data
    data.calc_loop_triangles()
    mat = evaluated.matrix_world
    norm = mat.to_3x3().inverted().transposed()
    uvs = data.uv_layers.active.data
    weights = {'Head': 1.0, 'Neck2': .78, 'Neck1': .42, 'Neck': .14}
    vertices = []
    mapping = {}
    indexes = []
    for tri in data.loop_triangles:
        for idx in reversed(tri.loops):
            vi = data.loops[idx].vertex_index
            uv = tuple(uvs[idx].uv)
            n = data.corner_normals[idx].vector
            key = (vi, *uv, *n)
            if key not in mapping:
                vertex = data.vertices[vi]
                position = unity(mat @ vertex.co)
                normal = unity((norm @ n).normalized())
                influence = sum(weights.get(obj.vertex_groups[x.group].name, 0) * x.weight for x in vertex.groups)
                if segment == 4:
                    # Stabilize the jaw while the neck blends down to the shirt.
                    influence = max(influence, min(1., (position[1] - 1.51) / .095))
                mapping[key] = len(vertices)
                vertices.append((*position, *normal, *uv, max(0., min(1., influence))))
            indexes.append(mapping[key])
    values = np.asarray(vertices, dtype='<f4')
    assert np.isfinite(values).all() and len(vertices) < 65535
    print(obj.name, len(vertices), len(indexes) // 3, values[:, :3].min(0).round(3), values[:, :3].max(0).round(3))
    return struct.pack('<II', len(vertices), len(indexes)) + values.tobytes() + np.asarray(indexes, dtype='<u2').tobytes()


def main(root):
    OUT.mkdir(parents=True, exist_ok=True)
    rig = stance(root)
    eyes = [unity(rig.matrix_world @ rig.pose.bones[n + 'Eye'].head) for n in ('Left', 'Right')]
    graph = bpy.context.evaluated_depsgraph_get()
    content = bytearray(struct.pack('<4s6f', b'MPS1', *eyes[0], *eyes[1]))
    for i, (name, diffuse, target) in enumerate(PARTS):
        content.extend(mesh(i, bpy.data.objects[name], graph))
        if diffuse is None:
            continue
        texture, = [p for p in (root / 'Models/model5').glob(diffuse + '_Color_*') if p.suffix in ('.jpg', '.png')]
        shutil.copyfile(texture, OUT / (target + texture.suffix))
    (OUT / 'Observer.bytes').write_bytes(content)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root', type=Path)
    main(parser.parse_args().root.resolve())
