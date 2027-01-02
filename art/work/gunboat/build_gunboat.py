"""Build the Hegemony gunboat: naval patrol hull, bridge, bow turret + clips.

Run: blender --background --python build_gunboat.py
Outputs (next to this file): gunboat.blend, gunboat.glb

Fully procedural, original design: ~14 m steel patrol hull with a low bridge,
a bow turret on a Barrel bone, and an aft depth-charge deck. Bones: root, hull,
bridge, turret, barrel.

Coordinate contract:
  - Blender Z-up, origin at the waterline. Parts are authored facing -Y, then
    rotated 180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, waterline at y=0.
  - Single skinned mesh 'Gunboat'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle (sway) / move (planing trim) / fire (8-frame one-shot recoil) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Gunboat")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


# ---------------------------------------------------------------- materials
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


mat_hull = pbr("hegemony_hull", (0.48, 0.43, 0.36), metallic=0.45, rough=0.55)
mat_hull2 = pbr("hull_underwater", (0.16, 0.12, 0.12), metallic=0.3, rough=0.7)
mat_deck = pbr("deck_steel", (0.44, 0.44, 0.46), metallic=0.4, rough=0.6)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_turret = pbr("turret_steel", (0.56, 0.44, 0.30), metallic=0.55, rough=0.45)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)
mat_glass = pbr("bridge_glass", (0.05, 0.07, 0.07), metallic=0.1, rough=0.15,
                emit=(0.5, 0.8, 0.9), emit_strength=1.2)

# ---------------------------------------------------------------- skeleton
BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0), (0, 0, 1), "root", 0),
    ("bridge", (0, 1.6, 1.5), (0, 1.6, 3.4), "hull", 0),
    ("turret", (0, -3.5, 1.2), (0, -3.5, 2.4), "hull", 0),
    ("barrel", (0, -3.6, 1.95), (0, -5.6, 1.95), "turret", 0),
]

arm_data = bpy.data.armatures.new("gunboat_arm")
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

# ---------------------------------------------------------------- parts
# (bone, material, primitive, args, world_centre, tag)
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts) | 'cylx'(r, length, verts: axis along -Y)
PARTS = [
    # hull: main strake + submerged body + bow taper
    ("hull", mat_hull, "box", (3.4, 12.0, 1.5), (0, 0.4, 0.35), "bevel10"),
    ("hull", mat_hull2, "box", (3.0, 10.5, 1.3), (0, 0.4, -0.85), "bevel10"),
    ("hull", mat_hull, "box", (2.4, 2.6, 1.3), (0, -6.6, 0.35), "bow"),
    ("hull", mat_hull2, "box", (2.0, 2.2, 1.0), (0, -6.5, -0.75), "bow_taper"),
    ("hull", mat_deck, "box", (3.0, 11.0, 0.18), (0, 0.4, 1.15), None),
    ("hull", mat_accent, "box", (3.45, 9.0, 0.16), (0, 0.4, 0.62), None),
    ("hull", mat_dark, "box", (0.25, 1.6, 0.9), (0, 6.3, 0.5), None),
    # aft deck stores + funnel
    ("hull", mat_dark, "box", (2.4, 1.6, 0.6), (0, 4.6, 1.5), "bevel025"),
    ("hull", mat_dark, "cyl", (0.35, 1.2, 10), (0.9, 2.6, 1.9), None),
    # bridge block
    ("bridge", mat_hull, "box", (2.4, 2.6, 1.9), (0, 1.6, 2.4), "bevel03"),
    ("bridge", mat_glass, "box", (2.0, 0.06, 0.5), (0, 0.32, 3.0), None),
    ("bridge", mat_dark, "cyl", (0.08, 1.6, 8), (0, 2.2, 4.1), None),
    ("bridge", mat_accent, "box", (0.5, 0.5, 0.12), (0, 1.6, 3.36), None),
    # bow turret + barrel
    ("turret", mat_turret, "cyl", (1.05, 0.9, 12), (0, -3.5, 1.6), None),
    ("turret", mat_turret, "box", (0.7, 0.9, 0.5), (0, -3.7, 2.15), "bevel025"),
    ("turret", mat_accent, "cyl", (1.08, 0.12, 12), (0, -3.5, 1.28), None),
    ("barrel", mat_dark, "cylx", (0.15, 2.4, 10), (0, -4.7, 1.95), None),
    ("barrel", mat_dark, "cylx", (0.22, 0.4, 10), (0, -3.8, 1.95), None),
]

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag in ("bevel025", "bevel03", "bevel10"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel10": 0.1}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        if tag == "bow":
            o.rotation_euler = (0, math.radians(6), 0)
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "bow_taper":
            o.scale = (1.0, 1.0, 1.0)
            # taper the front end: move -Y face toward centreline
            for v in o.data.vertices:
                if v.co.y < 0:
                    v.co.x *= 0.35
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "cylx":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        o.rotation_euler = (math.radians(90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    assert o is not None, primitive
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# ---------------------------------------------------------------- join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "Gunboat"
mesh_obj.data.name = "Gunboat"

# Rotate rest pose 180 deg about Z so Blender +Y is forward -> glTF -Z (Godot forward).
bpy.ops.object.select_all(action='DESELECT')
rig.rotation_euler = (0, 0, math.pi)
mesh_obj.rotation_euler = (0, 0, math.pi)
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.transform_apply(rotation=True)

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

# ---------------------------------------------------------------- actions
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
    cyc = t * 2 * math.pi
    p["hull"].rotation_euler = (R(0.8 * math.sin(cyc)), R(1.2 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.06 * math.sin(cyc + 0.4))
    p["turret"].rotation_euler = (0, R(12 * math.sin(cyc * 0.5)), 0)  # local Y = vertical spin


def pose_move(p, t):
    cyc = t * 2 * math.pi * 3  # faster chop
    p["hull"].rotation_euler = (R(-2.5 + 0.6 * math.sin(cyc)), R(0.9 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.10 * math.sin(cyc) + 0.05)
    p["turret"].rotation_euler = (0, R(3 * math.sin(cyc * 0.5)), 0)


def pose_fire(p, t):
    kick = t / 0.12 if t < 0.12 else max(0.0, 1.0 - (t - 0.12) / 0.45)
    p["barrel"].rotation_euler = (R(8 * kick), 0, 0)  # muzzle rise on recoil
    p["turret"].rotation_euler = (0, R(2 * math.sin(t * 2 * math.pi)), 0)
    p["hull"].rotation_euler = (R(1.2 * kick), 0, 0)
    p["hull"].location = (0, 0, -0.04 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 8, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "gunboat.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "gunboat.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "gunboat.blend"), "+ gunboat.glb")
