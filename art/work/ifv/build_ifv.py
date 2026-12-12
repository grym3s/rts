"""Build the Ifv (Coalition 8x8 wheeled infantry fighting vehicle) — stylized
Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_ifv.py

Outputs (next to this file): ifv.blend, ifv.glb

Authoring is fully procedural (no external references). Original design.
Coalition cues: angular upper-hull stealth plates, 2 sensor pods (tier 2),
twin missile rail (tier 2 barrel count), 8 exposed road wheels (4 per side).

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at wheels/footprint). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
  - Export structure: skinned hull mesh 'Ifv' (hull bone) plus rigid mesh nodes
    'Turret' (child of Armature, origin at the turret pivot) and 'Barrel' (child
    of Turret, origin at the barrel pivot). The renderer discovers Turret/Barrel
    via ModelRegistry.FindPart and drives turret yaw aim + barrel recoil itself;
    the baked clips deform the hull mesh only.
  - Bones: hull (root), turret (vertical), barrel — kept for clip compatibility
    and skin joints.
  - team_accent material slot is neutral PBR; the runtime tints it per faction
    (front plate + turret stripe, per docs/readability.md).
  - Scale: IFV ~2.8m long overall incl. rail, ~2.1m wide, ~1.7m high
    (light-vehicle band, docs/readability.md).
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

COLLECTION = bpy.data.collections.new("Ifv")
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


mat_hull = pbr("coalition_hull", (0.36, 0.48, 0.46), metallic=0.35, rough=0.55)
mat_plate = pbr("coalition_plate", (0.38, 0.50, 0.48), metallic=0.45, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15, emit=(0.35, 1.0, 0.75), emit_strength=2.5)
mat_gun = pbr("coalition_gun", (0.10, 0.12, 0.12), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg
BONES = [
    ("hull", (0, 0.5, 0.5), (0, -0.9, 0.5), None, 0),
    ("turret", (0, -0.1, 1.0), (0, -0.1, 1.4), "hull", 0),
    ("barrel", (0, -0.55, 1.2), (0, -1.4, 1.2), "turret", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("ifv_arm")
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
    # 8 exposed road wheels (countable: 4 per side, dark rubber)
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (0.92, -0.85, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (0.92, -0.28, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (0.92, 0.28, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (0.92, 0.85, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (-0.92, -0.85, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (-0.92, -0.28, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (-0.92, 0.28, 0.30), None),
    ("hull", mat_dark, "cyl", (0.30, 0.24, 10, 0, 90, 0), (-0.92, 0.85, 0.30), None),
    # side sponsons / wheel skirts
    ("hull", mat_hull, "box", (0.30, 2.30, 0.50), (0.85, 0, 0.55), None),
    ("hull", mat_hull, "box", (0.30, 2.30, 0.50), (-0.85, 0, 0.55), None),
    # lower hull
    ("hull", mat_hull, "box", (1.60, 2.40, 0.55), (0, 0, 0.70), "bevel03"),
    # angular upper hull (coalition stealth cue) + front glacis + rear deck
    ("hull", mat_plate, "box", (1.40, 2.10, 0.40), (0, 0.05, 1.05), "bevel03"),
    ("hull", mat_plate, "box", (1.25, 0.90, 0.35), (0, -0.85, 0.95), None),
    ("hull", mat_hull, "box", (1.25, 0.90, 0.40), (0, 0.80, 1.00), None),
    # rear ramp door
    ("hull", mat_dark, "box", (0.95, 0.08, 0.45), (0, 1.22, 1.00), None),
    # turret: small angular faceted block + flat roof
    ("turret", mat_plate, "box", (0.80, 0.90, 0.40), (0, -0.10, 1.20), "bevel03"),
    ("turret", mat_hull, "box", (0.60, 0.70, 0.14), (0, -0.10, 1.46), None),
    # sensor array (coalition countable cue: 2 emissive sensor pods)
    ("turret", mat_glow, "box", (0.10, 0.05, 0.09), (-0.26, -0.55, 1.28), None),
    ("turret", mat_glow, "box", (0.10, 0.05, 0.09), (0.26, -0.55, 1.28), None),
    # sensor mast
    ("turret", mat_dark, "cyl", (0.03, 0.20, 8, 0, 0, 0), (0, 0.15, 1.60), None),
    # missile rail (countable cue: 2 rails + 2 missiles)
    ("barrel", mat_dark, "box", (0.36, 0.25, 0.14), (0, -0.55, 1.20), None),
    ("barrel", mat_gun, "cyl", (0.05, 1.10, 10, 90, 0, 0), (-0.14, -1.00, 1.22), None),
    ("barrel", mat_gun, "cyl", (0.05, 1.10, 10, 90, 0, 0), (0.14, -1.00, 1.22), None),
    ("barrel", mat_plate, "cyl", (0.04, 0.50, 8, 90, 0, 0), (-0.14, -1.05, 1.24), None),
    ("barrel", mat_plate, "cyl", (0.04, 0.50, 8, 90, 0, 0), (0.14, -1.05, 1.24), None),
    ("barrel", mat_gun, "cone", (0.04, 0.005, 0.18, 8, -90, 0, 0), (-0.14, -1.39, 1.24), None),
    ("barrel", mat_gun, "cone", (0.04, 0.005, 0.18, 8, -90, 0, 0), (0.14, -1.39, 1.24), None),
    # team_accent slot (neutral, runtime-tinted): front plate + turret stripe
    ("hull", mat_accent, "box", (0.95, 0.07, 0.28), (0, -1.24, 0.85), None),
    ("turret", mat_accent, "box", (0.84, 0.10, 0.26), (0, -0.52, 1.20), None),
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


mesh_obj = _join_group([(b, o) for b, o in created if b == "hull"], "Ifv")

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
    p["turret"].rotation_euler = (R(1.2 * math.sin(t * math.pi + 0.8)), 0, R(6 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.02 * abs(math.sin(cyc)) - 0.01)
    p["hull"].rotation_euler = (R(2.0 * math.sin(cyc + 1.0)), R(2.5 * s), 0)
    p["turret"].rotation_euler = (R(-1.0 * math.sin(cyc + 1.0)), R(-2.0 * s), R(-2.5 * s))


def pose_fire(p, t):
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["barrel"].location = (0, -0.12 * kick, 0)
    p["turret"].rotation_euler = (R(2.5 * kick), 0, 0)
    p["hull"].location = (0, -0.02 * kick, 0)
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
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "ifv.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (mesh_obj, turret_obj, barrel_obj, rig):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "ifv.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "ifv.blend"), "+ ifv.glb")