"""Build the Bulwark (Hegemony heavy boxy dual-barrel tank) — stylized Dust Front / C&C industrial rig.

Run:
  blender --background --factory-startup --python build_bulwark.py

Outputs (next to this file): bulwark.blend, bulwark.glb

Authoring is fully procedural (no external references). Original design.

Coordinate contract:
  - Blender Z-up, origin at ground level (z=0 at tracks/footprint). Parts are
    authored facing -Y, then the rest pose is mirrored across the XZ plane
    (Y -> -Y) to face +Y. This is a mirror, not a 180 deg rotation. Exported
    pose quaternions are parent-relative, so fire-pitch signs invert under the
    mirror to preserve the authored world motion (see pose_fire).
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z, ground at y=0.
    Verified by a muzzle landmark probe on the exported GLB and a Godot import probe.
  - Single skinned mesh 'Bulwark'; one vertex group per bone, whole-part weights.
  - Bones: hull (root), turret, barrel — dual barrels ride the barrel bone.
  - team_accent material slot is neutral PBR; the runtime tints it per faction.
  - Scale: heavy tank ~4.2m long overall incl. barrels, ~2.3m wide, ~2.0m high
    (rest-mesh bounds; docs/readability.md).
  - Luminance: body colours stay in the >=0.42 body floor band; accents in the
    >=0.65 accent band (docs/readability.md).
  - Actions: idle / move / fire (looping clips at 24 fps).
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Bulwark")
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


mat_hull = pbr("hegemony_hull", (0.54, 0.42, 0.27), metallic=0.45, rough=0.6)
mat_plate = pbr("hegemony_plate", (0.55, 0.42, 0.28), metallic=0.5, rough=0.5)
mat_dark = pbr("hegemony_dark", (0.04, 0.038, 0.035), metallic=0.2, rough=0.6)
mat_fire = pbr("hegemony_exhaust", (0.08, 0.05, 0.04), metallic=0.3, rough=0.4, emit=(1.0, 0.45, 0.15), emit_strength=2.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)

# name, head, tail, parent, roll_deg
BONES = [
    ("hull", (0, 0, 0.35), (0, -1.3, 0.35), None, 0),
    ("turret", (0, -0.30, 1.25), (0, -0.30, 1.75), "hull", 0),
    ("barrel", (0, -0.95, 1.50), (0, -2.45, 1.50), "turret", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("bulwark_arm")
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
    # heavy riveted tracked hull (hegemony cue: 2 track runs, seam plates)
    ("hull", mat_dark, "box", (0.75, 3.6, 0.85), (1.15, 0, 0.45), None),
    ("hull", mat_dark, "box", (0.75, 3.6, 0.85), (-1.15, 0, 0.45), None),
    ("hull", mat_hull, "box", (2.1, 3.56, 0.75), (0, 0, 0.62), "bevel04"),
    # rivet seam plates (countable: 4 seam bands)
    ("hull", mat_plate, "box", (2.12, 0.12, 0.70), (0, -0.90, 0.62), None),
    ("hull", mat_plate, "box", (2.12, 0.12, 0.70), (0, 0, 0.62), None),
    ("hull", mat_plate, "box", (2.12, 0.12, 0.70), (0, 0.90, 0.62), None),
    ("hull", mat_plate, "box", (0.12, 3.5, 0.66), (1.06, 0, 0.62), None),
    # boxy superstructure + rear armour block
    ("hull", mat_hull, "box", (1.9, 1.4, 0.65), (0, 0.95, 1.15), None),
    # exhaust stacks (hegemony countable cue: 4 stacks with hot tips)
    ("hull", mat_dark, "cyl", (0.11, 0.55, 10, 0, 0, 0), (0.62, 1.55, 1.45), None),
    ("hull", mat_dark, "cyl", (0.11, 0.55, 10, 0, 0, 0), (-0.62, 1.55, 1.45), None),
    ("hull", mat_fire, "cyl", (0.08, 0.12, 10, 0, 0, 0), (0.62, 1.55, 1.78), None),
    ("hull", mat_fire, "cyl", (0.08, 0.12, 10, 0, 0, 0), (-0.62, 1.55, 1.78), None),
    ("hull", mat_dark, "cyl", (0.11, 0.55, 10, 0, 0, 0), (0.85, 0.60, 1.40), None),
    ("hull", mat_dark, "cyl", (0.11, 0.55, 10, 0, 0, 0), (-0.85, 0.60, 1.40), None),
    ("hull", mat_fire, "cyl", (0.08, 0.12, 10, 0, 0, 0), (0.85, 0.60, 1.73), None),
    ("hull", mat_fire, "cyl", (0.08, 0.12, 10, 0, 0, 0), (-0.85, 0.60, 1.73), None),
    # boxy riveted turret
    ("turret", mat_plate, "box", (1.5, 1.3, 0.62), (0, -0.30, 1.50), "bevel04"),
    ("turret", mat_hull, "box", (1.2, 1.0, 0.20), (0, -0.30, 1.90), None),
    # dual barrels (countable cue: 2 barrels)
    ("barrel", mat_dark, "cyl", (0.09, 1.3, 12, 90, 0, 0), (0.30, -1.75, 1.42), None),
    ("barrel", mat_dark, "cyl", (0.09, 1.3, 12, 90, 0, 0), (-0.30, -1.75, 1.42), None),
    ("barrel", mat_plate, "cyl", (0.11, 0.25, 12, 90, 0, 0), (0.30, -1.10, 1.42), None),
    ("barrel", mat_plate, "cyl", (0.11, 0.25, 12, 90, 0, 0), (-0.30, -1.10, 1.42), None),
    # team_accent slot (neutral, runtime-tinted): front block + side bands
    ("hull", mat_accent, "box", (2.1, 0.08, 0.40), (0, -1.84, 0.70), None),
    ("turret", mat_accent, "box", (1.52, 0.12, 0.42), (0, -0.95, 1.50), None),
]


def _fargs(pr, a):
    if pr == "cyl" and len(a) > 3:
        return (a[0], a[1], a[2], -a[3], -a[4], a[5])
    if pr == "cone":
        return (a[0], a[1], a[2], a[3], -a[4], -a[5], a[6])
    return a
PARTS = [(b, m, pr, _fargs(pr, a), _fy(ctr), tg) for b, m, pr, a, ctr, tg in PARTS]

# Uniform rest-pose scale to the locked overall length (docs/readability.md).
REST_SCALE = 0.965
for _n, _h, _t, _p, _r in BONES:
    pass
BONES = [(n, (h[0]*REST_SCALE, h[1]*REST_SCALE, h[2]*REST_SCALE),
         (t[0]*REST_SCALE, t[1]*REST_SCALE, t[2]*REST_SCALE), p, r)
        for n, h, t, p, r in BONES]
def _sargs(pr, a):
    if pr == "box":
        return tuple(v * REST_SCALE for v in a)
    if pr == "cyl":
        return (a[0]*REST_SCALE, a[1]*REST_SCALE, a[2]) + tuple(a[3:])
    if pr == "cone":
        return (a[0]*REST_SCALE, a[1]*REST_SCALE, a[2]*REST_SCALE, a[3]) + tuple(a[4:])
    if pr == "ico":
        return (a[0]*REST_SCALE,)
    return a
PARTS = [(b, m, pr, _sargs(pr, a),
          (ctr[0]*REST_SCALE, ctr[1]*REST_SCALE, ctr[2]*REST_SCALE), tg)
         for b, m, pr, a, ctr, tg in PARTS]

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

# join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "Bulwark"
mesh_obj.data.name = "Bulwark"

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"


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
    p["hull"].location = (0, 0, 0.006 * s)
    p["hull"].rotation_euler = (R(0.5 * math.sin(t * math.pi)), 0, R(0.8 * s))
    p["turret"].rotation_euler = (R(1.0 * math.sin(t * math.pi + 0.6)), 0, R(5 * math.sin(t * math.pi)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    s = math.sin(cyc)
    p["hull"].location = (0, 0, 0.025 * abs(math.sin(cyc)) - 0.012)
    p["hull"].rotation_euler = (R(2.2 * math.sin(cyc + 1.2)), R(3.0 * s), 0)
    p["turret"].rotation_euler = (R(-1.2 * math.sin(cyc + 1.2)), R(-2.4 * s), R(-2 * s))


def pose_fire(p, t):
    kick = t / 0.10 if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.45)
    p["barrel"].location = (0, -0.14 * kick, 0)
    # Authored world intent (measured at 25b5e36, unmirrored rig): muzzle kicks
    # UP +0.106 m, barrels recoil rearward, hull pitches back. Under the Y-mirror
    # rest flip, the exported pose quaternions are parent-relative, so BOTH the
    # turret and hull pitch signs invert to preserve that world motion. The
    # rearward recoil (barrel/hull local -Y) is mirror-invariant and unchanged.
    p["turret"].rotation_euler = (R(2.0 * kick), R(-1.0 * kick), 0)
    p["hull"].location = (0, -0.03 * kick, 0)
    p["hull"].rotation_euler = (R(2.0 * kick), R(1.0 * kick), 0)

actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 11, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "bulwark.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "bulwark.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "bulwark.blend"), "+ bulwark.glb")
