# Puts Biped animations on a converted model, see "Player models" in the README
import bpy, os, struct, sys
import numpy as np

src, model = sys.argv[sys.argv.index('--') + 1:][:2]
# clip: file, first and last frame (or where to look for a loop, and its length), frame step
CLIPS = {'idle': ('Standby', (1, 612), None, 6), 'walk': ('WalkCycle', (230, 330), (76, 88), 2), 'run': ('RunCycle', (168, 215), (38, 46), 1),
         'jump': ('JumpForRunL', (1, 30), None, 1), 'fall': ('DropDown', (1, 60), (48, 56), 2)}
BONES = {'Hip': 'Pelvis', 'Waist': 'Spine', 'Spine': 'Spine1', 'Chest': 'Spine2', 'Neck': 'Neck', 'Head': 'Head'}
for s in 'LR':
    BONES.update({f'Shoulder_{s}': f'{s} Clavicle', f'Arm_{s}': f'{s} UpperArm', f'Elbow_{s}': f'{s} Forearm',
                  f'Thigh_{s}': f'{s} Thigh', f'Knee_{s}': f'{s} Calf', f'Ankle_{s}': f'{s} Foot', f'Toe_{s}': f'{s} Toe0'})
CHILD = {'Arm': 'Elbow', 'Elbow': 'Wrist', 'Thigh': 'Knee', 'Knee': 'Ankle'}
C = np.array([[-1, 0, 0], [0, 0, 1], [0, -1, 0]], float)  # Blender to Unity

data = open(os.path.join(model, 'model.bin'), 'rb').read()
offset, names, parents, heads = 8, [], [], []
for _ in range(struct.unpack_from('<i', data, 4)[0]):
    n = data[offset]; names.append(data[offset + 1:offset + 1 + n].decode()); offset += 1 + n
    p, *h = struct.unpack_from('<i3f', data, offset); parents.append(p); heads.append(np.array(h)); offset += 16
index = {n: i for i, n in enumerate(names)}
missing = [n for n in list(BONES) + ['Wrist_L', 'Wrist_R'] if n not in index]
assert not missing, f'model has no {missing}'

def between(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b); v, c = np.cross(a, b), a @ b
    k = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3) + k + k @ k / (1 + c)
def quat(m):
    w, v = np.linalg.eigh(np.array([[m[0,0]-m[1,1]-m[2,2], 0, 0, 0], [m[0,1]+m[1,0], m[1,1]-m[0,0]-m[2,2], 0, 0],
        [m[0,2]+m[2,0], m[1,2]+m[2,1], m[2,2]-m[0,0]-m[1,1], 0], [m[2,1]-m[1,2], m[0,2]-m[2,0], m[1,0]-m[0,1], m.trace()]]) / 3)
    q = v[:, -1]; return q if q[3] >= 0 else -q
def rot(q):
    x, y, z, w = q / np.linalg.norm(q)
    return np.array([[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]])

def sample(arm, frames):
    """Bone rotations (Unity axes), pelvis position and distance for each frame."""
    mw = np.array(arm.matrix_world); rest = {}; align = {}
    for bone, source in BONES.items():
        b = arm.data.bones['Bip001 ' + source]
        rest[bone] = C @ (mw @ np.array(b.matrix_local))[:3, :3] @ C.T
        rest[bone] /= np.cbrt(np.linalg.det(rest[bone])); align[bone] = np.eye(3)
        kind, _, side = bone.partition('_')
        if kind in CHILD:
            child = f'{CHILD[kind]}_{side}'
            to = arm.data.bones['Bip001 ' + (BONES.get(child) or f'{side} Hand')].head_local
            align[bone] = between(heads[index[child]] - heads[index[bone]], C @ mw[:3, :3] @ np.array(to - b.head_local))
    turns, pelvis, travel = [], [], []  # the files move the whole object, not the pelvis
    for f in frames:
        bpy.context.scene.frame_set(f); g = {}
        for bone, source in BONES.items():
            r = C @ (mw @ np.array(arm.pose.bones['Bip001 ' + source].matrix))[:3, :3] @ C.T
            # how far it turned from its rest pose, plus the model's T-pose to its A-pose
            g[bone] = r / np.cbrt(np.linalg.det(r)) @ rest[bone].T @ align[bone]
        turns.append(g); pelvis.append(C @ (mw @ np.array(arm.pose.bones['Bip001 Pelvis'].matrix))[:3, 3])
        travel.append((C @ np.array(arm.matrix_world)[:3, 3])[2] + pelvis[-1][2])
    return turns, np.array(pelvis), np.array(travel), C @ (mw @ np.array(arm.data.bones['Bip001 Pelvis'].matrix_local))[:3, 3]

def feet(turn, hip):
    """Where ankles and toes are in this pose."""
    out = {}
    for s in 'LR':
        p, last = hip, 'Hip'
        for bone in (f'Thigh_{s}', f'Knee_{s}', f'Ankle_{s}', f'Toe_{s}'):
            p = p + turn[last] @ (heads[index[bone]] - heads[index[last]]); last = bone; out[bone] = p
    return out

