---
status: accepted
date: 2026-11-28
---
# 0007 — Formations and stances

**Group moves may carry a formation, and every unit has a stance.**
- **Formations.** A `move` or `attack-move` of two or more units may name a shape (line, column, wedge, box) and a spacing, and say whether vehicles or infantry lead.
  - Each unit then walks to its own slot around the target.
  - The whole group moves at its slowest member's speed.
  - No formation is still the default: everyone heads for the point and spreads out on arrival.
- **Stances.** Each unit holds one of three stances:
  - **Guard** (the default for armed units): holds its spot and shoots only what comes into reach.
  - **Pursue**: T05's chase within a leash, then walk back.
  - **Flee** (the default for unarmed units): runs to the nearest friend away from the attacker when hit, unless it is under an order.

This reverses the "no formations by design (arrive-and-spread)" line in `sim/navigation/CONTEXT.md`. It also changes T05's default: an idle armed unit no longer chases on its own. The computer players set their soldiers to Pursue, so they keep fighting the way they did before.

Why:
- Play-testing asked for mixed groups to arrive together, with tanks screening infantry or the other way round.
- Players also wanted units to stay where they are put instead of being pulled across the map by the first thing in sight.
- Both are standard controls in the genre, and the old defaults gave the player no way to choose.

How it stays inside the rules:
- **Determinism.** It is all sim state, driven by Commands:
  - slots come from `sim/orders/Formations.cs` (fixed point, ties broken by id);
  - the pace is a `MoveOrder.SpeedCap`;
  - stance is a `Unit` field, hashed only when it differs from the unit's default.
- **The host protocol stays protocolVersion 1.** The new pieces are additive: an optional `formation` on move bodies, the `stance` command and a `stance` field on unit rows.
- **Unreal** only draws the toggles and sends the choice.

Known limits:
- Slots are dealt once, when the order is given. A group that starts scattered keeps the slowest pace, but nobody waits for stragglers.
- There is no regrouping on the way, and a slot on blocked ground is swapped for the nearest open cell (navigation's footprint rule).
