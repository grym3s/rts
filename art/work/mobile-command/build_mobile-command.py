"""Build the MobileCommand (Coalition heavy wheeled MCV rig) — stylized Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_mobile-command.py

Outputs (next to this file): mobile-command.blend, mobile-command.glb

Authoring is fully procedural (no external references). Original design.

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at tracks/footprint). Parts are
    authored facing -Y, then the rest pose is mirrored across the XZ plane
    (Y -> -Y) to face +Y. This is a mirror, not a 180 deg rotation.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
    Verified by a muzzle landmark probe on the exported GLB and a Godot import probe.
  - Single skinned mesh 'MobileCommand'; one vertex group per bone, whole-part weights.
  - Bones: root, crane, deck — crane folds a payload module over the deck.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: heavy MCV scale ~4.2m long x 2.4m wide x 3.0m high (docs/readability.md).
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

COLLECTION = bpy.data.collections.new("MobileCommand")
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
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("deck", (0, 0.65, 1.75), (0, 1.55, 1.75), "root", 0),
    ("crane", (0, -0.45, 2.05), (0, -1.6, 2.9), "root", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("mobile-command_arm")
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
    # heavy wheeled chassis (4 wheels: 2 axles)
    ("root", mat_dark, "cyl", (0.42, 0.30, 14, 0, 90, 0), (1.05, -1.15, 0.42), None),
    ("root", mat_dark, "cyl", (0.42, 0.30, 14, 0, 90, 0), (-1.05, -1.15, 0.42), None),
    ("root", mat_dark, "cyl", (0.42, 0.30, 14, 0, 90, 0), (1.05, 1.05, 0.42), None),
    ("root", mat_dark, "cyl", (0.42, 0.30, 14, 0, 90, 0), (-1.05, 1.05, 0.42), None),
    ("root", mat_hull, "box", (2.1, 4.2, 0.85), (0, 0, 0.85), "bevel03"),
    # angular superstructure (coalition faceted block, forward cab)
    ("root", mat_plate, "box", (1.8, 1.2, 0.95), (0, -1.25, 1.70), "bevel04"),
    ("root", mat_hull, "box", (1.9, 2.2, 0.70), (0, 0.65, 1.65), None),
    # glow sensor mast (countable cue: 1 mast + 2 node lights)
    ("root", mat_gun, "cyl", (0.05, 1.0, 8, 0, 0, 0), (0.85, -1.55, 2.55), None),
    ("root", mat_glow, "ico", (0.09,), (0.85, -1.55, 3.10), None),
    ("root", mat_glow, "box", (0.12, 0.12, 0.06), (0.85, -1.55, 2.65), None),
    # deck (landing deck module, rides deck bone)
    ("deck", mat_plate, "box", (1.6, 1.4, 0.30), (0, 1.10, 1.88), None),
    ("deck", mat_dark, "box", (1.64, 0.14, 0.34), (0, 0.42, 1.88), None),
    # crane (boom + hook module, rides crane bone; folds over deck on fire)
    # Boom aligns along the crane bone: pivot head (0,-0.45,2.05), direction
    # (0,-0.807,0.597). Rotating the cylinder 54 deg about Blender X keeps it in
    # the Y/Z plane (rotating about Y would tilt it along exported X). End point
    # (0,-1.98,3.18) lands inside the hook block box at (0,-1.75,3.25).
    ("crane", mat_gun, "cyl", (0.08, 1.9, 8, 54, 0, 0), (0, -1.22, 2.62), None),
    ("crane", mat_plate, "box", (0.45, 0.6, 0.45), (0, -1.75, 3.25), None),
    ("crane", mat_dark, "cyl", (0.035, 0.55, 8, 0, 0, 0), (0, -1.75, 2.95), None),
    # team_accent slot (neutral, runtime-tinted): hull band + superstructure stripe
    ("root", mat_accent, "box", (2.12, 0.16, 0.75), (0, -0.45, 0.95), None),
    ("root", mat_accent, "box", (0.14, 1.1, 0.85), (0.93, -1.25, 1.70), None),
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

# join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "MobileCommand"
mesh_obj.data.name = "MobileCommand"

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
    p["root"].location = (0, 0, 0.008 * s)
    p["root"].rotation_euler = (R(0.6 * math.sin(t * math.pi)), R(0.8 * s), 0)
    p["crane"].rotation_euler = (R(2.0 * math.sin(t * math.pi + 1.0)), 0, R(3 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["root"].location = (0, 0, 0.02 * abs(math.sin(cyc)) - 0.01)
    p["root"].rotation_euler = (R(2.0 * math.sin(cyc + 1.1)), R(2.6 * s), 0)
    p["crane"].rotation_euler = (R(-3 * math.sin(cyc + 1.1)), R(-2 * s), R(-2 * s))


def pose_fire(p, t):
    # fire == crane deploy: boom swings down over the deck, module lowers
    kick = t / 0.15 if t < 0.15 else max(0.0, 1.0 - (t - 0.15) / 0.5)
    p["crane"].rotation_euler = (R(-28 * kick), 0, 0)
    p["deck"].rotation_euler = (R(4 * kick), 0, 0)
    p["root"].location = (0, 0, -0.02 * kick)

actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "mobile-command.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "mobile-command.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "mobile-command.blend"), "+ mobile-command.glb")
