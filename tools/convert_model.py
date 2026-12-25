# Converts a character to model.bin and textures.bin, see "Player models" in the README
# Also takes a .fbx: <model.fbx> <textures dir> <output dir>
import bpy, io, os, re, struct, sys, zlib
import numpy as np

HEAD_TOP_BONE, BODY_HEIGHT = 'Head_height', 1.62
BIPED = {'Pelvis': 'Hip', 'Spine': 'Waist', 'Spine1': 'Spine', 'Spine2': 'Chest', 'Neck': 'Neck', 'Head': 'Head'}
LIMBS = {'Clavicle': 'Shoulder', 'UpperArm': 'Arm', 'Forearm': 'Elbow', 'Hand': 'Wrist', 'Thigh': 'Thigh', 'Calf': 'Knee', 'Foot': 'Ankle', 'Toe0': 'Toe'}
# What swings, and how (see Kinds in Cloth.cs). The first match wins.
LOOSE = [(r'\+SkirtB . C', None), (r'\+SkirtB . [AB]01', 'Sp_Hi_CoatTop'), (r'\+SkirtF', 'Sp_Hi_CoatFront'), (r'\+Skirt', 'Sp_Hi_Coat'), (r'\+HairB CB A0[2-9]', 'Sp_He_Long'), (r'\+Hair', 'Sp_He_Hair'),
         (r'\+Sleeve[BF] |\+SleeveS . [BD]', 'Sp_El_Sleeve')]

args = sys.argv[sys.argv.index('--') + 1:]
src, out, tex_dir = args[0], args[-1], args[1] if len(args) > 2 else None
if src.lower().endswith('.blend'):
    bpy.ops.wm.open_mainfile(filepath=src, load_ui=False, use_scripts=False)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=src)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
meshes = sorted((o for o in bpy.data.objects if o.type == 'MESH' and not o.hide_render), key=lambda o: o.name)

def rename(name):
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
head = {b.name: unity(arm.matrix_world @ b.head_local) for b in arm.data.bones}
scale, floor = 1, np.zeros(3)
if HEAD_TOP_BONE in head: scale = BODY_HEIGHT / head[HEAD_TOP_BONE][1]
else: floor[1] = min(unity(o.matrix_world @ v.co)[1] for o in meshes for v in o.data.vertices)  # heels reach below the origin

images = {}
def texture_of(material):
    nodes = material.node_tree.nodes
    color = next((l.from_node for l in material.node_tree.links if l.to_socket.name == 'Base Color' and l.from_node.type == 'TEX_IMAGE'), None)
    image = (color or next(n for n in nodes if n.type == 'TEX_IMAGE' and n.image)).image
    name = os.path.basename(image.filepath.replace('\\', '/'))
    images[name] = image
    return name

verts, lookup, submeshes, used, seen = [], {}, {}, set(), set()
for o in meshes:
    m, mw = o.data, o.matrix_world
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
        image = bpy.data.images.load(os.path.join(tex_dir, texture)) if tex_dir else images[texture]
        f.write(struct.pack('<2I', *image.size) + pixels_of(image))
    save('textures.bin', b'PCT2', f.getvalue())
print(f'{len(keep)} bones, {len(verts)} vertices, {sum(map(len, submeshes.values())) // 3} triangles, textures {list(submeshes)}')
