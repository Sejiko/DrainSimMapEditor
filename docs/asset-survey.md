# Game asset survey (2026-12-10, game v0.5.1.02)

How it was made: every `BP_*` blueprint in the game's paks (551) minus editor/menu internals and obvious non-actors
(components, interfaces, game modes, UI, cameras, libraries) = 294 candidates. The editor bridge wrote them into 8 scenes
(`SaveScenes/zz_assets_00..07`, 40 each, 20 m grid), opened each in DrainSim's own level editor and saved it again
(`zz_assets_NN_ingame`). What the game kept tells which classes it can place; what it wrote back tells their settings.
A curated scene `zz_picks` (51 gameplay candidates, compact layout) was looked at in the editor.

**"Kept" means the class loads and saves. It does not mean it works in play.** Only the `zz_picks` objects were seen rendered.

## Result in numbers
- 294 asked, **276 kept**, **18 dropped** ("Some classes and assets were not found").
- Settings the game writes back (exposed in its Details panel): only `BP_DamBreachActor.BreachTime` and `BP_OverlapHint.Volume`.
  Everything else is saved with transform and tags only.
- Blueprints that spawn attached actors on save: pumps MK1–MK4 (2 outlets), BP_Generator (2), BP_Generator_MK2 (4),
  BP_Interaction_SiteLight (1), BP_Hydrant (2), BP_NavLink (NavLinkProxy + target), BP_Trash (particles),
  BP_FluxCoastlineDomain (a coastline surface), **BP_Subway (328 static meshes)**.

## Recommended for our catalogue
Gameplay (each should be tried in play before it ships):
- **Tools:** shovel (`DrainSim/Tools/Shovel/BP_Interaction_Shovel`), squeegee (`FloorSqueegee/BP_Interaction_Squeegee`),
  water vacuum (`WaterVacuum/BP_Interaction_Vacuum`), inflatable barrier (`InflateableBarrier/BP_InflateableBarrier_Tool`),
  sandbag (`Sandbag/BP_Sandbag`), monkey wrench (`PipeWrench/BP_Monkey_Wrench`), carry (`Carry/BP_Interaction_Carry`).
- **Machines:** pump tiers MK2/MK3/MK4 (`Pump/BP_Interaction_Pump_Child_MK2..4`), old generator (`Power/BP_Generator`),
  site light (`SiteLight/BP_Interaction_SiteLight`, has an outlet), drain booster (`Blueprints/Power/BP_DrainBooster`).
- **Helpers:** player blocker, navmesh blocker, overlap hint (all in `LevelEditor/EditorAssets`).
Decoration with logic (seen rendered in `zz_picks`): police car (lights), mission cars / `BP_Vehicle*`, passenger van,
bulldozer, fridge, TV, radio, house lamp, flood lights, garage door, safe (`HeistPack/BP_DS_Safe`), crate piles,
wheelbarrow, fountain on/off (Downtown), ceiling and hanging lights (DoubleTriangle), Downtown light posts, barns, windmill,
water depots, wooden bridges. The multiplayer editor's point/rect/spot light, wall, floor and cube also load.

## Not recommended
- **Dropped by the game** (see the list at the end).
- **Level-wide systems** that would fight the scene's own: sky (`FluidFlux/.../BP_Sky`), directional light, EasyFog,
  distant biomes, all `FluidFlux` surfaces / simulation modifiers / height map / world painter / coastline domain.
- **Story-mode systems:** minimap, objectives, trophies, teleporters, train/flood/Skibidi triggers, whiteboard, magnet fishing,
  reverse play, character teleporter.
- **Internal editor actors:** voxel loader/builder, water hider, editor min height, fluid save, mesh base.
- `BP_Subway` (328 meshes in one go).
- Seasonal meshes and collectibles: they load, but are tied to the season/collectible system; untested.

