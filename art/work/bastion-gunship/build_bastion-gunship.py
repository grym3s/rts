"""Build the Hegemony bastion-gunship: heavy VTOL rotor gunship + clips.

Run: blender --background --python build_bastion-gunship.py
Outputs (next to this file): bastion-gunship.blend, bastion-gunship.glb

Fully procedural, original design: ~16 m heavy tiltrotor gunship with wingtip
nacelles, 3-blade rotors on Rotor bones, and a chin WeaponPod bone. Bones:
root, hull, rotor_l, rotor_r, weapon_pod.

Coordinate contract:
  - Blender Z-up, origin at hover height above ground (unit floats). Parts are
    authored facing -Y, then rotated 180 deg about Z to face +Y before binding/baking.
  - glTF export +Y up: Godot sees forward = -Z.
  - Single skinned mesh 'BastionGunship'; one vertex group per bone.
  - 'team_accent' material slot is neutral grey for runtime faction tinting.
  - Actions: idle / move (looping) and fire (11-frame one-shot pod recoil) at 24 fps.
"""

import bpy
import math
import os
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.unit_settings.system = 'METRIC'

COLLECTION = bpy.data.collections.new("BastionGunship")
bpy.context.scene.collection.children.link(COLLECTION)


def link(obj):
    for c in obj.users_collection:
        c.objects.unlink(obj)
    COLLECTION.objects.link(obj)
    return obj


# ---------------------------------------------------------------- materials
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


mat_hull = pbr("hegemony_airframe", (0.52, 0.43, 0.31), metallic=0.50, rough=0.5)
mat_plate = pbr("gunship_plate", (0.56, 0.48, 0.37), metallic=0.55, rough=0.45)
mat_dark = pbr("equipment_dark", (0.035, 0.04, 0.045), metallic=0.2, rough=0.6)
mat_rotor = pbr("rotor_blade", (0.08, 0.08, 0.09), metallic=0.3, rough=0.6)
mat_accent = pbr("team_accent", (0.70, 0.70, 0.72), metallic=0.15, rough=0.5)
mat_glass = pbr("cockpit_glass", (0.05, 0.07, 0.07), metallic=0.1, rough=0.15,
                emit=(0.5, 0.8, 0.9), emit_strength=1.2)

# ---------------------------------------------------------------- skeleton
ROTOR_L_X = 5.4
ROTOR_R_X = -5.4

BONES = [
    ("root", (0, 0, 0), (0, -1.0, 0), None, 0),
    ("hull", (0, 0, 1.6), (0, 0, 3.2), "root", 0),
    ("rotor_l", (ROTOR_L_X, 0.8, 4.0), (ROTOR_L_X, 0.8, 4.6), "hull", 0),
    ("rotor_r", (ROTOR_R_X, 0.8, 4.0), (ROTOR_R_X, 0.8, 4.6), "hull", 0),
    ("weapon_pod", (0, -2.6, 1.6), (0, -2.6, 0.6), "hull", 0),
]

