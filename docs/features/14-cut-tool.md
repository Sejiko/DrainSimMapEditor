# 14 Cut tool for walls and dirt (V2, planning only)

- **Priority:** later, V2 like [12 Custom assets](12-custom-assets-v2.md) (user, 2026-12-25). **Not part of the current work; do not implement.**

Status: **plan, nothing built** (2026-12-24). Source: UX round 5, decision G: "needs a separate cut tool, also for dirt, needs more planning".
Today a door put onto a finished wall stands inside it and stays blocked (the check says so); dirt can only be removed a whole piece at a time.

## What the player does
One tool, **Cut**, in the Q ring beside Delete. It works on what you aim at first.

**On a wall** (also turned ones):
- Hold left and drag on the wall: a red box shows the hole, in 15 cm steps like the water grid (Alt = free). Let go: the hole is there, through the whole wall.
- R switches the hole: free box, door (1.05 x 2.10 m, always from the floor), window (0.75 x 1.85 m, 90 cm up: the smallest one can swim through). Door and window are one click.
- Its size shows beside the crosshair. A hole that is too small to swim or walk through says so in yellow and can still be cut.

**On dirt:**
- Hold left and drag over the dirt: the red rectangle shows what goes. The wheel sets how deep; at first all the way down to the ground.
- Not deeper than the ground: the bare ground cannot be dug in a level file, only the player can do that in the game.

Right click cancels, Ctrl+Z takes the whole cut back in one step. With several walls selected, a drag over several walls in one line cuts all of them.

## How it works inside
- **Wall:** it is replaced by up to four plain walls (left, right, above, below) in its own axes, so turned walls work too. `Slabs.Opening` already does this for doors and windows; the
  free box is the same with other numbers. Pieces under 15 cm are not made: the hole then goes to the edge. Material, lock and water switch are taken over.
- **Above the hole:** that piece lets water pass (`BlocksWater = false`), else the game fills the opening (see decision A and the test level). A hole down to the floor or up to the top needs no such piece.
- **Dirt area:** split into up to four areas around the hole with one group number, so they still select and move as one. Two cases need care: a *level top* is counted from the highest ground
  under the piece, so each part would get another height (the parts need the old level written into them); an imported hill has a height map, which can hold holes already (`HillMap`, NaN).
- **Brush dirt and blobs** are balls: a straight cut needs them turned into a height map first. Heaps with an overhang lose it.
- Pools beside the cut: `OpenPools` already finds water that runs out; the tool says it at once.
- Ladders, stairs, ramps, round pillars and game models cannot be cut: a message says so.
- The AI tools get the same function (`cut` with a piece and a box), so "put a door in this wall" works there too.

## Order
1. Walls: free box, door, window. 2. Dirt areas and blocks. 3. Brush dirt. 4. AI tool. Each can be tried before the next one starts.

## Questions for the product owner
1. **After the cut, what is the wall?** a) *(recommended)* separate walls that select together (as Tab groups do), each can still be changed. b) One wall with a hole: the hole can be moved later, but every other
   tool, the water and the export have to learn about holes.
2. **Brush dirt:** a) *(recommended)* areas and blocks first, brush dirt says "cannot be cut yet". b) Everything at once, later.
3. **Dirt depth:** a) *(recommended)* all the way down, the wheel makes it shallower. b) 0.5 m, the wheel makes it deeper.
4. **Placing a door (prefab) onto a wall:** a) *(recommended)* the wall is cut for it by itself, since nobody wants a blocked door. b) Only the cut tool cuts.
