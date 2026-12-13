"""Build the Hegemony incendiary: flamer infantry + armature + idle/move/fire.

Run: blender --background --factory-startup --python-exit-code 1 --python build_incendiary.py
Outputs (next to this file): incendiary.blend, incendiary.glb

Fully procedural, original design: heavy flametrooper with a large backpack
fuel tank (countable: 1 tank), ribbed chest guard, wide-brim helmet with dark
visor, and a shoulder-braced flamer nozzle with a pilot-flame tip. Follows the
conscript rig pattern (16 joints); the rifle bone is replaced by 'nozzle'.

Coordinate contract:
  - Blender Z-up, origin at feet. Parts authored facing -Y, rest pose rotated
    180 deg about Z to face +Y before binding.
  - glTF export +Y up: Godot forward = -Z, feet at y=0.
  - Single skinned mesh 'Incendiary'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle / move (looping) and fire (12-frame one-shot) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Incendiary")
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


mat_suit = pbr("flamer_suit", (0.50, 0.42, 0.32), metallic=0.15, rough=0.85)
mat_plate = pbr("hegemony_plate", (0.55, 0.46, 0.36), metallic=0.55, rough=0.45)
mat_leather = pbr("boots_leather", (0.06, 0.05, 0.045), metallic=0.0, rough=0.9)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_gun = pbr("flamer_gun", (0.06, 0.055, 0.06), metallic=0.5, rough=0.45)
mat_flame = pbr("pilot_flame", (0.95, 0.35, 0.06), metallic=0.0, rough=0.3,
                emit=(1.0, 0.4, 0.05), emit_strength=3.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

SHOULDER_L = Vector((0.26, 0.010, 1.28))
SHOULDER_R = Vector((-0.26, 0.010, 1.28))
ELBOW_L = SHOULDER_L + Vector((0.03, -0.04, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.03, -0.04, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.10, -0.16))
HAND_R = ELBOW_R + Vector((-0.01, -0.10, -0.16))
NOZZLE_ANCHOR = (HAND_L + HAND_R) / 2 + Vector((0.02, -0.04, -0.02))

BONES = [
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("hips", (0, 0, 0.95), (0, 0, 1.12), "root", 0),
    ("chest", (0, 0, 1.22), (0, 0, 1.60), "hips", 0),
    ("neck", (0, 0.010, 1.60), (0, 0.010, 1.70), "chest", 0),
    ("head", (0, 0.008, 1.70), (0, 0.008, 1.93), "chest", 0),
    ("arm_l", SHOULDER_L, ELBOW_L, "chest", -90),
    ("arm_r", SHOULDER_R, ELBOW_R, "chest", -90),
    ("fore_l", ELBOW_L, HAND_L, "arm_l", -90),
    ("fore_r", ELBOW_R, HAND_R, "arm_r", -90),
    ("thigh_l", (0.13, 0, 0.94), (0.13, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.13, 0, 0.94), (-0.13, 0, 0.58), "hips", -90),
    ("shin_l", (0.13, 0, 0.56), (0.13, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.13, 0, 0.56), (-0.13, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.13, -0.02, 0.19), (0.13, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.13, -0.02, 0.19), (-0.13, -0.16, 0.02), "shin_r", -90),
    ("nozzle", NOZZLE_ANCHOR + Vector((0, -0.16, 0)), NOZZLE_ANCHOR + Vector((0, 0.24, 0.02)), "fore_r", 0),
]

arm_data = bpy.data.armatures.new("incendiary_arm")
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
PARTS = [
    ("thigh_l", mat_suit, "box", (0.17, 0.19, 0.36), (0.13, 0, 0.77), None),
    ("thigh_r", mat_suit, "box", (0.17, 0.19, 0.36), (-0.13, 0, 0.77), None),
    ("shin_l", mat_leather, "box", (0.15, 0.17, 0.44), (0.13, 0, 0.39), None),
    ("shin_r", mat_leather, "box", (0.15, 0.17, 0.44), (-0.13, 0, 0.39), None),
    ("foot_l", mat_leather, "box", (0.16, 0.28, 0.10), (0.13, -0.045, 0.05), None),
    ("foot_r", mat_leather, "box", (0.16, 0.28, 0.10), (-0.13, -0.045, 0.05), None),
    ("foot_l", mat_plate, "box", (0.165, 0.10, 0.13), (0.13, -0.12, 0.115), None),
    ("foot_r", mat_plate, "box", (0.165, 0.10, 0.13), (-0.13, -0.12, 0.115), None),
    # hips + ribbed chest guard
    ("hips", mat_suit, "box", (0.38, 0.28, 0.18), (0, 0.010, 1.02), "bevel025"),
    ("hips", mat_accent, "box", (0.39, 0.29, 0.035), (0, 0.010, 0.915), None),
    ("chest", mat_plate, "box", (0.46, 0.32, 0.36), (0, 0.0, 1.40), "bevel04"),
    ("chest", mat_dark, "box", (0.40, 0.05, 0.06), (0, -0.19, 1.50), None),
    ("chest", mat_dark, "box", (0.40, 0.05, 0.06), (0, -0.19, 1.40), None),
    ("chest", mat_dark, "box", (0.40, 0.05, 0.06), (0, -0.19, 1.30), None),
    ("chest", mat_accent, "box", (0.14, 0.05, 0.22), (-0.14, -0.195, 1.42), None),
    # single large fuel tank (countable cue: 1 tank) + hose to the nozzle
    ("chest", mat_dark, "cyl", (0.16, 0.50, 12), (0, 0.26, 1.36), "tank"),
    ("chest", mat_gun, "cyl", (0.05, 0.10, 8), (0, 0.26, 1.64), None),
    ("chest", mat_gun, "box", (0.04, 0.22, 0.04), (0.14, 0.14, 1.52), "hose"),
    # shoulders + arms
    ("arm_l", mat_plate, "box", (0.20, 0.21, 0.15), SHOULDER_L + Vector((0.02, 0, -0.03)), "bevel03"),
    ("arm_r", mat_plate, "box", (0.20, 0.21, 0.15), SHOULDER_R + Vector((-0.02, 0, -0.03)), "bevel03"),
    ("arm_l", mat_suit, "box", (0.15, 0.12, 0.30), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_suit, "box", (0.15, 0.12, 0.30), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_plate, "box", (0.11, 0.24, 0.14), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_plate, "box", (0.11, 0.24, 0.14), (ELBOW_R + HAND_R) / 2, None),
    # wide-brim helmet, dark visor
    ("neck", mat_leather, "cyl", (0.07, 0.09, 12), (0, 0.010, 1.65), None),
    ("head", mat_suit, "ico", (0.115,), (0, 0.008, 1.78), None),
    ("head", mat_plate, "ico", (0.13,), (0, 0.006, 1.81), "helm"),
    ("head", mat_plate, "cyl", (0.23, 0.035, 16), (0, 0.006, 1.795), None),
    ("head", mat_dark, "box", (0.18, 0.05, 0.07), (0, -0.108, 1.76), "visor"),
    ("head", mat_accent, "box", (0.03, 0.22, 0.04), (0, 0.006, 1.935), None),
    # flamer nozzle (countable cue: 1 nozzle) with pilot-flame tip
    ("nozzle", mat_gun, "box", (0.06, 0.44, 0.09), NOZZLE_ANCHOR, "rifle"),
    ("nozzle", mat_gun, "box", (0.05, 0.10, 0.14), NOZZLE_ANCHOR + Vector((0, 0.12, -0.11)), "rifle"),
    ("nozzle", mat_gun, "cyl", (0.035, 0.22, 10), NOZZLE_ANCHOR + Vector((0, -0.31, 0.01)), "rifle_x"),
    ("nozzle", mat_flame, "cyl", (0.045, 0.05, 10), NOZZLE_ANCHOR + Vector((0, -0.44, 0.01)), "rifle_x"),
]

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag in ("bevel025", "bevel04", "bevel03"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel04": 0.04, "bevel03": 0.03}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        elif tag == "hose":
            o.rotation_euler = (math.radians(35), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "rifle_x":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "tank":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
        if tag == "helm":
            o.scale = (1.0, 1.04, 0.92)
            bpy.ops.object.transform_apply(scale=True)
    assert o is not None, primitive
    if tag == "visor":
        o.rotation_euler = (math.radians(-8), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "Incendiary"
mesh_obj.data.name = "Incendiary"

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
    breathe = math.sin(t * 2 * math.pi)
    p["chest"].rotation_euler = (R(1.2 * breathe), 0, R(0.8 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(1.5 * math.sin(t * 2 * math.pi + 0.7)), 0, R(2.0 * math.sin(t * math.pi)))
    p["arm_l"].rotation_euler = (R(-6), 0, R(-6 + 1.2 * breathe))
    p["arm_r"].rotation_euler = (R(-6), 0, R(6 - 1.2 * breathe))
    p["fore_l"].rotation_euler = (R(-16), 0, 0)
    p["fore_r"].rotation_euler = (R(-16), 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.024 * abs(math.sin(cyc)) - 0.012)
    p["hips"].rotation_euler = (0, 0, R(-4 * swing))
    p["chest"].rotation_euler = (R(-6), 0, R(4 * swing))
    p["head"].rotation_euler = (R(6), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(28 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-28 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -38 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 38 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (R(-14), R(-10 * swing), R(-8))
    p["arm_r"].rotation_euler = (R(-14), R(10 * swing), R(8))
    p["fore_l"].rotation_euler = (R(-26), 0, 0)
    p["fore_r"].rotation_euler = (R(-26), 0, 0)


def pose_fire(p, t):
    # raise the nozzle and lean into the stream; flame itself is runtime VFX
    up = math.sin(min(1.0, t / 0.35) * math.pi * 0.5) if t < 0.35 else 1.0
    fade = 1.0 if t < 0.7 else max(0.0, 1.0 - (t - 0.7) / 0.3)
    k = up * fade
    p["arm_l"].rotation_euler = (R(-45 - 25 * k), 0, R(-14))
    p["fore_l"].rotation_euler = (R(-20), 0, 0)
    p["arm_r"].rotation_euler = (R(-40 - 25 * k), 0, R(16))
    p["fore_r"].rotation_euler = (R(-24), 0, 0)
    p["chest"].rotation_euler = (R(-6 * k), 0, 0)
    p["head"].rotation_euler = (R(-4 * k), 0, 0)
    p["hips"].location = (0, 0, 0.01 * k)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "incendiary.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "incendiary.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "incendiary.blend"), "+ incendiary.glb")
