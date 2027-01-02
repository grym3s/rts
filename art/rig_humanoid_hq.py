#!/usr/bin/env python3
"""Blender headless CLI: fit the shared humanoid armature to a static infantry GLB.

Pipeline (TODO-04 HQ rig kit):
  1. Import a static (unrigged) infantry GLB.
  2. Build the shared humanoid armature (rifleman bone set) and fit it to the mesh bounds.
  3. Parent with automatic weights.
  4. Transfer idle / move / fire from a rigged reference GLB (bone-name matched),
     or bake procedural stand-ins when no reference is given.
  5. Bake a procedural one-shot death clip (backward topple).
  6. Export a self-contained GLB, then run loop_check.py and validate_glb.py.

Usage (system python or inside Blender):
  blender -b -P art/rig_humanoid_hq.py -- --input static.glb --output out.glb \
      [--reference rigged.glb] [--height 1.8] [--skip-checks]

Prints RIG_HQ PASS / RIG_HQ FAIL and exits accordingly.
"""
import argparse
import json
import math
import os
import subprocess
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
LOOP_CHECK = os.path.join(HERE, "..", ".agents", "skills", "blender-animation", "scripts", "loop_check.py")
VALIDATE = os.path.join(HERE, "validate_glb.py")

# Shared humanoid skeleton: name, head, tail, parent, roll_deg (rifleman convention, Z-up metres).
BONES = [
    ("root", (0, 0, 0), (0, -0.25, 0), None, 0),
    ("hips", (0, 0, 0.95), (0, 0, 1.12), "root", 0),
    ("chest", (0, 0, 1.22), (0, 0, 1.60), "hips", 0),
    ("neck", (0, 0.010, 1.60), (0, 0.010, 1.70), "chest", 0),
    ("head", (0, 0.008, 1.70), (0, 0.008, 1.95), "chest", 0),
    ("arm_l", (0.235, 0.010, 1.285), (0.265, -0.030, 1.005), "chest", -90),
    ("arm_r", (-0.235, 0.010, 1.285), (-0.265, -0.030, 1.005), "chest", -90),
    ("fore_l", (0.265, -0.030, 1.005), (0.275, -0.130, 0.845), "arm_l", -90),
    ("fore_r", (-0.265, -0.030, 1.005), (-0.275, -0.130, 0.845), "arm_r", -90),
    ("thigh_l", (0.11, 0, 0.94), (0.11, 0, 0.58), "hips", -90),
    ("thigh_r", (-0.11, 0, 0.94), (-0.11, 0, 0.58), "hips", -90),
    ("shin_l", (0.11, 0, 0.56), (0.11, -0.02, 0.20), "thigh_l", -90),
    ("shin_r", (-0.11, 0, 0.56), (-0.11, -0.02, 0.20), "thigh_r", -90),
    ("foot_l", (0.11, -0.02, 0.19), (0.11, -0.16, 0.02), "shin_l", -90),
    ("foot_r", (-0.11, -0.02, 0.19), (-0.11, -0.16, 0.02), "shin_r", -90),
]
FPS = 24


def parse_args():
    ap = argparse.ArgumentParser(description="Fit the shared humanoid rig to a static infantry GLB.")
    ap.add_argument("--input", required=True, help="Static infantry GLB (Tripo export)")
    ap.add_argument("--output", required=True, help="Output rigged/animated GLB path")
    ap.add_argument("--reference", default=None,
                    help="Rigged reference GLB whose idle/move/fire actions are transferred")
    ap.add_argument("--height", type=float, default=1.8, help="Target standing height in metres")
    ap.add_argument("--skip-checks", action="store_true", help="Skip loop_check/validate subprocesses")
    # Under `blender -b -P script.py -- args`, the script args start after the last '--'.
    argv = sys.argv[max(i for i, a in enumerate(sys.argv) if a == "--") + 1:] if "--" in sys.argv else sys.argv[1:]
    args, _ = ap.parse_known_args(argv)
    return args