arm_data = bpy.data.armatures.new("bastion_gunship_arm")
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
# primitive: 'box'(dx,dy,dz) | 'cyl'(r, depth, verts) | 'cylx'(axis X)
PARTS = [
    # fuselage + nose + cockpit
    ("hull", mat_hull, "box", (3.0, 9.0, 2.4), (0, 0.6, 2.4), "bevel10"),
    ("hull", mat_hull, "box", (2.2, 2.6, 1.7), (0, -5.2, 2.3), "bow"),
    ("hull", mat_glass, "box", (1.6, 0.5, 0.7), (0, -4.3, 3.0), None),
    ("hull", mat_accent, "box", (3.05, 2.0, 0.22), (0, 2.6, 2.4), None),
    # wings + wingtip nacelles
    ("hull", mat_plate, "box", (9.6, 2.2, 0.5), (0, 0.8, 2.7), "bevel025"),
    ("hull", mat_plate, "cyl", (0.75, 3.4, 12), (ROTOR_L_X, 0.8, 2.9), None),
    ("hull", mat_plate, "cyl", (0.75, 3.4, 12), (ROTOR_R_X, 0.8, 2.9), None),
    ("hull", mat_accent, "cyl", (0.78, 0.25, 12), (ROTOR_L_X, 0.8, 4.05), None),
    ("hull", mat_accent, "cyl", (0.78, 0.25, 12), (ROTOR_R_X, 0.8, 4.05), None),
    # tail boom + fin + stabilisers
    ("hull", mat_hull, "box", (0.9, 4.6, 0.9), (0, 6.6, 3.0), "bevel025"),
    ("hull", mat_plate, "box", (0.35, 1.6, 2.2), (0, 7.4, 4.0), None),
    ("hull", mat_plate, "box", (3.6, 1.0, 0.25), (0, 7.0, 3.4), None),
    # landing gear stubs
    ("hull", mat_dark, "box", (0.5, 0.9, 1.2), (1.2, -1.6, 0.7), None),
    ("hull", mat_dark, "box", (0.5, 0.9, 1.2), (-1.2, -1.6, 0.7), None),
    ("hull", mat_dark, "box", (0.5, 1.1, 0.9), (0, 4.2, 0.8), None),
    # rotors: hub + 3 blades each (120 deg spacing)
    ("rotor_l", mat_dark, "cyl", (0.45, 0.5, 10), (ROTOR_L_X, 0.8, 4.2), None),
    ("rotor_r", mat_dark, "cyl", (0.45, 0.5, 10), (ROTOR_R_X, 0.8, 4.2), None),
]
for bone_name, x in (("rotor_l", ROTOR_L_X), ("rotor_r", ROTOR_R_X)):
    for i in range(3):
        PARTS.append((bone_name, mat_rotor, "blade", (x, math.radians(120 * i)), None, None))

created = []
for bone_name, material, primitive, args, centre, tag in PARTS:
    o = None
    if primitive == "blade":
        x, ang = args
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = (4.2, 0.42, 0.08)
        bpy.ops.object.transform_apply(scale=True)
        for v in o.data.vertices:
            v.co.x += 2.1  # pivot at the hub end before rotating radially
        o.rotation_euler = (0, 0, ang)
        bpy.ops.object.transform_apply(rotation=True)
        o.location = (x, 0.8, 4.2)
    elif primitive == "box":
        bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
        o = bpy.context.active_object
        o.scale = args
        bpy.ops.object.transform_apply(scale=True)
        if tag in ("bevel025", "bevel10"):
            bev = o.modifiers.new("bevel", 'BEVEL')
            bev.width = {"bevel025": 0.025, "bevel10": 0.1}[tag]
            bev.segments = 2
            bpy.ops.object.modifier_apply(modifier=bev.name)
        if tag == "bow":
            o.rotation_euler = (0, math.radians(8), 0)
            bpy.ops.object.transform_apply(rotation=True)
            for v in o.data.vertices:
                if v.co.y < 0:
                    v.co.x *= 0.4
                    v.co.z *= 0.7
    elif primitive == "cyl":
        bpy.ops.mesh.primitive_cylinder_add(radius=args[0], depth=args[1], vertices=args[2], location=(0, 0, 0))
        o = bpy.context.active_object
    assert o is not None, primitive
    o.location = centre if primitive != "blade" else o.location
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(material)
    vg = o.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append((bone_name, o))

# chin weapon pod: mount + gun barrels
for mat_, size, pos in ((mat_dark, (0.9, 1.0, 0.8), (0, -2.6, 1.3)),
                        (mat_dark, (0.28, 2.2, 0.28), (0.22, -3.9, 1.0)),
                        (mat_dark, (0.28, 2.2, 0.28), (-0.22, -3.9, 1.0)),
                        (mat_accent, (1.0, 0.3, 0.3), (0, -2.6, 1.62))):
    bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0))
    o = bpy.context.active_object
    o.scale = size
    bpy.ops.object.transform_apply(scale=True)
    o.location = pos
    bpy.ops.object.transform_apply(location=True)
    o.data.materials.append(mat_)
    vg = o.vertex_groups.new(name="weapon_pod")
    vg.add(list(range(len(o.data.vertices))), 1.0, 'REPLACE')
    created.append(("weapon_pod", o))

