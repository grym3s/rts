"""Build the Ascendant glaive: phase hover tank with energy lance + idle/move/fire.

Run:
  blender --background --factory-startup --python build_glaive.py

Outputs (next to this file): glaive.blend, glaive.glb

Authoring is fully procedural (no external references). Original design:
sleek violet hover chassis on twin skids with a ventral phase-emitter strip,
faceted low turret, one energy lance barrel with glow tip and emitter ring,
rear thruster glow. Follows the lancer-mbt rig pattern (hull/turret/barrel).

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at skid underside). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
  - Skinned mesh 'Glaive' holds the hull geometry (hull bone only). Turret and
    Barrel are plain part nodes (empties named 'Turret'/'Barrel', Barrel nested
    under Turret) with their geometry parented under them: ModelRegistry.FindPart
    finds Node3D children by name (case-insensitive), and the renderer's runtime
    turret aim and barrel recoil move the geometry (Sol review of 4b0d27b).
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~3.2m long overall incl. barrel, ~2.4m wide, ~1.5m high.
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Glaive")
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


mat_hull = pbr("ascendant_hull", (0.16, 0.14, 0.22), metallic=0.45, rough=0.5)
mat_plate = pbr("ascendant_plate", (0.21, 0.18, 0.29), metallic=0.55, rough=0.4)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("phase_glow", (0.10, 0.05, 0.20), metallic=0.0, rough=0.15,
               emit=(0.62, 0.35, 1.0), emit_strength=3.0)
mat_gun = pbr("ascendant_gun", (0.10, 0.09, 0.13), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.55, 0.55, 0.55), metallic=0.3, rough=0.5)

# name, head, tail, parent, roll_deg — hull only; turret/barrel are part nodes.
BONES = [
    ("hull", (0, 0, 0.32), (0, -1.15, 0.32), None, 0),
]

# Part-node pivots (old turret/barrel bone heads, authored -Y then flipped).
TURRET_PIVOT = (0, -0.35, 1.00)
BARREL_PIVOT = (0, -0.80, 1.18)


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("glaive_arm")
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
    # hover skids (dark; countable cue: 2 skids, no tracks)
    ("hull", mat_dark, "box", (0.55, 2.60, 0.34), (0.95, 0, 0.28), "bevel03"),
    ("hull", mat_dark, "box", (0.55, 2.60, 0.34), (-0.95, 0, 0.28), "bevel03"),
    # ventral phase-emitter strip (ascendant phase-hover cue)
    ("hull", mat_glow, "box", (1.30, 1.90, 0.08), (0, 0.05, 0.12), None),
    # lower hull wedge
    ("hull", mat_hull, "box", (1.75, 2.45, 0.44), (0, 0, 0.62), "bevel03"),
    # front glacis wedge (raised, angled)
    ("hull", mat_plate, "box", (1.50, 0.90, 0.34), (0, -1.02, 0.74), None),
    # side sponson armour
    ("hull", mat_plate, "box", (0.34, 2.10, 0.26), (0.90, -0.08, 0.86), None),
    ("hull", mat_plate, "box", (0.34, 2.10, 0.26), (-0.90, -0.08, 0.86), None),
    # rear deck + twin thruster glow (countable cue: 2 thrusters)
    ("hull", mat_hull, "box", (1.40, 1.20, 0.42), (0, 0.82, 0.94), None),
    ("hull", mat_glow, "box", (0.30, 0.10, 0.24), (0.44, 1.44, 0.94), None),
    ("hull", mat_glow, "box", (0.30, 0.10, 0.24), (-0.44, 1.44, 0.94), None),
    # turret: faceted low dome + flat top
    ("turret", mat_plate, "box", (0.95, 1.00, 0.40), (0, -0.18, 1.18), "bevel03"),
    ("turret", mat_hull, "box", (0.70, 0.80, 0.14), (0, -0.18, 1.44), None),
    # AA sensor nodes (countable cue: 2 emissive sensors, hits-air role)
    ("turret", mat_glow, "box", (0.09, 0.05, 0.09), (-0.26, -0.62, 1.26), None),
    ("turret", mat_glow, "box", (0.09, 0.05, 0.09), (0.26, -0.62, 1.26), None),
    # energy lance: barrel tube + muzzle ring + glow tip (countable cue: 1 barrel)
    ("barrel", mat_gun, "cyl", (0.06, 1.25, 12, 90, 0, 0), (0, -1.48, 1.18), None),
    ("barrel", mat_glow, "cyl", (0.085, 0.12, 12, 90, 0, 0), (0, -1.05, 1.18), None),
    ("barrel", mat_glow, "cyl", (0.075, 0.16, 12, 90, 0, 0), (0, -2.12, 1.18), None),
    # team_accent slot (neutral, runtime-tinted): front plate + turret stripe
    ("hull", mat_accent, "box", (0.06, 0.85, 0.28), (0, -1.50, 0.74), None),
    ("turret", mat_accent, "box", (0.98, 0.10, 0.24), (0, -0.63, 1.18), None),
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

# join + bind — hull geometry stays skinned to the hull bone; turret/barrel
# geometry is parented under plain part nodes named 'Turret'/'Barrel' so
# ModelRegistry.FindPart finds Node3D children and the renderer's runtime aim
# and recoil move the geometry.
def _join(bones, mesh_name):
    objs = [o for bn, o in created if bn in bones]
    assert objs, mesh_name
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    m = bpy.context.active_object
    m.name = m.data.name = mesh_name
    return m


def _empty(name, loc, parent):
    e = bpy.data.objects.new(name, None)
    e.empty_display_size = 0.25
    link(e)
    e.location = loc
    e.parent = parent
    bpy.context.view_layer.update()  # refresh matrix_world before inverse
    e.matrix_parent_inverse = parent.matrix_world.inverted()
    return e


mesh_obj = _join({"hull"}, "Glaive")
bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

turret_node = _empty("Turret", _fy(TURRET_PIVOT), rig)
barrel_node = _empty("Barrel", _fy(BARREL_PIVOT), turret_node)
turret_mesh = _join({"turret"}, "GlaiveTurret")
barrel_mesh = _join({"barrel"}, "GlaiveBarrel")
bpy.context.view_layer.update()
for pm, node in ((turret_mesh, turret_node), (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()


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
    # phase hover: slow bob (turret aim is runtime-driven by the renderer)
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.02 * s)
    p["hull"].rotation_euler = (R(0.7 * math.sin(t * math.pi)), 0, R(1.2 * s))


def pose_move(p, t):
    # hover transit: stronger bob, chassis lean, skid vibration
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.035 * abs(math.sin(cyc)) - 0.015)
    p["hull"].rotation_euler = (R(2.5 * math.sin(cyc + 1.0)), R(2.8 * s), 0)


def pose_fire(p, t):
    # chassis kick on shot; barrel recoil itself is runtime-driven by the renderer
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].location = (0, -0.02 * kick, 0)
    p["hull"].rotation_euler = (R(1.4 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "glaive.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "glaive.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "glaive.blend"), "+ glaive.glb")