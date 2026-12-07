"""Build the Ascendant wraith: rotor gunship with chin cannon + idle/move/fire.

Run:
  blender --background --factory-startup --python build_wraith.py

Outputs (next to this file): wraith.blend, wraith.glb

Authoring is fully procedural (no external references). Original design:
sleek violet gunship fuselage with cockpit glass, straight wings with glow
engine tips, tail fin, a 3-blade main rotor on a dorsal mast (Rotor bone —
the renderer spins any part named "Rotor"), and a chin energy cannon
(Turret/Barrel bones for aim and recoil). Follows the bastion-gunship rotor
pattern and the lancer-mbt turret pattern.

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at skid underside; the renderer
    lifts air units by AirAltitude). Parts are authored facing -Y, then the
    rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, y=0 base.
  - Skinned mesh 'Wraith' holds the hull geometry (hull bone only). Rotor,
    Turret and Barrel are plain part nodes (empties; Barrel nested under
    Turret) with their geometry parented under them: ModelRegistry.FindPart
    finds Node3D children by name, and the renderer spins the Rotor node and
    drives Turret aim / Barrel recoil at runtime (Sol review of 4b0d27b).
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~5.4m fuselage + rotor span, ~2.4m high — a light gunship.
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Wraith")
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
mat_glass = pbr("cockpit_glass", (0.05, 0.06, 0.09), metallic=0.2, rough=0.15,
                emit=(0.35, 0.55, 1.0), emit_strength=0.8)
mat_rotor = pbr("rotor_blade", (0.08, 0.08, 0.11), metallic=0.3, rough=0.6)
mat_gun = pbr("ascendant_gun", (0.10, 0.09, 0.13), metallic=0.5, rough=0.4)
mat_accent = pbr("team_accent", (0.55, 0.55, 0.55), metallic=0.3, rough=0.5)

ROTOR_Z = 2.35  # hub height of the main rotor

# name, head, tail, parent, roll_deg — hull only; rotor/turret/barrel are part nodes.
BONES = [
    ("hull", (0, 0, 1.20), (0, -1.20, 1.20), None, 0),
]

# Part-node pivots: rotor hub is world (after the +Y flip); turret/barrel are
# authored -Y and flipped with _fy at creation.
ROTOR_PIVOT = (0, -0.25, ROTOR_Z)
TURRET_PIVOT = (0, -1.35, 0.45)
BARREL_PIVOT = (0, -1.70, 0.65)


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("wraith_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) | 'cone'(r1,r2,depth,verts,rx,ry,rz) | 'blade'(x_pivot_ang)
PARTS = [
    # fuselage: keel + mid body (countable cue: single sleek hull)
    ("hull", mat_hull, "box", (1.20, 4.40, 0.85), (0, 0.10, 1.20), "bevel04"),
    ("hull", mat_plate, "box", (0.95, 3.40, 0.55), (0, -0.10, 1.72), "bevel03"),
    # nose taper + cockpit glass (front = -Y; cone rx is negated by _fargs)
    ("hull", mat_plate, "cone", (0.55, 0.16, 1.10, 4, -90, 0, 0), (0, -2.55, 1.25), None),
    ("hull", mat_glass, "box", (0.62, 1.00, 0.42), (0, -1.55, 1.86), "bevel03"),
    # straight wings + glow engine tips (countable cue: 2 wings)
    ("hull", mat_plate, "box", (3.30, 0.75, 0.18), (0, 0.15, 1.55), "bevel025"),
    ("hull", mat_dark, "cyl", (0.24, 0.90, 10, 90, 0, 0), (1.72, 0.15, 1.55), None),
    ("hull", mat_dark, "cyl", (0.24, 0.90, 10, 90, 0, 0), (-1.72, 0.15, 1.55), None),
    ("hull", mat_glow, "cyl", (0.20, 0.12, 10, 90, 0, 0), (2.20, 0.15, 1.55), None),
    ("hull", mat_glow, "cyl", (0.20, 0.12, 10, 90, 0, 0), (-2.20, 0.15, 1.55), None),
    # tail: fin + stabiliser + rear thruster glow
    ("hull", mat_hull, "box", (0.18, 0.95, 1.05), (0, 2.45, 1.95), "bevel025"),
    ("hull", mat_plate, "box", (1.90, 0.55, 0.12), (0, 2.40, 1.55), None),
    ("hull", mat_glow, "box", (0.42, 0.10, 0.30), (0, 2.92, 1.20), None),
    # landing skids (dark, countable: 2)
    ("hull", mat_dark, "box", (0.22, 1.90, 0.16), (0.62, 0.10, 0.30), None),
    ("hull", mat_dark, "box", (0.22, 1.90, 0.16), (-0.62, 0.10, 0.30), None),
    ("hull", mat_dark, "box", (0.14, 0.30, 0.55), (0.62, -0.55, 0.62), None),
    ("hull", mat_dark, "box", (0.14, 0.30, 0.55), (-0.62, -0.55, 0.62), None),
    # dorsal rotor mast + nacelle (countable cue: 1 rotor)
    ("hull", mat_plate, "cyl", (0.30, 0.85, 10), (0, 0.25, 1.95), None),
    ("hull", mat_dark, "cyl", (0.20, 0.30, 10), (0, 0.25, 2.30), None),
    # rotor: hub + 3 blades (120 deg spacing, pivot at hub)
    ("rotor", mat_dark, "cyl", (0.26, 0.24, 10), (0, 0.25, ROTOR_Z), None),
    # chin turret: mount + housing; barrel: lance + glow tip
    ("turret", mat_dark, "box", (0.52, 0.72, 0.42), (0, -1.35, 0.62), "bevel03"),
    ("turret", mat_gun, "box", (0.34, 0.50, 0.26), (0, -1.62, 0.62), None),
    ("barrel", mat_gun, "cyl", (0.055, 1.30, 10, 90, 0, 0), (0, -2.30, 0.65), None),
    ("barrel", mat_glow, "cyl", (0.075, 0.14, 10, 90, 0, 0), (0, -2.95, 0.65), None),
    # team_accent slot (neutral, runtime-tinted): wing stripes + turret band
    ("hull", mat_accent, "box", (0.60, 0.70, 0.20), (1.35, 0.15, 1.56), None),
    ("hull", mat_accent, "box", (0.60, 0.70, 0.20), (-1.35, 0.15, 1.56), None),
    ("turret", mat_accent, "box", (0.54, 0.10, 0.30), (0, -1.05, 0.62), None),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
    if pr == "cone":
        return (a[0], a[1], a[2], a[3], -a[4], -a[5], a[6])
    return a


PARTS = [(b, m, pr, _fargs(pr, a), _fy(ctr), tg) for b, m, pr, a, ctr, tg in PARTS]

# rotor blades appended procedurally (bastion pattern): horizontal blades
# pivoting at the hub, 120 deg apart, parented to the Rotor part node.
for i in range(3):
    PARTS.append(("rotor", mat_rotor, "blade", (0.0, math.radians(120 * i)), None, None))


def _mk_blade(ang):
    bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
    o = bpy.context.active_object
    o.scale = (2.30, 0.30, 0.06)
    bpy.ops.object.transform_apply(scale=True)
    for v in o.data.vertices:
        v.co.x += 1.15  # pivot at the hub end, blade along +x
    o.rotation_euler = (0, 0, ang)
    bpy.ops.object.transform_apply(rotation=True)
    o.location = ROTOR_PIVOT  # hub centre, aligned with mast + hub cylinder
    return o


created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "blade":
        o = _mk_blade(args[1])
    elif primitive == "box":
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
    if primitive != "blade":
        o.location = centre
        bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# join + bind — hull geometry stays skinned to the hull bone; rotor/turret/barrel
# geometry is parented under plain part nodes named 'Rotor'/'Turret'/'Barrel' so
# ModelRegistry.FindPart finds Node3D children and the renderer's runtime spin,
# aim and recoil move the geometry.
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


mesh_obj = _join({"hull"}, "Wraith")
bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

rotor_node = _empty("Rotor", ROTOR_PIVOT, rig)
turret_node = _empty("Turret", _fy(TURRET_PIVOT), rig)
barrel_node = _empty("Barrel", _fy(BARREL_PIVOT), turret_node)
rotor_mesh = _join({"rotor"}, "WraithRotor")
turret_mesh = _join({"turret"}, "WraithTurret")
barrel_mesh = _join({"barrel"}, "WraithBarrel")
bpy.context.view_layer.update()
for pm, node in ((rotor_mesh, rotor_node), (turret_mesh, turret_node), (barrel_mesh, barrel_node)):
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
    # hover hold: slow bob (rotor spin is runtime-driven by the renderer)
    cyc = t * 2 * math.pi
    p["hull"].location = (0, 0, 0.05 * math.sin(cyc + 0.4))
    p["hull"].rotation_euler = (R(1.0 * math.sin(cyc)), 0, R(1.4 * math.sin(cyc + 1.1)))


def pose_move(p, t):
    # dash: nose-down pitch, blade-disc vibration
    cyc = t * 2 * math.pi * 2
    p["hull"].rotation_euler = (R(6.0 + 0.6 * math.sin(cyc)), 0, R(0.7 * math.sin(cyc)))
    p["hull"].location = (0, 0, 0.04 * math.sin(cyc))


def pose_fire(p, t):
    # chassis kick on shot; turret aim and barrel recoil are runtime-driven
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["hull"].rotation_euler = (R(-1.5 * kick), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "wraith.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, rotor_node, turret_node, barrel_node,
          rotor_mesh, turret_mesh, barrel_mesh):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "wraith.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "wraith.blend"), "+ wraith.glb")