order, clips = list(BONES), []
for clip, (file, first, period, step) in CLIPS.items():
    bpy.ops.wm.open_mainfile(filepath=os.path.join(src, f'Ambor_{file}.blend'), load_ui=False, use_scripts=False)
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE'); scene = bpy.context.scene
    fps = scene.render.fps / scene.render.fps_base
    if period:
        frames = list(range(first[0], first[1] + period[1] + 1)); turns, pelvis, travel, rest_pelvis = sample(arm, frames)
        flat = np.array([[t[b] for b in order] for t in turns])
        errors = {(a, p): np.abs(flat[a] - flat[a + p]).mean() for a in range(first[1] - first[0]) for p in range(period[0], period[1] + 1)}
        length = min(range(period[0], period[1] + 1), key=lambda p: np.mean([errors[a, p] for a in range(first[1] - first[0])]))
        # Walk and run both start with the left foot in front, so they can be blended
        reach = [feet(t, np.zeros(3))['Ankle_L'][2] - feet(t, np.zeros(3))['Ankle_R'][2] for t in turns]
        start = int(np.argmax(reach[:length])) if clip in ('walk', 'run') else min(range(first[1] - first[0]), key=lambda a: errors[a, length])
        pick = list(range(start, start + length, step)); error = errors.get((start, length), 0)
    else:
        frames = list(range(first[0], first[1] + 1, step)); turns, pelvis, travel, rest_pelvis = sample(arm, frames)
        pick, length, start, error = list(range(len(frames))), len(frames) * step, 0, 0
    loop, count = clip != 'jump', len(pick)
    scale = heads[index['Hip']][1] / rest_pelvis[1]
    speed = (travel[start + length] - travel[start]) / length if period else 0
    drift = (pelvis[start + length] - pelvis[start]) / length if period else np.zeros(3)
    hips, quats = [], []
    for i, a in enumerate(pick):
        turn, move = turns[a], pelvis[a] - rest_pelvis
        move = move - drift * (a - start)
        if clip in ('jump', 'fall'): move[:] = 0
        hips.append(move * scale)
        glob = {}; q = []
        for bone in order:
            p = parents[index[bone]]
            while p >= 0 and names[p] not in glob: p = parents[p]
            glob[bone] = turn[bone]; q.append(quat((glob[names[p]].T if p >= 0 else np.eye(3)) @ turn[bone]))
        quats.append(q)
    quats, hips = np.array(quats), np.array(hips)
    if loop:  # blend the last quarter into the first frame
        fade = max(2, count // 4)
        lead = [start - fade * step + k * step for k in range(fade)] if start >= fade * step else None
        if lead:
            for k, a in enumerate(lead):
                t = (k + 1) / (fade + 1); i = count - fade + k; q = []
                for j, bone in enumerate(order):
                    p = parents[index[bone]]
                    while p >= 0 and names[p] not in order: p = parents[p]
                    other = quat((turns[a][names[p]].T if p >= 0 else np.eye(3)) @ turns[a][bone])
                    if other @ quats[i, j] < 0: other = -other
                    m = quats[i, j] * (1 - t) + other * t; q.append(m / np.linalg.norm(m))
                quats[i] = q
    for i in range(1, count):
        flip = (quats[i] * quats[i - 1]).sum(1) < 0; quats[i][flip] *= -1
    if clip not in ('jump', 'fall'):  # lowest foot on the floor
        low = []
        for i in range(count):
            g = {}
            for j, bone in enumerate(order):
                p = parents[index[bone]]
                while p >= 0 and names[p] not in g: p = parents[p]
                g[bone] = (g[names[p]] if p >= 0 else np.eye(3)) @ rot(quats[i, j])
            f = feet(g, heads[index['Hip']] + hips[i]); low.append(min(f[b][1] - heads[index[b]][1] for b in f if b[:3] in ('Ank', 'Toe')))
        hips[:, 1] -= min(low)
    stride = speed * length * scale
    clips.append((clip, fps / step, loop, stride, hips, quats))
    print(f'CLIP {clip}: {count} frames at {fps / step:.0f}/s, loop {length} source frames from {frames[start]}, seam error {error:.4f}, '
          f'stride {stride:.2f} m, natural speed {stride / length * fps:.2f} m/s, hip height {hips[:, 1].min():.3f}..{hips[:, 1].max():.3f}')

def text(s): e = s.encode(); return struct.pack('<B', len(e)) + e
with open(os.path.join(model, 'anims.bin'), 'wb') as f:
    f.write(b'PCA1' + struct.pack('<i', len(order)) + b''.join(map(text, order)) + struct.pack('<i', len(clips)))
    for name, rate, loop, stride, hips, quats in clips:
        f.write(text(name) + struct.pack('<f?fi', rate, loop, stride, len(hips)))
        f.write(np.concatenate([hips, quats.reshape(len(hips), -1)], 1).astype('<f4').tobytes())
