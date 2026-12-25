# Converts a character to model.bin and textures.bin, see "Player models" in the README
# Also takes a .fbx: <model.fbx> <textures dir> <output dir>
# --inside <mesh> also adds the inner side, for clothes you can look into like a hood
import bpy, io, os, re, struct, sys, zlib
import numpy as np
from mathutils import Matrix, Vector

HEAD_TOP_BONE, BODY_HEIGHT = 'Head_height', 1.62
BIPED = {'Pelvis': 'Hip', 'Spine': 'Waist', 'Spine1': 'Spine', 'Spine2': 'Chest', 'Neck': 'Neck', 'Head': 'Head'}
LIMBS = {'Clavicle': 'Shoulder', 'UpperArm': 'Arm', 'Forearm': 'Elbow', 'Hand': 'Wrist', 'Thigh': 'Thigh', 'Calf': 'Knee', 'Foot': 'Ankle', 'Toe0': 'Toe'}
# Unreal's skeleton, the bones in between don't move on their own
UNREAL = {'pelvis': 'Hip', 'spine_01': 'Waist', 'spine_03': 'Spine', 'spine_05': 'Chest', 'neck_01': 'Neck', 'head': 'Head'}
UNREAL_LIMBS = {'clavicle': 'Shoulder', 'upperarm': 'Arm', 'lowerarm': 'Elbow', 'hand': 'Wrist', 'thigh': 'Thigh', 'calf': 'Knee', 'foot': 'Ankle', 'ball': 'Toe'}
UNREAL_LIMBS.update({f'{finger}_0{joint}': f'Finger{i}{["", 1, 2][joint - 1]}' for i, finger in enumerate(('thumb', 'index', 'middle', 'ring', 'pinky')) for joint in (1, 2, 3)})
# What swings, and how (see Kinds in Cloth.cs). The first match wins.
LOOSE = [(r'\+SkirtB . C', None), (r'\+SkirtB . [AB]01', 'Sp_Hi_CoatTop'), (r'\+SkirtF', 'Sp_Hi_CoatFront'), (r'\+Skirt', 'Sp_Hi_Coat'), (r'\+HairB CB A0[2-9]', 'Sp_He_Long'), (r'\+Hair', 'Sp_He_Hair'),
         (r'\+Sleeve[BF] |\+SleeveS . [BD]', 'Sp_El_Sleeve')]

args = sys.argv[sys.argv.index('--') + 1:]
open_mesh = None
if '--inside' in args: at = args.index('--inside'); open_mesh = args[at + 1]; del args[at:at + 2]
src, out, tex_dir = args[0], args[-1], args[1] if len(args) > 2 else None
if src.lower().endswith('.blend'):
    bpy.ops.wm.open_mainfile(filepath=src, load_ui=False, use_scripts=False)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
meshes = sorted((o for o in bpy.data.objects if o.type == 'MESH' and not o.hide_render), key=lambda o: o.name)
assert not open_mesh or any(o.name == open_mesh for o in meshes), f'no {open_mesh} in {[o.name for o in meshes]}'

def straighten(arm):
    """Unreal's arms are bent at rest, the plugin needs them straight with the palms down."""
    bones, mw = arm.pose.bones, arm.matrix_world
    head = lambda name: mw @ bones[name].head
    def turn(name, by):
        bone = bones[name]; at = mw.inverted() @ head(name); by = (mw.to_quaternion().inverted() @ by @ mw.to_quaternion()).to_matrix().to_4x4()
        bone.matrix = Matrix.Translation(at) @ by @ Matrix.Translation(-at) @ bone.matrix; bpy.context.view_layer.update()
    for s in 'lr':
        along = (head(f'lowerarm_{s}') - head(f'upperarm_{s}')).normalized()
        turn(f'lowerarm_{s}', (head(f'hand_{s}') - head(f'lowerarm_{s}')).rotation_difference(along))
        turn(f'hand_{s}', (head(f'middle_01_{s}') - head(f'hand_{s}')).rotation_difference(along))
        across = head(f'index_01_{s}') - head(f'pinky_01_{s}'); across -= along * across.dot(along)
        front = Vector((0, -1, 0)); front -= along * front.dot(along)
        turn(f'hand_{s}', across.rotation_difference(front))

