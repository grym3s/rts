# game/selection — what's selected

`SelectionController`: pure selection state (EntityId ints, no sim refs). Click toggles with shift, box select replaces or adds, control groups 1–6 (`AssignGroup`/`GetGroup`), `SelectAll` backs Ctrl+A, `RecallGroup(group, shift, now)` recalls a group and reports a double-tap (same group within 0.4 s) so the owner can focus the camera, `Prune` drops dead ids. `SelectionOverlay` draws the screen-space drag box over the 3D viewport. One instance serves the whole match (`Main._selection`). Input widgets live in game/orders; this class is headless-testable.
