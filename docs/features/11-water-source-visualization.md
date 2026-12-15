# 11 Water inflow / source visualization (design brainstorm)

- **Source:** Fixes.md 11
- **Type:** design proposals only. **Do not implement yet.**
- **Priority:** low (after 10)
- **Related:** 10, `docs/ux-issues.md` #20-22, handoff "Water"

## What the game does (handoff, confirmed in game unless marked)
- **Water source** `BP_DS_WaterSource`: box area from its scale. Mode 0 Add (spreads from a round patch),
  1 Set (holds its patch at **Intensity = absolute capture height** = world z + 1741, not a depth), 2 Adjust
  (untested). Negative Intensity drains; in Add mode it removes the **whole water column** at its spot whatever
  its Z. Duration (-1 = forever), DelayAtStart, Velocity (pushes).
- **Flood inflow**: its "level" is absolute too. **Drains** (sink, grate): take water from the whole column.
- **Goal** `BP_MeasureVolume`: MaxHeight = start level, TargetHeight = goal; reads water height at measure points.
- **Volume limit** about 136,000 m³; start-state spikes from deep water near walls, water on pieces, hills.
- Today the E dialog shows raw numbers (Mode 0/1/2, Intensity, Volume) with short hints (`ux-issues` #21).

## Which parameters to show
Mode, flow direction and strength (Intensity in Add mode, Velocity), **target level** (Set mode, flood
inflow), drain reach (the whole column), Duration / DelayAtStart, goal start and target levels, standing water
depth, dry margins, total volume vs limit.

## Visual ideas
1. **Per object, in the world** (when selected or hovered; faint otherwise):
   - Set mode / flood inflow: a translucent plane at the **absolute target level** over its patch, labelled
     "holds at 2.3 m above ground here"; red if that level is below the ground (it would do nothing).
   - Add mode: animated arrows or particles from the patch; arrow length = rate; Velocity as a direction arrow.
   - Drain (negative Intensity, sinks, grates): a red column through the **full height** at its spot, to show
     it empties the whole column ("a drain high on a wall empties the lake").
   - Timing badge: "starts after 10 s, runs 60 s" / "forever".
   - Goal: start level and target level as two planes over its footprint (partly exists: `DrawGoalTarget`).
2. **Water view mode** (a key, e.g. F7), a debug overlay for the whole map: depth heat map, the dry margins and
   strips the export will write (from 10's shared model), water pixel spikes (03-3), volume per body and the
   total vs the limit, and warnings drawn at their place.
3. **Presets instead of raw numbers** in the E dialog (`ux-issues` #21): "Pour in", "Hold level at…",
   "Drain", with the raw values under "Advanced".

## Finding wrong setups (warnings, shown live and in Finish)
- Set/flood level below the ground at the patch (does nothing) or far above (floods the map).
- Drain placed high on a wall over standing water (empties the lake).
- Source outside the build area; water touching the build-area edge (suspected spike cause, handoff bigDam).
- Total volume over the limit; deep water within 2 m of walls (`ux-issues` #20).

## Recommendation
Per-object visuals (idea 1) inside the existing tools, always for the selected/hovered object; the map-wide
overlay (idea 2) as a separate toggle; presets (idea 3) in the E dialog. Build after 10, reusing its shared
per-pixel water model.

## Questions for the product owner
- Which of the three would help most when building a level?
- Is a live warning list (needs bar) wanted, or only in Finish?