def rename(name):
    if name in UNREAL: return UNREAL[name]
    if name[-2:] in ('_l', '_r') and name[:-2] in UNREAL_LIMBS: return f'{UNREAL_LIMBS[name[:-2]]}_{name[-1].upper()}'
    if m := re.fullmatch(r'Bip001 ([LR]) (.+)', name):
        side, part = m.groups()
        return f'{LIMBS.get(part, part)}_{side}'
    if name.startswith('Bip001 '): return BIPED.get(name[7:], name)
    if name.startswith('+PelvisTwist'): return 'HipTwist'
    kind = next((kind for pattern, kind in LOOSE if re.match(pattern, name)), None)
    return f'{kind}_{name[1:]}'.replace(' ', '_') if kind else name

parent = {b.name: b.parent.name if b.parent else None for b in arm.data.bones}
if 'Bip001 Pelvis' in parent:
    parent.update({n: 'Bip001 Pelvis' for n, p in parent.items() if p == 'Bip001' and n != 'Bip001 Pelvis'})  # only the pelvis moves
    parent.update({n: '+PelvisTwist CF A01' for n in parent if n.startswith('+SkirtB') and n.endswith('C01') and '+PelvisTwist CF A01' in parent})  # coat tails lie on the hips

def unity(v): return np.array([-v[0], v[2], -v[1]])
if 'upperarm_l' in parent: straighten(arm)
bpy.context.view_layer.update()
head = {b.name: unity(arm.matrix_world @ (arm.pose.bones[b.name].head if 'upperarm_l' in parent else b.head_local)) for b in arm.data.bones}
def shape_of(o):
    """With straight arms, if they had to be straightened."""
    return bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get())) if 'upperarm_l' in parent else o.data
shapes = {o: shape_of(o) for o in meshes}
scale, floor = 1, np.zeros(3)
if HEAD_TOP_BONE in head: scale = BODY_HEIGHT / head[HEAD_TOP_BONE][1]
else: floor[1] = min(unity(o.matrix_world @ v.co)[1] for o in meshes for v in shapes[o].vertices)  # heels reach below the origin

images = {}
def texture_of(material):
    nodes = material.node_tree.nodes
    color = next((l.from_node for l in material.node_tree.links if l.to_socket.name == 'Base Color' and l.from_node.type == 'TEX_IMAGE'), None)
    image = (color or next(n for n in nodes if n.type == 'TEX_IMAGE' and n.image)).image
    name = os.path.basename(image.filepath.replace('\\', '/')) or image.name
    images[name] = image
    return name

verts, lookup, submeshes, used, seen, seen_inside = [], {}, {}, set(), set(), {}
for o in meshes:
    m, mw = shapes[o], o.matrix_world
    nm = mw.to_3x3().inverted().transposed()
    m.calc_loop_triangles()
    pos = [(unity(mw @ v.co) - floor) * scale for v in m.vertices]
    shape = (len(m.vertices), len(m.loop_triangles), np.round(np.array(pos), 5).tobytes(),
             np.array([t.vertices[:] for t in m.loop_triangles]).tobytes())
    if shape in seen:
        print('skipping duplicate mesh', o.name); continue
    seen.add(shape)
    names = {g.index: g.name for g in o.vertex_groups}
    weights = []
    for v in m.vertices:
        w = sorted(((g.weight, names[g.group]) for g in v.groups if g.weight > 1e-4 and names[g.group] in head), reverse=True)[:4]
        assert w, f'{o.name}: vertex {v.index} has no weights'
        total = sum(x for x, _ in w); w = [(x / total, n) for x, n in w]
        used.update(n for _, n in w); weights.append(tuple(w))
    uv = m.uv_layers[0].data
    parts = [submeshes.setdefault(texture_of(material), []) for material in m.materials]
    for t in m.loop_triangles:
        idx = parts[t.material_index]
        for loop, vi in reversed(list(zip(t.loops, t.vertices))):  # Unity wants them clockwise
            n = unity((nm @ m.corner_normals[loop].vector).normalized())
            key = (o.name, vi, *np.round(n, 3), *np.round(uv[loop].uv, 6))
            if key not in lookup:
                lookup[key] = len(verts); verts.append((pos[vi], n, tuple(uv[loop].uv), weights[vi]))
            idx.append(lookup[key])
        if o.name == open_mesh: seen_inside.setdefault(texture_of(m.materials[t.material_index]), []).append(idx[-3:])

