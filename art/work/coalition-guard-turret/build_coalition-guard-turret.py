"""Build the CoalitionGuardTurret (Coalition armored 1x1 defense turret) — stylized Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_coalition-guard-turret.py

Outputs (next to this file): coalition-guard-turret.blend, coalition-guard-turret.glb

Authoring is fully procedural (no external references). Original design.

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at tracks/footprint). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
    Verified by a muzzle landmark probe on the exported GLB and a Godot import probe.
  - Single skinned mesh 'CoalitionGuardTurret'; one vertex group per bone, whole-part weights.
  - Bones: base, turret, barrel — turret yaws, barrel recoils on fire.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: 1x1 cell footprint (1.0m x 1.0m), ~1.7m high (docs/readability.md).
  - Luminance: body colours stay in the >=0.42 body floor band; accents in the
    >=0.65 accent band (docs/readability.md).
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("CoalitionGuardTurret")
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


mat_hull = pbr("coalition_hull", (0.36, 0.48, 0.46), metallic=0.35, rough=0.55)
mat_plate = pbr("coalition_plate", (0.38, 0.50, 0.48), metallic=0.45, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15, emit=(0.35, 1.0, 0.75), emit_strength=2.5)
mat_gun = pbr("coalition_gun", (0.10, 0.12, 0.12), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg
BONES = [
    ("base", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("turret", (0, 0, 0.85), (0, 0, 1.25), "base", 0),
    ("barrel", (0, -0.30, 1.05), (0, -1.15, 1.05), "turret", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("coalition-guard-turret_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) | 'cone'(r1, r2, depth, verts, rx, ry, rz) | 'ico'(r)
PARTS = [
    # 1x1 armored base slab + faceted side armour
    ("base", mat_dark, "box", (1.0, 1.0, 0.35), (0, 0, 0.17), None),
    ("base", mat_hull, "box", (0.8, 0.8, 0.30), (0, 0, 0.50), "bevel03"),
    ("base", mat_plate, "box", (0.9, 0.16, 0.42), (0, -0.40, 0.62), None),
    ("base", mat_plate, "box", (0.9, 0.16, 0.42), (0, 0.40, 0.62), None),
    ("base", mat_plate, "box", (0.16, 0.76, 0.38), (0.40, 0, 0.62), None),
    ("base", mat_plate, "box", (0.16, 0.76, 0.38), (-0.40, 0, 0.62), None),
    # turret (faceted block on a stub)
    ("turret", mat_dark, "cyl", (0.22, 0.22, 10), (0, 0, 0.80), None),
    ("turret", mat_plate, "box", (0.62, 0.72, 0.48), (0, -0.08, 1.05), "bevel03"),
    ("turret", mat_hull, "box", (0.5, 0.55, 0.16), (0, -0.08, 1.32), None),
    # sensor bar (countable cue: 2 glow nodes + 1 barrel)
    ("turret", mat_glow, "box", (0.08, 0.06, 0.08), (-0.18, -0.48, 1.12), None),
    ("turret", mat_glow, "box", (0.08, 0.06, 0.08), (0.18, -0.48, 1.12), None),
    # barrel (single tube, rides barrel bone)
    ("barrel", mat_gun, "cyl", (0.07, 0.85, 12, 90, 0, 0), (0, -0.72, 1.05), None),
    ("barrel", mat_gun, "cyl", (0.09, 0.18, 12, 90, 0, 0), (0, -0.32, 1.05), None),
    # team_accent slot (neutral, runtime-tinted): turret band
    ("turret", mat_accent, "box", (0.64, 0.10, 0.34), (0, -0.44, 1.02), None),
    ("base", mat_accent, "box", (0.82, 0.10, 0.24), (0, -0.46, 0.48), None),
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
        if len(args) > 3 and any(args[3:6]):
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

# join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "CoalitionGuardTurret"
mesh_obj.data.name = "CoalitionGuardTurret"

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"


# actions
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
    s = math.sin(t * 2 * math.pi)
    p["base"].location = (0, 0, 0.004 * s)
    p["turret"].rotation_euler = (R(2.0 * math.sin(t * math.pi + 0.9)), 0, R(14 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["base"].location = (0, 0, 0.012 * abs(math.sin(cyc)) - 0.006)
    p["turret"].rotation_euler = (R(-2.0 * math.sin(cyc + 0.9)), R(3 * s), R(-10 * s))


def pose_fire(p, t):
    kick = t / 0.08 if t < 0.08 else max(0.0, 1.0 - (t - 0.08) / 0.35)
    p["barrel"].location = (0, -0.10 * kick, 0)
    p["turret"].rotation_euler = (R(3.0 * kick), 0, R(6 * kick))
    p["base"].location = (0, -0.015 * kick, 0.01 * kick)

actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 11, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "coalition-guard-turret.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "coalition-guard-turret.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "coalition-guard-turret.blend"), "+ coalition-guard-turret.glb")
