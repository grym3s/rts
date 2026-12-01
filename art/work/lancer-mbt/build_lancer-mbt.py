"""Build the LancerMBT (Coalition angular main battle tank) — stylized Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_lancer-mbt.py

Outputs (next to this file): lancer-mbt.blend, lancer-mbt.glb

Authoring is fully procedural (no external references). Original design.

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at tracks/footprint), unit faces -Y.
  - glTF export +Y up: Godot sees forward = -Z (unit's -Y Blender), ground at y=0.
  - Single skinned mesh 'LancerMBT'; one vertex group per bone, whole-part weights.
  - Bones: hull (root), turret, barrel — recoil on fire.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: MBT scale ~3.4m long x 1.9m wide x 1.7m high (docs/readability.md).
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

COLLECTION = bpy.data.collections.new("LancerMBT")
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


mat_hull = pbr("coalition_hull", (0.30, 0.40, 0.39), metallic=0.35, rough=0.55)
mat_plate = pbr("coalition_plate", (0.38, 0.50, 0.48), metallic=0.45, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15, emit=(0.35, 1.0, 0.75), emit_strength=2.5)
mat_gun = pbr("coalition_gun", (0.10, 0.12, 0.12), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.55, 0.55, 0.58), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg
BONES = [
    ("hull", (0, 0, 0.30), (0, -1.1, 0.30), None, 0),
    ("turret", (0, -0.30, 1.05), (0, -0.30, 1.45), "hull", 0),
    ("barrel", (0, -0.95, 1.25), (0, -2.55, 1.25), "turret", 0),
]

arm_data = bpy.data.armatures.new("lancer-mbt_arm")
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
    # tracks (dark, countable: 2 runs)
    ("hull", mat_dark, "box", (0.62, 3.3, 0.78), (0.95, 0, 0.42), None),
    ("hull", mat_dark, "box", (0.62, 3.3, 0.78), (-0.95, 0, 0.42), None),
    # lower hull
    ("hull", mat_hull, "box", (1.85, 3.4, 0.62), (0, 0, 0.55), "bevel03"),
    # angular stealth plates (coalition cue: chamfered side armour)
    ("hull", mat_plate, "box", (0.5, 2.9, 0.30), (0.95, -0.15, 0.95), None),
    ("hull", mat_plate, "box", (0.5, 2.9, 0.30), (-0.95, -0.15, 0.95), None),
    # front glacis wedge (raised, angled)
    ("hull", mat_plate, "box", (1.6, 1.15, 0.42), (0, -1.05, 0.98), None),
    # rear deck
    ("hull", mat_hull, "box", (1.5, 1.5, 0.50), (0, 0.95, 0.95), None),
    # turret: small angular faceted block + flat stealth top
    ("turret", mat_plate, "box", (1.05, 1.15, 0.48), (0, -0.30, 1.22), "bevel03"),
    ("turret", mat_hull, "box", (0.8, 0.9, 0.16), (0, -0.30, 1.50), None),
    # sensor array (coalition countable cue: 2 emissive sensor nodes)
    ("turret", mat_glow, "box", (0.10, 0.05, 0.09), (-0.28, -0.88, 1.30), None),
    ("turret", mat_glow, "box", (0.10, 0.05, 0.09), (0.28, -0.88, 1.30), None),
    # barrel: single long thin tube (countable cue: 1 barrel)
    ("barrel", mat_gun, "cyl", (0.07, 1.6, 12, 90, 0, 0), (0, -1.85, 1.25), None),
    ("barrel", mat_gun, "cyl", (0.09, 0.22, 12, 90, 0, 0), (0, -0.92, 1.25), None),
    # team_accent slot (neutral, runtime-tinted): front plate + side stripe
    ("hull", mat_accent, "box", (0.06, 1.1, 0.34), (0, -1.55, 0.80), None),
    ("turret", mat_accent, "box", (1.08, 0.10, 0.30), (0, -0.75, 1.22), None),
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
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel04": 0.04}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if args[3]:
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cone":
        bpy.ops.mesh.primitive_cone_add(radius1=args[0], radius2=args[1], depth=args[2], vertices=args[3], location=(0, 0, 0))
        o = bpy.context.active_object
        if args[4]:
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
mesh_obj.name = "LancerMBT"
mesh_obj.data.name = "LancerMBT"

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
    p["hull"].location = (0, 0, 0.008 * s)
    p["hull"].rotation_euler = (R(0.6 * math.sin(t * math.pi)), 0, R(1.0 * s))
    p["turret"].rotation_euler = (R(1.5 * math.sin(t * math.pi + 0.8)), 0, R(8 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.02 * abs(math.sin(cyc)) - 0.01)
    p["hull"].rotation_euler = (R(2.0 * math.sin(cyc + 1.0)), R(2.5 * s), 0)
    p["turret"].rotation_euler = (R(-1.0 * math.sin(cyc + 1.0)), R(-2.0 * s), R(-3 * s))


def pose_fire(p, t):
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["barrel"].location = (0, -0.12 * kick, 0)
    p["turret"].rotation_euler = (R(-2.5 * kick), 0, 0)
    p["hull"].location = (0, 0.02 * kick, 0)
    p["hull"].rotation_euler = (R(1.5 * kick), 0, 0)

actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "lancer-mbt.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "lancer-mbt.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "lancer-mbt.blend"), "+ lancer-mbt.glb")