def is_lower_leg(bone):
    while bone and not rename(bone).startswith('Knee_'): bone = parent[bone]
    return bone is not None
def darker(image):
    """Smaller and darker, nobody sees details inside."""
    copy = image.copy(); copy.scale(image.size[0] // 4, image.size[1] // 4)
    pixels = np.empty(len(copy.pixels), 'f4'); copy.pixels.foreach_get(pixels); copy.pixels.foreach_set(pixels * 0.45)
    return copy
for texture, triangles in seen_inside.items():
    turned, idx = {}, []
    for triangle in triangles:
        if all(is_lower_leg(verts[i][3][0][1]) for i in triangle): continue
        for i in reversed(triangle):
            if i not in turned: turned[i] = len(verts); p, n, uv, w = verts[i]; verts.append((p, -n, uv, w))
            idx.append(turned[i])
    submeshes[f'{texture} inside'] = idx; images[f'{texture} inside'] = darker(images[texture])
assert len(verts) < 65536, 'too many vertices for one mesh in the game'

used.update(n for n in head if rename(n) in ('Wrist_L', 'Wrist_R'))  # needed for posing, even without weights
needed = set()
for n in used:
    while n: needed.add(n); n = parent[n]
children, keep = {}, []
for n, p in parent.items(): children.setdefault(p, []).append(n)
def order(n):
    if n in needed: keep.append(n)
    for c in children.get(n, []): order(c)
for n in children[None]: order(n)
index = {n: i for i, n in enumerate(keep)}

def text(s): e = s.encode(); return struct.pack('<B', len(e)) + e
def pixels_of(image):
    """Bottom row first, like Unity. Alpha is always full, these textures use it for other things."""
    pixels = np.empty(len(image.pixels), 'f4')
    image.pixels.foreach_get(pixels)
    pixels[3::4] = 1
    return np.round(pixels * 255).astype('u1').tobytes()

def save(name, kind, data):
    """See PackedFile.cs."""
    with open(os.path.join(out, name), 'wb') as f: f.write(kind + zlib.compress(data, 9))

os.makedirs(out, exist_ok=True)
with io.BytesIO() as f:
    f.write(struct.pack('<i', len(keep)))
    for n in keep:
        f.write(text(rename(n)) + struct.pack('<i3f', index[parent[n]] if parent[n] else -1, *((head[n] - floor) * scale)))
    f.write(struct.pack('<i', len(verts)))
    for p, n, uv, w in verts:
        w = list(w) + [(0.0, keep[0])] * (4 - len(w))
        f.write(struct.pack('<8f4i4f', *p, *n, *uv, *(index[x] for _, x in w), *(x for x, _ in w)))
    f.write(struct.pack('<i', len(submeshes)))
    for texture, idx in submeshes.items():
        f.write(text(texture) + struct.pack(f'<i{len(idx)}i', len(idx), *idx))
    save('model.bin', b'PCM2', f.getvalue())
with io.BytesIO() as f:
    f.write(struct.pack('<I', len(submeshes)))
    for texture in submeshes:
        image = bpy.data.images.load(os.path.join(tex_dir, texture)) if tex_dir and not texture.endswith(' inside') else images[texture]
        f.write(struct.pack('<2I', *image.size) + pixels_of(image))
    save('textures.bin', b'PCT2', f.getvalue())
print(f'{len(keep)} bones, {len(verts)} vertices, {sum(map(len, submeshes.values())) // 3} triangles, textures {list(submeshes)}')
