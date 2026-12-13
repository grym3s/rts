"""Build the RocketBarrage (Hegemony tracked rocket artillery) — stylized
Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_rocket-barrage.py

Outputs (next to this file): rocket-barrage.blend, rocket-barrage.glb

Authoring is fully procedural (no external references). Original design.
Hegemony cues: heavy riveted tracked hull (2 track runs, seam plates),
2 exhaust stacks with hot tips (tier 2 stack count), 6-tube launcher pack
(tier 2 barrel count).

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at tracks/footprint). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
  - Export structure: skinned hull mesh 'RocketBarrage' (hull bone) plus rigid
    mesh nodes 'Turret' (child of Armature, origin at the turret pivot) and
    'Barrel' (child of Turret, origin at the barrel pivot, 10 deg rest
    elevation). The renderer discovers Turret/Barrel via ModelRegistry.FindPart
    and drives turret yaw aim + barrel recoil itself; the baked clips deform
    the hull mesh only.
  - Bones: hull (root), turret (vertical), barrel — kept for clip compatibility
    and skin joints.
  - team_accent material slot is neutral PBR; the runtime tints it per faction
    (front plate + pack stripe, per docs/readability.md).
  - Scale: ~3.3m long overall incl. tube pack, ~2.4m wide, ~1.9m high
    (docs/readability.md heavy band).
  - Luminance: body colours stay in the >=0.42 body floor band; accents in the
    >=0.65 accent band (docs/readability.md).
  - Actions: idle / move / fire at 24 fps. idle/move loop (renderer sets
    LOOP_LINEAR); fire is one-shot (LOOP_NONE) so the renderer can resume
    locomotion after the salvo.
"""

import bpy
import math
import os
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("RocketBarrage")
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


mat_hull = pbr("hegemony_hull", (0.48, 0.38, 0.25), metallic=0.45, rough=0.6)
mat_plate = pbr("hegemony_plate", (0.52, 0.41, 0.27), metallic=0.5, rough=0.55)
mat_dark = pbr("hegemony_dark", (0.04, 0.038, 0.035), metallic=0.2, rough=0.6)
mat_stack = pbr("stack_rust", (0.28, 0.15, 0.08), metallic=0.5, rough=0.65)
mat_exhaust = pbr("hegemony_exhaust", (0.08, 0.05, 0.04), metallic=0.3, rough=0.4, emit=(1.0, 0.45, 0.15), emit_strength=2.0)
mat_gun = pbr("hegemony_gun", (0.12, 0.13, 0.14), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg
BONES = [
    ("hull", (0, 0.85, 0.5), (0, -0.9, 0.5), None, 0),
    ("turret", (0, -0.2, 1.1), (0, -0.2, 1.5), "hull", 0),
    ("barrel", (0, -0.70, 1.62), (0, -1.60, 1.62), "turret", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("rocket-barrage_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) | 'cone'(r1, r2, depth, verts, rx, ry, rz)
PARTS = [
    # tracks (dark, countable: 2 runs)
    ("hull", mat_dark, "box", (0.55, 3.20, 0.72), (0.90, 0, 0.38), None),
    ("hull", mat_dark, "box", (0.55, 3.20, 0.72), (-0.90, 0, 0.38), None),
    # lower hull + seam plates (hegemony cue: riveted bands)
    ("hull", mat_hull, "box", (1.70, 3.05, 0.62), (0, 0, 0.68), "bevel03"),
    ("hull", mat_plate, "box", (1.72, 0.12, 0.56), (0, -0.85, 0.68), None),
    ("hull", mat_plate, "box", (1.72, 0.12, 0.56), (0, 0.05, 0.68), None),
    ("hull", mat_plate, "box", (1.72, 0.12, 0.56), (0, 1.00, 0.68), None),
    # upper hull / engine deck
    ("hull", mat_hull, "box", (1.50, 2.55, 0.40), (0, 0.15, 1.05), "bevel03"),
    ("hull", mat_plate, "box", (1.35, 0.85, 0.30), (0, -1.00, 1.00), None),
    # exhaust stacks (hegemony countable cue: 2 stacks with hot tips)
    ("hull", mat_stack, "cyl", (0.10, 0.60, 10, 0, 0, 0), (0.55, 1.05, 1.45), None),
    ("hull", mat_stack, "cyl", (0.10, 0.60, 10, 0, 0, 0), (-0.55, 1.05, 1.45), None),
    ("hull", mat_exhaust, "cyl", (0.07, 0.10, 10, 0, 0, 0), (0.55, 1.05, 1.80), None),
    ("hull", mat_exhaust, "cyl", (0.07, 0.10, 10, 0, 0, 0), (-0.55, 1.05, 1.80), None),
    # launcher pedestal (turret)
    ("turret", mat_gun, "cyl", (0.30, 0.24, 12, 0, 0, 0), (0, -0.20, 1.28), None),
    ("turret", mat_plate, "box", (0.60, 0.70, 0.26), (0, -0.25, 1.48), "bevel03"),
    ("turret", mat_dark, "box", (0.44, 0.30, 0.18), (0, -0.70, 1.62), None),
    # 6-tube launcher pack (hegemony countable cue: 6 tubes) — 2 rows x 3
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (-0.20, -1.15, 1.76), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (0.00, -1.15, 1.76), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (0.20, -1.15, 1.76), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (-0.20, -1.15, 1.56), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (0.00, -1.15, 1.56), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.05, 10, 90, 0, 0), (0.20, -1.15, 1.56), None),
    # tube collars (muzzle ends)
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (-0.20, -1.65, 1.76), None),
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (0.00, -1.65, 1.76), None),
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (0.20, -1.65, 1.76), None),
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (-0.20, -1.65, 1.56), None),
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (0.00, -1.65, 1.56), None),
    ("barrel", mat_dark, "cyl", (0.10, 0.10, 10, 90, 0, 0), (0.20, -1.65, 1.56), None),
    # team_accent slot (neutral, runtime-tinted): front plate + pack stripe
    ("hull", mat_accent, "box", (0.95, 0.07, 0.26), (0, -1.44, 1.00), None),
    ("barrel", mat_accent, "box", (0.66, 0.10, 0.44), (0, -0.80, 1.66), None),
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
# barrel along its bore. Barrel is parented under Turret so recoil follows aim,
# and carries a small rest elevation so the pack reads as artillery at rest.
PIVOTS = {name: Vector(head) for name, head, _t, _p, _r in BONES}
BARREL_REST_ELEV_DEG = 10.0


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


