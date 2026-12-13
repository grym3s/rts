"""Build the Hegemony scout-halftrack: wheeled/tracked scout + idle/move/fire.

Run: blender --background --factory-startup --python-exit-code 1 --python build_scout-halftrack.py
Outputs (next to this file): scout-halftrack.blend, scout-halftrack.glb

Fully procedural, original design: cheap mass-produced scout with a wheeled
front axle (countable: 2 wheels), rear track pods (countable: 2 tracks), an
open-topped hull with a raised driver cab, and a single light autocannon on a
shielded pintle mount at the rear (countable: 1 barrel). Follows the glaive
rig pattern: hull skinned mesh + 'Turret'/'Barrel' part nodes for runtime aim
and recoil (ModelRegistry.FindPart).

Coordinate contract:
  - Blender Z-up, origin at ground (z=0 at wheel bottoms). Parts authored
    facing -Y, rest pose flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, y=0 base.
  - 'team_accent' material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~4.4 m long, ~2.2 m wide, ~2.3 m high.
  - Actions: idle / move / fire at 24 fps (fire is a 12-frame one-shot).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("ScoutHalftrack")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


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


mat_hull = pbr("hegemony_hull", (0.52, 0.44, 0.34), metallic=0.4, rough=0.6)
mat_plate = pbr("hegemony_plate", (0.55, 0.46, 0.36), metallic=0.55, rough=0.45)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_rubber = pbr("rubber_track", (0.03, 0.03, 0.032), metallic=0.0, rough=0.9)
mat_gun = pbr("autocannon", (0.06, 0.06, 0.065), metallic=0.6, rough=0.4)
mat_lamp = pbr("headlamp", (0.9, 0.85, 0.6), metallic=0.0, rough=0.3,
               emit=(1.0, 0.95, 0.7), emit_strength=1.5)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

BONES = [
    ("hull", (0, 0, 0.4), (0, -1.4, 0.4), None, 0),
]

TURRET_PIVOT = (0, 0.55, 1.55)
BARREL_PIVOT = (0, 0.10, 1.62)


def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("scout_halftrack_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz)
PARTS = [
    # front wheels (countable: 2) — axles along X
    ("hull", mat_rubber, "cyl", (0.52, 0.28, 14, 0, 90, 0), (0.95, -1.45, 0.52), None),
    ("hull", mat_rubber, "cyl", (0.52, 0.28, 14, 0, 90, 0), (-0.95, -1.45, 0.52), None),
    ("hull", mat_plate, "cyl", (0.22, 0.30, 10, 0, 90, 0), (0.95, -1.45, 0.52), None),
    ("hull", mat_plate, "cyl", (0.22, 0.30, 10, 0, 90, 0), (-0.95, -1.45, 0.52), None),
    # rear track pods (countable: 2)
    ("hull", mat_rubber, "box", (0.42, 2.30, 0.60), (0.88, 0.55, 0.42), "trk"),
    ("hull", mat_rubber, "box", (0.42, 2.30, 0.60), (-0.88, 0.55, 0.42), "trk"),
    ("hull", mat_dark, "cyl", (0.30, 0.44, 10, 0, 90, 0), (0.88, -0.35, 0.42), None),
    ("hull", mat_dark, "cyl", (0.30, 0.44, 10, 0, 90, 0), (-0.88, -0.35, 0.42), None),
    ("hull", mat_dark, "cyl", (0.30, 0.44, 10, 0, 90, 0), (0.88, 1.42, 0.42), None),
    ("hull", mat_dark, "cyl", (0.30, 0.44, 10, 0, 90, 0), (-0.88, 1.42, 0.42), None),
    # hull frame + open-topped body
    ("hull", mat_hull, "box", (1.90, 3.90, 0.34), (0, 0.10, 0.85), "bevel03"),
    ("hull", mat_hull, "box", (1.86, 2.60, 0.52), (0, 0.70, 1.24), None),
    ("hull", mat_plate, "box", (1.90, 0.16, 0.62), (0, 1.92, 1.30), None),  # rear plate
    ("hull", mat_plate, "box", (0.14, 2.55, 0.62), (0.93, 0.70, 1.30), None),
    ("hull", mat_plate, "box", (0.14, 2.55, 0.62), (-0.93, 0.70, 1.30), None),
    # driver cab with dark armoured glass + headlamps
    ("hull", mat_plate, "box", (1.60, 1.00, 0.72), (0, -0.85, 1.62), "bevel03"),
    ("hull", mat_dark, "box", (1.30, 0.06, 0.34), (0, -1.36, 1.72), None),
    ("hull", mat_lamp, "cyl", (0.09, 0.06, 10, 90, 0, 0), (0.55, -1.38, 1.30), None),
    ("hull", mat_lamp, "cyl", (0.09, 0.06, 10, 90, 0, 0), (-0.55, -1.38, 1.30), None),
    # front bumper + grille (team_accent bar)
    ("hull", mat_dark, "box", (1.80, 0.18, 0.24), (0, -1.50, 0.62), None),
    ("hull", mat_accent, "box", (1.30, 0.08, 0.14), (0, -1.60, 1.05), None),
    # spare wheel on the rear plate
    ("hull", mat_rubber, "cyl", (0.46, 0.24, 14, 90, 0, 0), (0, 2.06, 1.24), None),
    # pintle autocannon: shield + 1 barrel (countable: 1 barrel).
    # Centres are authored WORLD coords: turret parts around TURRET_PIVOT,
    # barrel parts around BARREL_PIVOT (same convention as the hull parts).
    ("turret", mat_plate, "cyl", (0.34, 0.26, 12), (0, 0.55, 1.55), None),
    ("turret", mat_plate, "box", (0.72, 0.14, 0.56), (0, 0.33, 1.65), "bevel025"),
    ("turret", mat_accent, "box", (0.16, 0.15, 0.30), (0.40, 0.50, 1.65), None),
    ("turret", mat_accent, "box", (0.16, 0.15, 0.30), (-0.40, 0.50, 1.65), None),
    ("barrel", mat_gun, "cyl", (0.05, 1.10, 10, 90, 0, 0), (0, -0.45, 1.62), None),
    ("barrel", mat_gun, "cyl", (0.075, 0.18, 10, 90, 0, 0), (0, 0.05, 1.62), None),
    ("barrel", mat_dark, "box", (0.10, 0.22, 0.14), (0, 0.18, 1.60), None),  # ammo feed box
]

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
    bpy.context.view_layer.update()
    e.matrix_parent_inverse = parent.matrix_world.inverted()
    return e


mesh_obj = _join({"hull"}, "ScoutHalftrack")
bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

turret_node = _empty("Turret", _fy(TURRET_PIVOT), rig)
barrel_node = _empty("Barrel", _fy(BARREL_PIVOT), turret_node)
turret_mesh = _join({"turret"}, "ScoutHalftrackTurret")
barrel_mesh = _join({"barrel"}, "ScoutHalftrackBarrel")
# turret/barrel parts were authored in -Y space; flip them to match the rig
for pm in (turret_mesh, barrel_mesh):
    pm.rotation_euler = (0, 0, math.pi)
bpy.context.view_layer.update()
for pm, node in ((turret_mesh, turret_node), (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()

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
    # engine idle: fast small shudder
    s = math.sin(t * 2 * math.pi * 4)
    p["hull"].location = (0, 0, 0.006 * s)
    p["hull"].rotation_euler = (R(0.4 * s), 0, R(0.3 * math.sin(t * 2 * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc * 3)
    p["hull"].location = (0, 0, 0.02 * abs(s) - 0.01)
    p["hull"].rotation_euler = (R(1.6 * math.sin(cyc + 0.5)), R(1.2 * s), 0)


def pose_fire(p, t):
    # chassis recoil; barrel recoil itself is runtime-driven by the renderer
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].location = (0, 0.03 * kick, -0.006 * kick)
    p["hull"].rotation_euler = (R(-1.2 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 12, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "scout-halftrack.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "scout-halftrack.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "scout-halftrack.blend"), "+ scout-halftrack.glb")
