"""Build the Hegemony flak-track: tracked anti-air vehicle + armature + idle/move/fire.

Run: blender --background --factory-startup --python build_flak-track.py
Outputs (next to this file): flak-track.blend, flak-track.glb

Fully procedural, original design: light tracked chassis with an open-topped
twin-barrel flak turret held at anti-air elevation. Follows the bulwark /
lancer-mbt vehicle rig pattern.

Coordinate contract (matches build_bulwark.py / build_lancer-mbt.py):
  - Blender Z-up, origin at ground level. Parts are authored facing -Y, then
    the rest pose is mirrored across the XZ plane (Y -> -Y) to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground
    at y=0 (verified by the bulwark muzzle landmark probe).
  - Export structure: skinned hull mesh 'FlakTrack' (hull bone) plus rigid
    mesh nodes 'Turret' (child of Armature, origin at the turret pivot) and
    'Barrel' (child of Turret, origin at the barrel pivot, rotated so local
    -Z points along the 42 deg bore). The renderer discovers Turret/Barrel
    via ModelRegistry.FindPart and drives turret yaw aim + barrel recoil
    itself (recoil slides the Barrel along Basis * Vector3.Back, which
    points back-and-down along the bore); the baked clips deform the hull
    mesh only.
  - Bones: hull (root), turret, barrel — the Barrel bone points forward-up at
    flak elevation; kept for clip compatibility and skin joints.
  - team_accent material slot is neutral PBR; the runtime tints it per faction
    (front plate + side stripe, same anatomical location as the roster).
  - Scale: rest-mesh bounds (Godot space, W x H x L) 2.12 x 2.00 x 2.33 m,
    measured from the installed GLB (docs/readability.md light-vehicle band).
    Hegemony tier cue: 2 barrels + 2 exhaust stacks (tier 2).
  - Luminance: body colours stay in the >=0.42 body floor band; accents in the
    >=0.65 accent band (docs/readability.md).
  - Actions: idle / move / fire at 24 fps. idle/move loop (renderer sets
    LOOP_LINEAR); fire is one-shot (LOOP_NONE) so the renderer can resume
    locomotion after the shot.
"""

import bpy
import math
import os
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("FlakTrack")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


# ---------------------------------------------------------------- materials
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


