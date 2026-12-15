"""Build the dressed commuter library with Blender 4.5 (after commuters.py)."""
import struct
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector


ROOT = Path(__file__).resolve().parents[1]
INPUT = ROOT / "Artifacts/Commuters"
OUTPUT = ROOT / "Assets/Resources/Models/People.bytes"
MASTER = ROOT / "Models/StreetLife.blend"
JOINTS = [
    "Hips", "Spine", "Neck", "Head",
    "Thigh.L", "Shin.L", "Foot.L", "UpperArm.L", "Forearm.L", "Hand.L",
    "Thigh.R", "Shin.R", "Foot.R", "UpperArm.R", "Forearm.R", "Hand.R",
]
PARENT = [-1, 0, 1, 2, 0, 4, 5, 1, 7, 8, 0, 10, 11, 1, 13, 14]
# Triangle budgets. The far mesh is animated from the same joint positions.
TRIANGLES = {
    "Cloth": (6950, 795),
    "Skin": (6200, 565),
    "Shoes": (1420, 247),
    "Hair": (3500, 417),
    "Eyes": (260, 30),
    "Brows": (140, 18),
}


def fabric():
    atlas = bpy.data.images.load(str(OUTPUT.parent / "StreetLife.png"))
    atlas.pack()
    atlas.filepath = "//../Assets/Resources/Models/StreetLife.png"
    material = bpy.data.materials.new("Street Life")
    material.use_nodes = True
    tree = material.node_tree
    shader = tree.nodes.get("Principled BSDF")
    shader.inputs["Roughness"].default_value = .82
    image = tree.nodes.new("ShaderNodeTexImage")
    image.location = (-520, 150)
    image.image = atlas
    alpha = tree.nodes.new("ShaderNodeMath")
    alpha.location = (-200, -250)
    alpha.operation = "GREATER_THAN"
    alpha.inputs[1].default_value = .42
    tree.links.new(image.outputs["Color"], shader.inputs["Base Color"])
    tree.links.new(image.outputs["Alpha"], alpha.inputs[0])
    tree.links.new(alpha.outputs[0], shader.inputs["Alpha"])

    return material


def blender_points(xyz):
    return np.column_stack([xyz[:, 0], -xyz[:, 2], xyz[:, 1]])


def select(target):
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    bpy.context.view_layer.objects.active = target


def create_part(data, label, material):
    mesh = bpy.data.meshes.new(label)
    xyz = blender_points(data[label + "_xyz"])
    faces = data[label + "_faces"]
    texture = data[label + "_uv"]
    mesh.from_pydata(xyz.tolist(), [], faces.tolist())
    mesh.update()
    mesh.shade_smooth()
    uv = mesh.uv_layers.new(name="Atlas")
    uv.data.foreach_set("uv", texture.ravel())
    mesh.materials.append(material)
    body = bpy.data.objects.new(label, mesh)
    bpy.context.collection.objects.link(body)
    weights = data[label + "_weights"]

    for column, name in enumerate(JOINTS):
        group = body.vertex_groups.new(name=name)
        blend = weights[:, column]
        indices = np.flatnonzero(blend > .0005)

        for index in indices.tolist():
            group.add([index], float(blend[index]), "REPLACE")

    return body


def simplify(body, limit):
    select(body)
    triangles = len(body.data.polygons) * 2

    if triangles > limit:
        decimate = body.modifiers.new("Silhouette", "DECIMATE")
        decimate.ratio = limit / triangles
        decimate.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=decimate.name)

    body.data.shade_smooth()


def assemble(parts, name):
    target = parts[0]

    select(target)

    for part in parts:
        part.select_set(True)

    bpy.ops.object.join()
    target.name = name
    target.data.name = name

    return target


def models(data, slot, material):
    near = []
    far = []

    for label, (close, distant) in TRIANGLES.items():
        body = create_part(data, label, material)
        low = body.copy()
        low.data = body.data.copy()
        bpy.context.collection.objects.link(low)

        simplify(low, distant)
        simplify(body, close)
        near.append(body)
        far.append(low)

    return assemble(near, f"Commuter {slot:02}"), assemble(far, f"Distance {slot:02}")


