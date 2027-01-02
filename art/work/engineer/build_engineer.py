"""Build the Coalition engineer: utility backpack, visor, repair tool + clips.

Run: blender --background --python build_engineer.py
Outputs (next to this file): engineer.blend, engineer.glb

Fully procedural, original design: field engineer with a distinct utility
backpack (tank + frame), visor hardhat, and a repair/capture tool with a
claw head. Follows the rifleman rig pattern (16 joints).

Coordinate contract:
  - Blender Z-up, origin at feet. Parts are authored facing -Y, then rotated
    180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, feet at y=0.
  - Single skinned mesh 'Engineer'; one vertex group per bone, whole-part weights.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle / move (looping) and fire (12-frame one-shot tool use) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Engineer")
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


mat_coveralls = pbr("coalition_coveralls", (0.34, 0.46, 0.44), metallic=0.05, rough=0.85)
mat_vest = pbr("utility_vest", (0.40, 0.52, 0.50), metallic=0.1, rough=0.75)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_steel = pbr("tool_steel", (0.48, 0.50, 0.52), metallic=0.8, rough=0.35)
mat_tank = pbr("backpack_tank", (0.55, 0.58, 0.60), metallic=0.7, rough=0.3)
mat_visior = pbr("visor_glass", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
                 emit=(0.35, 1.0, 0.75), emit_strength=2.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# ---------------------------------------------------------------- skeleton
SHOULDER_L = Vector((0.22, 0.010, 1.30))
SHOULDER_R = Vector((-0.22, 0.010, 1.30))
ELBOW_L = SHOULDER_L + Vector((0.03, -0.04, -0.27))
ELBOW_R = SHOULDER_R + Vector((-0.03, -0.04, -0.27))
HAND_L = ELBOW_L + Vector((0.01, -0.09, -0.16))
HAND_R = ELBOW_R + Vector((-0.01, -0.11, -0.15))
TOOL_ANCHOR = HAND_R + Vector((0.0, -0.03, -0.04))

BONES = [
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("hips", (0, 0, 0.95), (0, 0, 1.12), "root", 0),
    ("chest", (0, 0, 1.22), (0, 0, 1.60), "hips", 0),
    ("neck", (0, 0.010, 1.60), (0, 0.010, 1.70), "chest", 0),
    ("head", (0, 0.008, 1.70), (0, 0.008, 1.94), "chest", 0),
    ("arm_l", SHOULDER_L, ELBOW_L, "chest", -90),
    ("arm_r", SHOULDER_R, ELBOW_R, "chest", -90),
    ("fore_l", ELBOW_L, HAND_L, "arm_l", -90),
    ("fore_r", ELBOW_R, HAND_R, "arm_r", -90),
    ("thigh_l", (0.11, 0, 0.94), (0.11, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.11, 0, 0.94), (-0.11, 0, 0.58), "hips", -90),
    ("shin_l", (0.11, 0, 0.56), (0.11, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.11, 0, 0.56), (-0.11, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.11, -0.02, 0.19), (0.11, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.11, -0.02, 0.19), (-0.11, -0.16, 0.02), "shin_r", -90),
    ("tool", TOOL_ANCHOR + Vector((0, -0.14, 0.02)), TOOL_ANCHOR + Vector((0, 0.16, -0.04)), "fore_r", 0),
]

arm_data = bpy.data.armatures.new("engineer_arm")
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
    ("thigh_l", mat_coveralls, "box", (0.14, 0.16, 0.38), (0.11, 0, 0.78), None),
    ("thigh_r", mat_coveralls, "box", (0.14, 0.16, 0.38), (-0.11, 0, 0.78), None),
    ("shin_l", mat_coveralls, "box", (0.12, 0.14, 0.52), (0.11, 0, 0.35), None),
    ("shin_r", mat_coveralls, "box", (0.12, 0.14, 0.52), (-0.11, 0, 0.35), None),
    ("foot_l", mat_dark, "box", (0.14, 0.26, 0.10), (0.11, -0.045, 0.05), None),
    ("foot_r", mat_dark, "box", (0.14, 0.26, 0.10), (-0.11, -0.045, 0.05), None),
    ("hips", mat_vest, "box", (0.30, 0.21, 0.16), (0, 0.010, 1.03), "bevel025"),
    ("hips", mat_dark, "box", (0.32, 0.24, 0.06), (0, 0.0, 0.96), None),
    ("hips", mat_accent, "box", (0.06, 0.03, 0.05), (0.10, -0.115, 0.96), None),
    ("chest", mat_coveralls, "box", (0.36, 0.24, 0.30), (0, 0.0, 1.40), "bevel04"),
    ("chest", mat_vest, "box", (0.34, 0.09, 0.26), (0, -0.14, 1.40), "bevel03"),
    ("chest", mat_accent, "box", (0.34, 0.02, 0.05), (0, -0.187, 1.50), None),
    # utility backpack: frame + tank + hose
    ("chest", mat_dark, "box", (0.26, 0.13, 0.32), (0, 0.20, 1.40), "bevel025"),
    ("chest", mat_tank, "cyl", (0.075, 0.28, 10), (0.07, 0.24, 1.44), None),
    ("chest", mat_steel, "cyl", (0.03, 0.26, 8), (-0.07, 0.235, 1.44), None),
    ("chest", mat_dark, "box", (0.05, 0.05, 0.10), (-0.07, 0.175, 1.56), None),
    ("arm_l", mat_coveralls, "box", (0.14, 0.105, 0.30), (SHOULDER_L + ELBOW_L) / 2, None),
    ("arm_r", mat_coveralls, "box", (0.14, 0.105, 0.30), (SHOULDER_R + ELBOW_R) / 2, None),
    ("fore_l", mat_vest, "box", (0.09, 0.24, 0.14), (ELBOW_L + HAND_L) / 2, None),
    ("fore_r", mat_vest, "box", (0.09, 0.24, 0.14), (ELBOW_R + HAND_R) / 2, None),
    # visor hardhat
    ("neck", mat_coveralls, "cyl", (0.06, 0.09, 12), (0, 0.010, 1.65), None),
    ("head", mat_coveralls, "ico", (0.105,), (0, 0.008, 1.78), None),
    ("head", mat_steel, "ico", (0.125,), (0, 0.006, 1.83), "helm"),
    ("head", mat_accent, "cyl", (0.135, 0.03, 16), (0, 0.006, 1.86), "brim"),
    ("head", mat_visior, "box", (0.16, 0.045, 0.06), (0, -0.105, 1.76), "visor"),
    # repair/capture tool: body + claw prongs
    ("tool", mat_steel, "box", (0.05, 0.30, 0.07), TOOL_ANCHOR, "tool"),
    ("tool", mat_dark, "box", (0.045, 0.10, 0.10), TOOL_ANCHOR + Vector((0, 0.13, -0.07)), "tool"),
    ("tool", mat_accent, "box", (0.015, 0.10, 0.035), TOOL_ANCHOR + Vector((0.03, -0.17, 0.03)), "tool"),
    ("tool", mat_accent, "box", (0.015, 0.10, 0.035), TOOL_ANCHOR + Vector((-0.03, -0.17, 0.03)), "tool"),
    ("tool", mat_steel, "box", (0.056, 0.06, 0.05), TOOL_ANCHOR + Vector((0, -0.13, 0.05)), "tool"),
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
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "brim":
            o.scale = (1.0, 1.15, 1.0)
            bpy.ops.object.transform_apply(scale=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
        if tag == "helm":
            o.scale = (1.0, 1.08, 0.85)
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
mesh_obj.name = "Engineer"
mesh_obj.data.name = "Engineer"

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
    p["arm_r"].rotation_euler = (R(-14), 0, R(6))
    p["fore_r"].rotation_euler = (R(-24), 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi
    swing = math.sin(cyc)
    p["hips"].location = (0, 0, 0.022 * abs(math.sin(cyc)) - 0.011)
    p["hips"].rotation_euler = (0, 0, R(-4 * swing))
    p["chest"].rotation_euler = (R(-5), 0, R(4 * swing))
    p["head"].rotation_euler = (R(5), 0, 0)
    p["thigh_l"].rotation_euler = (0, R(30 * swing), 0)
    p["thigh_r"].rotation_euler = (0, R(-30 * swing), 0)
    p["shin_l"].rotation_euler = (0, R(max(0.0, -40 * math.sin(cyc - 0.9))), 0)
    p["shin_r"].rotation_euler = (0, R(max(0.0, 40 * math.sin(cyc - 0.9))), 0)
    p["arm_l"].rotation_euler = (0, R(-24 * swing), R(-5))
    p["arm_r"].rotation_euler = (R(-10), R(18 * swing), R(5))
    p["fore_r"].rotation_euler = (R(-20), 0, 0)


def pose_fire(p, t):
    # tool-use motion: reach forward, work pulse, return
    reach = min(1.0, t / 0.25) if t < 0.25 else max(0.0, 1.0 - (t - 0.6) / 0.4)
    pulse = math.sin(t * 2 * math.pi * 3) * (1.0 if 0.25 <= t < 0.6 else 0.0)
    p["arm_r"].rotation_euler = (0, R(-55 * reach), R(15 * reach))
    p["fore_r"].rotation_euler = (0, R(-30 * reach + 12 * pulse), R(-10 * reach))
    p["tool"].rotation_euler = (R(10 * pulse), 0, 0)
    p["arm_l"].rotation_euler = (0, R(-20 * reach), R(-12 * reach))
    p["fore_l"].rotation_euler = (0, R(-35 * reach), 0)
    p["chest"].rotation_euler = (R(-8 * reach), 0, R(4 * reach))
    p["head"].rotation_euler = (R(-6 * reach), 0, 0)
    p["hips"].location = (0, 0, -0.01 * reach)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "engineer.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "engineer.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "engineer.blend"), "+ engineer.glb")
