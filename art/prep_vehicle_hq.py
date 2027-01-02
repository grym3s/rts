#!/usr/bin/env python3
"""Blender headless CLI: prepare a HQ vehicle GLB for the Godot runtime.

Pipeline (TODO-04 HQ rig kit):
  1. Import the source GLB and join its meshes into one vehicle object.
  2. Ground it: origin at the ground plane (Z=0 in Blender), centred on X/Y.
     Blender +Y forward exports (export_yup) to glTF +Y up = Godot -Z forward.
  3. Enforce the poly cap and downscale oversized textures.
  4. Guarantee a neutral 'team_accent' material slot for runtime faction tinting.
  5. Optionally split Turret / Barrel / Rotor part nodes (--split Turret Barrel).
  6. Export a self-contained GLB, then run qa_check.py and validate_glb.py.

Usage:
  blender -b -P art/prep_vehicle_hq.py -- --input src.glb --output out.glb \
      [--max-height 3.0] [--max-tris 30000] [--max-texture 1024] \
      [--face +Y|-Y|+X|-X] [--split Turret Barrel Rotor] [--skip-checks]

Prints PREP_HQ PASS / PREP_HQ FAIL and exits accordingly.
"""
import argparse
import os
import subprocess
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
QA_CHECK = os.path.join(HERE, "..", ".agents", "skills", "blender-asset-qa", "scripts", "qa_check.py")
VALIDATE = os.path.join(HERE, "validate_glb.py")

ACCENT_RGB = (0.72, 0.72, 0.75)  # neutral >= 0.65 luminance per docs/readability.md


def parse_args():
    ap = argparse.ArgumentParser(description="Prepare a HQ vehicle GLB for Godot.")
    ap.add_argument("--input", required=True)
    ap.add_argument("--output", required=True)
    ap.add_argument("--max-height", type=float, default=3.0, help="Cap on vehicle height in metres")
    ap.add_argument("--max-tris", type=int, default=30000)
    ap.add_argument("--max-texture", type=int, default=1024)
    ap.add_argument("--face", default=None, choices=["+Y", "-Y", "+X", "-X"],
                    help="Rotate the model so it faces this Blender direction (+Y is the house convention)")
    ap.add_argument("--split", nargs="*", default=[], choices=["Turret", "Barrel", "Rotor"],
                    help="Parent these already-separate mesh objects under named part nodes")
    ap.add_argument("--skip-checks", action="store_true")
    # Under `blender -b -P script.py -- args`, the script args start after the last '--'.
    argv = sys.argv[max(i for i, a in enumerate(sys.argv) if a == "--") + 1:] if "--" in sys.argv else sys.argv[1:]
    args, _ = ap.parse_known_args(argv)
    return args


