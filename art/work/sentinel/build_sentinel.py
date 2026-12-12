"""Build the Coalition sentinel: heavy naval destroyer with twin turrets + clips.

Run:
  blender --background --factory-startup --python build_sentinel.py

Outputs (next to this file): sentinel.blend, sentinel.glb

Authoring is fully procedural (no external references). Original design:
coalition heavy destroyer — long armoured hull with a tapered bow, deck
planking, stern superstructure with bridge glass and mast, a forward twin-barrel
gun turret (Turret/Barrel bones for aim and recoil), a static aft turret for
silhouette weight, funnel and radar glow. Follows the gunboat rig pattern.

Coordinate contract:
  - Blender Z-up, origin at the waterline (z=0 at hull waterline). Parts are
    authored facing -Y, then the rest pose is flipped 180 deg about Z to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, waterline y=0.
  - Skinned mesh 'Sentinel' holds hull + bridge geometry (hull/bridge bones).
    Turret and Barrel are plain part nodes (empties; Barrel nested under Turret)
    with their geometry parented under them: ModelRegistry.FindPart finds Node3D
    children by name, and the renderer drives Turret aim / Barrel recoil at
    runtime (Sol review of 4b0d27b).
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: ~10m destroyer (rest-mesh bounds), heavier than the gunboat.
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Sentinel")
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


mat_hull = pbr("coalition_hull", (0.19, 0.24, 0.24), metallic=0.45, rough=0.55)
mat_plate = pbr("coalition_plate", (0.24, 0.30, 0.30), metallic=0.5, rough=0.45)
mat_dark = pbr("coalition_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_deck = pbr("deck_steel", (0.22, 0.22, 0.23), metallic=0.4, rough=0.6)
mat_turret = pbr("turret_steel", (0.17, 0.20, 0.20), metallic=0.55, rough=0.45)
mat_glass = pbr("bridge_glass", (0.05, 0.07, 0.07), metallic=0.1, rough=0.15,
                emit=(0.45, 0.85, 0.75), emit_strength=1.2)
mat_glow = pbr("coalition_glow", (0.05, 0.08, 0.07), metallic=0.1, rough=0.15,
               emit=(0.35, 1.0, 0.75), emit_strength=2.5)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg — hull/bridge only; turret/barrel are part nodes.
BONES = [
    ("hull", (0, 0, 0.35), (0, -1.30, 0.35), None, 0),
    ("bridge", (0, 1.90, 1.40), (0, 1.90, 3.20), "hull", 0),
]

# Part-node pivots (old turret/barrel bone heads, authored -Y then flipped).
TURRET_PIVOT = (0, -2.60, 1.05)
BARREL_PIVOT = (0, -3.05, 1.55)


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])


BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("sentinel_arm")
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
    # hull: main body + underwater taper + tapered bow (front = -Y)
    ("hull", mat_hull, "box", (3.00, 9.00, 1.40), (0, 0.40, 0.45), "bevel10"),
    ("hull", mat_plate, "box", (2.70, 8.20, 1.00), (0, 0.40, -0.55), "bevel10"),
    ("hull", mat_hull, "box", (2.10, 2.20, 1.10), (0, -5.30, 0.45), "bow"),
    ("hull", mat_plate, "box", (1.70, 1.80, 0.80), (0, -5.25, -0.45), "bow_taper"),
    # deck planking + waterline accent stripe
    ("hull", mat_deck, "box", (2.80, 8.60, 0.14), (0, 0.40, 1.20), None),
    ("hull", mat_accent, "box", (3.04, 7.60, 0.14), (0, 0.40, 0.62), None),
    # stern quarterdeck + aft static turret (bound to hull; silhouette weight)
    ("hull", mat_deck, "box", (2.40, 1.60, 0.55), (0, 4.30, 1.50), "bevel025"),
    ("hull", mat_turret, "box", (1.30, 1.40, 0.55), (0, 4.30, 1.95), "bevel03"),
    ("hull", mat_dark, "cyl", (0.09, 0.90, 8, 90, 0, 0), (-0.28, 3.55, 2.00), None),
    ("hull", mat_dark, "cyl", (0.09, 0.90, 8, 90, 0, 0), (0.28, 3.55, 2.00), None),
    # superstructure: bridge block + glass + mast + radar glow
    ("bridge", mat_hull, "box", (2.20, 2.40, 1.70), (0, 1.90, 2.20), "bevel03"),
    ("bridge", mat_plate, "box", (1.80, 1.80, 0.80), (0, 1.95, 3.35), "bevel025"),
    ("bridge", mat_glass, "box", (1.70, 0.06, 0.50), (0, 0.82, 3.45), None),
    ("bridge", mat_dark, "cyl", (0.09, 1.70, 8), (0, 2.30, 4.40), None),
    ("bridge", mat_glow, "box", (0.55, 0.10, 0.10), (0, 2.30, 5.20), None),
    # funnel + glow intake (stern)
    ("hull", mat_dark, "cyl", (0.42, 1.10, 10), (0, 3.10, 2.10), None),
    ("hull", mat_glow, "cyl", (0.34, 0.10, 10), (0, 3.10, 2.62), None),
    # forward twin gun turret: housing + faces (turret bone)
    ("turret", mat_turret, "box", (1.70, 1.80, 0.85), (0, -2.60, 1.50), "bevel04"),
    ("turret", mat_plate, "box", (1.20, 0.90, 0.45), (0, -3.30, 1.60), "bevel03"),
    ("turret", mat_accent, "box", (1.74, 0.12, 0.45), (0, -1.85, 1.55), None),
    # twin barrels + muzzle brakes (barrel bone; countable cue: 2 barrels)
    ("barrel", mat_dark, "cyl", (0.11, 2.10, 10, 90, 0, 0), (-0.34, -4.35, 1.55), None),
    ("barrel", mat_dark, "cyl", (0.11, 2.10, 10, 90, 0, 0), (0.34, -4.35, 1.55), None),
    ("barrel", mat_dark, "cyl", (0.15, 0.24, 10, 90, 0, 0), (-0.34, -5.25, 1.55), None),
    ("barrel", mat_dark, "cyl", (0.15, 0.24, 10, 90, 0, 0), (0.34, -5.25, 1.55), None),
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
            bev.width = {"bevel025": 0.025, "bevel03": 0.03, "bevel04": 0.04, "bevel10": 0.10}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        if tag == "bow":
            # taper the bow tip: narrow and flatten the front-most vertices
            o.rotation_euler = (0, math.radians(-6), 0)
            bpy.ops.object.transform_apply(rotation=True)
            for v in o.data.vertices:
                if v.co.y < 0:
                    v.co.x *= 0.55
                    v.co.z *= 0.75
        elif tag == "bow_taper":
            o.rotation_euler = (0, math.radians(10), 0)
            bpy.ops.object.transform_apply(rotation=True)
            for v in o.data.vertices:
                if v.co.y < 0:
                    v.co.x *= 0.6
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

# join + bind — hull/bridge geometry stays skinned; turret/barrel geometry is
# parented under plain part nodes named 'Turret'/'Barrel' so ModelRegistry.FindPart
# finds Node3D children and the renderer's runtime aim and recoil move the geometry.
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


mesh_obj = _join({"hull", "bridge"}, "Sentinel")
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
turret_mesh = _join({"turret"}, "SentinelTurret")
barrel_mesh = _join({"barrel"}, "SentinelBarrel")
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
    # sea state: slow roll + heave, bridge settle (turret aim is runtime-driven)
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.02 * s)
    p["hull"].rotation_euler = (R(0.8 * math.sin(cyc + 0.6)), R(1.6 * s), R(0.5 * math.sin(cyc + 1.3)))
    p["bridge"].rotation_euler = (R(-0.5 * math.sin(cyc + 0.9)), R(-0.8 * s), 0)


def pose_move(p, t):
    # underway: bow dive, roll with the wake
    cyc = t * 2 * math.pi * 2
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.03 * abs(math.sin(cyc)) - 0.012)
    p["hull"].rotation_euler = (R(1.6 + 0.9 * math.sin(cyc + 1.0)), R(2.2 * s), R(0.8 * math.sin(cyc + 0.5)))
    p["bridge"].rotation_euler = (R(-0.8 * math.sin(cyc + 1.2)), R(-1.2 * s), 0)


def pose_fire(p, t):
    # chassis kick on shot; barrel recoil is runtime-driven by the renderer
    kick = t / 0.08 if t < 0.08 else max(0.0, 1.0 - (t - 0.08) / 0.5)
    p["hull"].rotation_euler = (R(1.2 * kick), 0, 0)
    p["hull"].location = (0, -0.025 * kick, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 24, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "sentinel.blend"))

bpy.ops.object.select_all(action='DESELECT')
for o in (rig, mesh_obj, turret_node, barrel_node, turret_mesh, barrel_mesh):
    o.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "sentinel.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "sentinel.blend"), "+ sentinel.glb")