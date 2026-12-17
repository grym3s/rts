"""Build the coalition silent: patrol submarine (rigid hull, no part nodes).

Run: blender --background --factory-startup --python build_silent.py
Outputs (next to this file): silent.blend, silent.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/vanguard-jet/build_vanguard-jet.py — single rigid
'hull' bone; a submarine has no turret, barrel or rotor, so ModelRegistry
returns null for those parts and the renderer skips aim/recoil/spin.
Torpedo tubes are fixed bow geometry (visual only).

Silent cues: cigar hull with bow/tail tapering (countable: 1 hull),
sail with dive planes (countable: 1), stern cruciform fins (countable:
4 fins), bow torpedo-tube glow. Submarine role: hidden until detected.

Coordinate contract:
  - Blender Z-up, origin at the waterline. Parts authored facing -Y, then
    flipped 180 deg about Z to face +Y. Sail above z=0, hull below.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~11 m hull, ~2.6 m overall with sail + planes.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Silent")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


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


mat_hull = pbr("sub_hull", (0.08, 0.11, 0.11), metallic=0.45, rough=0.5)
mat_plate = pbr("sub_plate", (0.14, 0.19, 0.18), metallic=0.5, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.25, rough=0.55)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.2)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0), (0, -1.3, 0), None, 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("silent_arm")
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
# 'cylx' = cylinder along -Y (hull axis). Cone tags: 'nose' (bow taper),
# 'tail' (stern taper).
PARTS = [
    # cigar hull: main barrel + bow taper + stern taper (along -Y authored)
    ("hull", mat_hull, "cylx", (0.72, 8.0, 16), (0, 0.2, -0.25), None),
    ("hull", mat_hull, "cone", (0.72, 0.18, 1.6, 16), (0, -4.6, -0.25), "nose"),
    ("hull", mat_hull, "cone", (0.72, 0.10, 1.2, 16), (0, 4.9, -0.25), "tail"),
    # anechoic stripe (countable cue: accent band)
    ("hull", mat_accent, "cylx", (0.735, 0.5, 16), (0, -2.0, -0.25), None),
    # sail (conning tower) + dive planes + periscope masts
    ("hull", mat_plate, "box", (0.55, 2.20, 0.95), (0, -0.4, 0.75), "bevel04"),
    ("hull", mat_plate, "box", (1.90, 0.55, 0.09), (0, -0.4, 1.05), "planes"),
    ("hull", mat_dark, "cyl", (0.045, 0.75, 8), (0.14, -0.9, 1.55), None),
    ("hull", mat_dark, "cyl", (0.045, 0.60, 8), (-0.14, -0.9, 1.45), None),
    ("hull", mat_glow, "box", (0.06, 0.06, 0.05), (0.14, -0.9, 1.95), None),
    # stern cruciform fins (countable cue: 4)
    ("hull", mat_plate, "box", (2.00, 0.60, 0.07), (0, 4.35, -0.25), "fin_h"),
    ("hull", mat_plate, "box", (0.07, 0.60, 1.70), (0, 4.35, -0.25), "fin_v"),
    # bow torpedo-tube glow (countable cue: 1)
    ("hull", mat_glow, "cylx", (0.14, 0.16, 10), (0, -5.35, -0.25), None),
    ("hull", mat_dark, "cylx", (0.26, 0.20, 10), (0, -5.25, -0.25), None),
    # propulsor shroud + glow
    ("hull", mat_dark, "cylx", (0.34, 0.30, 12), (0, 5.35, -0.25), None),
    ("hull", mat_glow, "cylx", (0.16, 0.12, 10), (0, 5.52, -0.25), None),
    # deck stripe (team_accent slot, neutral at rest)
    ("hull", mat_accent, "box", (0.14, 1.60, 0.03), (0, 1.6, 0.46), None),
]


def _fargs(pr, a):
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
        if tag and tag.startswith("bevel"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel04": 0.04}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "cylx":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        o.rotation_euler = (math.radians(90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "nose":
            o.rotation_euler = (math.radians(-90), 0, 0)  # taper toward -Y (bow)
        elif tag == "tail":
            o.rotation_euler = (math.radians(90), 0, 0)   # taper toward +Y (stern)
        bpy.ops.object.transform_apply(rotation=True)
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
mesh_obj.name = "Silent"
mesh_obj.data.name = "Silent"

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
    for f in range(1, duration_frames + 2):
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
    # submerged drift: slow swell roll and heave
    cyc = t * 2 * math.pi
    p["hull"].rotation_euler = (R(1.4 * math.sin(cyc)), R(1.0 * math.sin(cyc + 1.1)), R(0.8 * math.sin(cyc + 0.5)))
    p["hull"].location = (0, 0, 0.07 * math.sin(cyc + 0.4))


def pose_move(p, t):
    # crash-dive transit: bow down, deeper roll, stern wash
    cyc = t * 2 * math.pi * 2
    s = math.sin(cyc)
    p["hull"].rotation_euler = (R(-5.0 + 1.6 * s), R(1.4 * s), R(1.2 * s))
    p["hull"].location = (0, 0, 0.05 * s - 0.02)


def pose_fire(p, t):
    # tube launch: boat shivers and rolls on the 0.375 s clip
    kick = t / 0.12 if t < 0.12 else max(0.0, 1.0 - (t - 0.12) / 0.45)
    p["hull"].location = (0, -0.03 * kick, -0.02 * kick)
    p["hull"].rotation_euler = (R(2.0 * kick), 0, R(1.2 * kick))


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "silent.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "silent.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "silent.blend"), "+ silent.glb")
