# Test slot: Workshop page text

The test slot is an empty map published once by the product owner. Players of DrainSimMapEditor subscribe to it; the editor's
"Test in game (test slot)" overwrites their local copy, so they can play their level with the truck and all tools.

How to publish it:
1. In DrainSim's level editor, make a new empty scene named `editor_test_slot` and save it.
2. Publish it to the Workshop with the title and description below. A plain picture is enough (for example "TEST SLOT" text).
3. Send the Workshop id (the number in the page's URL) so it goes into `GamePaths.TestSlotItem`.

## Title

DrainSimMapEditor – Test Slot

## Description

This map is intentionally empty. It is a **test slot** for [DrainSimMapEditor](https://github.com/Sejiko/DrainSimMapEditor),
a standalone map editor for DrainSim.

**Why it exists:** a level played from DrainSim's own level editor has no truck, so you have no tools to test it with.
DrainSimMapEditor puts the level you are building into your local copy of this map, so you can play it like a real
Workshop map: truck, pump, hoses and all.

**How to use it:**
1. Subscribe to this map and start DrainSim once, so it downloads.
2. In DrainSimMapEditor press Esc > **Test in game (test slot)**.
3. In DrainSim: mission board > Workshop > this map.

**Good to know:**
- Only your own local copy is changed; nothing is uploaded and nobody else sees your level.
- When Steam updates or verifies this map, it becomes empty again. Just press Test in game again.
- Playing it without the editor shows an empty map. That is expected.

Publish your finished level as its own Workshop map from DrainSim's level editor (the editor's Finish level button explains how).
