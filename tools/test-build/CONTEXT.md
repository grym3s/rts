# tools/test-build — a Windows folder anyone can unzip and try

Owns: `build.sh` (export the game, put `content/` and the kit beside it, zip it) and `kit/`, everything the tester sees besides the game: the numbered `.bat` files, `READ ME FIRST.txt`, and `setup-models.ps1`, which takes the full-size models from a folder or from Google Drive and has Godot pack them into `models.pck` on the tester's own machine.
Reads: `game/`, `content/`, Godot 4.7.2 .NET with its Windows export templates (`godot` on the PATH, or `GODOT=<path>`).
Writes: `build/test-build/` (ignored by git). Never commit the zip or a `models.pck` (`docs/asset-storage.md`).
Usage: `tools/test-build/build.sh`. The game itself is about 71 MB zipped; the models are about 4.6 GB to download and 5.4 GB packed. A `models.pck` made for one build works with later ones: copy it beside the new `rts.exe`.
Lists in `kit/`: `models.json` = models in Drive (unit or building id, Drive file id, path, size); `missing.json` = ids with no model yet, and the words that recognise one in a file name; `drive-files.json` = names of other Drive files, so the setup doesn't mistake them for new models. Update all three when models are added to Drive.
Tests: none automatic; `build.sh` fails if the export does. Look at a side with `2 Look at <side>.bat` (`--lineup`, `game/render/CONTEXT.md`).
Do NOT: shrink or simplify models here (that is for the owners to decide); put rules or content here; add personal paths or keys to the kit.
Change impact: none in `sim/`. `Main.LoadModelPack` loads the pack.
Known limits (2026-12-27): the exe is unsigned, so Windows warns. Export is made on Linux; the maintainers' checks never ran it on Windows. The game has no computer opponent yet (`game/CONTEXT.md`).
