"""Build the coalition recon buggy: 4-wheel scout car with pintle autocannon.

Run:
  blender --background --factory-startup --python build_recon-buggy.py

Outputs (next to this file): recon-buggy.blend, recon-buggy.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/glaive/build_glaive.py — hull geometry skinned to a
single 'hull' bone; Turret and Barrel are plain part nodes (empties named
'Turret'/'Barrel', Barrel nested under Turret) with their geometry parented
under them, so ModelRegistry.FindPart finds Node3D children by name and the
renderer's runtime turret aim and barrel recoil move the geometry.

Recon-buggy cues: open-top buggy chassis, 4 large wheels (countable: 4),
roll cage, low pintle autocannon on a small turret ring, 1 sensor node.

Coordinate contract (same as glaive):
  - Blender Z-up, origin at ground level. Parts authored facing -Y, rest
    pose flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~2.6 m long, ~1.8 m wide, ~1.3 m high (roll cage).
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("ReconBuggy")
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
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("recon-buggy_arm")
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
# cyl args: (r, depth, verts, rx, ry, rz) degrees.
TURRET_PIVOT = (0, -0.10, 0.92)
BARREL_PIVOT = (0, -0.42, 1.02)

PARTS = [
    # 4 large wheels (countable cue: 4); axle along X via ry=90
    ("hull", mat_dark, "cyl", (0.34, 0.22, 16, 0, 90, 0), (0.78, -0.78, 0.34), None),
    ("hull", mat_dark, "cyl", (0.34, 0.22, 16, 0, 90, 0), (-0.78, -0.78, 0.34), None),
    ("hull", mat_dark, "cyl", (0.34, 0.22, 16, 0, 90, 0), (0.78, 0.72, 0.34), None),
    ("hull", mat_dark, "cyl", (0.34, 0.22, 16, 0, 90, 0), (-0.78, 0.72, 0.34), None),
    # low open-top chassis
    ("hull", mat_hull, "box", (1.20, 2.10, 0.34), (0, 0, 0.52), "bevel03"),
    # nose wedge
    ("hull", mat_plate, "box", (0.95, 0.70, 0.26), (0, -0.85, 0.66), None),
    # seat bucket + dash
    ("hull", mat_dark, "box", (0.44, 0.40, 0.30), (0, 0.18, 0.78), None),
    ("hull", mat_dark, "box", (0.50, 0.16, 0.20), (0, -0.32, 0.80), None),
    # roll cage (4 posts + top hoop)
    ("hull", mat_plate, "cyl", (0.035, 0.62, 8), (0.48, -0.30, 0.95), None),
    ("hull", mat_plate, "cyl", (0.035, 0.62, 8), (-0.48, -0.30, 0.95), None),
    ("hull", mat_plate, "cyl", (0.035, 0.62, 8), (0.48, 0.42, 0.95), None),
    ("hull", mat_plate, "cyl", (0.035, 0.62, 8), (-0.48, 0.42, 0.95), None),
    ("hull", mat_plate, "box", (1.00, 0.07, 0.07), (0, -0.30, 1.26), None),
    ("hull", mat_plate, "box", (1.00, 0.07, 0.07), (0, 0.42, 1.26), None),
    ("hull", mat_plate, "box", (0.07, 0.79, 0.07), (0.48, 0.06, 1.26), None),
    ("hull", mat_plate, "box", (0.07, 0.79, 0.07), (-0.48, 0.06, 1.26), None),
    # rear engine deck + exhaust glow
    ("hull", mat_hull, "box", (0.90, 0.55, 0.26), (0, 0.72, 0.76), None),
    ("hull", mat_glow, "box", (0.16, 0.08, 0.14), (0.30, 1.00, 0.78), None),
    # sensor node (coalition countable cue: 1 emissive sensor)
    ("hull", mat_glow, "box", (0.10, 0.06, 0.08), (0, -0.88, 0.84), None),
    # turret ring + gun mount
    ("turret", mat_plate, "cyl", (0.22, 0.10, 12), (0, -0.10, 0.90), None),
    ("turret", mat_dark, "box", (0.16, 0.22, 0.12), (0, -0.24, 1.00), None),
    # pintle autocannon: tube + muzzle brake
    ("barrel", mat_gun, "cyl", (0.045, 0.62, 12, 90, 0, 0), (0, -0.62, 1.02), None),
    ("barrel", mat_gun, "cyl", (0.06, 0.10, 12, 90, 0, 0), (0, -0.36, 1.02), None),
    # team_accent slot (neutral, runtime-tinted): nose plate + turret stripe
    ("hull", mat_accent, "box", (0.06, 0.60, 0.20), (0, -1.06, 0.66), None),
    ("turret", mat_accent, "box", (0.46, 0.08, 0.06), (0, -0.10, 0.97), None),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
    if pr == "cone":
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


def _empty(name, loc, parent):
    e = bpy.data.objects.new(name, None)
    e.empty_display_size = 0.25
    link(e)
    e.location = loc
    e.parent = parent
    bpy.context.view_layer.update()
    e.matrix_parent_inverse = parent.matrix_world.inverted()
    return e


mesh_obj = _join({"hull"}, "ReconBuggy")
bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

turret_node = _empty("Turret", _fy(TURRET_PIVOT), rig)
barrel_node = _empty("Barrel", _fy(BARREL_PIVOT), turret_node)
turret_mesh = _join({"turret"}, "ReconBuggyTurret")
barrel_mesh = _join({"barrel"}, "ReconBuggyBarrel")
bpy.context.view_layer.update()
for pm, node in ((turret_mesh, turret_node), (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()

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
    # engine idle: slow chassis bob (turret aim is runtime-driven)
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.010 * s)
    p["hull"].rotation_euler = (R(0.5 * math.sin(t * math.pi)), 0, R(0.8 * s))


def pose_move(p, t):
    # fast transit: suspension bob, chassis lean, track vibration
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.028 * abs(math.sin(cyc)) - 0.012)
    p["hull"].rotation_euler = (R(2.2 * math.sin(cyc + 1.0)), R(2.4 * s), 0)


def pose_fire(p, t):
    # chassis kick on shot; barrel recoil itself is runtime-driven
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].location = (0, -0.025 * kick, 0)
    p["hull"].rotation_euler = (R(1.6 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "recon-buggy.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "recon-buggy.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "recon-buggy.blend"), "+ recon-buggy.glb")
