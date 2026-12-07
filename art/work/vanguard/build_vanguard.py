"""Build the Coalition vanguard: strike carrier ship + armature + idle/move/fire.

Run: blender --background --factory-startup --python build_vanguard.py
Outputs (next to this file): vanguard.blend, vanguard.glb

Fully procedural, original design: flat-deck strike carrier (~22 m) with an
angular starboard island, three sensor dishes (Coalition tier cue), an aft
funnel and a centreline catapult whose shuttle runs out on fire. The carrier
launches vanguard-jets; the jets are separate units, not part of this mesh.

Coordinate contract (matches build_bulwark.py / build_gunboat.py):
  - Blender Z-up, origin at the waterline. Parts are authored facing -Y, then
    the rest pose is mirrored across the XZ plane (Y -> -Y) to face +Y.
  - glTF export +Y up maps Blender +Y to glTF -Z: Godot forward = -Z,
    waterline at y=0 (verified by the bulwark muzzle landmark probe).
  - Single skinned mesh 'Vanguard'; one vertex group per bone, whole-part weights.
  - Bones: root, hull, island, catapult. No turret/barrel: the carrier's
    weapon is its air wing, so the renderer's turret aim does not apply.
  - team_accent material slot is neutral PBR; the runtime tints it per faction
    (bow plate + deck-edge stripe, same anatomical location as the roster).
  - Scale: rest-mesh bounds (Godot space, W x H x L) 8.30 x 6.30 x 23.40 m,
    measured from the installed GLB (ships scale above the ground-vehicle
    bands, per the gunboat; docs/readability.md).
  - Luminance: body colours stay in the >=0.42 body floor band; accents in the
    >=0.65 accent band (docs/readability.md).
  - Actions: idle (sea sway) / move (planing trim) / fire (catapult shot) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("Vanguard")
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


mat_hull = pbr("coalition_hull", (0.50, 0.52, 0.55), metallic=0.5, rough=0.55)
mat_deck = pbr("deck_steel", (0.44, 0.44, 0.46), metallic=0.3, rough=0.7)
mat_under = pbr("hull_underwater", (0.30, 0.29, 0.30), metallic=0.3, rough=0.7)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_glass = pbr("bridge_glass", (0.05, 0.07, 0.07), metallic=0.1, rough=0.15,
                emit=(0.5, 0.8, 0.9), emit_strength=1.2)
mat_blast = pbr("catapult_blast", (0.08, 0.05, 0.04), metallic=0.3, rough=0.4,
                emit=(1.0, 0.55, 0.15), emit_strength=2.0)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)
mat_shuttle = pbr("shuttle_steel", (0.60, 0.60, 0.62), metallic=0.6, rough=0.4)

# ---------------------------------------------------------------- skeleton
# Authored facing -Y; flipped to +Y below (see _fy).
BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 0), (0, 0, 2.6), "root", 0),
    ("island", (2.2, 1.8, 2.7), (2.2, 1.8, 5.6), "hull", 0),
    ("catapult", (0, -1.0, 2.72), (0, -5.0, 2.72), "hull", 0),
]


# Convention: +Y forward in Blender (glTF export maps +Y to glTF -Z = Godot
# forward). Authoring tuples above are -Y facing; flip them to +Y here.
def _fy(c):
    return (c[0], -c[1], c[2])
BONES = [(n, _fy(h), _fy(t), p, r) for n, h, t, p, r in BONES]

arm_data = bpy.data.armatures.new("vanguard_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts, rx, ry, rz) | 'cone'(r1, r2, depth, verts, rx, ry, rz)
PARTS = [
    # hull: underwater band, main side, full-length flight deck
    ("hull", mat_under, "box", (6.6, 19.0, 1.4), (0, 0.5, 0.7), None),
    ("hull", mat_hull, "box", (7.0, 20.0, 1.6), (0, 0.3, 1.9), None),
    ("hull", mat_deck, "box", (7.6, 22.0, 0.30), (0, 0, 2.6), "bevel03"),
    # clipped bow wedge (coalition cue: angular plates)
    ("hull", mat_hull, "box", (5.0, 2.6, 1.5), (0, -10.6, 1.9), "bow"),
    ("hull", mat_deck, "box", (5.4, 2.4, 0.28), (0, -11.2, 2.6), "bowdeck"),
    # sponson walkways
    ("hull", mat_deck, "box", (0.5, 16.0, 0.18), (3.9, 0.5, 2.5), None),
    ("hull", mat_deck, "box", (0.5, 16.0, 0.18), (-3.9, 0.5, 2.5), None),
    # stern flight-deck overhang + arresting gear strip
    ("hull", mat_dark, "box", (5.6, 0.10, 0.05), (0, 9.6, 2.77), None),
    ("hull", mat_dark, "box", (5.6, 0.10, 0.05), (0, 7.6, 2.77), None),
    # aft funnel (angled, coalition cue)
    ("hull", mat_hull, "box", (1.2, 1.0, 1.6), (-2.6, 8.2, 3.6), "funnel"),
    ("hull", mat_blast, "box", (0.9, 0.7, 0.12), (-2.6, 8.2, 4.45), None),
    # angular starboard island: base, bridge with glass, mast
    ("island", mat_hull, "box", (1.5, 3.4, 2.2), (2.2, 1.8, 3.8), "islandbase"),
    ("island", mat_hull, "box", (1.3, 1.6, 0.9), (2.2, 0.6, 5.0), "bridge"),
    ("island", mat_glass, "box", (1.34, 0.06, 0.42), (2.2, -0.22, 5.05), "glass"),
    ("island", mat_dark, "box", (0.16, 0.16, 1.4), (2.2, 2.2, 5.6), None),
    # 3 sensor dishes (coalition tier cue: 3)
    ("island", mat_dark, "cyl", (0.30, 0.12, 12, 90, 0, 0), (2.2, -0.4, 5.75), "dish"),
    ("island", mat_dark, "cyl", (0.24, 0.10, 12, 90, 0, 0), (2.9, 1.8, 4.9), "dish_side"),
    ("island", mat_dark, "cyl", (0.24, 0.10, 12, 90, 0, 0), (1.5, 1.8, 4.9), "dish_side"),
    # centreline catapult: fixed track + blast box on the hull, only the
    # shuttle sled rides the animated catapult bone (rts-nbl Sol fix)
    ("hull", mat_dark, "box", (0.7, 8.0, 0.06), (0, -5.5, 2.79), None),
    ("hull", mat_blast, "box", (0.7, 0.5, 0.14), (0, -1.3, 2.80), None),
    ("catapult", mat_shuttle, "box", (0.6, 1.6, 0.16), (0, -2.2, 2.90), None),
    # team_accent slot (neutral, runtime-tinted): bow plate + deck-edge stripes
    ("hull", mat_accent, "box", (3.6, 0.08, 0.9), (0, -11.85, 1.9), None),
    ("hull", mat_accent, "box", (0.12, 14.0, 0.10), (3.75, 0.5, 2.78), None),
    ("hull", mat_accent, "box", (0.12, 14.0, 0.10), (-3.75, 0.5, 2.78), None),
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
            bev.width = {"bevel03": 0.03}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        # rotations applied after the Y-mirror, so authored here in +Y world
        if tag == "bow":
            o.rotation_euler = (math.radians(-14), 0, 0)  # clipped bow rises
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "bowdeck":
            o.rotation_euler = (math.radians(-14), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "funnel":
            o.rotation_euler = (math.radians(12), 0, 0)  # rake aft
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "islandbase":
            o.rotation_euler = (math.radians(6), 0, math.radians(-4))
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "bridge":
            o.rotation_euler = (math.radians(-8), 0, math.radians(4))  # lean forward
            bpy.ops.object.transform_apply(rotation=True)
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
        if any(args[3:6]):
            o.rotation_euler = (math.radians(args[3]), math.radians(args[4]), math.radians(args[5]))
            bpy.ops.object.transform_apply(rotation=True)
        if tag == "dish":
            o.rotation_euler = (math.radians(70), 0, 0)  # face up-forward
            bpy.ops.object.transform_apply(rotation=True)
        elif tag == "dish_side":
            o.rotation_euler = (math.radians(70), 0, 0)
            bpy.ops.object.transform_apply(rotation=True)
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
mesh_obj.name = "Vanguard"
mesh_obj.data.name = "Vanguard"

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')  # keep our exact per-part groups

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"


# actions
# Signs authored for the flipped (+Y facing) rig: hull +X pitch = bow-up trim.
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
    cyc = t * 2 * math.pi
    p["hull"].location = (0, 0, 0.05 * math.sin(cyc))
    p["hull"].rotation_euler = (R(0.8 * math.sin(cyc + 0.5)), 0, R(1.2 * math.sin(cyc * 0.5)))
    p["island"].rotation_euler = (0, 0, R(0.4 * math.sin(cyc)))


def pose_move(p, t):
    cyc = t * 2 * math.pi
    p["hull"].location = (0, 0, 0.06 * math.sin(cyc) + 0.03)
    p["hull"].rotation_euler = (R(2.2 + 0.6 * math.sin(cyc)), 0, R(0.5 * math.sin(cyc * 2)))
    p["island"].rotation_euler = (R(0.3 * math.sin(cyc)), 0, 0)


def pose_fire(p, t):
    # catapult shot: blast glows, shuttle runs out along the track, deck dips
    run = min(1.0, t / 0.35)
    ease = run * run * (3 - 2 * run)
    p["catapult"].location = (0, 2.6 * ease, 0)  # local +Y = forward after mirror
    p["hull"].location = (0, 0, -0.05 * math.sin(math.pi * min(1.0, t / 0.3)))
    p["hull"].rotation_euler = (R(-0.8 * math.sin(math.pi * min(1.0, t / 0.3))), 0, 0)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 48, pose_move),
    "fire": bake("fire", 36, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "vanguard.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "vanguard.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "vanguard.blend"), "+ vanguard.glb")
