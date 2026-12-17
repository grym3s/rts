"""Build the coalition falcon: air-interceptor jet (vanguard-jet pattern).

Run:
  blender --background --factory-startup --python build_falcon.py

Outputs (next to this file): falcon.blend, falcon.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/vanguard-jet/build_vanguard-jet.py — single rigid
'hull' bone; a strike jet has no turret, barrel or rotor, so ModelRegistry
returns null for those parts and the renderer skips aim/recoil/spin.

Falcon cues: swept delta wings (countable: 2), twin canted fins (countable:
2), twin emissive engine nozzles (countable: 2), nose cannon glow.
Interceptor role: thin wings, speed 8.

Coordinate contract (same as vanguard-jet):
  - Blender Z-up, origin at ground level. Parts authored facing -Y, then
    flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~3.6 m long, ~4.2 m wing span, ~1.1 m high.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Falcon")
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


mat_hull = pbr("coalition_hull", (0.36, 0.48, 0.46), metallic=0.4, rough=0.5)
mat_plate = pbr("coalition_plate", (0.38, 0.50, 0.48), metallic=0.5, rough=0.42)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.25, rough=0.55)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.8)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0.45), (0, -1.1, 0.45), None, 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("falcon_arm")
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
    # fuselage: nose cone + body + spine
    ("hull", mat_plate, "cone", (0.22, 0.06, 0.95, 10), (0, -1.55, 0.52), "nose"),
    ("hull", mat_hull, "box", (0.46, 2.30, 0.42), (0, 0.0, 0.52), "bevel04"),
    ("hull", mat_plate, "box", (0.30, 1.10, 0.20), (0, 0.35, 0.78), "bevel03"),
    # cockpit canopy glow
    ("hull", mat_glow, "box", (0.22, 0.55, 0.12), (0, -0.75, 0.76), None),
    # swept delta wings (countable cue: 2); sweep via rz rotation about Z
    ("hull", mat_plate, "box", (1.85, 0.85, 0.08), (0.95, 0.35, 0.50), "wing_r"),
    ("hull", mat_plate, "box", (1.85, 0.85, 0.08), (-0.95, 0.35, 0.50), "wing_l"),
    # wingtip sensor blisters
    ("hull", mat_glow, "box", (0.08, 0.22, 0.08), (1.82, 0.42, 0.52), None),
    ("hull", mat_glow, "box", (0.08, 0.22, 0.08), (-1.82, 0.42, 0.52), None),
    # twin canted fins (countable cue: 2)
    ("hull", mat_plate, "box", (0.08, 0.62, 0.55), (0.30, 0.95, 0.85), "fin_r"),
    ("hull", mat_plate, "box", (0.08, 0.62, 0.55), (-0.30, 0.95, 0.85), "fin_l"),
    # twin engine nozzles (countable cue: 2) + glow cores
    ("hull", mat_dark, "cyl", (0.13, 0.34, 12), (0.17, 1.22, 0.52), "noz"),
    ("hull", mat_dark, "cyl", (0.13, 0.34, 12), (-0.17, 1.22, 0.52), "noz"),
    ("hull", mat_glow, "cyl", (0.09, 0.08, 12), (0.17, 1.40, 0.52), "noz"),
    ("hull", mat_glow, "cyl", (0.09, 0.08, 12), (-0.17, 1.40, 0.52), "noz"),
    # nose cannon glow (fixed forward gun)
    ("hull", mat_glow, "box", (0.07, 0.10, 0.07), (0, -1.98, 0.52), None),
    # team_accent slot (neutral, runtime-tinted): wing leading stripes
    ("hull", mat_accent, "box", (1.20, 0.10, 0.09), (0.95, -0.02, 0.51), None),
    ("hull", mat_accent, "box", (1.20, 0.10, 0.09), (-0.95, -0.02, 0.51), None),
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
    assert o is not None, primitive
    if tag == "nose":
        o.rotation_euler = (math.radians(90), 0, 0)  # cone axis along -Y (nose)
        bpy.ops.object.transform_apply(rotation=True)
    elif tag in ("wing_r", "wing_l"):
        o.rotation_euler = (0, 0, math.radians(-28 if tag == "wing_r" else 28))  # sweep
        bpy.ops.object.transform_apply(rotation=True)
    elif tag in ("fin_r", "fin_l"):
        o.rotation_euler = (0, math.radians(18 if tag == "fin_r" else -18), 0)  # cant outward
        bpy.ops.object.transform_apply(rotation=True)
    elif tag == "noz":
        o.rotation_euler = (math.radians(90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# join + bind (single rigid hull mesh)
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "Falcon"
mesh_obj.data.name = "Falcon"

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
    # airborne hover: gentle float, wing rock
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.035 * s)
    p["hull"].rotation_euler = (R(0.6 * math.sin(t * math.pi)), R(1.6 * s), R(0.9 * s))


def pose_move(p, t):
    # fast transit: bank into the turn, nose-down cruise attitude
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, -0.02 * abs(math.sin(cyc)), 0.045 * s)
    p["hull"].rotation_euler = (R(2.0), R(5.0 * s), R(3.0 * s))


def pose_fire(p, t):
    # cannon shudder on the 0.375 s clip
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].location = (0, -0.025 * kick, 0)
    p["hull"].rotation_euler = (R(1.4 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "falcon.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "falcon.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "falcon.blend"), "+ falcon.glb")