## How the zones work (from the game's blueprints; not yet confirmed in play)
| Zone | What the blueprint does |
|---|---|
| Flood zone (`BP_FloodZone`, tag FloodZone) | No gameplay logic. Only the minimap widgets read it: it draws a "flooding zone" area (`M_FloodingZone`) on the tablet map. A marker for the player. |
| Dam breach (`BP_DamBreachActor`, setting **Breach Time** s) | Shows a **"Time till flood:"** countdown; when it runs out, every actor tagged **`BreachActor`** disappears and the water behind rushes out. **Confirmed in game 2026-12-10** (map `dam_breach`: 8 mesh walls tagged BreachActor vanished at 0:00, the yard flooded within about 25 s). |
| Water blocker (`WaterBlocker`, tag WaterBlocker) | Invisible box (`M_LevelEditorPhantomMesh`, visible only in the minimap capture) that is written into the water simulation as a wall. The level controller has `CleanWaterBlockers`, so blockers can be cleared by game events. |
| Dirt blocker (`BP_DirtBlocker`, tag **NoPlace**) | Query-only box on a custom trace channel; only the player character checks it: no dirt can be dumped/placed inside. |
| Player blocker (`BP_PlayerBlocker`) | Box that blocks the player (Pawn) and is cut out of the navigation mesh (`NavArea_Null`). An invisible wall for people only. |
| Navmesh blocker (`BP_NavMeshBlocker`) | Box with `NavArea_Null`: cut out of the navigation mesh (hoses and AI paths avoid it); no player collision. |
| Overlap hint (`BP_OverlapHint`, setting saved as `Volume`) | Trigger box: when the player enters, it calls `ShowHintPlayer` with its text (default "example hint"). |
| Hose crossing (`BP_NavLink` + target) | Spawns a NavLinkProxy and a target 1 m away: lets hoses cross an obstacle between the two points. |

### Flood zone vs. "water coming in" (checked 2026-12-10)
- The flood zone cannot add water: its blueprint has no water logic, the game's C++ never mentions it, and only the minimap reads it.
- Story levels bring water in through their own `_Water` sub-level (e.g. `Maps/11_ConstructionSite/11_ConstructionSite_Water`):
  FluidFlux `BP_FluxModifierSourceActor`s with the "Fill"/"Circle" source shapes, plus `BP_FakeWaterborder`. No flood zone,
  no `BP_DS_WaterSource`. The editor copy of that level (`StoryLevels/11_ConstructionEditor`) has no water actors at all.
- The placeable water source (`BP_DS_WaterSource`) wraps the same FluidFlux source component. Enums from the plugin:
  `BE_FluxShape` = Rect, Circle, Fill; `BE_FluxMode` = **Add, Set, Adjust**. The game's Details panel shows Volume, Velocity,
  **Mode (a plain number, so 0 = Add, 1 = Set, 2 = Adjust)**, Edge, Intensity, Duration, Delay at Start, Wave Intervals;
  Shape is not exposed (the blueprint builds a box), so the area is the actor's box (scale).