mesh_obj = _join_group([(b, o) for b, o in created if b == "hull"], "RocketBarrage")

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
barrel_obj.rotation_euler = (math.radians(BARREL_REST_ELEV_DEG), 0, 0)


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
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.008 * s)
    p["hull"].rotation_euler = (R(0.5 * math.sin(t * math.pi)), 0, R(0.8 * s))
    p["turret"].rotation_euler = (R(1.0 * math.sin(t * math.pi + 0.6)), 0, R(6 * math.sin(t * math.pi)))
    p["barrel"].rotation_euler = (R(2.0 * math.sin(t * math.pi)), 0, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.02 * abs(math.sin(cyc)) - 0.01)
    p["hull"].rotation_euler = (R(2.2 * math.sin(cyc + 1.0)), R(2.5 * s), 0)
    p["turret"].rotation_euler = (R(-1.0 * math.sin(cyc + 1.0)), R(-2.0 * s), R(-2.5 * s))
    p["barrel"].rotation_euler = (R(4.0), 0, 0)  # tubes travel elevated


def pose_fire(p, t):
    # snap to high elevation, kick back along the bore, settle
    kick = t / 0.08 if t < 0.08 else max(0.0, 1.0 - (t - 0.08) / 0.50)
    p["barrel"].rotation_euler = (R(14.0 + 6.0 * kick), 0, 0)
    p["barrel"].location = (0, -0.10 * kick, 0)
    p["turret"].rotation_euler = (R(-3.0 * kick), 0, 0)
    p["hull"].location = (0, -0.03 * kick, 0)
    p["hull"].rotation_euler = (R(1.8 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "rocket-barrage.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (mesh_obj, turret_obj, barrel_obj, rig):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "rocket-barrage.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "rocket-barrage.blend"), "+ rocket-barrage.glb")