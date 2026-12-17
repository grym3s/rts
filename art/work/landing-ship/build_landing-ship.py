"""Build the coalition landing-ship: sea transport with bow ramp.

Run: blender --background --factory-startup --python build_landing-ship.py
Outputs (next to this file): landing-ship.blend, landing-ship.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/gunboat/build_gunboat.py — skinned bones root/hull/
bridge (no turret/barrel: transport role, FindPart returns null and the
renderer skips aim/recoil). The bow ramp is hull geometry in the raised
beachhead position.

Landing-ship cues: flat transport deck with container stacks (countable:
4 containers), bow ramp plate (countable: 1), aft bridge island, twin
stern engine glows. Sea-transport role: 10 cargo slots, lands on shore.

Coordinate contract (same as gunboat):
  - Blender Z-up, origin at the waterline, unit faces -Y (authored),
    flipped to +Y via _fy before rigging.
  - glTF export +Y up: Godot sees forward = -Z, waterline at y=0.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~18 m hull, ~4.5 m bridge top.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("LandingShip")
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
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.2)
mat_cont = pbr("container_steel", (0.30, 0.40, 0.38), metallic=0.3, rough=0.65)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0), (0, 0, 1), "root", 0),
    ("bridge", (0, 5.6, 1.5), (0, 5.6, 3.6), "hull", 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("landing-ship_arm")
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

PARTS = [
    # broad transport hull: main strake + submerged body + blunt bow
    ("hull", mat_hull, "box", (4.2, 14.0, 1.6), (0, 0.6, 0.35), "bevel10"),
    ("hull", mat_under, "box", (3.6, 12.0, 1.3), (0, 0.6, -0.8), "bevel10"),
    ("hull", mat_hull, "box", (3.6, 1.6, 1.4), (0, -7.0, 0.4), "bow"),
    ("hull", mat_deck, "box", (3.8, 13.0, 0.16), (0, 0.6, 1.22), None),
    ("hull", mat_accent, "box", (4.25, 12.5, 0.15), (0, 0.6, 0.58), None),
    # bow ramp (countable cue: 1): raised beachhead plate
    ("hull", mat_dark, "box", (3.2, 2.6, 0.18), (0, -6.0, 1.6), "ramp"),
    ("hull", mat_dark, "cyl", (0.09, 3.2, 8, 0, 90, 0), (0, -6.0, 1.35), "ramp_hinge"),
    # container stacks on the deck (countable cue: 4 containers)
    ("hull", mat_cont, "box", (1.5, 2.2, 1.3), (-0.9, 1.4, 1.95), "bevel025"),
    ("hull", mat_cont, "box", (1.5, 2.2, 1.3), (0.9, 1.4, 1.95), "bevel025"),
    ("hull", mat_cont, "box", (1.5, 2.2, 1.3), (-0.9, -1.4, 1.95), "bevel025"),
    ("hull", mat_cont, "box", (1.5, 2.2, 1.3), (0.9, -1.4, 1.95), "bevel025"),
    ("hull", mat_accent, "box", (1.52, 0.14, 0.30), (-0.9, 0.28, 1.95), None),
    ("hull", mat_accent, "box", (1.52, 0.14, 0.30), (0.9, -2.52, 1.95), None),
    # aft bridge island (countable cue: 1) + mast
    ("bridge", mat_hull, "box", (2.6, 2.2, 2.0), (0, 5.6, 2.5), "bevel03"),
    ("bridge", mat_glow, "box", (2.0, 0.06, 0.5), (0, 4.44, 3.1), None),
    ("bridge", mat_dark, "cyl", (0.07, 1.4, 8), (0, 6.0, 4.1), None),
    ("bridge", mat_accent, "box", (0.45, 0.45, 0.12), (0, 5.6, 3.56), None),
    # stern engine glows (countable cue: 2)
    ("hull", mat_glow, "cylx", (0.22, 0.30, 10), (1.0, 7.35, 0.4), None),
    ("hull", mat_glow, "cylx", (0.22, 0.30, 10), (-1.0, 7.35, 0.4), None),
    ("hull", mat_dark, "box", (3.4, 0.5, 0.6), (0, 7.2, 0.9), None),
]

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
            o.rotation_euler = (0, math.radians(5), 0)
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "ramp":
            o.rotation_euler = (math.radians(-35), 0, 0)  # raised beachhead position
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if len(args) > 3 and any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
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

bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "LandingShip"
mesh_obj.data.name = "LandingShip"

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
    p["hull"].rotation_euler = (R(0.6 * math.sin(cyc)), R(1.0 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.06 * math.sin(cyc + 0.4))


def pose_move(p, t):
    cyc = t * 2 * math.pi * 3
    p["hull"].rotation_euler = (R(-1.8 + 0.5 * math.sin(cyc)), R(0.8 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.09 * math.sin(cyc) + 0.04)


def pose_fire(p, t):
    # signal flare beat: hull settles and shivers (no main gun on a transport)
    kick = t / 0.15 if t < 0.15 else max(0.0, 1.0 - (t - 0.15) / 0.50)
    p["hull"].rotation_euler = (R(0.9 * kick), R(0.7 * math.sin(t * 2 * math.pi)) * kick, 0)
    p["hull"].location = (0, 0, -0.03 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "landing-ship.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "landing-ship.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "landing-ship.blend"), "+ landing-ship.glb")
