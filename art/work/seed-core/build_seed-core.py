"""Build the Ascendant seed-core: floating geometric crystal MCV + clips.

Run: blender --background --python build_seed-core.py
Outputs (next to this file): seed-core.blend, seed-core.glb

Fully procedural, original design: a floating faceted crystal core inside two
orbiting emitter rings, with drifting shards. Bones: root, core, ring_a
(horizontal ring), ring_b (tilted ring).

Coordinate contract:
  - Blender Z-up, origin at ground beneath the floating core. Parts are
    authored facing -Y, then rotated 180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z, ground at y=0.
  - Single skinned mesh 'SeedCore'; one vertex group per bone.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle (bob + slow rings) / move (lean + fast rings) / fire (12-frame one-shot pulse) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("SeedCore")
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


mat_crystal = pbr("seed_crystal", (0.46, 0.40, 0.60), metallic=0.3, rough=0.25,
                  emit=(0.5, 0.25, 0.9), emit_strength=1.5)
mat_shell = pbr("ascendant_shell", (0.45, 0.43, 0.52), metallic=0.55, rough=0.35)
mat_ring = pbr("emitter_ring", (0.52, 0.46, 0.64), metallic=0.65, rough=0.3)
mat_glow = pbr("emitter_glow", (0.1, 0.05, 0.2), metallic=0.0, rough=0.2,
               emit=(0.75, 0.4, 1.0), emit_strength=3.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

CORE_Z = 3.0

# ---------------------------------------------------------------- skeleton
BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("core", (0, 0, CORE_Z), (0, 0, CORE_Z + 1.0), "root", 0),
    ("ring_a", (0, 0, CORE_Z), (0, 0, CORE_Z + 1.0), "core", 0),
    ("ring_b", (0, -1.0, CORE_Z), (0, 1.0, CORE_Z), "core", 0),
]

arm_data = bpy.data.armatures.new("seed_core_arm")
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
# primitive: 'oct'(r, depth: bipyramid) | 'torus'(R, r) | 'torus_x'(R, r: hole along Y)
#            | 'ico'(r) | 'box'(dx,dy,dz) | 'cyl'(r, depth, verts)
PARTS = [
    # central crystal + crown
    ("core", mat_crystal, "oct", (1.1, 2.6), (0, 0, CORE_Z), None),
    ("core", mat_shell, "ico", (0.55,), (0, 0, CORE_Z), "shell"),
    ("core", mat_accent, "oct", (0.35, 0.9), (0, 0, CORE_Z + 1.6), None),
    ("core", mat_glow, "ico", (0.16,), (0, 0, CORE_Z + 2.0), None),
    # horizontal emitter ring + 4 emitter nodes
    ("ring_a", mat_ring, "torus", (2.2, 0.16), (0, 0, CORE_Z), None),
    ("ring_a", mat_glow, "box", (0.3, 0.3, 0.3), (2.2, 0, CORE_Z), None),
    ("ring_a", mat_glow, "box", (0.3, 0.3, 0.3), (-2.2, 0, CORE_Z), None),
    ("ring_a", mat_accent, "box", (0.26, 0.26, 0.26), (0, 2.2, CORE_Z), None),
    ("ring_a", mat_accent, "box", (0.26, 0.26, 0.26), (0, -2.2, CORE_Z), None),
    # tilted emitter ring (hole along Y) + nodes
    ("ring_b", mat_ring, "torus_x", (2.9, 0.12), (0, 0, CORE_Z), None),
    ("ring_b", mat_glow, "box", (0.24, 0.24, 0.24), (0, 0, CORE_Z + 2.9), None),
    ("ring_b", mat_glow, "box", (0.24, 0.24, 0.24), (0, 0, CORE_Z - 2.9), None),
    # drifting shards
    ("core", mat_crystal, "oct", (0.3, 0.8), (1.6, 1.0, CORE_Z + 0.9), None),
    ("core", mat_crystal, "oct", (0.26, 0.7), (-1.4, -1.2, CORE_Z - 0.8), None),
    ("core", mat_shell, "oct", (0.22, 0.6), (-1.8, 1.3, CORE_Z - 0.4), None),
]

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "oct":
        r, depth = args
        bpy.ops.mesh.primitive_cone_add(radius1=r, radius2=0.0, depth=depth / 2, vertices=6, location=(0, 0, 0))
        o = bpy.context.active_object
        bpy.ops.mesh.primitive_cone_add(radius1=r, radius2=0.0, depth=depth / 2, vertices=6, location=(0, 0, 0))
        o2 = bpy.context.active_object
        o2.rotation_euler = (math.radians(180), 0, 0)
        bpy.ops.object.transform_apply(rotation=True)
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True)
        o2.select_set(True)
        bpy.context.view_layer.objects.active = o
        bpy.ops.object.join()
        o = bpy.context.active_object
    elif primitive == "ico":
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=args[0], location=(0, 0, 0))
        o = bpy.context.active_object
        if tag == "shell":
            o.scale = (1.0, 1.0, 1.25)
            bpy.ops.object.transform_apply(scale=True)
        bpy.ops.object.shade_smooth()
    elif primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
    elif primitive == "torus":
        bpy.ops.mesh.primitive_torus_add(major_radius=args[0], minor_radius=args[1],
                                        major_segments=24, minor_segments=8, location=(0, 0, 0))
        o = bpy.context.active_object
    elif primitive == "torus_x":
        bpy.ops.mesh.primitive_torus_add(major_radius=args[0], minor_radius=args[1],
                                        major_segments=24, minor_segments=8, location=(0, 0, 0))
        o = bpy.context.active_object
        o.rotation_euler = (math.radians(90), 0, 0)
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
mesh_obj.name = "SeedCore"
mesh_obj.data.name = "SeedCore"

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
    cyc = t * 2 * math.pi
    p["core"].location = (0, 0, 0.12 * math.sin(cyc))
    p["core"].rotation_euler = (0, 0, 0)  # shards break twist symmetry; bob only
    p["ring_a"].rotation_euler = (0, R(-90 * t), 0)  # 90 deg = node symmetry step
    p["ring_b"].rotation_euler = (0, R(180 * t), 0)  # 180 deg = node symmetry step


def pose_move(p, t):
    cyc = t * 2 * math.pi
    p["core"].location = (0, 0, 0.08 * math.sin(cyc * 2))
    p["core"].rotation_euler = (R(10), 0, 0)  # lean forward into travel
    p["ring_a"].rotation_euler = (0, R(-180 * t), 0)
    p["ring_b"].rotation_euler = (0, R(360 * t), 0)


def pose_fire(p, t):
    pulse = math.sin(t * 2 * math.pi * 2)
    p["core"].location = (0, 0, 0.10 * math.sin(t * 2 * math.pi))
    p["core"].rotation_euler = (R(4 * pulse), 0, 0)
    p["ring_a"].rotation_euler = (0, R(-360 * t), R(6 * pulse))
    p["ring_b"].rotation_euler = (0, R(720 * t), 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "seed-core.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "seed-core.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "seed-core.blend"), "+ seed-core.glb")