def rig_models(slot, anchor, near, far):
    armature = bpy.data.armatures.new(f"Rig {slot:02}")
    rig = bpy.data.objects.new(armature.name, armature)
    bpy.context.collection.objects.link(rig)
    rig.location = ((slot % 6 - 2.5) * .91, slot // 6 * 2.35, 0)

    select(rig)
    bpy.ops.object.mode_set(mode="EDIT")
    markers = [Vector(point) for point in blender_points(anchor)]
    endings = {
        3: (0, 0, .17),
        6: (0, -.16, -.04),
        9: (.04, -.088, -.113),
        12: (0, -.16, -.04),
        15: (-.04, -.088, -.113),
    }

    for i, name in enumerate(JOINTS):
        bone = armature.edit_bones.new(name)
        bone.head = markers[i]
        bone.tail = markers[i] + Vector(endings[i]) if i in endings else markers[i + 1]

        if PARENT[i] >= 0:
            bone.parent = armature.edit_bones[JOINTS[PARENT[i]]]

    bpy.ops.object.mode_set(mode="OBJECT")

    for model in (near, far):
        model.parent = rig
        model.modifiers.new("Walking", "ARMATURE").object = rig

    far.hide_render = True
    far.hide_set(True)
    rig.show_in_front = True
    rig.hide_set(True)
    standing(rig, markers, slot)

    return rig


def standing(rig, markers, slot):
    desired = [point.copy() for point in markers]
    rotations = [Matrix.Identity(3) for _ in markers]

    for index in (4, 10):
        side = 1 if index == 4 else -1
        stride = side * (.07 if slot % 3 == 1 else -.03)

        for i, target in (
            (index, (.008 * side, -.035 + stride, -.39)),
            (index + 1, (.006 * side, .041 + stride, -.39)),
            (index + 3, (.058 * side, .04 - stride, -.25)),
            (index + 4, (.018 * side, -.085 - stride, -.267)),
        ):
            direction = Vector(target).normalized()
            original = markers[i + 1] - markers[i]
            rotations[i] = original.rotation_difference(direction).to_matrix()
            desired[i + 1] = desired[i] + direction * original.length

        rotations[index + 5] = rotations[index + 4]

    transforms = []

    for i, name in enumerate(JOINTS):
        bone = rig.pose.bones[name]
        bind = bone.bone.matrix_local
        goal = rotations[i].to_4x4() @ bind
        goal.translation = desired[i]
        parent = PARENT[i]
        local = goal

        if parent >= 0:
            local = bone.parent.bone.matrix_local @ transforms[parent].inverted() @ goal

        bone.matrix_basis = bind.inverted() @ local
        transforms.append(goal)


def influence(vertex):
    largest = sorted(vertex.groups, key=lambda g: -g.weight)[:4]
    total = sum(group.weight for group in largest)
    indices = [group.group for group in largest]
    values = [round(255 * group.weight / total) for group in largest]
    values[0] += 255 - sum(values)

    return indices + [0] * (4 - len(indices)), values + [0] * (4 - len(values))


def write_mesh(stream, model):
    mesh = model.data
    mesh.calc_loop_triangles()
    loops = mesh.loops
    vertices = mesh.vertices
    atlas = mesh.uv_layers.active.data
    indices = {}
    order = []
    points = bytearray()

    for face in mesh.loop_triangles:
        for item in face.loops:
            index = loops[item].vertex_index
            u, v = (max(0, min(65535, round(x * 65535))) for x in atlas[item].uv)
            key = (index, u, v)

            if key not in indices:
                vertex = vertices[index]
                x, y, z = vertex.co
                normal = vertex.normal

                if normal.length_squared < .1:
                    normal = face.normal

                if normal.length_squared < .1:
                    normal = Vector((0, 0, 1))

                nx, ny, nz = normal.normalized()
                bones, weights = influence(vertex)

                # Reflect MakeHuman X for Unity's left-handed, +Z-forward frame.
                coords = [round(value * 12000) for value in (-x, z, -y)]
                direction = [round(value * 32767) for value in (-nx, nz, -ny)]
                indices[key] = len(indices)
                points.extend(struct.pack(
                    "<6h2H8B", *coords, *direction, u, v, *bones, *weights,
                ))

            order.append(indices[key])

    stream.write(struct.pack("<2i", len(indices), len(order) // 3))
    stream.write(points)
    stream.write(np.asarray(order, dtype="<u2").tobytes())

    return len(order) // 3

def studio():
    scene = bpy.context.scene
    scene.world.color = (.42, .46, .54)
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4 if "--quick" in sys.argv else 20
    scene.cycles.use_denoising = True
    scene.cycles.transparent_max_bounces = 18
    scene.render.resolution_x = 1810
    scene.render.resolution_y = 710
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "JPEG"
    scene.render.image_settings.quality = 96

    bpy.ops.mesh.primitive_plane_add(size=200, location=(0, 0, -.027))
    stage = bpy.context.object
    mat = bpy.data.materials.new("Floor")
    mat.diffuse_color = (.22, .23, .25, 1)
    stage.data.materials.append(mat)

    for x, y, z, size, power in ((-2, -3, 6, 5, 540), (4, 0, 4, 3.2, 320), (-3, 4, 4, 3, 200)):
        bpy.ops.object.light_add(type="AREA", location=(x, y, z))
        lamp = bpy.context.object
        lamp.data.energy = power
        lamp.data.size = size
        lamp.rotation_euler = (Vector((0, 1, 1)) - lamp.location).to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.camera_add(location=(0, -10, 1.08))
    scene.camera = bpy.context.object
    scene.camera.data.type = "ORTHO"
    scene.camera.data.ortho_scale = 5.49
    scene.camera.rotation_euler = (Vector((0, 0, .921)) - scene.camera.location).to_track_quat("-Z", "Y").to_euler()

    return scene


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.world = bpy.data.worlds.new("Studio")
    material = fabric()
    actors = []
    partial = "--quick" in sys.argv
    count = 6 if partial else 12
    destination = INPUT / "Draft.bytes" if partial else OUTPUT

    with destination.open("wb") as stream:
        stream.write(struct.pack("<4s3i", b"SFP1", count, len(JOINTS), 2))

        for slot in range(count):
            with np.load(INPUT / f"{slot:02}.npz") as data:
                close, far = models(data, slot, material)
                anchor = data["anchors"]
                joints = (anchor * np.array([-1, 1, 1])).astype("<f4")
                stream.write(joints.tobytes())
                budgets = [write_mesh(stream, body) for body in (close, far)]
                actors.append(rig_models(slot, anchor, close, far))
                print(f"Passenger {slot:02} | triangles {budgets}", flush=True)

    scene = studio()
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.outliner.orphans_purge(do_recursive=True)

    if not partial:
        MASTER.parent.mkdir(parents=True, exist_ok=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=str(MASTER), compress=True)

    if "--render" in sys.argv:
        for row in range(count // 6):
            for index, rig in enumerate(actors):
                rig.location.y = 0 if index // 6 == row else 5
                rig.rotation_euler.z = -.48 if index % 2 == 1 else .33

                for body in rig.children:
                    body.hide_render = body.name.startswith("Distance") or index // 6 != row

            scene.render.filepath = str(INPUT / f"Commuters{row}.jpg")
            bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    build()
