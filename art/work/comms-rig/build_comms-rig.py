"""Build the coalition comms-rig: wheeled support rig with scanning dish.

Run:
  blender --background --factory-startup --python build_comms-rig.py

Outputs (next to this file): comms-rig.blend, comms-rig.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/glaive/build_glaive.py — hull geometry skinned to a
'hull' bone; the dish is a second skinned bone ('dish', child of hull) that
the pose functions rotate as a scan. No weapon (support role: marks enemies),
so no Turret/Barrel part nodes.

Comms-rig cues: 4-wheel light truck chassis (countable: 4), tall antenna
mast (countable: 1), parabolic dish with feed glow (countable: 1).

Coordinate contract (same as glaive):
  - Blender Z-up, origin at ground level. Parts authored facing -Y, rest
    pose flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~3.0 m long, ~1.8 m wide, ~2.6 m high (mast head).
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("CommsRig")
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


mat_hull = pbr("coalition_hull", (0.36, 0.48, 0.46), metallic=0.35, rough=0.55)
mat_plate = pbr("coalition_plate", (0.38, 0.50, 0.48), metallic=0.45, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.5)
mat_gun = pbr("coalition_gun", (0.10, 0.12, 0.12), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0.30), (0, -1.1, 0.30), None, 0),
    ("dish", (0, 0.45, 1.62), (0, 0.45, 1.92), "hull", 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("comms-rig_arm")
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
    # 4 wheels (countable cue: 4); axle along X via ry=90
    ("hull", mat_dark, "cyl", (0.30, 0.20, 16, 0, 90, 0), (0.72, -0.85, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.20, 16, 0, 90, 0), (-0.72, -0.85, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.20, 16, 0, 90, 0), (0.72, 0.75, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.20, 16, 0, 90, 0), (-0.72, 0.75, 0.30), None),
    # truck chassis + cab
    ("hull", mat_hull, "box", (1.15, 2.30, 0.30), (0, 0, 0.48), "bevel03"),
    ("hull", mat_plate, "box", (0.90, 0.75, 0.55), (0, -0.72, 0.88), "bevel03"),
    ("hull", mat_dark, "box", (0.70, 0.30, 0.30), (0, -1.05, 0.95), None),  # windscreen band
    # flatbed + equipment locker
    ("hull", mat_hull, "box", (1.00, 1.10, 0.24), (0, 0.42, 0.72), None),
    ("hull", mat_dark, "box", (0.85, 0.40, 0.30), (0, 0.85, 0.88), None),
    # antenna mast (countable cue: 1) + base + glow tip
    ("hull", mat_gun, "cyl", (0.045, 0.90, 10), (0, 0.45, 1.20), None),
    ("hull", mat_plate, "cyl", (0.10, 0.14, 10), (0, 0.45, 0.86), None),
    ("hull", mat_glow, "cyl", (0.055, 0.06, 10), (0, 0.45, 1.68), None),
    # dish: parabola approximated by a shallow cone + feed glow (countable: 1 dish)
    ("dish", mat_plate, "cone", (0.34, 0.10, 0.16, 14), (0, 0.45, 1.92), "dish"),
    ("dish", mat_glow, "cyl", (0.035, 0.14, 8), (0, 0.45, 2.00), "dishfeed"),
    # sensor glow on the nose
    ("hull", mat_glow, "box", (0.10, 0.06, 0.08), (0, -1.12, 0.70), None),
    # team_accent slot (neutral, runtime-tinted): cab stripe + bed edge
    ("hull", mat_accent, "box", (0.06, 0.60, 0.22), (0.46, -0.72, 0.92), None),
    ("hull", mat_accent, "box", (1.02, 0.07, 0.10), (0, -0.14, 0.86), None),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
    if pr == "cone":
        a = tuple(a) + (0, 0, 0)  # pad: (r1, r2, depth, verts[, rx, ry, rz])
        return (a[0], a[1], a[2], a[3], -a[4], -a[5], a[6])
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
        if any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
        if any(args[4:7]):
            o.rotation_euler = (math.radians(args[4]), math.radians(args[5]), math.radians(args[6]))
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "dish":
            o.rotation_euler = (math.radians(-90), 0, 0)  # dish faces forward (-Y authored)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.object.shade_smooth()
    assert o is not None, primitive
    if tag == "dishfeed":
        o.rotation_euler = (math.radians(-90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))


def _join(bones, mesh_name):
    objs = [o for bn, o in created if bn in bones]
    assert objs, mesh_name
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    m = bpy.context.active_object
    m.name = m.data.name = mesh_name
    return m


mesh_obj = _join({"hull"}, "CommsRig")
dish_obj = _join({"dish"}, "CommsRigDish")

bpy.ops.object.select_all(action='DESELECT')
for m in (mesh_obj, dish_obj):
    m.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
weighted += sum(1 for v in dish_obj.data.vertices if v.groups)
total = len(mesh_obj.data.vertices) + len(dish_obj.data.vertices)
print(f"SKIN groups={len(mesh_obj.vertex_groups) + len(dish_obj.vertex_groups)} weighted={weighted} meshverts={total}")
assert weighted == total, "skinning lost vertices on bind"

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
    # engine idle + slow dish scan (dish bone yaw sweeps)
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.008 * s)
    p["hull"].rotation_euler = (R(0.5 * math.sin(t * math.pi)), 0, R(0.7 * s))
    p["dish"].rotation_euler = (0, 0, R(38 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.022 * abs(math.sin(cyc)) - 0.010)
    p["hull"].rotation_euler = (R(1.8 * math.sin(cyc + 1.0)), R(2.2 * s), 0)
    p["dish"].rotation_euler = (0, 0, R(26 * math.sin(cyc * 2)))


def pose_fire(p, t):
    # mark pulse: dish snaps to a hard scan beat on the 0.375 s clip
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["dish"].rotation_euler = (0, 0, R(-30 * kick))
    p["hull"].rotation_euler = (R(1.0 * kick), 0, 0)
    p["hull"].location = (0, 0, 0.012 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "comms-rig.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, dish_obj):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "comms-rig.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "comms-rig.blend"), "+ comms-rig.glb")
