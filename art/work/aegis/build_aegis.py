"""Build the coalition aegis: anti-air cruiser with AA turret + VLS cells.

Run: blender --background --factory-startup --python build_aegis.py
Outputs (next to this file): aegis.blend, aegis.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/gunboat/build_gunboat.py — skinned bones root/hull/
bridge/turret/barrel; FindPart locates Turret/Barrel bones by name.

Aegis cues: twin AA turret (countable: 1 skinned Turret + Barrel; launch
rails are turret geometry), VLS glow cells on the foredeck (countable: 6),
rotating radar mast with glow dish, bridge block. Anti-air role: radar +
launchers, not guns — the Barrel node is the ready tube.

Coordinate contract (same as gunboat):
  - Blender Z-up, origin at the waterline, unit faces -Y (authored),
    flipped to +Y via _fy before rigging.
  - glTF export +Y up: Godot sees forward = -Z, waterline at y=0.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~16 m hull, ~5 m mast top.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Aegis")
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

BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0), (0, 0, 1), "root", 0),
    ("bridge", (0, 1.2, 1.5), (0, 1.2, 3.6), "hull", 0),
    ("turret", (0, -3.8, 1.2), (0, -3.8, 2.6), "hull", 0),
    ("barrel", (0, -4.3, 2.3), (0, -6.3, 2.7), "turret", 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("aegis_arm")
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
    # hull: main strake + submerged body + bow taper + deck
    ("hull", mat_hull, "box", (3.2, 12.0, 1.5), (0, 0.3, 0.35), "bevel10"),
    ("hull", mat_under, "box", (2.8, 10.5, 1.2), (0, 0.3, -0.8), "bevel10"),
    ("hull", mat_hull, "box", (2.3, 2.4, 1.3), (0, -6.4, 0.4), "bow"),
    ("hull", mat_hull, "box", (2.0, 2.0, 1.0), (0, -6.3, -0.6), "bow_taper"),
    ("hull", mat_deck, "box", (2.9, 11.0, 0.16), (0, 0.3, 1.18), None),
    ("hull", mat_accent, "box", (3.25, 10.0, 0.15), (0, 0.3, 0.58), None),
    # VLS glow cells on the foredeck (countable cue: 6)
    ("hull", mat_dark, "box", (1.4, 1.4, 0.30), (0, -4.9, 1.42), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (-0.4, -5.3, 1.60), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (0.0, -5.3, 1.60), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (0.4, -5.3, 1.60), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (-0.4, -4.9, 1.60), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (0.0, -4.9, 1.60), None),
    ("hull", mat_glow, "box", (0.36, 0.36, 0.10), (0.4, -4.9, 1.60), None),
    # radar mast with glow dish (aft)
    ("hull", mat_dark, "cyl", (0.09, 2.4, 8), (0, 3.4, 2.6), None),
    ("hull", mat_glow, "box", (1.1, 0.10, 0.5), (0, 3.4, 3.7), "dish"),
    ("hull", mat_dark, "cyl", (0.30, 1.1, 10), (0.9, 2.2, 1.9), None),
    # bridge block (aft superstructure)
    ("bridge", mat_hull, "box", (2.4, 2.4, 2.1), (0, 1.2, 2.6), "bevel03"),
    ("bridge", mat_glow, "box", (1.9, 0.06, 0.5), (0, -0.04, 3.2), None),
    ("bridge", mat_accent, "box", (0.45, 0.45, 0.12), (0, 1.2, 3.72), None),
    # AA turret: ring + housing + twin launch rails (skinned Turret bone)
    ("turret", mat_accent, "cyl", (1.05, 0.13, 12), (0, -3.8, 1.30), None),
    ("turret", mat_turret, "cyl", (0.95, 0.9, 12), (0, -3.8, 1.70), None),
    ("turret", mat_turret, "box", (0.7, 0.85, 0.5), (0, -4.05, 2.2), "bevel025"),
    ("turret", mat_dark, "box", (0.16, 0.9, 0.16), (-0.30, -4.2, 2.42), "rail"),
    ("turret", mat_dark, "box", (0.16, 0.9, 0.16), (0.30, -4.2, 2.42), "rail"),
    # ready tube (skinned Barrel bone), elevated for AA
    ("barrel", mat_dark, "cylx", (0.11, 2.0, 10), (0, -5.2, 2.5), None),
    ("barrel", mat_glow, "cylx", (0.07, 0.12, 10), (0, -6.2, 2.5), None),
]


def _fargs(pr, a):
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
        if tag == "rail":
            o.rotation_euler = (math.radians(-18), 0, 0)  # elevated launch rails
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "dish":
            o.rotation_euler = (math.radians(90), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "cylx":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        o.rotation_euler = (math.radians(90), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
        if bone_name == "barrel":
            o.rotation_euler = (math.radians(72), 0, 0)  # elevated AA tube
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
mesh_obj.name = "Aegis"
mesh_obj.data.name = "Aegis"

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
    p["turret"].rotation_euler = (0, R(16 * math.sin(cyc * 0.5)), 0)  # AA scan


def pose_move(p, t):
    cyc = t * 2 * math.pi * 3
    p["hull"].rotation_euler = (R(-2.0 + 0.5 * math.sin(cyc)), R(0.9 * math.sin(cyc + 1.1)), 0)
    p["hull"].location = (0, 0, 0.09 * math.sin(cyc) + 0.04)
    p["turret"].rotation_euler = (0, R(5 * math.sin(cyc * 0.5)), 0)


def pose_fire(p, t):
    # launch flash: tube snaps up, hull settles on the 0.375 s clip
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["barrel"].rotation_euler = (R(-10 * kick), 0, 0)
    p["turret"].rotation_euler = (0, R(3 * math.sin(t * 2 * math.pi)), 0)
    p["hull"].rotation_euler = (R(1.0 * kick), 0, 0)
    p["hull"].location = (0, 0, -0.035 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "aegis.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "aegis.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "aegis.blend"), "+ aegis.glb")
