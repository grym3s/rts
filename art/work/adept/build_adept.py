"""Build the Ascendant adept: hooded emitter infantry with staff + idle/move/fire.

Run: blender --background --python build_adept.py
Outputs (next to this file): adept.blend, adept.glb

Fully procedural, original design: sleek hooded figure in a long dark robe,
glowing eye slit, emitter staff with a floating crystal. Follows the rifleman
rig pattern (16 joints).

Coordinate contract:
  - Blender Z-up, origin at feet. Parts are authored facing -Y, then rotated
    180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, feet at y=0.
  - Single skinned mesh 'Adept'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle / move (looping) and fire (11-frame one-shot) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Adept")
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


mat_robe = pbr("ascendant_robe", (0.44, 0.41, 0.54), metallic=0.1, rough=0.75)
mat_robe2 = pbr("ascendant_robe_dark", (0.12, 0.10, 0.16), metallic=0.1, rough=0.85)
mat_skin = pbr("ascendant_skin", (0.55, 0.48, 0.52), metallic=0.0, rough=0.7)
mat_trim = pbr("ascendant_trim", (0.56, 0.44, 0.68), metallic=0.55, rough=0.35)
mat_glow = pbr("emitter_glow", (0.1, 0.05, 0.2), metallic=0.0, rough=0.2,
               emit=(0.75, 0.4, 1.0), emit_strength=3.0)
mat_staff = pbr("staff_body", (0.10, 0.09, 0.13), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# ---------------------------------------------------------------- skeleton
SHOULDER_L = Vector((0.19, 0.010, 1.34))
SHOULDER_R = Vector((-0.19, 0.010, 1.34))
ELBOW_L = SHOULDER_L + Vector((0.02, -0.03, -0.28))
ELBOW_R = SHOULDER_R + Vector((-0.02, -0.03, -0.28))
HAND_L = ELBOW_L + Vector((0.01, -0.08, -0.18))
HAND_R = ELBOW_R + Vector((-0.01, -0.10, -0.16))
STAFF_ANCHOR = HAND_L + Vector((0.03, -0.02, -0.05))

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
    ("staff", STAFF_ANCHOR + Vector((0, 0, -0.35)), STAFF_ANCHOR + Vector((0, 0, 0.75)), "fore_l", 0),
]

arm_data = bpy.data.armatures.new("adept_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts) | 'ico'(r) | 'cone'(r1,r2,depth,verts) | 'oct'(r)
PARTS = [
    ("thigh_l", mat_robe2, "box", (0.10, 0.12, 0.38), (0.09, 0, 0.78), None),
    ("thigh_r", mat_robe2, "box", (0.10, 0.12, 0.38), (-0.09, 0, 0.78), None),
    ("shin_l", mat_robe2, "box", (0.09, 0.11, 0.54), (0.09, 0, 0.34), None),
    ("shin_r", mat_robe2, "box", (0.09, 0.11, 0.54), (-0.09, 0, 0.34), None),
    ("foot_l", mat_robe2, "box", (0.09, 0.22, 0.07), (0.09, -0.04, 0.035), None),
    ("foot_r", mat_robe2, "box", (0.09, 0.22, 0.07), (-0.09, -0.04, 0.035), None),
    # long robe: hips skirt to below the knees
    ("hips", mat_robe, "cone", (0.30, 0.16, 0.42, 12), (0, 0.010, 0.86), None),
    ("hips", mat_trim, "box", (0.30, 0.20, 0.05), (0, 0.010, 1.06), None),
    ("hips", mat_accent, "box", (0.31, 0.06, 0.05), (0, -0.22, 0.69), None),
    ("chest", mat_robe, "box", (0.28, 0.19, 0.34), (0, 0.0, 1.42), "bevel03"),
    ("chest", mat_trim, "box", (0.30, 0.06, 0.26), (0, -0.10, 1.42), "bevel025"),
    ("chest", mat_glow, "box", (0.05, 0.03, 0.05), (0, -0.125, 1.50), None),
    ("arm_l", mat_robe, "box", (0.075, 0.085, 0.26), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_robe, "box", (0.075, 0.085, 0.26), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_skin, "box", (0.065, 0.16, 0.07), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_skin, "box", (0.065, 0.16, 0.07), (ELBOW_R + HAND_R) / 2, None),
    ("arm_l", mat_trim, "box", (0.09, 0.09, 0.06), SHOULDER_L + Vector((0, 0, -0.02)), None),
    ("arm_r", mat_trim, "box", (0.09, 0.09, 0.06), SHOULDER_R + Vector((0, 0, -0.02)), None),
    # hood: dome + forward cone cowl with a glowing eye slit
    ("neck", mat_robe, "cone", (0.13, 0.07, 0.20, 12), (0, 0.012, 1.76), None),
    ("head", mat_skin, "ico", (0.095,), (0, 0.006, 1.80), None),
    ("head", mat_robe, "ico", (0.12,), (0, 0.012, 1.84), "helm"),
    ("head", mat_glow, "box", (0.09, 0.03, 0.022), (0, -0.098, 1.78), "visor"),
    ("head", mat_accent, "box", (0.02, 0.16, 0.03), (0, 0.02, 1.94), None),
    # emitter staff: shaft + floating crystal head
    ("staff", mat_staff, "cyl", (0.022, 1.05, 8), STAFF_ANCHOR + Vector((0, 0, 0.18)), None),
    ("staff", mat_glow, "oct", (0.075,), STAFF_ANCHOR + Vector((0, 0, 0.78), ), "float"),
    ("staff", mat_trim, "cyl", (0.045, 0.05, 8), STAFF_ANCHOR + Vector((0, 0, 0.55)), None),
    ("staff", mat_accent, "oct", (0.035,), STAFF_ANCHOR + Vector((0, 0, 1.02)), "float"),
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
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
        if tag == "helm":
            o.scale = (0.95, 1.1, 1.0)
            bpy.ops.object.transform_apply(scale=True)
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
    assert o is not None, primitive
    if tag == "visor":
        o.rotation_euler = (math.radians(-6), 0, 0)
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
mesh_obj.name = "Adept"
mesh_obj.data.name = "Adept"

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
    p["chest"].rotation_euler = (R(1.5 * breathe), 0, R(1.0 * math.sin(t * math.pi)))
    p["head"].rotation_euler = (R(1.8 * math.sin(t * 2 * math.pi + 0.7)), 0, R(2.5 * math.sin(t * math.pi)))
    p["arm_l"].rotation_euler = (R(-6 + 2 * breathe), 0, R(-3))
    p["arm_r"].rotation_euler = (R(-2), 0, R(3 - 1.0 * breathe))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.018 * abs(math.sin(cyc)) - 0.009)
    p["hips"].rotation_euler = (0, 0, R(-3 * swing))
    p["chest"].rotation_euler = (R(-4), 0, R(3 * swing))
    p["head"].rotation_euler = (R(4), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(26 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-26 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -34 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 34 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (R(-8), R(-14 * swing), R(-3))
    p["arm_r"].rotation_euler = (0, R(16 * swing), R(4))


def pose_fire(p, t):
    if t < 0.25:
        charge = t / 0.25
    elif t < 0.55:
        charge = 1.0
    else:
        charge = max(0.0, 1.0 - (t - 0.55) / 0.40)
    burst = max(0.0, 1.0 - abs(t - 0.40) / 0.25)
    p["arm_l"].rotation_euler = (R(-20 * charge - 25 * burst), 0, R(-8 * charge))
    p["fore_l"].rotation_euler = (R(-10 * charge), 0, 0)
    p["staff"].rotation_euler = (R(-12 * charge - 8 * burst), 0, 0)
    p["arm_r"].rotation_euler = (R(-30 * charge), 0, R(20 * charge))
    p["fore_r"].rotation_euler = (R(-25 * charge), 0, 0)
    p["chest"].rotation_euler = (R(-2 * charge + 4 * burst), 0, 0)
    p["head"].rotation_euler = (R(-2 * charge), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 11, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "adept.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "adept.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "adept.blend"), "+ adept.glb")