def main():
    args = parse_args()
    problems = []
    bpy.ops.wm.read_factory_settings(use_empty=True)

    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=args.input)
    imported = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in imported if o.type == "MESH"]
    if not meshes:
        print(f"PREP_HQ FAIL: no mesh in {args.input}")
        return 1

    # Optional part split: keep chosen objects as separate nodes under named empties.
    part_nodes = {}
    split_meshes = []
    for name in args.split:
        objs = [m for m in meshes if name.lower() in m.name.lower()]
        if not objs:
            problems.append(f"split: no mesh matches '{name}'")
            continue
        empty = bpy.data.objects.new(name, None)
        bpy.context.scene.collection.objects.link(empty)
        part_nodes[name] = empty
        split_meshes.extend(objs)
        for o in objs:
            world = o.matrix_world.copy()
            o.parent = empty
            o.matrix_world = world

    rest = [m for m in meshes if m not in split_meshes]
    body = None
    if rest:
        bpy.ops.object.select_all(action="DESELECT")
        for m in rest:
            m.select_set(True)
        bpy.context.view_layer.objects.active = rest[0]
        if len(rest) > 1:
            bpy.ops.object.join()
        body = bpy.context.active_object
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    # Orientation: rotate everything so the model faces the requested Blender axis.
    if args.face and args.face != "+Y":
        ang = {"-Y": 3.14159, "+X": -1.5708, "-X": 1.5708}[args.face]
        for o in ([body] if body else []) + split_meshes:
            o.rotation_euler.y += 0  # keep object rotation; rotate via matrix below
            o.matrix_world = rot_y(ang) @ o.matrix_world
        for e in part_nodes.values():
            e.matrix_world = rot_y(ang) @ e.matrix_world
        if body:
            bpy.context.view_layer.objects.active = body
            bpy.ops.object.select_all(action="DESELECT")
            body.select_set(True)
            bpy.ops.object.transform_apply(rotation=True)

    # Ground + centre + height cap across body and parts.
    def world_coords(o):
        return [o.matrix_world @ Vector(c.co) for c in o.data.vertices]
    all_pts = []
    for o in ([body] if body else []) + split_meshes:
        all_pts += world_coords(o)
    mins = Vector((min(p.x for p in all_pts), min(p.y for p in all_pts), min(p.z for p in all_pts)))
    maxs = Vector((max(p.x for p in all_pts), max(p.y for p in all_pts), max(p.z for p in all_pts)))
    scale = min(1.0, args.max_height / max(maxs.z - mins.z, 1e-4))
    shift = Vector((-0.5 * (mins.x + maxs.x), -0.5 * (mins.y + maxs.y), -mins.z * scale))
    for o in ([body] if body else []) + split_meshes:
        o.scale *= scale
        o.location += shift
    if body:
        bpy.context.view_layer.objects.active = body
        bpy.ops.object.select_all(action="DESELECT")
        body.select_set(True)
        bpy.ops.object.transform_apply(location=True, scale=True)

    # Poly cap (triangulated count).
    tris = 0
    for o in ([body] if body else []) + split_meshes:
        for poly in o.data.polygons:
            tris += max(1, len(poly.vertices) - 2)
    print(f"triangles: {tris} (cap {args.max_tris})")
    if tris > args.max_tris:
        problems.append(f"poly cap exceeded: {tris} > {args.max_tris}")

    # Texture cap. GLB imports arrive as *packed* images and the glTF exporter exports the
    # packed bytes verbatim, so the old `not img.packed_file` guard skipped exactly the
    # textures a GLB carries. Scale the in-memory buffer AND repack it so the export
    # carries the downscaled pixels. (Image.scale takes a target size, not a factor.)
    for img in bpy.data.images:
        w, h = img.size
        if max(w, h) > args.max_texture:
            f = args.max_texture / max(w, h)
            img.scale([max(1, round(w * f)), max(1, round(h * f))])
            if img.packed_file:
                img.pack()  # re-embed the scaled buffer over the oversized original bytes
            print(f"scaled texture {img.name}: {w}x{h} -> {img.size[0]}x{img.size[1]}")

    # team_accent material slot (runtime faction tint target).
    target = body if body is not None else split_meshes[0]
    if not any(m and "team_accent" in m.name.lower() for m in target.data.materials):
        mat = bpy.data.materials.new("team_accent")
        mat.use_nodes = True
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (*ACCENT_RGB, 1.0)
            bsdf.inputs["Roughness"].default_value = 0.6
        target.data.materials.append(mat)
        print("added team_accent material slot")

    # Export self-contained GLB (Blender +Y up -> glTF Y-up; +Y forward -> Godot -Z).
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in imported:
        o.select_set(True)
    bpy.ops.export_scene.gltf(filepath=args.output, export_format="GLB", use_selection=True,
                              export_yup=True, export_apply=True)

    if not args.skip_checks:
        blender = os.environ.get("BLENDER_EXE", "blender")
        blend_path = os.path.abspath(args.output)[:-4] + ".blend"
        bpy.ops.wm.save_as_mainfile(filepath=blend_path)
        r = subprocess.run([blender, "-b", blend_path, "--python-exit-code", "9", "-P", QA_CHECK, "--",
                            "--profile", "game"], capture_output=True, text=True)
        if r.returncode != 0:
            problems.append(f"qa_check: {r.stdout[-300:]} {r.stderr[-200:]}")
        r = subprocess.run([sys.executable, VALIDATE, args.output, "--require-tint-slot"],
                           capture_output=True, text=True)
        if r.returncode != 0 or "RESULT: PASS" not in r.stdout:
            problems.append(f"validate_glb: {r.stdout[-400:]}")

    for p in problems:
        print(f"  fail: {p}")
    ok = os.path.exists(args.output) and not problems
    print(f"output {args.output}")
    print("PREP_HQ PASS" if ok else "PREP_HQ FAIL")
    return 0 if ok else 1


def rot_y(ang):
    from mathutils import Matrix
    return Matrix.Rotation(ang, 4, "Y")


if __name__ == "__main__":
    sys.exit(main())
