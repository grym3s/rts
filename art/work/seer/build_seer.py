"""Build the Ascendant seer: phasing sniper/detector infantry with idle/move/fire.

Run: blender --background --factory-startup --python build_seer.py
Outputs (next to this file): seer.blend, seer.glb

Fully procedural, original design: slim marksman in dark hull armour with a
plate cuirass, hooded cowl with a glowing lens eye, a detector halo carrying
3 floating sensor nodes behind the head, and a long phase-energy sniper rifle
with scope (glowing objective), folded bipod and glowing energy cell.
Follows the conscript/rifleman rig pattern (16 joints, 'rifle' weapon bone).

Coordinate contract:
  - Blender Z-up, origin at feet. Parts are authored facing -Y, then rotated
    180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, feet at y=0.
  - Single skinned mesh 'Seer'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle / move (looping) and fire (15-frame one-shot) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Seer")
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


mat_hull = pbr("ascendant_hull", (0.16, 0.14, 0.22), metallic=0.45, rough=0.5)
mat_plate = pbr("ascendant_plate", (0.21, 0.18, 0.29), metallic=0.55, rough=0.4)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("phase_glow", (0.10, 0.05, 0.20), metallic=0.0, rough=0.15,
               emit=(0.62, 0.35, 1.0), emit_strength=3.0)
mat_gun = pbr("ascendant_gun", (0.10, 0.09, 0.13), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.55, 0.55, 0.55), metallic=0.3, rough=0.5)

# ---------------------------------------------------------------- skeleton
SHOULDER_L = Vector((0.21, 0.010, 1.32))
SHOULDER_R = Vector((-0.21, 0.010, 1.32))
ELBOW_L = SHOULDER_L + Vector((0.02, -0.04, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.02, -0.04, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.10, -0.16))
HAND_R = ELBOW_R + Vector((-0.01, -0.10, -0.16))
RIFLE_ANCHOR = (HAND_L + HAND_R) / 2 + Vector((0.02, -0.02, -0.03))

BONES = [
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("hips", (0, 0, 0.98), (0, 0, 1.14), "root", 0),
    ("chest", (0, 0, 1.24), (0, 0, 1.62), "hips", 0),
    ("neck", (0, 0.010, 1.62), (0, 0.010, 1.72), "chest", 0),
    ("head", (0, 0.008, 1.72), (0, 0.008, 1.95), "chest", 0),
    ("arm_l", SHOULDER_L, ELBOW_L, "chest", -90),
    ("arm_r", SHOULDER_R, ELBOW_R, "chest", -90),
    ("fore_l", ELBOW_L, HAND_L, "arm_l", -90),
    ("fore_r", ELBOW_R, HAND_R, "arm_r", -90),
    ("thigh_l", (0.09, 0, 0.96), (0.09, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.09, 0, 0.96), (-0.09, 0, 0.58), "hips", -90),
    ("shin_l", (0.09, 0, 0.56), (0.09, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.09, 0, 0.56), (-0.09, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.09, -0.02, 0.19), (0.09, -0.15, 0.02), "shin_l", -90),
    ("foot_r", (-0.09, -0.02, 0.19), (-0.09, -0.15, 0.02), "shin_r", -90),
    ("rifle", RIFLE_ANCHOR + Vector((0, -0.16, 0)), RIFLE_ANCHOR + Vector((0, 0.24, 0.02)), "fore_r", 0),
]

arm_data = bpy.data.armatures.new("seer_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts) | 'ico'(r) | 'oct'(r) | 'ring'(R, r)
PARTS = [
    ("thigh_l", mat_hull, "box", (0.09, 0.13, 0.38), (0.09, 0, 0.78), None),
    ("thigh_r", mat_hull, "box", (0.09, 0.13, 0.38), (-0.09, 0, 0.78), None),
    ("shin_l", mat_hull, "box", (0.08, 0.12, 0.52), (0.09, 0, 0.36), None),
    ("shin_r", mat_hull, "box", (0.08, 0.12, 0.52), (-0.09, 0, 0.36), None),
    ("foot_l", mat_dark, "box", (0.085, 0.22, 0.07), (0.09, -0.04, 0.035), None),
    ("foot_r", mat_dark, "box", (0.085, 0.22, 0.07), (-0.09, -0.04, 0.035), None),
    # torso: plate cuirass over dark undersuit, belt tab for faction tint
    ("hips", mat_dark, "box", (0.26, 0.18, 0.22), (0, 0.010, 0.94), None),
    ("hips", mat_accent, "box", (0.27, 0.19, 0.045), (0, 0.010, 1.075), None),
    ("chest", mat_plate, "box", (0.26, 0.18, 0.34), (0, 0.0, 1.42), "bevel03"),
    ("chest", mat_dark, "box", (0.18, 0.10, 0.26), (0, 0.14, 1.44), "bevel025"),
    # 1 phase core on the chest: the phasing capacitor
    ("chest", mat_glow, "oct", (0.05,), (0, -0.105, 1.50), None),
    ("arm_l", mat_hull, "box", (0.07, 0.09, 0.26), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_hull, "box", (0.07, 0.09, 0.26), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_plate, "box", (0.07, 0.17, 0.08), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_plate, "box", (0.07, 0.17, 0.08), (ELBOW_R + HAND_R) / 2, None),
    # 2 pauldrons: left carries the phase antenna strip
    ("arm_l", mat_plate, "box", (0.12, 0.13, 0.10), SHOULDER_L + Vector((0.02, 0, -0.02)), "bevel03"),
    ("arm_r", mat_plate, "box", (0.12, 0.13, 0.10), SHOULDER_R + Vector((-0.02, 0, -0.02)), "bevel03"),
    ("arm_l", mat_glow, "box", (0.025, 0.10, 0.025), SHOULDER_L + Vector((0.085, 0, 0.03)), None),
    # hooded cowl: neck collar, lens eye, antenna fin
    ("neck", mat_dark, "cyl", (0.075, 0.10, 10), (0, 0.010, 1.66), None),
    ("head", mat_dark, "ico", (0.095,), (0, 0.006, 1.80), None),
    ("head", mat_plate, "cone", (0.15, 0.06, 0.24, 12), (0, 0.020, 1.83), None),
    ("head", mat_glow, "box", (0.075, 0.03, 0.030), (0, -0.100, 1.78), "visor"),
    ("head", mat_accent, "box", (0.02, 0.14, 0.03), (0, 0.03, 1.95), None),
    # detector halo: 1 ring carrying 3 floating sensor nodes (stealth reveal)
    ("head", mat_gun, "ring", (0.21, 0.016), (0, 0.05, 1.86), "halo_ring"),
    ("head", mat_glow, "ico", (0.038,), (0.185, 0.05, 1.94), None),
    ("head", mat_glow, "ico", (0.038,), (-0.185, 0.05, 1.94), None),
    ("head", mat_glow, "ico", (0.038,), (0.0, 0.26, 1.94), None),
    # long phase-energy sniper rifle: total length ~0.95 m (marksman cue)
    ("rifle", mat_gun, "box", (0.05, 0.34, 0.10), RIFLE_ANCHOR, None),
    ("rifle", mat_gun, "box", (0.045, 0.10, 0.15), RIFLE_ANCHOR + Vector((0, 0.12, -0.11)), None),
    ("rifle", mat_dark, "cyl", (0.020, 0.62, 8), RIFLE_ANCHOR + Vector((0, -0.44, 0.015)), "rifle_x"),
    # scope: tube + glowing objective lens
    ("rifle", mat_gun, "cyl", (0.038, 0.22, 8), RIFLE_ANCHOR + Vector((0, -0.06, 0.09)), "rifle_x"),
    ("rifle", mat_glow, "cyl", (0.034, 0.015, 8), RIFLE_ANCHOR + Vector((0, -0.175, 0.09)), "rifle_x"),
    # 1 glowing phase energy cell in the stock
    ("rifle", mat_glow, "box", (0.03, 0.10, 0.05), RIFLE_ANCHOR + Vector((0, 0.09, 0.02)), None),
    # 2 bipod legs folded under the barrel
    ("rifle", mat_dark, "box", (0.016, 0.16, 0.016), RIFLE_ANCHOR + Vector((0, -0.50, -0.05)), "bipod_l"),
    ("rifle", mat_dark, "box", (0.016, 0.16, 0.016), RIFLE_ANCHOR + Vector((0, -0.50, -0.05)), "bipod_r"),
    # muzzle emitter ring + glow tip
    ("rifle", mat_plate, "ring", (0.034, 0.010), RIFLE_ANCHOR + Vector((0, -0.70, 0.015)), "ring_x"),
    ("rifle", mat_glow, "cyl", (0.024, 0.02, 8), RIFLE_ANCHOR + Vector((0, -0.735, 0.015)), "rifle_x"),
]

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag in ("bevel025", "bevel03"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel03": 0.03}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "rifle_x":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
    elif primitive == "oct":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=0.0, depth=args[0] * 3.2, vertices=4, location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=0.0, depth=args[0] * 3.2, vertices=4, location=(0, 0, 0))
        o2 = bpy.context.active_object
        o2.rotation_euler = (math.radians(180), 0, math.radians(45))
        bpy.ops.object.transform_apply(rotation=True)
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True)
        o2.select_set(True)
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.join()
        o = bpy.context.active_object
    elif primitive == "ring":
        bpy.ops.mesh.primitive_torus_add(major_radius=args[0], minor_radius=args[1],
                                         major_segments=16, minor_segments=6, location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
        if tag in ("halo_ring", "ring_x"):
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    assert o is not None, primitive
    if tag == "visor":
        o.rotation_euler = (math.radians(-6), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    if tag == "bipod_l":
        o.rotation_euler = (math.radians(20), 0, math.radians(10))
        bpy.ops.object.transform_apply(rotation=True)
    if tag == "bipod_r":
        o.rotation_euler = (math.radians(20), 0, math.radians(-10))
        bpy.ops.object.transform_apply(rotation=True)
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
mesh_obj.name = "Seer"
mesh_obj.data.name = "Seer"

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
    breathe = math.sin(t * 2 * math.pi)
    p["chest"].rotation_euler = (R(1.2 * breathe), 0, R(0.8 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(1.5 * math.sin(t * 2 * math.pi + 0.7)), 0, R(2.2 * math.sin(t * math.pi)))
    p["arm_l"].rotation_euler = (R(-3), 0, R(-4 + 1.2 * breathe))
    p["arm_r"].rotation_euler = (R(-3), 0, R(4 - 1.2 * breathe))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.020 * abs(math.sin(cyc)) - 0.010)
    p["hips"].rotation_euler = (0, 0, R(-4 * swing))
    p["chest"].rotation_euler = (R(-5), 0, R(4 * swing))
    p["head"].rotation_euler = (R(5), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(28 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-28 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -36 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 36 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (0, R(-20 * swing), R(-4))
    p["arm_r"].rotation_euler = (0, R(20 * swing), R(4))


def pose_fire(p, t):
    # long phase charge, then a hard recoil snap and recovery (one-shot)
    charge = t / 0.40 if t < 0.40 else 1.0
    kick = max(0.0, 1.0 - abs(t - 0.55) / 0.22)
    aim = charge
    p["arm_l"].rotation_euler = (0, R(-58 * aim - 6 * kick), R(-26 * aim))
    p["fore_l"].rotation_euler = (0, R(-42 * aim), R(8 * aim))
    p["arm_r"].rotation_euler = (0, R(-52 * aim - 10 * kick), R(24 * aim + 12 * kick))
    p["fore_r"].rotation_euler = (0, R(-38 * aim), R(-14 * aim - 6 * kick))
    p["rifle"].rotation_euler = (R(-8 * aim + 16 * kick), 0, 0)
    p["chest"].rotation_euler = (R(2 * aim + 4 * kick), 0, 0)
    p["head"].rotation_euler = (R(-4 * aim + 3 * kick), 0, 0)
    p["hips"].location = (0, 0, -0.016 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "seer.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "seer.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "seer.blend"), "+ seer.glb")
