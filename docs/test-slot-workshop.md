# Test slot: how to publish it, and the Workshop page text

The test slot is an empty map that the product owner publishes once. Players of DrainSimMapEditor subscribe to it.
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

## Title

DrainSimMapEditor Test Slot (empty on purpose)

## Description

(Only this text goes on the Workshop page. The how-to steps live in the editor: Settings > Test in game and the
Esc > Test in game help.)

Empty on purpose. Test slot for DrainSimMapEditor (coming soon): it lets you play your own levels privately with the truck.
