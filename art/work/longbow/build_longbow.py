"""Build the coalition longbow: bombardment ship with heavy bow turret.

Run: blender --background --factory-startup --python build_longbow.py
Outputs (next to this file): longbow.blend, longbow.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/gunboat/build_gunboat.py — skinned bones root/hull/
bridge/turret/barrel; FindPart locates Turret/Barrel bones by name. The
aft secondary turret is hull geometry only (one skinned turret bone).

Longbow cues: heavy bow turret (countable: 1 skinned Turret+Barrel), aft
secondary turret (visual), radar mast with glow dish, funnel, waterline
accent stripe. Bombardment role: long-range, slow, heavy guns.

Coordinate contract (same as gunboat):
  - Blender Z-up, origin at the waterline, unit faces -Y (authored),
    flipped to +Y via _fy before rigging.
  - glTF export +Y up: Godot sees forward = -Z, waterline at y=0.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~20 m hull, ~4.5 m superstructure top.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Longbow")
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


mat_hull = pbr("coalition_hull", (0.36, 0.48, 0.46), metallic=0.4, rough=0.55)
mat_under = pbr("hull_underwater", (0.12, 0.16, 0.16), metallic=0.3, rough=0.7)
mat_deck = pbr("deck_steel", (0.22, 0.26, 0.25), metallic=0.4, rough=0.6)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_turret = pbr("turret_steel", (0.24, 0.32, 0.30), metallic=0.55, rough=0.45)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.2)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# ---------------------------------------------------------------- skeleton (authored -Y; flipped)
BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0), (0, 0, 1), "root", 0),
    ("bridge", (0, -1.6, 1.5), (0, -1.6, 3.4), "hull", 0),
    ("turret", (0, -4.6, 1.2), (0, -4.6, 2.5), "hull", 0),
    ("barrel", (0, -5.2, 2.0), (0, -7.6, 2.0), "turret", 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("longbow_arm")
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
# 'cylx' = cylinder along -Y (barrels). bevel tags: bevel025/03/10.
PARTS = [
    # hull: main strake + submerged body + bow taper + deck
    ("hull", mat_hull, "box", (3.8, 14.0, 1.7), (0, 0.4, 0.35), "bevel10"),
    ("hull", mat_under, "box", (3.2, 12.5, 1.4), (0, 0.4, -0.9), "bevel10"),
    ("hull", mat_hull, "box", (2.8, 2.8, 1.5), (0, -7.6, 0.4), "bow"),
    ("hull", mat_hull, "box", (2.4, 2.4, 1.2), (0, -7.5, -0.7), "bow_taper"),
    ("hull", mat_deck, "box", (3.3, 13.0, 0.18), (0, 0.4, 1.28), None),
    ("hull", mat_accent, "box", (3.85, 12.0, 0.16), (0, 0.4, 0.62), None),
    # aft secondary turret (visual only) + magazine
    ("hull", mat_turret, "cyl", (0.75, 0.65, 12), (0, 5.6, 1.7), None),
    ("hull", mat_turret, "box", (0.5, 0.65, 0.4), (0, 5.45, 2.1), "bevel025"),
    ("hull", mat_dark, "cylx", (0.11, 1.5, 10), (0, 4.6, 2.05), None),
    ("hull", mat_dark, "box", (1.8, 1.6, 0.6), (0, 6.9, 1.6), "bevel025"),
    # funnel + radar mast with glow dish
    ("hull", mat_dark, "cyl", (0.32, 1.3, 10), (0.9, 2.8, 2.0), None),
    ("hull", mat_dark, "cyl", (0.07, 1.9, 8), (-0.9, 2.8, 2.4), None),
    ("hull", mat_glow, "cyl", (0.30, 0.08, 12), (-0.9, 2.8, 3.3), "dish"),
    # bridge block (forward superstructure)
    ("bridge", mat_hull, "box", (2.8, 2.6, 1.9), (0, -1.6, 2.4), "bevel03"),
    ("bridge", mat_glow, "box", (2.2, 0.06, 0.5), (0, -2.96, 3.0), None),
    ("bridge", mat_dark, "cyl", (0.07, 1.5, 8), (0, -1.2, 4.1), None),
    ("bridge", mat_accent, "box", (0.5, 0.5, 0.12), (0, -1.6, 3.42), None),
    # bow turret: ring + housing + mantlet (skinned Turret bone)
    ("turret", mat_accent, "cyl", (1.25, 0.14, 12), (0, -4.6, 1.36), None),
    ("turret", mat_turret, "cyl", (1.15, 0.95, 12), (0, -4.6, 1.75), None),
    ("turret", mat_turret, "box", (0.8, 1.0, 0.55), (0, -4.95, 2.25), "bevel025"),
    # barrel: long gun + muzzle brake (skinned Barrel bone)
    ("barrel", mat_dark, "cylx", (0.17, 3.0, 10), (0, -6.5, 2.0), None),
    ("barrel", mat_dark, "cylx", (0.26, 0.5, 10), (0, -7.9, 2.0), None),
    ("barrel", mat_glow, "cylx", (0.10, 0.14, 10), (0, -8.18, 2.0), None),
]


def _fargs(pr, a):
    if pr == "cylx":
        return a  # handled inline (rotation 90 deg about X)
    return a


created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag in ("bevel025", "bevel03", "bevel10"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel10": 0.1}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        if tag == "bow":
            o.rotation_euler = (0, math.radians(6), 0)
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "bow_taper":
            for v in o.data.vertices:
                if v.co.y < 0:
                    v.co.x *= 0.35
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "dish":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cylx":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        o.rotation_euler = (math.radians(90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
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
mesh_obj.name = "Longbow"
mesh_obj.data.name = "Longbow"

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
    cyc = t * 2 * math.pi
    p["hull"].rotation_euler = (R(0.7 * math.sin(cyc)), R(1.1 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.06 * math.sin(cyc + 0.4))
    p["turret"].rotation_euler = (0, R(10 * math.sin(cyc * 0.5)), 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi * 3
    p["hull"].rotation_euler = (R(-2.2 + 0.5 * math.sin(cyc)), R(0.8 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.09 * math.sin(cyc) + 0.04)
    p["turret"].rotation_euler = (0, R(2 * math.sin(cyc * 0.5)), 0)


def pose_fire(p, t):
    kick = t / 0.12 if t < 0.12 else max(0.0, 1.0 - (t - 0.12) / 0.45)
    p["barrel"].rotation_euler = (R(7 * kick), 0, 0)  # muzzle rise on recoil
    p["hull"].rotation_euler = (R(1.1 * kick), 0, 0)
    p["hull"].location = (0, 0, -0.04 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "longbow.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "longbow.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "longbow.blend"), "+ longbow.glb")
