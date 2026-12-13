"""Build the Ascendant sever: amphibious hover destroyer with twin naval guns.

Run:
  blender --background --factory-startup --python-exit-code 1 --python build_sever.py

Outputs (next to this file): sever.blend, sever.glb

Authoring is fully procedural (no external references). Original design:
long sleek hover hull on two side pods with a ventral phase-glow strip, raised
forecastle, aft superstructure block with bridge, single naval twin-gun turret
(two joined barrels + muzzle flash). Follows the glaive rig pattern
(skinned hull + plain 'Turret'/'Barrel' part nodes).

Coordinate contract:
  - Blender Z-up, origin at the waterline (z=0 at waterline). Parts are
    authored facing -Y, then flipped to +Y (glTF export +Y up maps Blender +Y
    to glTF -Z: Godot forward = -Z).
  - Skinned mesh 'Sever' holds the hull geometry (hull bone only). Turret and
    Barrel are plain part nodes (empties named 'Turret'/'Barrel', Barrel nested
    under Turret) with their geometry parented under them: ModelRegistry.FindPart
    finds Node3D children by name (case-insensitive) for runtime aim/recoil.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~7m long, ~2.8m wide, ~2.4m high.
  - Actions at 24 fps: idle (waterline bob, 48f loop) / move (pitch/lean, 24f
    loop) / fire (9f one-shot <= 0.40s: barrel recoil kick + muzzle flash pop).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Sever")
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
mat_flash = pbr("muzzle_flash", (0.30, 0.18, 0.55), metallic=0.0, rough=0.2,
                emit=(0.75, 0.55, 1.0), emit_strength=6.0)

# name, head, tail, parent, roll_deg — hull only; turret/barrel are part nodes.
BONES = [
    ("hull", (0, 0, 0.60), (0, -1.40, 0.60), None, 0),
]

# Part-node pivots (authored -Y then flipped to +Y).
TURRET_PIVOT = (0, 1.55, 1.55)
BARREL_PIVOT = (0, 2.00, 1.62)


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("sever_arm")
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
    # side hover pods (countable cue: 2 pods)
    ("hull", mat_dark, "box", (0.58, 6.20, 0.52), (1.10, 0.10, 0.32), "bevel04"),
    ("hull", mat_dark, "box", (0.58, 6.20, 0.52), (-1.10, 0.10, 0.32), "bevel04"),
    # pod aft thruster glow (amphibious hover drive)
    ("hull", mat_glow, "box", (0.40, 0.10, 0.28), (1.10, -3.02, 0.34), None),
    ("hull", mat_glow, "box", (0.40, 0.10, 0.28), (-1.10, -3.02, 0.34), None),
    # ventral phase-glow strip (ascendant phase-hover cue)
    ("hull", mat_glow, "box", (1.70, 4.60, 0.10), (0, 0.10, 0.10), None),
    # main hull deck spanning the pods
    ("hull", mat_hull, "box", (2.10, 5.60, 0.50), (0, 0.10, 0.75), "bevel03"),
    # raised forecastle (bow)
    ("hull", mat_plate, "box", (1.70, 1.60, 0.55), (0, 2.00, 1.05), "bevel03"),
    ("hull", mat_plate, "box", (1.30, 0.80, 0.34), (0, 2.95, 0.95), None),
    # side sponson plates
    ("hull", mat_plate, "box", (0.30, 3.60, 0.30), (0.95, 0.30, 1.05), None),
    ("hull", mat_plate, "box", (0.30, 3.60, 0.30), (-0.95, 0.30, 1.05), None),
    # aft superstructure block
    ("hull", mat_hull, "box", (1.60, 1.70, 0.80), (0, -1.55, 1.40), "bevel03"),
    # bridge (countable cue: 1 bridge) with phase-glass band
    ("hull", mat_plate, "box", (1.30, 0.90, 0.50), (0, -1.05, 1.98), "bevel025"),
    ("hull", mat_glow, "box", (1.12, 0.06, 0.22), (0, -0.57, 1.98), None),
    # mast + sensor
    ("hull", mat_dark, "cyl", (0.05, 0.55, 8, 0, 0, 0), (0, -1.80, 2.45), None),
    ("hull", mat_glow, "box", (0.16, 0.16, 0.08), (0, -1.80, 2.76), None),
    # team_accent slot (neutral, runtime-tinted): bow plate + hull stripes
    ("hull", mat_accent, "box", (0.06, 0.90, 0.34), (0, 3.32, 0.95), None),
    ("hull", mat_accent, "box", (0.05, 2.40, 0.14), (1.11, 0.30, 0.98), None),
    ("hull", mat_accent, "box", (0.05, 2.40, 0.14), (-1.11, 0.30, 0.98), None),
    # turret: faceted mount + flat top
    ("turret", mat_plate, "box", (1.05, 1.25, 0.52), (0, 1.45, 1.80), "bevel03"),
    ("turret", mat_hull, "box", (0.80, 0.95, 0.16), (0, 1.45, 2.12), None),
    ("turret", mat_glow, "box", (0.09, 0.05, 0.09), (0.34, 0.88, 1.92), None),
    ("turret", mat_glow, "box", (0.09, 0.05, 0.09), (-0.34, 0.88, 1.92), None),
    ("turret", mat_accent, "box", (1.08, 0.10, 0.26), (0, 0.88, 1.80), None),
    # twin naval guns: two joined barrels + mantlet + muzzle rings (countable
    # cue: 2 barrels)
    ("barrel", mat_gun, "box", (0.66, 0.26, 0.34), (0, 2.08, 1.62), "bevel025"),
    ("barrel", mat_gun, "cyl", (0.085, 1.60, 10, 90, 0, 0), (0.20, 2.95, 1.62), None),
    ("barrel", mat_gun, "cyl", (0.085, 1.60, 10, 90, 0, 0), (-0.20, 2.95, 1.62), None),
    ("barrel", mat_glow, "cyl", (0.098, 0.10, 10, 90, 0, 0), (0.20, 3.68, 1.62), None),
    ("barrel", mat_glow, "cyl", (0.098, 0.10, 10, 90, 0, 0), (-0.20, 3.68, 1.62), None),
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


mesh_obj = _join({"hull"}, "Sever")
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
turret_mesh = _join({"turret"}, "SeverTurret")
barrel_mesh = _join({"barrel"}, "SeverBarrel")
bpy.context.view_layer.update()
for pm, node in ((turret_mesh, turret_node), (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()

# muzzle flash: twin cones at the barrel tips, parented under Barrel, hidden
# (scale 0) except during the fire clip pop.
mflash_objs = []
for mx in (0.20, -0.20):
    bpy.ops.mesh.primitive_cone_add(radius1=0.16, radius2=0.0, depth=0.55,
                                    vertices=8, location=(0, 0, 0))
    fc = bpy.context.active_object
    fc.rotation_euler = (math.radians(-90), 0, 0)
    bpy.ops.object.transform_apply(rotation=True)
    fc.location = (mx, 4.05, 1.62)
    bpy.ops.object.transform_apply(location=True)
    fc.data.materials.append(mat_flash)
    fc.name = fc.data.name = "SeverMuzzleFlash" if not mflash_objs else f"SeverMuzzleFlash{len(mflash_objs) + 1}"
    link(fc)
    bpy.context.view_layer.update()
    fc.parent = barrel_node
    fc.matrix_parent_inverse = barrel_node.matrix_world.inverted()
    mflash_objs.append(fc)


# actions
scene = bpy.context.scene
scene.render.fps = 24
rig.animation_data_create()
R = math.radians


def bake(name, duration_frames, pose_fn):
    act = bpy.data.actions.new(name)
    try:
        act.solo = 'NONE'  # allow extra object F-Curves (barrel/flash) in same action
    except (AttributeError, TypeError):
        pass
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
    # waterline bob for the amphibious hover (turret aim is runtime-driven)
    s = math.sin(t * 2 * math.pi)
    p["hull"].location = (0, 0, 0.035 * s)
    p["hull"].rotation_euler = (R(1.1 * math.sin(t * math.pi)), 0, R(0.8 * s))


def pose_move(p, t):
    # hover transit: pitch/lean, chine spray bob
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.05 * abs(math.sin(cyc)) - 0.02)
    p["hull"].rotation_euler = (R(-2.2 + 1.8 * s), R(2.4 * s), 0)


def pose_fire(p, t):
    # chassis kick only; barrel recoil + muzzle flash are keyed on the part
    # nodes below (fire is a 9-frame one-shot, <= 0.40 s ship cap)
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].location = (0, -0.05 * kick, 0)
    p["hull"].rotation_euler = (R(-1.8 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 8, pose_fire),  # 9 keyframes: exporter time = frame/24 → 0.375 s max
}

# fire extras on the part nodes: Barrel slides back along its local Y (turret
# aim axis) and the muzzle flash pops. Keyframed into the same 'fire' action.
fire_act = actions["fire"]
barrel_node.animation_data_create()
barrel_node.animation_data.action = fire_act
_bp = _fy(BARREL_PIVOT)
for f in (1, 3, 4, 9):
    slide = {1: 0.0, 3: -0.24, 4: -0.18, 9: 0.0}[f]
    barrel_node.location = (_bp[0], _bp[1] + slide, _bp[2])
    barrel_node.keyframe_insert("location", frame=f)
for fc in mflash_objs:
    fc.animation_data_create()
    fc.animation_data.action = fire_act
    for f, s in ((1, 0.0), (2, 1.3), (4, 0.8), (6, 0.0), (9, 0.0)):
        fc.scale = (s, s, s)
        fc.keyframe_insert("scale", frame=f)

scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "sever.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in [rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh] + mflash_objs:
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "sever.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "sever.blend"), "+ sever.glb")
