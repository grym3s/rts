"""Build the Ascendant warden: AA-cruiser hover ship with flak barrels + idle/move/fire.

Run:
  blender --background --factory-startup --python-exit-code 1 --python build_warden.py

Outputs (next to this file): warden.blend, warden.glb

Authoring is fully procedural (no external references). Original design:
wide angular violet hover hull on twin side pods with phase-glow strips, a
central dome shield emitter (countable cue: 1 dome), twin AA flak barrels
joined into the 'Barrel' part node under a 'Turret' node (countable cue:
2 barrels), and a muzzle-flash glow mesh at the barrel tips. Follows the
glaive / lancer-mbt rig pattern (hull skinned mesh + Turret/Barrel part nodes).

Coordinate contract:
  - Blender Z-up, origin at waterline/ground level (z=0). Parts are authored
    facing -Y, then flipped to +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground
    at y=0.
  - Skinned mesh 'Warden' holds the hull geometry (hull bone only). Turret and
    Barrel are plain part nodes (empties named 'Turret'/'Barrel', Barrel nested
    under Turret) with their geometry parented under them: ModelRegistry.FindPart
    finds Node3D children by name (case-insensitive); the renderer's runtime
    turret aim and barrel recoil move the geometry.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~5.9 m long (barrel tips to stern), ~3.6 m wide, ~2.2 m high.
  - Actions: idle / move (seamless loops) / fire (one-shot, 9 frames = 0.375 s)
    at 24 fps.
"""

import bpy
import json
import math
import os
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Warden")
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
    ("hull", (0, 0, 0.55), (0, -1.40, 0.55), None, 0),
]

# Part-node pivots (authored -Y then flipped to +Y).
TURRET_PIVOT = (0, -0.10, 1.55)
BARREL_PIVOT = (0, -0.58, 1.62)


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("warden_arm")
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
    # side hover pods with phase-glow strips (countable cue: 2 pods)
    ("hull", mat_dark, "box", (0.80, 4.60, 0.60), (1.35, 0, 0.50), "bevel04"),
    ("hull", mat_dark, "box", (0.80, 4.60, 0.60), (-1.35, 0, 0.50), "bevel04"),
    ("hull", mat_glow, "box", (0.06, 3.80, 0.16), (1.76, 0, 0.50), None),
    ("hull", mat_glow, "box", (0.06, 3.80, 0.16), (-1.76, 0, 0.50), None),
    ("hull", mat_glow, "box", (0.55, 0.10, 0.14), (1.35, -2.36, 0.50), None),
    ("hull", mat_glow, "box", (0.55, 0.10, 0.14), (-1.35, -2.36, 0.50), None),
    # wide angular central hull (fore wedge, mid deck, aft deck)
    ("hull", mat_plate, "box", (1.90, 1.60, 0.50), (0, -1.55, 0.85), "bevel03"),
    ("hull", mat_hull, "box", (2.60, 2.80, 0.66), (0, 0.25, 0.95), "bevel04"),
    ("hull", mat_plate, "box", (2.20, 1.30, 0.50), (0, 2.05, 0.90), "bevel03"),
    # angular sponsons
    ("hull", mat_plate, "box", (0.45, 2.80, 0.34), (1.05, 0.05, 1.05), None),
    ("hull", mat_plate, "box", (0.45, 2.80, 0.34), (-1.05, 0.05, 1.05), None),
    # aft thruster glow (countable cue: 2 thrusters)
    ("hull", mat_glow, "box", (0.42, 0.10, 0.30), (0.70, 2.75, 0.95), None),
    ("hull", mat_glow, "box", (0.42, 0.10, 0.30), (-0.70, 2.75, 0.95), None),
    # team_accent slot (neutral, runtime-tinted): prow plates
    ("hull", mat_accent, "box", (0.50, 0.06, 0.30), (0.55, -2.40, 0.85), None),
    ("hull", mat_accent, "box", (0.50, 0.06, 0.30), (-0.55, -2.40, 0.85), None),
    # central shield emitter base (countable cue: 1 dome): ring + dome plate.
    # The glow core is a separate bone-parented mesh so idle can pulse it.
    ("hull", mat_dark, "cyl", (0.62, 0.16, 16, 0, 0, 0), (0, 0.10, 1.30), None),
    ("hull", mat_plate, "cyl", (0.50, 0.22, 16, 0, 0, 0), (0, 0.10, 1.45), None),
    # turret base ring
    ("turret", mat_dark, "cyl", (0.50, 0.14, 16, 0, 0, 0), (0, 0.10, 1.36), None),
    # AA flak barrels (countable cue: 2 barrels) with mantlet + shrouds
    ("barrel", mat_gun, "box", (0.56, 0.36, 0.30), (0, -0.58, 1.62), "bevel03"),
    ("barrel", mat_gun, "cyl", (0.075, 2.10, 12, 90, 0, 0), (0.19, -1.80, 1.62), None),
    ("barrel", mat_gun, "cyl", (0.075, 2.10, 12, 90, 0, 0), (-0.19, -1.80, 1.62), None),
    ("barrel", mat_dark, "cyl", (0.115, 0.34, 12, 90, 0, 0), (0.19, -1.05, 1.62), None),
    ("barrel", mat_dark, "cyl", (0.115, 0.34, 12, 90, 0, 0), (-0.19, -1.05, 1.62), None),
    ("barrel", mat_glow, "cyl", (0.09, 0.10, 12, 90, 0, 0), (0.19, -2.87, 1.62), None),
    ("barrel", mat_glow, "cyl", (0.09, 0.10, 12, 90, 0, 0), (-0.19, -2.87, 1.62), None),
    # turret sensor mast with emissive tip (AA fire-control cue)
    ("turret", mat_dark, "box", (0.10, 0.10, 0.42), (0, -0.16, 1.78), None),
    ("turret", mat_glow, "ico", (0.09,), (0, -0.16, 2.02), None),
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


