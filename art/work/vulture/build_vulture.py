"""Build the coalition vulture: stealth bomber (rigid hull, no part nodes).

Run: blender --background --factory-startup --python build_vulture.py
Outputs (next to this file): vulture.blend, vulture.glb

Authoring is fully procedural (no external references). Original design.
Rig pattern: art/work/vanguard-jet/build_vanguard-jet.py — single rigid
'hull' bone; a bomber has no turret, barrel or rotor, so ModelRegistry
returns null for those parts and the renderer skips aim/recoil/spin.

Vulture cues: blended flying-wing body (countable: 2 wings), twin buried
engine intakes with glow nozzles (countable: 2), ventral bomb-bay glow
strip. Stealth role: dark faceted surfaces, low profile, ground attack.

Coordinate contract (same as vanguard-jet):
  - Blender Z-up, origin at ground level. Parts authored facing -Y, then
    flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~7.5 m span, ~1.4 m high.
  - Actions: idle 48f / move 24f / fire 9f (0.375 s <= 0.40 s ship cap) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Vulture")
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


mat_hull = pbr("stealth_hull", (0.10, 0.14, 0.14), metallic=0.45, rough=0.45)
mat_plate = pbr("stealth_plate", (0.16, 0.22, 0.21), metallic=0.5, rough=0.4)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.25, rough=0.55)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.6)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0.50), (0, -1.2, 0.50), None, 0),
]


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("vulture_arm")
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
    # blended centre body (faceted stealth profile)
    ("hull", mat_hull, "box", (1.30, 4.60, 0.55), (0, 0.10, 0.55), "bevel10"),
    ("hull", mat_plate, "box", (0.90, 2.20, 0.35), (0, -1.10, 0.85), "bevel04"),  # spine hump
    ("hull", mat_dark, "box", (0.55, 0.90, 0.16), (0, -1.75, 1.02), None),          # cockpit shade
    ("hull", mat_glow, "box", (0.40, 0.50, 0.08), (0, -1.80, 0.98), None),          # cockpit glow
    # swept wings (countable cue: 2); sweep via rz rotation about Z
    ("hull", mat_plate, "box", (3.10, 1.90, 0.16), (1.70, 0.55, 0.52), "wing_r"),
    ("hull", mat_plate, "box", (3.10, 1.90, 0.16), (-1.70, 0.55, 0.52), "wing_l"),
    # wingtip rails
    ("hull", mat_dark, "box", (0.50, 0.16, 0.10), (3.10, 0.60, 0.56), None),
    ("hull", mat_dark, "box", (0.50, 0.16, 0.10), (-3.10, 0.60, 0.56), None),
    # buried intakes (countable cue: 2) + glow nozzles (countable: 2)
    ("hull", mat_dark, "box", (0.45, 1.10, 0.22), (0.55, 0.90, 0.80), "intake"),
    ("hull", mat_dark, "box", (0.45, 1.10, 0.22), (-0.55, 0.90, 0.80), "intake"),
    ("hull", mat_glow, "box", (0.34, 0.10, 0.14), (0.55, 1.48, 0.78), None),
    ("hull", mat_glow, "box", (0.34, 0.10, 0.14), (-0.55, 1.48, 0.78), None),
    # ventral bomb-bay glow strip (countable cue: 1)
    ("hull", mat_glow, "box", (0.50, 1.30, 0.06), (0, -0.20, 0.30), None),
    ("hull", mat_dark, "box", (0.70, 1.60, 0.16), (0, -0.20, 0.40), None),
    # canted tail fins (stealth: low, canted outward)
    ("hull", mat_plate, "box", (0.07, 0.70, 0.42), (0.35, 1.95, 0.85), "fin_r"),
    ("hull", mat_plate, "box", (0.07, 0.70, 0.42), (-0.35, 1.95, 0.85), "fin_l"),
    # team_accent slot (neutral, runtime-tinted): leading-edge stripes
    ("hull", mat_accent, "box", (2.10, 0.12, 0.08), (1.70, -0.32, 0.55), None),
    ("hull", mat_accent, "box", (2.10, 0.12, 0.08), (-1.70, -0.32, 0.55), None),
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
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel04": 0.04, "bevel10": 0.1}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        if tag in ("wing_r", "wing_l"):
            o.rotation_euler = (0, 0, math.radians(-22 if tag == "wing_r" else 22))  # sweep
            bpy.ops.object.transform_apply(rotation=True)
        elif tag in ("fin_r", "fin_l"):
            o.rotation_euler = (0, math.radians(24 if tag == "fin_r" else -24), 0)  # cant outward
            bpy.ops.object.transform_apply(rotation=True)
    assert o is not None, primitive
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
mesh_obj.name = "Vulture"
mesh_obj.data.name = "Vulture"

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
    # heavy aircraft float: slow, stable bob
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.030 * s)
    p["hull"].rotation_euler = (R(0.4 * math.sin(t * math.pi)), R(1.0 * s), R(0.6 * s))


def pose_move(p, t):
    # cruise: steady bank into the turn
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, -0.02 * abs(math.sin(cyc)), 0.040 * s)
    p["hull"].rotation_euler = (R(1.2), R(4.0 * s), R(2.2 * s))


def pose_fire(p, t):
    # bomb-release shudder on the 0.375 s clip
    kick = t / 0.12 if t < 0.12 else max(0.0, 1.0 - (t - 0.12) / 0.45)
    p["hull"].location = (0, -0.02 * kick, 0.015 * kick)
    p["hull"].rotation_euler = (R(-1.2 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 9, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "vulture.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "vulture.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "vulture.blend"), "+ vulture.glb")