mat_hull = pbr("hegemony_hull", (0.54, 0.42, 0.27), metallic=0.45, rough=0.6)
mat_plate = pbr("hegemony_plate", (0.55, 0.42, 0.28), metallic=0.5, rough=0.5)
mat_dark = pbr("hegemony_dark", (0.04, 0.038, 0.035), metallic=0.2, rough=0.6)
mat_fire = pbr("hegemony_exhaust", (0.08, 0.05, 0.04), metallic=0.3, rough=0.4,
               emit=(1.0, 0.45, 0.15), emit_strength=2.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# ---------------------------------------------------------------- skeleton
# Authored facing -Y; flipped to +Y below (see _fy).
# Barrel bone points forward-up at ~42 deg anti-air elevation.
BONES = [
    ("hull", (0, 0, 0.35), (0, -1.0, 0.35), None, 0),
    ("turret", (0, 0.10, 1.05), (0, 0.10, 1.55), "hull", 0),
    ("barrel", (0, 0.10, 1.30), (0, -0.65, 2.00), "turret", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("flak_track_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz)
# Barrel cylinders are tilted 48 deg about X to lie along the Barrel bone
# (authored -Y, up at flak elevation; _fargs mirrors the tilt with the rig).
PARTS = [
    # light tracked chassis (hegemony cue: 2 track runs)
    ("hull", mat_dark, "box", (0.42, 2.1, 0.55), (0.85, 0, 0.30), None),
    ("hull", mat_dark, "box", (0.42, 2.1, 0.55), (-0.85, 0, 0.30), None),
    ("hull", mat_hull, "box", (1.35, 1.9, 0.50), (0, 0, 0.68), "bevel03"),
    # sloped glacis (authored nose at -Y)
    ("hull", mat_plate, "box", (1.30, 0.55, 0.42), (0, -0.95, 0.78), "glacis"),
    # 2 exhaust stacks with hot tips (tier cue: 2)
    ("hull", mat_dark, "cyl", (0.09, 0.42, 10, 0, 0, 0), (0.45, 0.80, 1.10), None),
    ("hull", mat_dark, "cyl", (0.09, 0.42, 10, 0, 0, 0), (-0.45, 0.80, 1.10), None),
    ("hull", mat_fire, "cyl", (0.065, 0.10, 10, 0, 0, 0), (0.45, 0.80, 1.36), None),
    ("hull", mat_fire, "cyl", (0.065, 0.10, 10, 0, 0, 0), (-0.45, 0.80, 1.36), None),
    # open-topped flak turret ring + chest shield
    ("turret", mat_plate, "cyl", (0.55, 0.30, 14, 0, 0, 0), (0, 0.10, 1.15), None),
    ("turret", mat_hull, "box", (0.90, 0.60, 0.42), (0, 0.10, 1.32), "bevel025"),
    ("turret", mat_dark, "box", (0.30, 0.30, 0.26), (0.45, 0.25, 1.42), None),  # ammo drum
    # twin barrels at flak elevation (tier cue: 2) — centres lie on the Barrel bone
    ("barrel", mat_dark, "cyl", (0.05, 0.95, 10, 48, 0, 0), (0.14, -0.275, 1.65), None),
    ("barrel", mat_dark, "cyl", (0.05, 0.95, 10, 48, 0, 0), (-0.14, -0.275, 1.65), None),
    ("barrel", mat_plate, "box", (0.46, 0.26, 0.26), (0, 0.0, 1.38), None),  # mantlet
    ("barrel", mat_fire, "cyl", (0.062, 0.10, 10, 48, 0, 0), (0.14, -0.60, 1.95), None),
    ("barrel", mat_fire, "cyl", (0.062, 0.10, 10, 48, 0, 0), (-0.14, -0.60, 1.95), None),
    # team_accent slot (neutral, runtime-tinted): front plate + side stripes
    ("hull", mat_accent, "box", (1.30, 0.07, 0.34), (0, -1.24, 0.70), None),
    ("hull", mat_accent, "box", (0.06, 1.6, 0.22), (0.98, 0, 0.68), None),
    ("hull", mat_accent, "box", (0.06, 1.6, 0.22), (-0.98, 0, 0.68), None),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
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
        if tag == "glacis":
            o.rotation_euler = (math.radians(18), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
    assert o is not None, primitive
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# Split by bone group: the hull stays a skinned mesh; Turret and Barrel become
# rigid mesh nodes whose object origins sit at the bone pivots, so the runtime
# (ModelRegistry.FindPart -> UnitRenderer) can yaw the turret and slide the
# barrel along its bore. Barrel is parented under Turret so recoil follows aim.
PIVOTS = {name: Vector(head) for name, head, _t, _p, _r in BONES}


def _join_group(entries, name):
    bpy.ops.object.select_all(action='DESELECT')
    for _, o in entries:
        o.select_set(True)
    bpy.context.view_layer.objects.active = entries[0][1]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    return obj


def _rigid_at_pivot(obj, pivot, parent=None, local_pos=None):
    """Move the object origin to `pivot` (geometry keeps its world placement)
    and parent it so the node transform is pivot-relative."""
    obj.data.transform(Matrix.Translation(-pivot))
    obj.parent = parent if parent is not None else rig
    obj.location = local_pos if local_pos is not None else pivot


mesh_obj = _join_group([(b, o) for b, o in created if b == "hull"], "FlakTrack")

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

turret_obj = _join_group([(b, o) for b, o in created if b == "turret"], "Turret")
_rigid_at_pivot(turret_obj, PIVOTS["turret"])

barrel_obj = _join_group([(b, o) for b, o in created if b == "barrel"], "Barrel")
_rigid_at_pivot(barrel_obj, PIVOTS["barrel"], parent=turret_obj,
                local_pos=PIVOTS["barrel"] - PIVOTS["turret"])

# Bore-aligned recoil (rts-nbl Sol fix): UnitRenderer slides the Barrel along
# Basis * Vector3.Back, so the imported node rotation must put +Z back-and-down
# along the 42 deg bore (BarrelBack.Y < 0, BarrelBack.Z > 0 in Godot space).
# Godot's glTF import maps a Blender Rot_X(a) node to Rot_X(a - 180) (verified
# against the rocket-barrage 10 deg node), so author Rot_X(42) here to import
# as Rot_X(-138): BarrelBack = (0, -sin 42, +cos 42). The inverse rotation is
# baked into the mesh data so the world placement is unchanged (geometry keeps
# its authored 42 deg tilt).
BORE_ELEV_DEG = 42.0
_bore_rot = Matrix.Rotation(math.radians(BORE_ELEV_DEG), 4, 'X')
barrel_obj.data.transform(_bore_rot.inverted())
barrel_obj.rotation_euler = (math.radians(BORE_ELEV_DEG), 0, 0)


# actions
# Signs authored for the flipped (+Y facing) rig: turret +X pitch = muzzle
# climb, hull +X pitch = rearward recoil, barrel recoil = local -Y along bone.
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
    p["hull"].location = (0, 0, 0.006 * s)
    p["hull"].rotation_euler = (R(0.5 * math.sin(t * math.pi)), R(0.8 * s), 0)
    # slow anti-air scan across the sky
    p["turret"].rotation_euler = (0, 0, R(14 * s))
    p["barrel"].rotation_euler = (R(2.0 * math.sin(t * math.pi + 0.6)), 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.020 * abs(math.sin(cyc)) - 0.010)
    p["hull"].rotation_euler = (R(2.0 * math.sin(cyc + 1.0)), R(2.6 * s), 0)
    p["turret"].rotation_euler = (R(-1.0 * math.sin(cyc + 1.0)), R(-2.2 * s), R(-2 * s))


def pose_fire(p, t):
    # fast autocannon burst cadence inside the 24-frame loop: two kicks
    ph = (t * 2) % 1.0
    kick = ph / 0.12 if ph < 0.12 else max(0.0, 1.0 - (ph - 0.12) / 0.40)
    p["barrel"].location = (0, -0.09 * kick, 0)
    p["turret"].rotation_euler = (R(2.5 * kick), R(-1.2 * kick), 0)
    p["hull"].location = (0, -0.02 * kick, -0.004 * kick)
    p["hull"].rotation_euler = (R(1.5 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "flak-track.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (mesh_obj, turret_obj, barrel_obj, rig):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "flak-track.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "flak-track.blend"), "+ flak-track.glb")
