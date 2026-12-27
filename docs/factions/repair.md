# Repair: one way per side

Design agreed with the owner on 2026-12-24/25. **Built**; the numbers are first values and may still move in balance passes.

| Side | Repairer | How it works | Strength | Weakness | Today |
|---|---|---|---|---|---|
| Ascendant | Weaver | Heals infantry near it in an aura, **or** mends one vehicle or building at a time. The aura stops while it mends and comes back after. Vehicles and buildings are slower because they are harder. | Moves with the army, does everything | Dear (700) and dies to one sniper shot. Losing it should hurt | Built. Aura: infantry within 5 cells, 6 hp a second. One vehicle or building at a time: 16 hp a second |
| Coalition | Fixer: an engineer in a fast scout vehicle | Travels with or near the army and mends in the field. Flees from combat by itself | Fast, always where the army is | Light; does nothing while it runs | Built: tier 2, 600 credits, 110 hp. Mends one thing at a time within 4 cells, 15 hp a second, and runs from armed enemies. The Engineer still captures and repairs bridges |
| Hegemony | Repair tower: a turret that can switch from shooting to repairing | Mends what is near it, or shoots. Not both | The fastest repair in the game, behind walls and an army | Can't move | Built: tier 2, 1000 credits, 2500 hp, 50 power. Mends one thing at a time within 8 cells, 20 hp a second, or fires a light autocannon. The Field Repair vehicle (area heal for units) also exists |

## Attacking a repairer

- **Nothing shoots at a repairer by itself.** Units keep shooting what is nearest. A player has to spot it and give the order.
- The computer plays by the same rule: it goes for a repairer only when one of its own units sees it, with snipers or commandos first.
- **A repairer can be bait.** Chasing one past units that are shooting back loses the fight. So the computer goes only when it can kill it quickly and without walking into more firepower than it brings. Otherwise it keeps shooting what hurts it.
- The repair tower is a hard target on purpose: it takes artillery, aircraft or a spy to break it.

## Watch when tuning it

- As of 2026-12-27 the turtle is no longer too strong (15 won, 31 lost, 38 unfinished: `../current-state.md`), but its matches are the ones that drag on. The tower's repair speed must leave attackers a way through.
- Open: does Hegemony keep the Field Repair vehicle beside the tower, or does the tower replace it?