# ---------------------------------------------------------------- join + bind
bpy.ops.object.select_all(action='DESELECT')
for _, o in created:
    o.select_set(True)
bpy.context.view_layer.objects.active = created[0][1]
bpy.ops.object.join()
mesh_obj = bpy.context.active_object
mesh_obj.name = "BastionGunship"
mesh_obj.data.name = "BastionGunship"

# Rotate rest pose 180 deg about Z so Blender +Y is forward -> glTF -Z (Godot forward).
bpy.ops.object.select_all(action='DESELECT')
rig.rotation_euler = (0, 0, math.pi)
mesh_obj.rotation_euler = (0, 0, math.pi)
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.transform_apply(rotation=True)

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.object.parent_set(type='ARMATURE_NAME')

weighted = sum(1 for v in mesh_obj.data.vertices if v.groups)
print(f"SKIN groups={len(mesh_obj.vertex_groups)} weighted={weighted} meshverts={len(mesh_obj.data.vertices)}")
assert weighted == len(mesh_obj.data.vertices), "skinning lost vertices on bind"

# ---------------------------------------------------------------- actions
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
    p["hull"].rotation_euler = (R(1.0 * math.sin(cyc)), 0, R(1.4 * math.sin(cyc + 1.1)))
    p["hull"].location = (0, 0, 0.08 * math.sin(cyc + 0.4))
    spin = R(240 * t)  # 3-blade symmetry: 240 deg loops seamlessly
    p["rotor_l"].rotation_euler = (0, spin, 0)
    p["rotor_r"].rotation_euler = (0, -spin, 0)


def pose_move(p, t):
    cyc = t * 2 * math.pi * 2
    p["hull"].rotation_euler = (R(6.0 + 0.5 * math.sin(cyc)), 0, R(0.6 * math.sin(cyc)))
    p["hull"].location = (0, 0, 0.05 * math.sin(cyc))
    spin = R(360 * t)
    p["rotor_l"].rotation_euler = (0, spin, 0)
    p["rotor_r"].rotation_euler = (0, -spin, 0)


def pose_fire(p, t):
    kick = t / 0.1 if t < 0.1 else max(0.0, 1.0 - (t - 0.1) / 0.4)
    cyc = t * 2 * math.pi * 2
    p["rotor_l"].rotation_euler = (0, R(360 * t), 0)
    p["rotor_r"].rotation_euler = (0, -R(360 * t), 0)
    p["weapon_pod"].rotation_euler = (R(-10 * kick), 0, R(4 * math.sin(t * 2 * math.pi)))
    p["hull"].rotation_euler = (R(6.0 - 1.5 * kick), 0, R(0.8 * math.sin(cyc)))
    p["hull"].location = (0, 0, 0.05 * math.sin(cyc) - 0.05 * kick)


actions = {
    "idle": bake("idle", 48, pose_idle),
    "move": bake("move", 24, pose_move),
    "fire": bake("fire", 11, pose_fire),
}
scene.frame_start = 1
scene.frame_end = 48
rig.animation_data.action = actions["idle"]

# ---------------------------------------------------------------- save + export
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(HERE, "bastion-gunship.blend"))

bpy.ops.object.select_all(action='DESELECT')
mesh_obj.select_set(True)
rig.select_set(True)
bpy.context.view_layer.objects.active = rig
bpy.ops.export_scene.gltf(
    filepath=os.path.join(HERE, "bastion-gunship.glb"),
    export_format='GLB',
    use_selection=True,
    export_apply=False,
    export_yup=True,
    export_animations=True,
    export_skins=True,
    export_materials='EXPORT',
    export_extras=False,
)
print("WROTE", os.path.join(HERE, "bastion-gunship.blend"), "+ bastion-gunship.glb")
