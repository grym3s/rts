"""Build the Hegemony foundry-crawler: heavy tracked industrial MCV + clips.

Run: blender --background --python build_foundry-crawler.py
Outputs (next to this file): foundry-crawler.blend, foundry-crawler.glb

Fully procedural, original design: ~9 m twin-tracked mobile construction
vehicle with a foundry superstructure, twin smokestacks, a front dozer blade
and an articulated crane arm. Bones: root, hull, blade, crane, smoke_l, smoke_r.

Coordinate contract:
  - Blender Z-up, origin at ground. Parts are authored facing -Y, then rotated
    180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, ground at y=0.
  - Single skinned mesh 'FoundryCrawler'; one vertex group per bone.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle (engine tick) / move (track rumble) / fire (24-frame one-shot deploy) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("FoundryCrawler")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


# ---------------------------------------------------------------- materials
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


mat_hull = pbr("hegemony_industrial", (0.52, 0.42, 0.29), metallic=0.4, rough=0.6)
mat_track = pbr("tracks_rubber", (0.04, 0.04, 0.045), metallic=0.0, rough=0.9)
mat_plate = pbr("crawler_plate", (0.58, 0.48, 0.35), metallic=0.45, rough=0.5)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_stack = pbr("stack_rust", (0.42, 0.24, 0.15), metallic=0.5, rough=0.65)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)
mat_forge = pbr("forge_glow", (0.2, 0.06, 0.02), metallic=0.0, rough=0.4,
                emit=(1.0, 0.35, 0.08), emit_strength=2.5)

# ---------------------------------------------------------------- skeleton
BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0.9), (0, 0, 2.0), "root", 0),
    ("blade", (0, -4.6, 0.7), (0, -4.6, 1.7), "hull", 0),
    ("crane", (1.4, 1.6, 2.6), (1.4, 1.6, 3.6), "hull", 0),
    ("smoke_l", (0.9, 2.2, 3.0), (0.9, 2.2, 4.0), "hull", 0),
    ("smoke_r", (-0.9, 2.2, 3.0), (-0.9, 2.2, 4.0), "hull", 0),
]

arm_data = bpy.data.armatures.new("foundry_crawler_arm")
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

# ---------------------------------------------------------------- parts
# (bone, material, primitive, args, world_centre, tag)
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts)
PARTS = [
    # tracks
    ("hull", mat_track, "box", (1.1, 7.2, 1.0), (1.9, 0, 0.55), "bevel10"),
    ("hull", mat_track, "box", (1.1, 7.2, 1.0), (-1.9, 0, 0.55), "bevel10"),
    ("hull", mat_dark, "box", (1.15, 6.4, 0.25), (1.9, 0, 1.02), None),
    ("hull", mat_dark, "box", (1.15, 6.4, 0.25), (-1.9, 0, 1.02), None),
    # chassis + deck
    ("hull", mat_hull, "box", (3.4, 6.6, 0.8), (0, 0, 1.4), "bevel025"),
    ("hull", mat_accent, "box", (3.45, 1.2, 0.18), (0, -2.4, 1.4), None),
    # foundry superstructure with a glowing furnace mouth
    ("hull", mat_plate, "box", (2.8, 3.6, 1.8), (0, 0.9, 2.6), "bevel03"),
    ("hull", mat_forge, "box", (1.2, 0.1, 0.7), (0, -0.92, 2.3), None),
    ("hull", mat_dark, "box", (2.4, 1.0, 0.9), (0, 3.0, 2.2), "bevel025"),
    # front dozer blade
    ("blade", mat_plate, "box", (3.6, 0.35, 1.4), (0, -4.7, 0.75), "blade"),
    ("blade", mat_accent, "box", (3.64, 0.12, 0.16), (0, -4.9, 1.35), None),
    ("blade", mat_dark, "box", (0.3, 0.8, 0.3), (1.3, -4.2, 1.1), None),
    ("blade", mat_dark, "box", (0.3, 0.8, 0.3), (-1.3, -4.2, 1.1), None),
    # crane: pedestal + boom + hook head
    ("crane", mat_dark, "cyl", (0.4, 0.5, 10), (1.4, 1.6, 2.7), None),
    ("crane", mat_plate, "box", (0.35, 3.4, 0.35), (1.4, 0.0, 3.4), "crane_boom"),
    ("crane", mat_dark, "box", (0.25, 0.25, 0.7), (1.4, -1.6, 3.1), None),
    ("crane", mat_accent, "box", (0.5, 0.5, 0.3), (1.4, -1.6, 2.7), None),
    # smokestacks
    ("smoke_l", mat_stack, "cyl", (0.28, 1.4, 10), (0.9, 2.2, 3.6), None),
    ("smoke_r", mat_stack, "cyl", (0.28, 1.4, 10), (-0.9, 2.2, 3.6), None),
    ("smoke_l", mat_dark, "cyl", (0.34, 0.18, 10), (0.9, 2.2, 4.25), None),
    ("smoke_r", mat_dark, "cyl", (0.34, 0.18, 10), (-0.9, 2.2, 4.25), None),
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
        if tag == "blade":
            o.rotation_euler = (math.radians(12), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "crane_boom":
            o.rotation_euler = (math.radians(-20), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
    assert o is not None, primitive
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# ---------------------------------------------------------------- join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "FoundryCrawler"
mesh_obj.data.name = "FoundryCrawler"

# Rotate rest pose 180 deg about Z so Blender +Y is forward -> glTF -Z (Godot forward).
bpy.ops.object.select_all(action='DESELECT')
rig.rotation_euler = (0, 0, math.pi)
mesh_obj.rotation_euler = (0, 0, math.pi)
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.transform_apply(rotation=True)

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
    cyc = t * 2 * math.pi * 4  # slow engine tick
    p["hull"].location = (0, 0, 0.015 * math.sin(cyc))
    p["hull"].rotation_euler = (R(0.3 * math.sin(cyc)), 0, R(0.2 * math.sin(cyc * 0.5)))
    smoke = R(1.5 * math.sin(t * 2 * math.pi))
    p["smoke_l"].rotation_euler = (smoke, 0, 0)
    p["smoke_r"].rotation_euler = (smoke, 0, 0)
    p["blade"].rotation_euler = (0, 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi * 6  # track rumble
    p["hull"].location = (0, 0, 0.035 * math.sin(cyc))
    p["hull"].rotation_euler = (R(0.8 * math.sin(cyc + 0.7)), 0, R(0.5 * math.sin(cyc)))
    smoke = R(3.0 * math.sin(cyc))
    p["smoke_l"].rotation_euler = (smoke, 0, 0)
    p["smoke_r"].rotation_euler = (smoke, 0, R(1.0 * math.sin(cyc)))
    p["blade"].rotation_euler = (R(-10), 0, 0)  # raised for travel


def pose_fire(p, t):
    # construction cycle: crane swings out and back, blade digs
    swing = math.sin(t * 2 * math.pi)
    dig = 0.5 - 0.5 * math.cos(t * 2 * math.pi)
    p["crane"].rotation_euler = (R(-25 * (0.5 - 0.5 * math.cos(t * 2 * math.pi))), 0, R(10 * swing))
    p["blade"].rotation_euler = (R(14 * dig), 0, 0)
    p["hull"].location = (0, 0, 0.02 * math.sin(t * 2 * math.pi * 2))
    p["hull"].rotation_euler = (R(1.2 * dig), 0, R(0.6 * swing))
    p["smoke_l"].rotation_euler = (R(4 * math.sin(t * 2 * math.pi * 3)), 0, 0)
    p["smoke_r"].rotation_euler = (R(4 * math.sin(t * 2 * math.pi * 3 + 1)), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "foundry-crawler.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "foundry-crawler.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "foundry-crawler.blend"), "+ foundry-crawler.glb")