def import_glb(path):
    """Import a GLB and return the top-level objects it added (not armature bones)."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    return [o for o in bpy.data.objects if o not in before and o.users_collection]


def action_fcurves(act):
    """All F-curves of an action on both the 5.x layer/strip/channelbag tree and the legacy flat list."""
    if hasattr(act, "fcurves") and act.fcurves:
        return list(act.fcurves)
    curves = []
    for layer in getattr(act, "layers", ()):
        for strip in getattr(layer, "strips", ()):
            for cb in getattr(strip, "channelbags", ()):
                curves.extend(cb.fcurves)
    return curves


def ensure_channelbag(act, slot):
    from bpy_extras import anim_utils
    return anim_utils.action_ensure_channelbag_for_slot(act, slot)


def main():
    args = parse_args()
    problems = []
    bpy.ops.wm.read_factory_settings(use_empty=True)

    imported = import_glb(args.input)
    meshes = [o for o in imported if o.type == "MESH"]
    if not meshes:
        print(f"RIG_HQ FAIL: no mesh found in {args.input}")
        return 1
    body = max(meshes, key=lambda m: len(m.data.vertices))
    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    if len(meshes) > 1:
        bpy.ops.object.join()
    body = bpy.context.view_layer.objects.active

    # glTF exports object-slot materials: gather every surface material onto the joined object.
    for o in meshes:
        for slot_mat in o.data.materials:
            if slot_mat and slot_mat.name not in [m.name for m in body.data.materials if m]:
                body.data.materials.append(slot_mat)
    if not [m for m in body.data.materials if m]:
        # The source had no exportable materials: give the mesh a neutral team_accent slot.
        accent = bpy.data.materials.get("team_accent") or bpy.data.materials.new("team_accent")
        accent.use_nodes = True
        body.data.materials.append(accent)

    # Fit bounds: ground at Z=0, target standing height.
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    coords = [body.matrix_world @ Vector(c.co) for c in body.data.vertices]
    mins = Vector((min(c.x for c in coords), min(c.y for c in coords), min(c.z for c in coords)))
    maxs = Vector((max(c.x for c in coords), max(c.y for c in coords), max(c.z for c in coords)))
    scale = args.height / max(maxs.z - mins.z, 1e-4)
    body.scale = (scale, scale, scale)
    body.location -= Vector((0, 0, mins.z * scale))
    bpy.ops.object.transform_apply(location=True, scale=True)

    # Shared armature, scaled to the fitted mesh height.
    arm_data = bpy.data.armatures.new("humanoid_hq")
    rig = bpy.data.objects.new("GAME_RIG", arm_data)
    bpy.context.scene.collection.objects.link(rig)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")
    k = args.height / 1.95
    for name, head, tail, parent, roll in BONES:
        b = arm_data.edit_bones.new(name)
        b.head = Vector(head) * k
        b.tail = Vector(tail) * k
        b.roll = math.radians(roll)
        if parent:
            b.parent = arm_data.edit_bones[parent]
    bpy.ops.object.mode_set(mode="OBJECT")

    # Automatic weights.
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    try:
        bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    except RuntimeError as e:
        problems.append(f"auto-weights failed: {e}")

    # Clip transfer: copy pose F-curves from the reference rig by bone name.
    transferred = []
    if args.reference:
        ref_objects = import_glb(args.reference)
        ref_rig = next((o for o in ref_objects if o.type == "ARMATURE"), None)
        if ref_rig is None or ref_rig.animation_data is None:
            problems.append(f"reference {args.reference} has no animated armature")
        else:
            ref_names = {b.name for b in ref_rig.data.bones}
            my_names = {b.name for b in arm_data.bones}
            common = sorted(ref_names & my_names)
            ref_actions = [a for a in bpy.data.actions if a.name in ("idle", "move", "fire")]
            mine = {}
            for act in ref_actions:
                new = bpy.data.actions.new(act.name)
                mine[act.name] = new
                rig.animation_data_create()
                rig.animation_data.action = new
                if rig.animation_data.action_slot is None:
                    rig.animation_data.action_slot = new.slots.new(id_type="OBJECT", name=rig.name)
                cb = ensure_channelbag(new, rig.animation_data.action_slot)
                for fcur in action_fcurves(act):
                    bone = fcur.group or fcur.data_path.split(".")[0]
                    if bone not in common:
                        continue
                    tgt = cb.fcurves.ensure(fcur.data_path, index=fcur.array_index, group_name=bone or "")
                    for kp in fcur.keyframe_points:
                        tgt.keyframe_points.insert(kp.co.x, kp.co.y)
                transferred.append(act.name)
            for o in ref_objects:
                bpy.data.objects.remove(o, do_unlink=True)
            # Drop the reference's own actions (and suffixed copies) so only ours remain.
            for a in list(bpy.data.actions):
                if a.name.split(".")[0] in mine and a not in mine.values():
                    bpy.data.actions.remove(a)
            for name, act in mine.items():
                act.name = name  # strip import suffixes so exported clips are named plainly
    if not transferred:
        problems.append("no idle/move/fire transferred from reference (procedural stand-ins baked)")
        for cname, frames in (("idle", 48), ("move", 24), ("fire", 11)):
            act = bpy.data.actions.new(cname)
            rig.animation_data_create()
            rig.animation_data.action = act
            p = rig.pose.bones
            for f in range(1, frames + 1):
                t = f / frames
                bpy.context.scene.frame_set(f)
                p["chest"].rotation_quaternion = (math.cos(0.05 * math.sin(t * math.tau) / 2), 0.05 * math.sin(t * math.tau), 0, 0)
                p["arm_l"].rotation_mode = "QUATERNION"
                p["arm_l"].rotation_quaternion = (1, 0, 0, 0)
                for b in p:
                    b.keyframe_insert("rotation_quaternion", frame=f)
            transferred.append(cname)

    # Procedural one-shot death clip: backward topple, limbs go limp.
    death = bpy.data.actions.new("death")
    rig.animation_data.action = death
    p = rig.pose.bones
    for b in p:
        b.rotation_mode = "QUATERNION"
    for f, lean in ((1, 0.0), (8, 0.35), (16, 0.9), (22, 1.35)):
        bpy.context.scene.frame_set(f)
        q = (math.cos(lean / 2), math.sin(lean / 2), 0, 0)
        p["hips"].rotation_quaternion = q
        p["chest"].rotation_quaternion = (math.cos(lean / 3 / 2), math.sin(lean / 3 / 2), 0, 0)
        p["root"].location = (0, -0.1 * lean, -0.35 * lean)
        for b in p:
            b.keyframe_insert("rotation_quaternion", frame=f)
        p["root"].keyframe_insert("location", frame=f)
    for b in p:
        b.keyframe_insert("rotation_quaternion", frame=1)

    # Export self-contained GLB (Blender +Y forward -> glTF/Godot -Z forward).
    # The exporter drops actions without a fake user, so pin every clip first.
    for act in bpy.data.actions:
        act.use_fake_user = True
    bpy.context.scene.frame_set(1)
    rig.animation_data.action = bpy.data.actions["idle"]
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    body.select_set(True)
    print(f"export check: body materials {[m.name if m else None for m in body.data.materials]}, "
          f"actions {[a.name for a in bpy.data.actions]}")
    print(f"export check: body={body.name} sel={body.select_get} parent={body.parent} "
          f"mods={[m.type for m in body.modifiers]} hide_viewport={body.hide_viewport} "
          f"hide_get={body.hide_get()} in_vl={body.name in bpy.context.view_layer.objects}")
    try:
        bpy.ops.export_scene.gltf(filepath=args.output, export_format="GLB", use_selection=True,
                                  export_yup=True, export_skins=True, export_animations=True,
                                  export_anim_action_all=True, export_apply=True)
    except TypeError:  # exporter without the action-all knob: push every clip to an NLA track
        for track in list(rig.animation_data.nla_tracks):
            rig.animation_data.nla_tracks.remove(track.name)
        for act in bpy.data.actions:
            track = rig.animation_data.nla_tracks.new()
            track.strips.new(act.name, 1, act)
        bpy.ops.export_scene.gltf(filepath=args.output, export_format="GLB", use_selection=True,
                                  export_yup=True, export_skins=True, export_animations=True,
                                  export_apply=True)

    if not args.skip_checks:
        blender = os.environ.get("BLENDER_EXE", "blender")
        blend_path = os.path.abspath(args.output)[:-4] + ".blend"
        bpy.ops.wm.save_as_mainfile(filepath=blend_path)
        for clip in ("idle", "move"):
            r = subprocess.run([blender, "-b", blend_path, "--python-exit-code", "9", "-P", LOOP_CHECK, "--",
                                "--object", "GAME_RIG", "--action", clip],
                               capture_output=True, text=True)
            if r.returncode != 0:
                problems.append(f"loop_check {clip}: {r.stdout[-300:]} {r.stderr[-200:]}")
        r = subprocess.run([sys.executable, VALIDATE, args.output], capture_output=True, text=True)
        if r.returncode != 0 or "RESULT: PASS" not in r.stdout:
            problems.append(f"validate_glb: {r.stdout[-400:]}")

    if problems:
        for pr in problems:
            print(f"  fail: {pr}")
    ok = os.path.exists(args.output) and not problems
    print(f"clips: {sorted(transferred)} + death; output {args.output}")
    print("RIG_HQ PASS" if ok else "RIG_HQ FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
