"""Build the Hegemony sharpshooter-team: sniper + spotter + idle/move/fire.

Run: blender --background --factory-startup --python-exit-code 1 --python build_sharpshooter-team.py
Outputs (next to this file): sharpshooter-team.blend, sharpshooter-team.glb

Fully procedural, original design: a two-man anti-materiel team in one asset.
The sniper (front) carries a long heavy rifle with a folded bipod; the spotter
(back-right) stands with binoculars raised. The spotter is authored as rigid
geometry weighted to the shooter's hips/chest bones — at RTS zoom the pair
reads as one dug-in team; the shooter animates, the spotter rides the body.
Follows the conscript rig pattern (16 joints). Must-deploy-to-fire reads in the
fire pose: the body drops, the rifle shouldors and kicks.

Coordinate contract:
  - Blender Z-up, origin at feet. Parts authored facing -Y, rest pose rotated
    180 deg about Z to face +Y before binding.
  - glTF export +Y up: Godot forward = -Z, feet at y=0.
  - Single skinned mesh 'SharpshooterTeam'; one vertex group per bone.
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

COLLECTION = bpy.data.collections.new("SharpshooterTeam")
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


mat_gear = pbr("sharpshooter_gear", (0.50, 0.43, 0.33), metallic=0.15, rough=0.85)
mat_plate = pbr("hegemony_plate", (0.55, 0.46, 0.36), metallic=0.55, rough=0.45)
mat_leather = pbr("boots_leather", (0.06, 0.05, 0.045), metallic=0.0, rough=0.9)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_gun = pbr("anti_materiel_rifle", (0.05, 0.05, 0.055), metallic=0.5, rough=0.45)
mat_lens = pbr("spotter_lens", (0.1, 0.12, 0.16), metallic=0.3, rough=0.2,
               emit=(0.35, 0.55, 0.75), emit_strength=0.8)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

SHOULDER_L = Vector((0.25, 0.010, 1.28))
SHOULDER_R = Vector((-0.25, 0.010, 1.28))
ELBOW_L = SHOULDER_L + Vector((0.03, -0.04, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.03, -0.04, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.10, -0.16))
HAND_R = ELBOW_R + Vector((-0.01, -0.10, -0.16))
RIFLE_ANCHOR = (HAND_L + HAND_R) / 2 + Vector((0.02, -0.02, -0.03))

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
    ("thigh_l", (0.12, 0, 0.94), (0.12, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.12, 0, 0.94), (-0.12, 0, 0.58), "hips", -90),
    ("shin_l", (0.12, 0, 0.56), (0.12, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.12, 0, 0.56), (-0.12, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.12, -0.02, 0.19), (0.12, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.12, -0.02, 0.19), (-0.12, -0.16, 0.02), "shin_r", -90),
    ("rifle", RIFLE_ANCHOR + Vector((0, -0.16, 0)), RIFLE_ANCHOR + Vector((0, 0.24, 0.02)), "fore_r", 0),
]

arm_data = bpy.data.armatures.new("sharpshooter_arm")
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

# Spotter offset: back-right of the shooter (authored -Y facing, +Y is back).
SP = Vector((0.34, 0.42, 0))

# (bone, material, primitive, args, world_centre, tag)
PARTS = [
    # ---- sniper (animated rig)
    ("thigh_l", mat_gear, "box", (0.15, 0.17, 0.36), (0.12, 0, 0.77), None),
    ("thigh_r", mat_gear, "box", (0.15, 0.17, 0.36), (-0.12, 0, 0.77), None),
    ("shin_l", mat_leather, "box", (0.13, 0.15, 0.44), (0.12, 0, 0.39), None),
    ("shin_r", mat_leather, "box", (0.13, 0.15, 0.44), (-0.12, 0, 0.39), None),
    ("foot_l", mat_leather, "box", (0.14, 0.26, 0.10), (0.12, -0.045, 0.05), None),
    ("foot_r", mat_leather, "box", (0.14, 0.26, 0.10), (-0.12, -0.045, 0.05), None),
    ("hips", mat_gear, "box", (0.34, 0.24, 0.16), (0, 0.010, 1.02), "bevel025"),
    ("hips", mat_gear, "box", (0.40, 0.28, 0.22), (0, 0.010, 0.86), "bevel03"),
    ("hips", mat_accent, "box", (0.41, 0.29, 0.035), (0, 0.010, 0.755), None),
    ("chest", mat_plate, "box", (0.40, 0.27, 0.32), (0, 0.0, 1.40), "bevel04"),
    ("chest", mat_accent, "box", (0.34, 0.06, 0.20), (0, -0.155, 1.42), None),
    ("chest", mat_gear, "box", (0.18, 0.14, 0.24), (0, 0.19, 1.42), "bevel03"),
    ("arm_l", mat_plate, "box", (0.17, 0.18, 0.13), SHOULDER_L + Vector((0.02, 0, -0.03)), "bevel03"),
    ("arm_r", mat_plate, "box", (0.17, 0.18, 0.13), SHOULDER_R + Vector((-0.02, 0, -0.03)), "bevel03"),
    ("arm_l", mat_gear, "box", (0.13, 0.10, 0.30), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_gear, "box", (0.13, 0.10, 0.30), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_plate, "box", (0.09, 0.22, 0.13), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_plate, "box", (0.09, 0.22, 0.13), (ELBOW_R + HAND_R) / 2, None),
    # boonnie hat + head
    ("neck", mat_leather, "cyl", (0.06, 0.09, 12), (0, 0.010, 1.65), None),
    ("head", mat_gear, "ico", (0.11,), (0, 0.008, 1.78), None),
    ("head", mat_gear, "cyl", (0.19, 0.05, 14), (0, 0.008, 1.86), "brim"),
    ("head", mat_plate, "cyl", (0.13, 0.09, 14), (0, 0.008, 1.90), None),
    ("head", mat_accent, "box", (0.05, 0.05, 0.05), (0, 0.008, 1.96), None),
    # long anti-materiel rifle with folded bipod (countable cue: 1 long barrel)
    ("rifle", mat_gun, "box", (0.06, 0.62, 0.10), RIFLE_ANCHOR, "rifle"),
    ("rifle", mat_gun, "box", (0.05, 0.14, 0.16), RIFLE_ANCHOR + Vector((0, 0.16, -0.10)), "rifle"),
    ("rifle", mat_dark, "box", (0.05, 0.20, 0.05), RIFLE_ANCHOR + Vector((0, -0.05, 0.09)), "rifle"),  # scope
    ("rifle", mat_dark, "cyl", (0.026, 0.34, 10), RIFLE_ANCHOR + Vector((0, -0.44, 0.01)), "rifle_x"),
    ("rifle", mat_gun, "box", (0.02, 0.20, 0.03), RIFLE_ANCHOR + Vector((0.05, -0.30, -0.05)), "bipod"),
    ("rifle", mat_gun, "box", (0.02, 0.20, 0.03), RIFLE_ANCHOR + Vector((-0.05, -0.30, -0.05)), "bipod"),
    # ---- spotter (rigid, rides hips/chest)
    ("hips", mat_gear, "box", (0.15, 0.17, 0.86), SP + Vector((0, 0, 0.43)), None),
    ("hips", mat_leather, "box", (0.16, 0.30, 0.10), SP + Vector((0, -0.03, 0.05)), None),
    ("chest", mat_gear, "box", (0.32, 0.22, 0.42), SP + Vector((0, 0, 1.36), ), None),
    ("chest", mat_accent, "box", (0.06, 0.20, 0.10), SP + Vector((0.17, 0, 1.42)), None),
    ("chest", mat_gear, "box", (0.30, 0.26, 0.14), SP + Vector((0, -0.06, 1.56)), None),  # arms up
    ("chest", mat_gear, "ico", (0.10,), SP + Vector((0, 0, 1.74)), None),
    ("chest", mat_gear, "cyl", (0.17, 0.04, 14), SP + Vector((0, 0, 1.80)), "brim"),
    ("chest", mat_plate, "cyl", (0.115, 0.08, 14), SP + Vector((0, 0, 1.83)), None),
    ("chest", mat_dark, "cyl", (0.045, 0.12, 10), SP + Vector((0.05, -0.11, 1.75)), "binoc"),
    ("chest", mat_dark, "cyl", (0.045, 0.12, 10), SP + Vector((-0.05, -0.11, 1.75)), "binoc"),
    ("chest", mat_lens, "cyl", (0.042, 0.02, 10), SP + Vector((0.05, -0.175, 1.75)), "binoc"),
    ("chest", mat_lens, "cyl", (0.042, 0.02, 10), SP + Vector((-0.05, -0.175, 1.75)), "binoc"),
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
        elif tag == "bipod":
            o.rotation_euler = (math.radians(20), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "rifle_x":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "binoc":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
    assert o is not None, primitive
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
mesh_obj.name = "SharpshooterTeam"
mesh_obj.data.name = "SharpshooterTeam"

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
    p["chest"].rotation_euler = (R(1.0 * breathe), 0, R(1.6 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(1.2 * breathe), 0, R(3.0 * math.sin(t * math.pi)))  # scanning
    p["arm_l"].rotation_euler = (R(-3), 0, R(-4 + 1.0 * breathe))
    p["arm_r"].rotation_euler = (R(-3), 0, R(4 - 1.0 * breathe))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.024 * abs(math.sin(cyc)) - 0.012)
    p["hips"].rotation_euler = (0, 0, R(-4 * swing))
    p["chest"].rotation_euler = (R(-7), 0, R(4 * swing))
    p["head"].rotation_euler = (R(7), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(28 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-28 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -38 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 38 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (0, R(-20 * swing), R(-5))
    p["arm_r"].rotation_euler = (0, R(20 * swing), R(5))


def pose_fire(p, t):
    # deploy-to-fire: drop onto the rifle, shouldor, recoil kick, recover
    drop = math.sin(min(1.0, t / 0.30) * math.pi * 0.5) if t < 0.30 else 1.0
    kick = 0.0 if t < 0.30 else max(0.0, 1.0 - (t - 0.30) / 0.60)
    p["arm_l"].rotation_euler = (R(-56 * drop - 6 * kick), 0, R(-24))
    p["fore_l"].rotation_euler = (R(-40 * drop), 0, 0)
    p["arm_r"].rotation_euler = (R(-50 * drop - 8 * kick), 0, R(22 + 10 * kick))
    p["fore_r"].rotation_euler = (R(-36 * drop), 0, R(-12 - 6 * kick))
    p["chest"].rotation_euler = (R(4 * drop + 4 * kick), 0, 0)
    p["head"].rotation_euler = (R(-3 * drop - 3 * kick), 0, 0)
    p["hips"].location = (0, 0, -0.06 * drop)
    p["hips"].rotation_euler = (R(6 * drop), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "sharpshooter-team.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "sharpshooter-team.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "sharpshooter-team.blend"), "+ sharpshooter-team.glb")
