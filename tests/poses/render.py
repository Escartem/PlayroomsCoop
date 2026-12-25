# Draws the poses that tests/poses saved, from two sides:
# blender --background --factory-startup --python render.py -- <model folder> <folder with poses> <pose>[,<pose>]
# Held items are boxes, unless the game's meshes (broom_local.npz, handvac_local.npz) are next to this file

import math
import os
import struct
import sys
import zlib

import bpy
import numpy as np
from mathutils import Vector

VERTEX = np.dtype([('position', '<3f4'), ('normal', '<3f4'), ('uv', '<2f4'), ('bones', '<4i4'), ('weights', '<4f4')])
MESHES = {1: 'broom_local.npz', 2: 'handvac_local.npz'}  # by GripKind
BOXES = {1: (0.03, 0.6, 0.03), 2: (0.06, 0.08, 0.2), 3: (0.17, 0.05, 0.17)}  # half the size
SIDES = (-50, 60)  # degrees


def main():
    model, folder, names = sys.argv[sys.argv.index('--') + 1 :][:3]
    model, folder = os.path.abspath(model), os.path.abspath(folder)  # Blender reads relative paths differently
    uvs, parts = read_model(os.path.join(model, 'model.bin'))
    scene, camera = set_up()
    materials = read_materials(os.path.join(model, 'textures.bin'))
    triangles = np.concatenate(parts)
    part_of = np.concatenate([[i] * len(x) for i, x in enumerate(parts)])
    held_color = bpy.data.materials.new('held')
    held_color.diffuse_color = (0.8, 0.45, 0.1, 1)

    for name in names.split(','):
        with open(os.path.join(folder, f'{name}.pose'), 'rb') as f:
            pose = f.read()
        held, *place = struct.unpack_from('<i7f', pose)
        body = add_mesh(name, np.frombuffer(pose, '<f4', offset=32).reshape(-1, 3), triangles)
        for material in materials:
            body.data.materials.append(material)
        body.data.polygons.foreach_set('material_index', part_of)
        corners = np.zeros(len(body.data.loops), int)
        body.data.loops.foreach_get('vertex_index', corners)
        body.data.uv_layers.new().data.foreach_set('uv', uvs[corners].ravel())
        shown = [body]
        if held in BOXES:
            vertices, faces = held_shape(held)
            item = add_mesh('held', vertices @ to_matrix(place[3:]).T + place[:3], faces)
            item.data.materials.append(held_color)
            shown.append(item)

        for side in SIDES:
            angle = math.radians(side)
            direction = Vector((math.cos(angle), math.sin(angle), 0.12))
            camera.location = Vector((0, 0, 0.86)) + direction * 4
            camera.rotation_euler = (-direction).to_track_quat('-Z', 'Y').to_euler()
            scene.render.filepath = os.path.join(folder, f'{name}_{side}.png')
            bpy.ops.render.render(write_still=True)
        for x in shown:
            bpy.data.objects.remove(x)


def unpack(path):
    """See PackedFile.cs."""
    with open(path, 'rb') as f:
        return zlib.decompress(f.read()[4:])


def read_model(path):
    """The uv of each vertex, and the triangles of each part. See ModelData.cs."""
    data, offset = unpack(path), 4
    for _ in range(struct.unpack_from('<i', data)[0]):
        offset += 17 + data[offset]  # a bone: its name, parent and position
    count = struct.unpack_from('<i', data, offset)[0]
    vertices = np.frombuffer(data, VERTEX, count, offset + 4)
    offset += 4 + count * VERTEX.itemsize
    parts, count = [], struct.unpack_from('<i', data, offset)[0]
    offset += 4
    for _ in range(count):
        offset += 1 + data[offset]  # its name
        size = struct.unpack_from('<i', data, offset)[0]
        parts.append(np.frombuffer(data, '<i4', size, offset + 4).reshape(-1, 3)[:, ::-1])
        offset += 4 + size * 4
    return vertices['uv'], parts


def set_up():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.world = bpy.data.worlds.new('world')
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.render.resolution_x, scene.render.resolution_y = 300, 390
    scene.view_settings.view_transform = 'Standard'
    shading = scene.display.shading
    shading.light, shading.color_type, shading.show_backface_culling = 'STUDIO', 'TEXTURE', True
    shading.background_type, shading.background_color = 'VIEWPORT', (0.35, 0.4, 0.45)
    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera'))
    camera.data.type, camera.data.ortho_scale = 'ORTHO', 2.05
    scene.collection.objects.link(camera)
    scene.camera = camera
    return scene, camera


def read_materials(path):
    """One for each part. See TexturePack.cs."""
    data, materials, offset = unpack(path), [], 4
    for i in range(struct.unpack_from('<I', data)[0]):
        width, height = struct.unpack_from('<2I', data, offset)
        pixels = np.frombuffer(data, 'u1', width * height * 4, offset + 8)
        offset += 8 + len(pixels)
        image = bpy.data.images.new(f'texture {i}', width, height)
        image.pixels.foreach_set((pixels / 255).astype('f4'))
        image.pack()
        material = bpy.data.materials.new(f'part {i}')
        material.use_nodes = True
        node = material.node_tree.nodes.new('ShaderNodeTexImage')
        node.image = image
        material.node_tree.nodes.active = node
        materials.append(material)
    return materials


def held_shape(held):
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), MESHES.get(held, ''))
    if os.path.isfile(path):
        shape = np.load(path)
        return shape['v'], shape['f'][:, ::-1]
    corners = [[x, y, z] for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]
    quads = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    return np.array(corners) * BOXES[held], np.array(quads)


def add_mesh(name, vertices, faces):
    """Takes Unity's axes."""
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(np.c_[-vertices[:, 0], -vertices[:, 2], vertices[:, 1]].tolist(), [], faces.tolist())
    item = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(item)
    return item


def to_matrix(q):
    x, y, z, w = q
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
            [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
            [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
        ]
    )


main()