- So "a large area where water slowly comes in" = a water source scaled to the area with a low Intensity (mode Add), or mode Set
  (presumably fills the area up to the source's height). The game's new-scene template source (scale 1, Intensity 1, forever)
  covered the whole blank floor within about a minute.
- The editor's play mode is no good for this (its grid overlay hides thin water): a 20 x 20 source at Intensity 0.5 showed nothing.
- **In the real game (Barns, blank world, viewed from the 55 m preview deck, 2026-12-10):**
  - **Mode 0 (Add)**, scale 20 x 20 x 1, Intensity 0.5, forever: water appears at once as a foamy round patch and spreads in rings;
    together with the source below it covered the whole dirt square in about 150 s and kept rising. Area infill works.
  - **Mode 1 (Set)**, same scale, Intensity 1: its round patch **stayed dry** while the floor around it flooded (it held the level
    at about zero there, i.e. a drain limited to its area).
  - **Mode 1 (Set)**, Intensity 150, alone: the round patch stays deep (dark) and water flows out of it in a ring until the whole
    square is covered (about 90 to 150 s). So Set = "hold this area at a water level"; Intensity is that level (unit not measured,
    probably cm). It both adds and removes water, like a reservoir that floods the area around it up to that level.
  - Both patches are **circles**, not the 20 x 20 box (the blueprint's default shape seems to be Circle); their size follows the scale.
  - Untested: Mode 2 (Adjust), Volume, Edge, Set with the source higher/lower than the ground, and the exact circle size per scale unit.
- For the editor: offer "Flood inflow" as a water source preset with Mode Add (rate) or Mode Set (target level), sized by its circle.

Play test in the level editor (`zz_zones`: two concrete pools, a dam tagged BreachActor + dam breach 25 s, a water blocker
divider, overlap hint at the start, flood zone) was **inconclusive**: the game's new-scene template contains its own water
source (pours forever, flooded the first runs) and an always-met example goal (rating screen at once); after removing both,
the test sources (8 s, intensity 2) gave too little water to see, and the hint text did not show.

## Full list of kept classes
- **Background_Cars** (2): BP_Parking, BP_Parking_Bus
- **BarnyardStructures** (11): BP_Barn_1, BP_Barn_2, BP_Barn_3, BP_Barn_4, BP_Barn_5, BP_Barn_6, BP_Barn_6_Roof, BP_Water_Depot_1_Blueprint, BP_Water_Depot_2_Blueprint, BP_Water_Depot_3_Blueprint, BP_Windmill_Blueprint
- **BarriersTapesST** (2): BP_TapeSplineTool, BP_TapeSplineToolYellowBlack
- **ChurchUSA** (2): BP_Spline, BP_SplineTrees
- **Commercial_Vehicles_Pack** (1): BP_Passenger_Van
- **ConstructionSite** (7): BP_RoadTrack, BP_WasteChute, BP_Wire01, bp_CaptureHeight_01_01, bp_EmissiveP_01_01, bp_Fog_01_01, bp_Mist_01_01_Particle
- **Construction_VOL1** (2): BP_BrickStack_02, BP_BrickStack_03
- **Construction_VOL2** (2): BP_Roller_01a, BP_WheelBarrow_01a
- **ConvenienceStore** (3): BP_StoreDoorEntrance, BP_StoreDoorFridge, BP_StoreDoorInner
- **Creepwood_Carnival_Meshingun** (14): BP_AmbientSound, BP_AnnouncementSound, BP_Carnival_Manager_LevelActor, BP_Circus_Ride_01a, BP_Customizable, BP_DirectionPole_01a, BP_DirectionPole_01b, BP_FloodLights_01a, BP_HauntedHouse_Ride_01a, BP_Pole_02b, BP_Pole_02c, BP_Prefab_Parent, BP_Rides_Parent, BP_SoundParent
- **Defect** (1): BP_P120_Headphones
- **DefectPropsVol1** (3): BP_CratesPile_04, BP_CratesPile_07, BP_CratesPile_08
- **Deko_MatrixDemo** (1): BP_Record_CDCase_C01_N1
- **DoubleTriangle** (9): BP_CeilingLight_01a, BP_CeilingLight_02a, BP_CeilingLight_Flicker_03a, BP_CeilingLight_Rockwall_04a, BP_HangingLight_01a, BP_HangingLight_02a, BP_HangingLight_03a, BP_HangingLight_04a, BP_HangingLight_05a
- **Downtown_West** (10): BP_TreeNarrowLeaf_FX1, BP_fountain_off, BP_fountain_on, BP_lamps_light_sign_a, BP_lamps_light_sign_b, BP_lamps_tree_light, BP_light_streetlight, BP_light_streetlight_complete, BP_lightpost_a, BP_lightpost_a1
- **DrainSim/Animations** (1): BP_CharTeleporter
- **DrainSim/Blueprints** (41): BP_CarDrive, BP_Debree, BP_DrainBooster, BP_EditorMinHeight, BP_FakeWaterborder, BP_FindInteractors, BP_FloodLights, BP_FloodTrigger, BP_Fridge, BP_GarageDoor, BP_Grate, BP_HouseLamp, BP_MagnetFishingTeleport, BP_Measure, BP_MissionCar1, BP_MissionCar2, BP_MissionCar3, BP_MissionCar4, BP_PoliceCar, BP_Radio, BP_RegionMask, BP_ShovelMud, BP_Skibidi, BP_SkibidiTrigger, BP_StreetLight_LargerRadius, BP_Subway (+328 meshes), BP_SuperDigger, BP_TV, BP_ToolTeleport, BP_Townmap_Whiteboard, BP_TrainTrigger, BP_Trophy, BP_TrophyShelf, BP_TrophySiteLights, BP_TrophySpawner, BP_UtilityBox, BP_Vehicle, BP_Vehicle_1, BP_Vehicle_2, BP_Vehicle_3, BP_VolumetricFogSwitch
- **DrainSim/FluidFlux** (2): BP_FluidSave, BP_FluxNiagaraActorParticles
- **DrainSim/LevelEditor** (17): BP_DamBreachActor, BP_DirtBlocker, BP_FloodZone, BP_FluxNiagaraActor_Fountain, BP_Hydrant (+2× BP_Outlet), BP_LampPost, BP_MeshBase, BP_NavLink (+1× NavLinkProxy, 1× BP_NavLinkTarget), BP_NavLinkTarget, BP_NavMeshBlocker, BP_OverlapHint, BP_PlayerBlocker, BP_StreetLight, BP_StreetLight_Townsquare, BP_VoxelLoader, BP_VoxelNavmeshMover, BP_WaterHider
- **DrainSim/MagnetFishing** (7): BP_CollectionVolume, BP_CollectionZone, BP_MeasureMagnet, BP_ThrowableRope, BP_ThrowableRope_Mesh, BP_Trash (+1× BP_FluxNiagaraActorParticles), BP_TrashScatter
- **DrainSim/Meme** (1): BP_ReversePlay
- **DrainSim/Meshes** (1): BP_Bulldozer
- **DrainSim/Minimap** (3): BP_Minimap, BP_MinimapTablet, BP_MinimapZoom
- **DrainSim/ObjectiveSystem** (2): BP_ObjectiveActorProxy, BP_ObjectiveTeleporter
- **DrainSim/Objectives** (3): BP_ObjectiveCylinder, BP_ObjectiveSpline, BP_SplineMesh
- **DrainSim/Seasons** (8): BP_Collectible, BP_Season_Base, BP_Season_BasicMesh_Christmas1, BP_Season_BasicMesh_Christmas2, BP_Season_BasicMesh_Christmas3, BP_Season_BasicMesh_Christmas4, BP_Season_BasicMesh_Halloween1, BP_Season_Pumpkin
- **DrainSim/Tools** (32): BP_DebugLocation, BP_Generator (+2× BP_Outlet), BP_Generator_MK2 (+4× BP_Outlet), BP_HoseSource, BP_HoseSpline, BP_InflateableBarrier_Spline, BP_InflateableBarrier_Tool, BP_InflateableCollider, BP_InflateableHose, BP_InteractionBase, BP_Interaction_Bucket, BP_Interaction_Carry, BP_Interaction_Pump (+2× BP_Outlet), BP_Interaction_Pump_Child_MK2 (+2× BP_Outlet), BP_Interaction_Pump_Child_MK3 (+2× BP_Outlet), BP_Interaction_Pump_Child_MK4 (+2× BP_Outlet), BP_Interaction_Rake, BP_Interaction_Shovel, BP_Interaction_Shovel_Intro, BP_Interaction_SiteLight (+1× BP_Outlet), BP_Interaction_Squeegee, BP_Interaction_Vacuum, BP_Interaction_Wrench, BP_Monkey_Wrench, BP_Outlet, BP_PowerCable, BP_PowerCord, BP_PreviewMesh, BP_Sandbag, BP_SqueegeePush, BP_VacuumMeasure, BP_VacuumPositioner
- **DrainSim/Townsquare** (2): BP_CanalBrick, BP_SplinePath
- **DrainSim/VoxelEditor** (1): BP_VoxelBuilder
- **DrainSim/interactibles** (1): BP_MudClump
- **EasyBiomes** (2): BP_DistantBiome, BP_DistantBiome_SmoothHills
- **EasyFog** (1): BP_EasyFog
- **FluidFlux** (27): BP_BreakableDam, BP_FluxBoat, BP_FluxBuoyancyActor, BP_FluxCoastlineDomain (+1× BP_FluxSurfaceoastline), BP_FluxCrate, BP_FluxHeightMap, BP_FluxInteractionCapture, BP_FluxModifierContainerActor, BP_FluxModifierSourceActor, BP_FluxModifierWaveActor, BP_FluxNiagaraActor, BP_FluxOceanWave, BP_FluxRotatorActor, BP_FluxSurfaceCutMask, BP_FluxSurface_Coastline, BP_FluxSurface_Ocean, BP_FluxSurface_River, BP_FluxSurface_River_Townsquare, BP_FluxSurface_Water, BP_FluxTextureGenerator, BP_FluxWaveProfileGenerator, BP_FluxWorldBrush, BP_FluxWorldPainter, BP_Helicopter, BP_InteractiveBox, BP_ModifierExample, BP_Sky
- **HeistPack** (5): BP_Case, BP_DS_Safe, BP_Safe01, BP_Safe02, BP_Safe03
- **MWCommon** (1): BP_MW_Wind
- **MapBorderCollection** (3): BP_Blocking_Border, BP_Mesh_Border, BP_Spline_Border
- **MultiplayerLevelEditor** (15): BP_BaseItem, BP_Bump, BP_Cube, BP_DirectionalLight, BP_Floor, BP_LeftArm, BP_OneCubeTwoColor, BP_PointLight, BP_RectLight, BP_RightArm, BP_Spotlight, BP_Stairs, BP_TwoCubeOneColor, BP_TwoCubeTwoColor, BP_Wall
- **NiceInteractionSystem** (4): BP_FoliageToInteractableActor, BP_InteractionOutliner, BP_InteractionSystemPC, BP_LockableDoor
- **Old_MetaHumans** (2): BP_OskarHome, BP_OskarWork
- **Paks** (1): BP_Empty
- **ParkingGarage** (7): BP_Barrier, BP_Fan, BP_Lamp, BP_LampStreet_A, BP_LampStreet_B, BP_Monitor, BP_SecurityCam
- **PhysicsCollisionSound** (2): BP_PhysicalMaterials, BP_VolumesProxy
- **ResidentialHouses** (4): BP_CableSpline, BP_PathSpline, BP_SimpleDoor, BP_TableFan
- **SewerPumpRoom** (3): BP_Ceiling_Light_Fitting, BP_FluorescentLight_01, BP_FluorescentLight_02
- **Subway_Station** (2): BP_RevolvingDoor, BP_Train_SM
- **WoodenBridgesOptimized** (5): BP_Bridge, BP_Bridge_03_20m_debris, BP_Bridge_05_36m_debris, BP_Bridge_06_20m_damaged, BP_Bridge_08_12m_debris

## Dropped by the game
- `ConstructionSite/Effects/Footprints_01/Blueprints/BP_DecalMud_01_01_Left`
- `ConstructionSite/Effects/Footprints_01/Blueprints/BP_DecalMud_01_02_Right`
- `ConstructionSite/Effects/Footprints_01/Blueprints/BP_DecalWater_01_01`
- `ConstructionSite/Effects/Footprints_01/Blueprints/BP_DecalWater_01_02_small`
- `ConstructionSite/Vehicle/Bulldozer_01/Blueprints/BP_VehicleExhaust_01_01`
- `DrainSim/MagnetFishing/Blueprints/BP_TimeOfDayLimit`
- `DrainSim/ObjectiveSystem/NewSystem/BP_Objective`
- `DrainSim/Seasons/Halloween/BP_Season_BasicMesh_Halloween2`
- `DrainSim/functions/BP_Functions`
- `FluidFlux/Editor/Blueprints/BP_FluxMeshGenerator`
- `FluidFlux/Surface/Blueprints/BP_FluxMeshGenerator`
- `FluidFlux/Surface/Blueprints/BP_FluxSurface`
- `NiceInteractionSystem/Blueprints/General/BP_InteractionFunctions`
- `PhysicsCollisionSound/Blueprints/BP_CustomBoneSound`
- `PhysicsCollisionSound/Blueprints/BP_OverrideVolumesProxy`
- `PhysicsCollisionSound/Blueprints/BP_PhysicsCollisionSound`
- `PhysicsCollisionSound/Blueprints/BP_SurfaceSounds`
- `PhysicsCollisionSound/Blueprints/BP_SurfaceSoundsPhysMat`
