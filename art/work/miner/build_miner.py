"""Build the Hegemony miner: armored ore harvester + idle/move/fire.

Run: blender --background --factory-startup --python-exit-code 1 --python build_miner.py
Outputs (next to this file): miner.blend, miner.glb

Fully procedural, original design: heavy six-wheel armored hauler (countable:
3 wheels per side) with a front excavation drum ringed with teeth, a conveyor
arch feeding a rear ore bin heaped with glowing ore chunks, and a bristled
armoured cab. No weapon: 'fire' is the harvest pulse (drum lunge + bin rattle).
Follows the glaive rig pattern (hull skinned mesh); no Turret/Barrel — the
role has neither (ModelRegistry capsule fallback is not used; skin is present).

Coordinate contract:
  - Blender Z-up, origin at ground (z=0 at wheel bottoms). Parts authored
    facing -Y, rest pose flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, y=0 base.
  - 'team_accent' material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~6.0 m long, ~2.6 m wide, ~3.0 m high.
  - Actions: idle / move / fire at 24 fps (fire is a 12-frame one-shot).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Miner")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


def pbr(name, color, metallic=0.0, rough=0.75, emit=None, emit_strength=0.0):
    mat = bpy.data.materials.new(name)
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = rough
    if emit is not None:
        bsdf.inputs["Emission Color"].default_value = (*emit, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit_strength
    return mat


mat_hull = pbr("hegemony_hull", (0.52, 0.44, 0.34), metallic=0.4, rough=0.6)
mat_plate = pbr("hegemony_plate", (0.55, 0.46, 0.36), metallic=0.55, rough=0.45)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_rubber = pbr("rubber_tire", (0.03, 0.03, 0.032), metallic=0.0, rough=0.9)
mat_drum = pbr("drum_steel", (0.12, 0.11, 0.11), metallic=0.7, rough=0.35)
mat_ore = pbr("ore_chunk", (0.35, 0.26, 0.12), metallic=0.3, rough=0.5,
              emit=(1.0, 0.62, 0.18), emit_strength=0.9)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0.5), (0, -1.8, 0.5), None, 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("miner_arm")
rig = bpy.data.objects.new("Armature", arm_data)
link(rig)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.mode_set(mode='EDIT')
for name, head, tail, parent, roll in BONES:
    b = arm_data.edit_bones.new(name)
    b.head, b.tail = Vector(head), Vector(tail)
    b.roll = math.radians(roll)
    if parent:
        b.parent = arm_data.edit_bones[parent]
bpy.ops.object.mode_set(mode='OBJECT')

# (bone, material, primitive, args, world_centre, tag)
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) | 'ico'(r)
PARTS = [
    # six wheels (countable: 3 per side)
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (1.05, -1.55, 0.55), None),
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (-1.05, -1.55, 0.55), None),
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (1.05, 0.55, 0.55), None),
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (-1.05, 0.55, 0.55), None),
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (1.05, 1.85, 0.55), None),
    ("hull", mat_rubber, "cyl", (0.55, 0.34, 14, 0, 90, 0), (-1.05, 1.85, 0.55), None),
    ("hull", mat_plate, "cyl", (0.24, 0.36, 10, 0, 90, 0), (1.05, -1.55, 0.55), None),
    ("hull", mat_plate, "cyl", (0.24, 0.36, 10, 0, 90, 0), (-1.05, -1.55, 0.55), None),
    # chassis + main body
    ("hull", mat_dark, "box", (2.10, 4.60, 0.30), (0, 0.30, 0.78), None),
    ("hull", mat_hull, "box", (2.30, 4.20, 0.70), (0, 0.50, 1.28), "bevel03"),
    # armoured cab (front, raised) with dark glass slit + grille accent
    ("hull", mat_plate, "box", (1.90, 1.10, 0.90), (0, -1.55, 1.98), "bevel03"),
    ("hull", mat_dark, "box", (1.50, 0.08, 0.30), (0, -2.12, 2.10), None),
    ("hull", mat_dark, "box", (0.10, 0.90, 0.70), (0.95, -1.60, 1.98), None),   # cab bristle L
    ("hull", mat_dark, "box", (0.10, 0.90, 0.70), (-0.95, -1.60, 1.98), None),  # cab bristle R
    ("hull", mat_accent, "box", (1.40, 0.10, 0.18), (0, -2.16, 1.62), None),
    # exhaust stacks behind cab
    ("hull", mat_dark, "cyl", (0.09, 0.70, 8), (0.75, -0.90, 2.05), None),
    ("hull", mat_dark, "cyl", (0.09, 0.70, 8), (-0.75, -0.90, 2.05), None),
    # rear ore bin + glowing heap (countable cue: bin + 3 ore chunks)
    ("hull", mat_hull, "box", (2.20, 1.70, 0.90), (0, 1.85, 2.02), None),
    ("hull", mat_plate, "box", (2.28, 0.12, 1.00), (0, 2.72, 2.05), None),
    ("hull", mat_plate, "box", (0.12, 1.70, 1.00), (1.12, 1.85, 2.05), None),
    ("hull", mat_plate, "box", (0.12, 1.70, 1.00), (-1.12, 1.85, 2.05), None),
    ("hull", mat_ore, "ico", (0.26,), (0.45, 1.70, 2.55), "ore"),
    ("hull", mat_ore, "ico", (0.22,), (-0.35, 2.00, 2.52), "ore"),
    ("hull", mat_ore, "ico", (0.18,), (0.05, 1.45, 2.50), "ore"),
    # conveyor arch from drum to bin
    ("hull", mat_plate, "box", (0.50, 1.90, 0.16), (0, -0.35, 2.42), "conv"),
    # front excavation drum with teeth (countable: 4 teeth rows visible)
    ("hull", mat_drum, "cyl", (0.62, 2.00, 14, 0, 90, 0), (0, -2.45, 0.78), None),
    ("hull", mat_drum, "box", (2.05, 0.16, 0.16), (0, -2.45, 1.38), "tooth"),
    ("hull", mat_drum, "box", (2.05, 0.16, 0.16), (0, -2.98, 0.78), "tooth"),
    ("hull", mat_drum, "box", (2.05, 0.16, 0.16), (0, -2.45, 0.18), "tooth"),
    ("hull", mat_drum, "box", (2.05, 0.16, 0.16), (0, -1.92, 0.78), "tooth"),
    ("hull", mat_accent, "box", (0.30, 0.30, 0.10), (0, -2.45, 1.44), None),
]

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag and tag.startswith("bevel"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel04": 0.04}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        elif tag == "conv":
            o.rotation_euler = (math.radians(-25), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "tooth":
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = 0.05
            bev.segments = 1
            bpy.ops.object.modifier_apply(modifier=bev.name)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "ore":
            o.scale = (1.0, 0.8, 0.7)
            o.rotation_euler = (0.4, 0.3, 0.8)
            bpy.ops.object.transform_apply(scale=True, rotation=True)
    assert o is not None, primitive
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

objs = [o for _, o in created]
bpy.ops.object.select_all(action='DESELECT')
for o in objs:
    o.select_set(True)
bpy.context.view_layer.objects.active = objs[0]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = mesh_obj.data.name = "Miner"

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

scene = bpy.context.scene
scene.render.fps = 24
rig.animation_data_create()
R = math.radians


def bake(name, duration_frames, pose_fn):
    act = bpy.data.actions.new(name)
    rig.animation_data.action = act
    pose = rig.pose.bones
    for f in range(1, duration_frames + 2):  # extra frame == frame 1 (seamless loop)
        t = ((f - 1) % duration_frames) / duration_frames
        for b in pose:
            b.location = (0, 0, 0)
            b.rotation_mode = 'XYZ'
            b.rotation_euler = (0, 0, 0)
        pose_fn(pose, t)
        for b in pose:
            b.keyframe_insert("location", frame=f)
            b.keyframe_insert("rotation_euler", frame=f)
    act.use_fake_user = True
    return act


def pose_idle(p, t):
    s = math.sin(t * 2 * math.pi * 3)
    p["hull"].location = (0, 0, 0.008 * s)
    p["hull"].rotation_euler = (R(0.5 * s), 0, R(0.4 * math.sin(t * 2 * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc * 2)
    p["hull"].location = (0, 0, 0.025 * abs(s) - 0.012)
    p["hull"].rotation_euler = (R(1.8 * math.sin(cyc + 0.6)), R(1.0 * s), 0)


def pose_fire(p, t):
    # harvest pulse: drum lunge forward-down, bin shudders with the load
    lunge = math.sin(min(1.0, t / 0.40) * math.pi * 0.5) if t < 0.40 else max(0.0, 1.0 - (t - 0.40) / 0.60)
    shudder = math.sin(t * 2 * math.pi * 6) * lunge
    p["hull"].location = (0, -0.05 * lunge, 0.01 * shudder)
    p["hull"].rotation_euler = (R(-2.5 * lunge + 0.8 * shudder), R(0.6 * shudder), 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "miner.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "miner.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "miner.blend"), "+ miner.glb")
