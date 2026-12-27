# game/debug — F1/F4 overlays

`DebugOverlay` (CanvasLayer): F1 toggles tick, smoothed sim ms/step, selected count + ids, and first path nodes of selected units. F4 toggles the perf/stats layer: tick, smoothed sim ms, FPS, per-faction unit counts, plus world-space active path polylines, target lines and #id/state labels drawn by `DebugWorld` (a sibling node Main feeds each frame). With the Bastion HUD, which builds with F1 to F9, the keys are Ctrl+F1 and Ctrl+F4 (`NeedsCtrl`). Read-only; text set by Main each frame.
