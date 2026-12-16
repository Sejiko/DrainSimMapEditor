# Test slot: how to publish it, and the Workshop page text

The test slot is the Workshop item "DrainSimMapEditor Test Slot". It started as an empty map; since 2026-12-16 it holds a
small level, the Mini Construction Site. The product owner publishes it. Players of DrainSimMapEditor subscribe to it.
The editor's "Test in game (test slot)" then overwrites their own local copy, so they can play their level with the
truck and all tools. Nobody else sees it.

## How to publish it (once)

1. **Open DrainSim's level editor.** In Steam press Play on DrainSim and choose **Launch Level Editor**. It is a launch
   option; the game's own menus have no way into the editor.
2. **Make an empty scene.** Click **File** (top left) > **New**. Then **File** > **Save As**, enter the name
   `editor_test_slot`, and press OK. If the upload later refuses a completely empty scene, place one small block and
   save again.
3. **Upload it.** Open the **Upload** tab, the last entry of the menu bar after Play. Use the title and description below
   and a plain picture (for example the words "TEST SLOT").
4. **Choose the visibility.**
   - **Public** lets other editor users find and subscribe to it.
   - **Unlisted** works only through its link.
   - **Hidden/private** works only for you.

   If the upload screen has no visibility choice, change it afterwards on the item's Steam page.
5. **Subscribe to it yourself** and start DrainSim once, so it downloads.
6. **Connect the editor.** In DrainSimMapEditor open Settings > **Test in game** and paste the Workshop link (or just the
   number from it). Send the number too, so it can become the default (`GamePaths.TestSlotItem`) for everyone.

Then in the editor: Esc > **Test in game (test slot)**. In DrainSim: Play > Continue, walk to the mission board and press
E, click the workshop icon (top left of the map), open the Workshop tab, pick the test slot map, press Start Mission.

## Updating it to the public level (2026-12-16)

The slot now carries a small playable level, "Mini construction site" (project `mini_construction_site`, rebuilt with
`--create-level "Mini construction site:0" --build-mini-site`). It is exported to the test slot and to SaveScenes as
`editor_test_slot`. To update the Workshop item: DrainSim's level editor > File > Open `editor_test_slot` > Upload tab,
update the existing item with the title and text below, then set the visibility to **Public** (on the item's Steam page
if the upload screen has no choice). Players' "Test in game" still overwrites their own local copy only.

## Title

Mini Construction Site

## Description

Storm night on a small building site.

The new building's basement stands under almost two metres of water. Next door, the neighbour's excavation is full to
the brim, and only a temporary soil wall holds it back. It won't last three minutes.

- The van stays on the road, and the only drain is a drain grate on a raised plinth by the gate: pump uphill.
- One small generator with two outlets: choose what gets power.
- The basement floor drain is clogged, and the only way out of the basement is the climb rungs.
- Sandbags and an inflatable barrier lie by the soil wall: shore it up, or race the water.

Goal: pump the basement dry.

Built with DrainSimMapEditor, a level editor for DrainSim (coming soon). The editor also uses this map as its test slot:
when you test your own level from the editor, it replaces your local copy of this map, and Steam restores it on the next
update.
