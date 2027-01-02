"""Build the Ascendant skimmer: hover scout on three hover pods + idle/move/fire.

Run:
  blender --background --factory-startup --python build_skimmer.py

Outputs (next to this file): skimmer.blend, skimmer.glb

Authoring is fully procedural (no external references). Original design:
small flat delta-wing skimmer riding on three dark hover pods (countable cue:
3 pods), a tall thin sensor mast (countable cue: 1 mast) topped by a rotating
sensor dish on the 'Rotor' part node, and a tiny autocannon on a small
'Turret'+'Barrel' part-node pair with a muzzle-flash cone. Follows the
glaive/wraith rig pattern (hull skinned mesh + plain part nodes).

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at the ground plane; the hover
    pods float ~0.11 m above it). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
  - Skinned mesh 'Skimmer' holds the hull geometry (hull bone only). Rotor,
    Turret and Barrel are plain part nodes (empties named 'Rotor'/'Turret'/
    'Barrel', Barrel nested under Turret) with their geometry parented under
    them: ModelRegistry.FindPart finds Node3D children by name
    (case-insensitive); the renderer spins the Rotor node and drives turret
    aim / barrel recoil on the geometry (glaive/wraith pattern).
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~2.5 m long overall, ~2.5 m wingspan, ~1.6 m high to the dish.
  - Actions: idle / move (looping, bob + rotor spin) and fire (8-frame
    one-shot, loop:false, barrel muzzle-flash scale), all at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Skimmer")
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

# name, head, tail, parent, roll_deg — hull carries the skinned geometry;
# rotorSpin/flash are animation-only bones (the Rotor/Turret/Barrel part-node
# empties stay plain Node3Ds for ModelRegistry.FindPart and runtime aim).
BONES = [
    ("hull", (0, 0, 0.30), (0, -1.15, 0.30), None, 0),
    ("rotorSpin", (0.0, 0.62, 1.36), (0.0, 0.62, 1.60), None, 0),
    ("flash", (0.0, -1.10, 0.50), (0.0, -1.34, 0.50), None, 0),
]

# Part-node pivots (authored -Y then flipped to +Y).
ROTOR_PIVOT = (0.0, 0.62, 1.44)   # top of the sensor mast (sensor dish hub)
TURRET_PIVOT = (0.0, -0.55, 0.50)  # small autocannon ring
BARREL_PIVOT = (0.0, -0.80, 0.50)  # barrel trunnion
FLASH_LOC = (0.0, -1.30, 0.50)     # muzzle tip (flash cone origin)

# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("skimmer_arm")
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
    # flat delta hull: nose wedge + centre body + rear deck
    ("hull", mat_hull, "box", (0.42, 0.90, 0.16), (0.0, -0.62, 0.42), "bevel025"),
    ("hull", mat_hull, "box", (0.92, 1.30, 0.20), (0.0, 0.05, 0.40), "bevel03"),
    ("hull", mat_plate, "box", (0.70, 0.60, 0.14), (0.0, 0.75, 0.46), None),
    # swept delta wings (countable cue: 2 wings)
    ("hull", mat_plate, "box", (1.05, 0.50, 0.07), (0.62, 0.18, 0.34), "z35"),
    ("hull", mat_plate, "box", (1.05, 0.50, 0.07), (-0.62, 0.18, 0.34), "z-35"),
    # three hover pods: dark discs with phase-glow undersides (countable cue: 3 pods)
    ("hull", mat_dark, "cyl", (0.30, 0.16, 16), (0.0, -0.72, 0.24), None),
    ("hull", mat_glow, "cyl", (0.22, 0.05, 16), (0.0, -0.72, 0.135), None),
    ("hull", mat_dark, "cyl", (0.30, 0.16, 16), (0.95, 0.52, 0.24), None),
    ("hull", mat_glow, "cyl", (0.22, 0.05, 16), (0.95, 0.52, 0.135), None),
    ("hull", mat_dark, "cyl", (0.30, 0.16, 16), (-0.95, 0.52, 0.24), None),
    ("hull", mat_glow, "cyl", (0.22, 0.05, 16), (-0.95, 0.52, 0.135), None),
    # tall thin sensor mast (countable cue: 1 mast) + sensor head box
    ("hull", mat_gun, "cyl", (0.045, 1.00, 10), (0.0, 0.62, 0.92), None),
    ("hull", mat_plate, "box", (0.14, 0.14, 0.12), (0.0, 0.62, 1.40), None),
    # sensor dish on the Rotor node (spins about Z; countable cue: 1 dish)
    ("rotor", mat_dark, "cyl", (0.05, 0.10, 8), (0.0, 0.62, 1.44), None),
    ("rotor", mat_plate, "cone", (0.34, 0.06, 0.20, 16, -20, 0, 0), (0.0, 0.62, 1.56), None),
    ("rotor", mat_glow, "cyl", (0.035, 0.06, 8), (0.0, 0.55, 1.66), None),
    # tiny autocannon: ring on the Turret node, barrel on the Barrel node
    # (countable cue: 1 barrel)
    ("turret", mat_gun, "box", (0.24, 0.30, 0.18), (0.0, -0.50, 0.52), "bevel025"),
    ("turret", mat_plate, "cyl", (0.13, 0.12, 10), (0.0, -0.55, 0.63), None),
    ("barrel", mat_gun, "cyl", (0.035, 0.55, 10, 90, 0, 0), (0.0, -1.02, 0.50), None),
    ("barrel", mat_glow, "cyl", (0.05, 0.08, 10, 90, 0, 0), (0.0, -1.24, 0.50), None),
    # team_accent slot (neutral, runtime-tinted): nose chevron + wing stripes
    ("hull", mat_accent, "box", (0.10, 0.30, 0.18), (0.0, -1.04, 0.42), "z45"),
    ("hull", mat_accent, "box", (0.45, 0.10, 0.075), (0.62, 0.18, 0.38), "z35"),
    ("hull", mat_accent, "box", (0.45, 0.10, 0.075), (-0.62, 0.18, 0.38), "z-35"),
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
            bev.width = {"bevel025": 0.025, "bevel03": 0.03}[tag]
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
    if tag and tag.startswith("z"):
        o.rotation_euler = (0.0, 0.0, math.radians(float(tag[1:])))
    o.location = centre
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# join + bind — hull geometry stays skinned to the hull bone; rotor/turret/
# barrel geometry is parented under plain part nodes named 'Rotor'/'Turret'/
# 'Barrel' so ModelRegistry.FindPart finds Node3D children and the renderer
# spins the Rotor node and moves turret/barrel geometry for aim and recoil.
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


mesh_obj = _join({"hull"}, "Skimmer")
bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

rotor_node = _empty("Rotor", _fy(ROTOR_PIVOT), rig)
turret_node = _empty("Turret", _fy(TURRET_PIVOT), rig)
barrel_node = _empty("Barrel", _fy(BARREL_PIVOT), turret_node)
rotor_mesh = _join({"rotor"}, "SkimmerRotor")
turret_mesh = _join({"turret"}, "SkimmerTurret")
barrel_mesh = _join({"barrel"}, "SkimmerBarrel")
bpy.context.view_layer.update()
for pm, node in ((rotor_mesh, rotor_node), (turret_mesh, turret_node),
                 (barrel_mesh, barrel_node)):
    pm.parent = node
    pm.matrix_parent_inverse = node.matrix_world.inverted()

# Re-parent the Rotor part node to the animation-only 'rotorSpin' bone so the
# baked idle/move clips spin the dish; the empty keeps its world transform and
# FindPart still sees a plain Node3D named 'Rotor'. The renderer may also spin
# this node at runtime (wraith pattern).
bpy.context.view_layer.update()
_rotor_world = rotor_node.matrix_world.copy()
rotor_node.parent = rig
rotor_node.parent_type = 'BONE'
rotor_node.parent_bone = "rotorSpin"
rotor_node.matrix_parent_inverse.identity()
rotor_node.matrix_world = _rotor_world
bpy.context.view_layer.update()

# muzzle flash cone on the animation-only 'flash' bone: hidden by default,
# scaled up during the 8-frame fire one-shot (the countable muzzle-flash cue).
bpy.ops.mesh.primitive_cone_add(radius1=0.10, radius2=0.015, depth=0.34,
                                vertices=10, location=(0, 0, 0))
flash = bpy.context.active_object
flash.rotation_euler = (math.radians(-90), 0, 0)  # cone axis -> +Y (final forward)
bpy.ops.object.transform_apply(rotation=True)
flash.location = _fy(FLASH_LOC)
flash.data.materials.append(mat_glow)
flash.name = flash.data.name = "SkimmerFlash"
link(flash)
bpy.context.view_layer.update()
_flash_world = flash.matrix_world.copy()
flash.parent = rig
flash.parent_type = 'BONE'
flash.parent_bone = "flash"
flash.matrix_parent_inverse.identity()
flash.matrix_world = _flash_world
bpy.context.view_layer.update()
flash.scale = (0.001, 0.001, 0.001)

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
            b.scale = (1, 1, 1)
        pose_fn(pose, t)
        for b in pose:
            b.keyframe_insert("location", frame=f)
            b.keyframe_insert("rotation_euler", frame=f)
            b.keyframe_insert("scale", frame=f)
    act.use_fake_user = True
    return act


def pose_idle(p, t):
    # hover hold: gentle bob + sensor dish spin (1 rev per 48-frame loop)
    cyc = t * 2 * math.pi
    p["hull"].location = (0, 0, 0.025 * math.sin(cyc))
    p["hull"].rotation_euler = (R(0.8 * math.sin(cyc + 0.5)), R(1.0 * math.sin(cyc)), 0)
    p["rotorSpin"].rotation_euler = (0, 0, R(360 * t))


def pose_move(p, t):
    # hover transit: stronger bob + chassis lean, dish spins faster
    # (2 rev per 24-frame loop = 4x the idle rate)
    cyc = t * 2 * math.pi
    p["hull"].location = (0, 0, 0.05 * math.sin(cyc) - 0.01)
    p["hull"].rotation_euler = (R(3.5 + 0.8 * math.sin(cyc)), R(1.8 * math.sin(cyc + 0.7)), 0)
    p["rotorSpin"].rotation_euler = (0, 0, R(720 * t))


def pose_fire(p, t):
    # recoil kick + muzzle-flash scale pop over the 8-frame one-shot; barrel
    # aim/recoil itself is runtime-driven by the renderer
    kick = math.sin(math.pi * t)
    p["hull"].location = (0, -0.05 * kick, 0.01 * kick)
    p["hull"].rotation_euler = (R(-2.5 * kick), 0, 0)
    s = 0.001 + 0.999 * kick
    p["flash"].scale = (s, s, s)


# fire is a one-shot: duration 7 + the seamless extra frame == 8 keyframed
# frames, max time 8/24 s = 0.333 s (weapon cooldown is 10 ticks).
actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 7, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "skimmer.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, rotor_node, rotor_mesh, turret_node, barrel_node,
          turret_mesh, barrel_mesh, flash):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "skimmer.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "skimmer.blend"), "+ skimmer.glb")
