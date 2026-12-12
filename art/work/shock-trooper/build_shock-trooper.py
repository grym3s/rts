"""Build the Hegemony shock trooper: heavy assault infantry + armature + idle/move/fire.

Run: blender --background --factory-startup --python build_shock-trooper.py
Outputs (next to this file): shock-trooper.blend, shock-trooper.glb

Fully procedural, original design: broad-shouldered heavy infantry in slab
chest armour and a bucket helmet with a wide visor, carrying a belt-fed
assault gun. Follows the conscript 16-joint humanoid rig pattern.

Coordinate contract (matches build_bulwark.py / build_lancer-mbt.py):
  - Blender Z-up, origin at feet. Parts are authored facing -Y, then the rest
    pose is mirrored across the XZ plane (Y -> -Y) to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, feet at
    y=0 (verified by the bulwark muzzle landmark probe).
  - Down-limbs rolled -90: local Z pitches the limb (negative = toward +Y =
    forward after the flip), local Y twists, local X swings sideways.
    Torso bones point up: local X pitches (negative = lean forward after flip).
    Pose pitch/yaw signs below are authored for the flipped (+Y) rig.
  - Single skinned mesh 'ShockTrooper'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting
    (front chest plate + helmet crest, same anatomical location as conscript).
  - Scale: rest-mesh bounds (Godot space, W x H x L) 0.90 x 1.95 x 0.90 m,
    measured from the installed GLB (docs/readability.md); body colours stay
    in the >=0.42 luminance band, accents >=0.65.
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("ShockTrooper")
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


mat_armor = pbr("shock_plate", (0.46, 0.45, 0.47), metallic=0.55, rough=0.5)
mat_suit = pbr("shock_suit", (0.42, 0.40, 0.37), metallic=0.1, rough=0.85)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_gun = pbr("assault_gun", (0.06, 0.06, 0.065), metallic=0.5, rough=0.45)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# ---------------------------------------------------------------- skeleton
# Authored facing -Y; flipped to +Y below (see _fy).
SHOULDER_L = Vector((0.29, 0.010, 1.30))
SHOULDER_R = Vector((-0.29, 0.010, 1.30))
ELBOW_L = SHOULDER_L + Vector((0.03, -0.04, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.03, -0.04, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.10, -0.16))
HAND_R = ELBOW_R + Vector((-0.01, -0.10, -0.16))
GUN_ANCHOR = (HAND_L + HAND_R) / 2 + Vector((0.02, -0.02, -0.03))

BONES = [
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("hips", (0, 0, 0.95), (0, 0, 1.12), "root", 0),
    ("chest", (0, 0, 1.22), (0, 0, 1.60), "hips", 0),
    ("neck", (0, 0.010, 1.60), (0, 0.010, 1.70), "chest", 0),
    ("head", (0, 0.008, 1.70), (0, 0.008, 1.90), "chest", 0),
    ("arm_l", SHOULDER_L, ELBOW_L, "chest", -90),
    ("arm_r", SHOULDER_R, ELBOW_R, "chest", -90),
    ("fore_l", ELBOW_L, HAND_L, "arm_l", -90),
    ("fore_r", ELBOW_R, HAND_R, "arm_r", -90),
    ("thigh_l", (0.14, 0, 0.94), (0.14, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.14, 0, 0.94), (-0.14, 0, 0.58), "hips", -90),
    ("shin_l", (0.14, 0, 0.56), (0.14, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.14, 0, 0.56), (-0.14, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.14, -0.02, 0.19), (0.14, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.14, -0.02, 0.19), (-0.14, -0.16, 0.02), "shin_r", -90),
    ("rifle", GUN_ANCHOR + Vector((0, -0.16, 0)), GUN_ANCHOR + Vector((0, 0.24, 0.02)), "fore_r", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("shock_trooper_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts) | 'ico'(r)
PARTS = [
    ("thigh_l", mat_armor, "box", (0.20, 0.22, 0.36), (0.14, 0, 0.78), None),
    ("thigh_r", mat_armor, "box", (0.20, 0.22, 0.36), (-0.14, 0, 0.78), None),
    ("shin_l", mat_suit, "box", (0.16, 0.18, 0.34), (0.14, 0, 0.40), None),
    ("shin_r", mat_suit, "box", (0.16, 0.18, 0.34), (-0.14, 0, 0.40), None),
    # knee plates (accent, same band as chest plate)
    ("shin_l", mat_accent, "box", (0.17, 0.05, 0.12), (0.14, -0.10, 0.52), None),
    ("shin_r", mat_accent, "box", (0.17, 0.05, 0.12), (-0.14, -0.10, 0.52), None),
    ("foot_l", mat_dark, "box", (0.17, 0.28, 0.11), (0.14, -0.045, 0.055), None),
    ("foot_r", mat_dark, "box", (0.17, 0.28, 0.11), (-0.14, -0.045, 0.055), None),
    # slab chest armour + belt
    ("hips", mat_suit, "box", (0.40, 0.26, 0.18), (0, 0.010, 1.02), "bevel025"),
    ("hips", mat_dark, "box", (0.42, 0.28, 0.06), (0, 0.010, 0.92), None),
    ("chest", mat_armor, "box", (0.52, 0.32, 0.36), (0, 0.0, 1.40), "bevel04"),
    ("chest", mat_accent, "box", (0.40, 0.06, 0.22), (0, -0.175, 1.42), None),
    ("chest", mat_armor, "box", (0.24, 0.18, 0.30), (0, 0.19, 1.42), "bevel03"),
    # massive pauldrons
    ("arm_l", mat_armor, "box", (0.24, 0.24, 0.18), SHOULDER_L + Vector((0.04, 0, -0.03)), "bevel03"),
    ("arm_r", mat_armor, "box", (0.24, 0.24, 0.18), SHOULDER_R + Vector((-0.04, 0, -0.03)), "bevel03"),
    ("arm_l", mat_suit, "box", (0.12, 0.13, 0.26), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_suit, "box", (0.12, 0.13, 0.26), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_armor, "box", (0.12, 0.20, 0.11), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_armor, "box", (0.12, 0.20, 0.11), (ELBOW_R + HAND_R) / 2, None),
    # bucket helmet: dome + brim + wide visor + crest
    ("neck", mat_dark, "cyl", (0.07, 0.09, 12), (0, 0.010, 1.65), None),
    ("head", mat_suit, "ico", (0.115,), (0, 0.008, 1.76), None),
    ("head", mat_armor, "ico", (0.135,), (0, 0.006, 1.79), "helm"),
    ("head", mat_armor, "cyl", (0.155, 0.10, 14), (0, 0.006, 1.80), "helm"),
    ("head", mat_dark, "box", (0.20, 0.05, 0.07), (0, -0.115, 1.76), "visor"),
    ("head", mat_accent, "box", (0.035, 0.24, 0.05), (0, 0.006, 1.925), None),
    # belt-fed assault gun
    ("rifle", mat_gun, "box", (0.09, 0.50, 0.13), GUN_ANCHOR, "rifle"),
    ("rifle", mat_gun, "box", (0.05, 0.10, 0.16), GUN_ANCHOR + Vector((0, 0.13, -0.12)), "rifle"),
    ("rifle", mat_dark, "cyl", (0.034, 0.26, 10), GUN_ANCHOR + Vector((0, -0.34, 0.02)), "rifle_x"),
    ("rifle", mat_dark, "box", (0.05, 0.14, 0.10), GUN_ANCHOR + Vector((0, -0.02, -0.13)), "rifle"),
    ("rifle", mat_accent, "box", (0.095, 0.06, 0.03), GUN_ANCHOR + Vector((0, -0.16, 0.085)), "rifle"),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
    return a
PARTS = [(b, m, pr, _fargs(pr, a), _fy(ctr), tg) for b, m, pr, a, ctr, tg in PARTS]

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
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "rifle_x":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
        if tag == "helm":
            o.scale = (1.06, 1.0, 0.95)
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

# ---------------------------------------------------------------- join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "ShockTrooper"
mesh_obj.data.name = "ShockTrooper"

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

# ---------------------------------------------------------------- actions
# Signs are authored for the flipped (+Y facing) rig: down-limb forward swing
# is local -Z; torso forward lean is local -X; recoil is local -Y along bone.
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
    p["chest"].rotation_euler = (R(-1.2 * breathe), 0, R(0.8 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(-1.5 * math.sin(t * 2 * math.pi + 0.7)), 0, R(2.0 * math.sin(t * math.pi)))
    p["arm_l"].rotation_euler = (0, 0, R(3 - 1.2 * breathe))
    p["arm_r"].rotation_euler = (0, 0, R(-3 + 1.2 * breathe))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.024 * abs(math.sin(cyc)) - 0.012)
    p["hips"].rotation_euler = (0, 0, R(5 * swing))
    p["chest"].rotation_euler = (R(-6), 0, R(-5 * swing))
    p["head"].rotation_euler = (R(6), 0, 0)
    # heavy trudge: smaller swing than the conscript, knees lift, shins trail
    p["thigh_l"].rotation_euler = (0, 0, R(-26 * swing))
    p["thigh_r"].rotation_euler = (0, 0, R(26 * swing))
    p["shin_l"].rotation_euler = (0, 0, R(-max(0.0, 34 * math.sin(cyc - 0.9))))
    p["shin_r"].rotation_euler = (0, 0, R(max(0.0, 34 * math.sin(cyc - 0.9))))
    p["arm_l"].rotation_euler = (0, 0, R(20 * swing))
    p["arm_r"].rotation_euler = (0, 0, R(-20 * swing))


def pose_fire(p, t):
    kick = t / 0.15 if t < 0.15 else max(0.0, 1.0 - (t - 0.15) / 0.5)
    # arms shoulder the gun forward (-Z pitches toward +Y), muzzle climbs on kick
    p["arm_l"].rotation_euler = (0, 0, R(-58 - 5 * kick))
    p["fore_l"].rotation_euler = (0, 0, R(-42))
    p["arm_r"].rotation_euler = (0, 0, R(-52 - 8 * kick))
    p["fore_r"].rotation_euler = (0, 0, R(-38))
    p["chest"].rotation_euler = (R(-4 * kick), 0, 0)
    p["head"].rotation_euler = (R(3 * kick), 0, 0)
    p["hips"].location = (0, 0, -0.018 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "shock-trooper.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "shock-trooper.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "shock-trooper.blend"), "+ shock-trooper.glb")
