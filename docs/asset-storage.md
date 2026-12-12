# Asset storage — Google Drive, not GitHub

Storage policy from 2026-12-08: models and other binaries live in Google Drive. The GitHub repo holds code, docs, and content data. Agents must not look for models in GitHub.

## Where

- Google Drive folder: **RTS Assets**
- URL: https://drive.google.com/drive/folders/1QrcmThtIGsFnHVRlTJgejVx3chv6ZlCe
- Folder ID: `1QrcmThtIGsFnHVRlTJgejVx3chv6ZlCe`

## What goes where

| Location | Holds |
|---|---|
| Google Drive "RTS Assets" | 3D models (`.glb`, `.blend`), textures, audio, review renders, and other large binaries |
| GitHub `grym3s/rts` | code, docs, content JSON, manifests, scripts, and this policy |

Migration complete (2026-12-08): all 164 binaries previously tracked in Git LFS (53.4 MiB) were copied to Drive and removed from the repo. Drive paths mirror repo paths, e.g. `RTS Assets/art/export/<asset-id>/<file>.glb`. The Git LFS rules in `.gitattributes` remain for historical blobs; new binaries do not go into git.

## How agents access Drive

The `gdrive:` rclone remote on master (`brian-FAEX1-master`) is authorized for this Drive.

```bash
rclone lsf "gdrive:RTS Assets"                                # list
rclone copy "gdrive:RTS Assets/<asset-id>" art/export/<asset-id>/   # download
rclone copy art/export/<asset-id>/ "gdrive:RTS Assets/<asset-id>"   # upload
```

Use one Drive subfolder per asset ID and mirror `art/export/<asset-id>/`.

## Faction layout (2026-12-10)

New models are filed by faction and branch under `RTS Assets/art/export/`:

```
art/export/<FACTION>/<BRANCH>/<asset-id>/
```

`<FACTION>` is `ASCENDANT`, `COALITION` or `HEGEMONY`; `<BRANCH>` is `INFANTRY`, `VEHICLES`, `AIR FORCE`, `NAVY` or `BUILDINGS`. All 25 Ascendant units have a folder there (harvester and MCV under `VEHICLES`, Nest Drone under `AIR FORCE`). Coalition and Hegemony have the branch folders only so far.

The flat `art/export/<asset-id>/` folders from the 2026-12-08 LFS migration are still in place and still hold the migrated files; they have not been moved into the faction tree. Check both locations until they are.

The Drive folder and exact file name of each Ascendant model are listed per unit in `art/ascendant-units-status.md`.

## Rules

1. Fetch models from Drive, not from a GitHub checkout. A fresh clone may contain no models.
2. Store new or updated binaries in Drive. Do not commit new `.glb`, `.blend`, or audio binaries to GitHub.
3. Manifests and `CONTEXT.md` files stay in the repo. They describe assets; they do not replace them.
