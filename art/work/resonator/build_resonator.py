"""Build the Ascendant resonator: AoE mortar infantry with idle/move/fire.

Run: blender --background --factory-startup --python-exit-code 1 --python build_resonator.py
Outputs (next to this file): resonator.blend, resonator.glb

Fully procedural, original design: bulky plated infantry (broader shoulders
than the adept) carrying a shoulder-mounted resonator mortar tube on the
'staff' bone: one short wide tube angled up with a phase_glow muzzle ring,
plus 2 ammo canisters strapped to the back (countable cues: 1 tube, 2
canisters). Follows the adept rig pattern (16 joints).

Coordinate contract:
  - Blender Z-up, origin at feet. Parts are authored facing -Y, then rotated
    180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, feet at y=0.
  - Single skinned mesh 'Resonator'; one vertex group per bone, whole-part
    weights.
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

COLLECTION = bpy.data.collections.new("Resonator")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


# ---------------------------------------------------------------- materials
def pbr(name, color, metallic=0.0, rough=0.75, emit=None, emit_strength=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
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
# Bulky frame: shoulders wider than the adept (+/-0.19 -> +/-0.25).
SHOULDER_L = Vector((0.25, 0.010, 1.36))
SHOULDER_R = Vector((-0.25, 0.010, 1.36))
ELBOW_L = SHOULDER_L + Vector((0.03, -0.03, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.03, -0.03, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.06, -0.26))
HAND_R = ELBOW_R + Vector((-0.01, -0.06, -0.26))

# Mortar tube axis: short wide tube angled ~40 deg up from horizontal,
# mounted over the left shoulder (authored facing -Y = forward).
STAFF_DIR = Vector((0.0, -math.cos(math.radians(40)), math.sin(math.radians(40)))).normalized()
STAFF_ANCHOR = SHOULDER_L + Vector((0.09, -0.02, 0.10))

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
    ("thigh_l", (0.11, 0, 0.96), (0.11, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.11, 0, 0.58 + 0.38), (-0.11, 0, 0.58), "hips", -90),
    ("shin_l", (0.11, 0, 0.56), (0.11, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.11, 0, 0.56), (-0.11, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.11, -0.02, 0.19), (0.11, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.11, -0.02, 0.19), (-0.11, -0.16, 0.02), "shin_r", -90),
    ("staff", STAFF_ANCHOR - 0.28 * STAFF_DIR, STAFF_ANCHOR + 0.36 * STAFF_DIR, "chest", 0),
]

arm_data = bpy.data.armatures.new("resonator_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) |
#            'cone'(r1,r2,depth,verts) | 'ico'(r)
RX_TUBE = math.degrees(math.acos(-STAFF_DIR.z))  # Z -> STAFF_DIR about +X


def along(dist):
    return STAFF_ANCHOR + STAFF_DIR * dist


PARTS = [
    # legs (bulky)
    ("thigh_l", mat_hull, "box", (0.13, 0.16, 0.40), (0.11, 0, 0.78), None),
    ("thigh_r", mat_hull, "box", (0.13, 0.16, 0.40), (-0.11, 0, 0.78), None),
    ("shin_l", mat_plate, "box", (0.12, 0.14, 0.40), (0.11, -0.01, 0.38), None),
    ("shin_r", mat_plate, "box", (0.12, 0.14, 0.40), (-0.11, -0.01, 0.38), None),
    ("foot_l", mat_dark, "box", (0.12, 0.26, 0.08), (0.11, -0.05, 0.04), None),
    ("foot_r", mat_dark, "box", (0.12, 0.26, 0.08), (-0.11, -0.05, 0.04), None),
    # hips + belt
    ("hips", mat_hull, "box", (0.40, 0.26, 0.24), (0, 0.010, 1.06), "bevel03"),
    ("hips", mat_accent, "box", (0.42, 0.28, 0.05), (0, 0.010, 1.16), None),
    # torso: broad chest plate with front accent panel
    ("chest", mat_hull, "box", (0.44, 0.26, 0.38), (0, 0.0, 1.42), "bevel03"),
    ("chest", mat_plate, "box", (0.30, 0.06, 0.30), (0, -0.15, 1.44), None),
    ("chest", mat_accent, "box", (0.18, 0.03, 0.18), (0, -0.185, 1.50), None),
    # back pack + 2 ammo canisters (countable cue: 2 canisters)
    ("chest", mat_dark, "box", (0.34, 0.14, 0.34), (0, 0.20, 1.42), None),
    ("chest", mat_gun, "cyl", (0.075, 0.30, 10, 90, 0, 0), (0.11, 0.27, 1.44), None),
    ("chest", mat_gun, "cyl", (0.075, 0.30, 10, 90, 0, 0), (-0.11, 0.27, 1.44), None),
    ("chest", mat_glow, "box", (0.05, 0.03, 0.05), (0.11, 0.345, 1.44), None),
    ("chest", mat_glow, "box", (0.05, 0.03, 0.05), (-0.11, 0.345, 1.44), None),
    # shoulder yokes (broader than adept)
    ("arm_l", mat_plate, "box", (0.16, 0.20, 0.10), SHOULDER_L + Vector((0.02, 0, 0.02)), "bevel03"),
    ("arm_r", mat_plate, "box", (0.16, 0.20, 0.10), SHOULDER_R + Vector((-0.02, 0, 0.02)), "bevel03"),
    # arms
    ("arm_l", mat_hull, "box", (0.10, 0.11, 0.28), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_hull, "box", (0.10, 0.11, 0.28), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_plate, "box", (0.09, 0.10, 0.26), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_plate, "box", (0.09, 0.10, 0.26), (ELBOW_R + HAND_R) / 2, None),
    ("fore_l", mat_dark, "box", (0.10, 0.10, 0.08), HAND_L + Vector((0, 0, 0.05)), None),
    ("fore_r", mat_dark, "box", (0.10, 0.10, 0.08), HAND_R + Vector((0, 0, 0.05)), None),
    # helmeted head with glowing visor slit
    ("neck", mat_dark, "cyl", (0.07, 0.10, 8, 0, 0, 0), (0, 0.010, 1.66), None),
    ("head", mat_hull, "box", (0.20, 0.22, 0.20), (0, 0.008, 1.82), "bevel04"),
    ("head", mat_glow, "box", (0.14, 0.03, 0.04), (0, -0.115, 1.80), None),
    ("head", mat_accent, "box", (0.04, 0.18, 0.04), (0, 0.02, 1.93), None),
    # resonator mortar on the 'staff' bone (countable cue: 1 tube)
    ("staff", mat_gun, "cyl", (0.13, 0.62, 12, RX_TUBE, 0, 0), along(0.02), None),
    ("staff", mat_plate, "cyl", (0.155, 0.10, 12, RX_TUBE, 0, 0), along(-0.22), None),
    ("staff", mat_glow, "cyl", (0.145, 0.09, 12, RX_TUBE, 0, 0), along(0.30), None),
    ("staff", mat_dark, "cyl", (0.10, 0.06, 12, RX_TUBE, 0, 0), along(0.375), None),
    ("staff", mat_plate, "box", (0.16, 0.16, 0.10), along(-0.30), None),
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
            bev.width = {"bevel03": 0.03, "bevel04": 0.04}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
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

# ---------------------------------------------------------------- join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "Resonator"
mesh_obj.data.name = "Resonator"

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


def bake_once(name, keyframe_count, pose_fn):
    """One-shot clip: keyframes 1..keyframe_count, t goes 0 -> 1, no wrap."""
    act = bpy.data.actions.new(name)
    rig.animation_data.action = act
    pose = rig.pose.bones
    for f in range(1, keyframe_count + 1):
        t = (f - 1) / (keyframe_count - 1)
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
    p["chest"].rotation_euler = (R(1.5 * breathe), 0, R(1.0 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(1.8 * math.sin(t * 2 * math.pi + 0.7)), 0, R(2.5 * math.sin(t * math.pi)))
    p["arm_l"].rotation_euler = (R(-6 + 2 * breathe), 0, R(-3))
    p["arm_r"].rotation_euler = (R(-2), 0, R(3 - 1.0 * breathe))
    # tube hum: sub-degree vibration along the mortar axis (phase_glow pulse)
    hum = math.sin(t * 4 * 2 * math.pi)
    p["staff"].rotation_euler = (R(0.6 * hum), 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.018 * abs(math.sin(cyc)) - 0.009)
    p["hips"].rotation_euler = (0, 0, R(-3 * swing))
    p["chest"].rotation_euler = (R(-4), 0, R(3 * swing))
    p["head"].rotation_euler = (R(4), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(24 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-24 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -32 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 32 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (R(-8), R(-12 * swing), R(-3))
    p["arm_r"].rotation_euler = (0, R(14 * swing), R(4))
    p["staff"].rotation_euler = (R(1.0 * math.sin(cyc + 0.5)), 0, 0)


def pose_fire(p, t):
    # 12-frame lob: charge -> muzzle lift + chassis recoil -> settle
    if t < 0.18:
        charge = t / 0.18
    elif t < 0.45:
        charge = 1.0
    else:
        charge = max(0.0, 1.0 - (t - 0.45) / 0.55)
    burst = max(0.0, 1.0 - abs(t - 0.36) / 0.22)
    # tube tilts further up (bone +Y local = world up pre-flip)
    p["staff"].rotation_euler = (R(16 * charge + 6 * burst), 0, 0)
    # slight chassis recoil under the shot
    p["hips"].location = (0, 0, -0.03 * burst)
    p["hips"].rotation_euler = (R(-2.5 * burst), 0, 0)
    p["chest"].rotation_euler = (R(-3 * charge + 4 * burst), 0, 0)
    p["head"].rotation_euler = (R(-2 * charge), 0, 0)
    p["arm_l"].rotation_euler = (R(-10 * charge), 0, R(-6 * charge))
    p["arm_r"].rotation_euler = (R(-14 * charge), 0, R(10 * charge))
    p["fore_r"].rotation_euler = (R(-18 * charge), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake_once("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "resonator.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "resonator.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "resonator.blend"), "+ resonator.glb")