mesh_obj = _join({"hull"}, "Warden")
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
turret_mesh = _join({"turret"}, "WardenTurret")
barrel_mesh = _join({"barrel"}, "WardenBarrel")
bpy.context.view_layer.update()
for pm, node in ((turret_mesh, turret_node), (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()

# muzzle flash: glow mesh at the barrel tips, scaled to 0 in the rest pose;
# the fire action pops its scale (countable fire cue, no extra part node).
bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=0.26, location=(0, 0, 0))
flash = bpy.context.active_object
flash.name = flash.data.name = "WardenMuzzleFlash"
link(flash)
flash.data.materials.append(mat_glow)
bpy.context.view_layer.update()
flash.parent = barrel_node
flash.matrix_parent_inverse = barrel_node.matrix_world.inverted()
flash.location = (0, 3.05, 1.62)  # world-space via matrix_parent_inverse cancellation (barrel tips at y=+2.92, z=1.62)
flash.scale = (0.001, 0.001, 0.001)
bpy.context.view_layer.update()

# shield emitter glow core: separate mesh bone-parented to the hull bone so
# idle can pulse its scale (countable cue: 1 glowing dome).
bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=0.34, location=(0, 0, 0))
core = bpy.context.active_object
core.name = core.data.name = "WardenShieldCore"
link(core)
core.data.materials.append(mat_glow)
bpy.ops.object.shade_smooth()
core.parent = rig
core.parent_type = 'BONE'
core.parent_bone = "hull"
bpy.context.view_layer.update()
# Bone parenting is relative to the bone TAIL, so include the tail offset in
# the parent inverse; then core.location reads as world space.
_hull_pb = rig.pose.bones["hull"]
_tail_mat = _hull_pb.matrix @ Matrix.Translation((0, _hull_pb.length, 0))
core.matrix_parent_inverse = (rig.matrix_world @ _tail_mat).inverted()
core.location = (0, -0.10, 1.62)  # world-space via matrix_parent_inverse cancellation
bpy.context.view_layer.update()
print(f"CORE world pos {tuple(round(v, 3) for v in core.matrix_world.translation)} (want ~(0, -0.10, 1.62))")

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
    # phase hover: slow bob + roll/yaw sway (turret aim is runtime-driven)
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.030 * s)
    p["hull"].rotation_euler = (R(1.0 * math.sin(t * math.pi)), 0, R(1.6 * s))


def pose_move(p, t):
    # hover transit: stronger bob, chassis lean
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.05 * abs(math.sin(cyc)) - 0.02)
    p["hull"].rotation_euler = (R(3.2 * math.sin(cyc + 1.0)), R(3.6 * s), 0)


def pose_fire(p, t):
    # chassis kick on shot; barrel recoil itself is runtime-driven by the renderer
    kick = t / 0.08 if t < 0.08 else max(0.0, 1.0 - (t - 0.08) / 0.29)
    p["hull"].location = (0, -0.05 * kick, 0)
    p["hull"].rotation_euler = (R(2.0 * kick), 0, 0)


def flash_scale(f):
    # 9-frame muzzle flash: pop at frame 2, decay to invisible by frame 8
    if f <= 2:
        return 0.15 + 0.85 * (f - 1)
    if f <= 7:
        return max(0.001, 1.0 - 0.165 * (f - 2))
    return 0.001


actions = {
    "idle": bake("idle", 72, pose_idle),
    "move": bake("move", 36, pose_move),
    "fire": bake("fire", 8, pose_fire),  # keys frames 1..10 -> max 0.375 s
}

# add muzzle-flash scale keys to the fire action (shared multi-object action)
fire = actions["fire"]
for f in range(1, 10):
    flash.scale = (flash_scale(f),) * 3
    flash.animation_data_create()
    flash.animation_data.action = fire
    flash.keyframe_insert("scale", frame=f)


def add_scale_track(act, obj, duration_frames, scale_fn):
    """Seamless-looping scale track on a shared multi-object action."""
    obj.animation_data_create()
    obj.animation_data.action = act
    for f in range(1, duration_frames + 2):
        t = ((f - 1) % duration_frames) / duration_frames
        s = scale_fn(t)
        obj.scale = (s, s, s)
        obj.keyframe_insert("scale", frame=f)


# shield emitter pulse on idle (countable cue: dome breathes)
add_scale_track(actions["idle"], core, 72, lambda t: 1.0 + 0.12 * math.sin(t * 2 * math.pi))
core.scale = (1.0, 1.0, 1.0)
for o in (rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh, flash, core):
    o.select_set(False)
flash.scale = (0.001, 0.001, 0.001)

scene.frame_start = 1
scene.frame_end = 72
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "warden.blend"))

EXPORTED = [rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh, flash, core]
bpy.ops.object.select_all(action='DESELECT')
for o in EXPORTED:
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "warden.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)

# stats for the manifest
stats = {
    "hullVertices": len(mesh_obj.data.vertices),
    "totalVertices": sum(len(o.data.vertices) for o in EXPORTED if o.type == 'MESH'),
    "glbBytes": os.path.getsize(os.path.join(HERE, "warden.glb")),
}
with open(os.path.join(HERE, "build_stats.json"), "w") as fh:
    json.dump(stats, fh, indent=2)
print("STATS", json.dumps(stats))
print("WROTE", os.path.join(HERE, "warden.blend"), "+ warden.glb")
