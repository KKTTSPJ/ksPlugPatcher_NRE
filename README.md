# ksPlugPatcher_NRE

English / [日本語](README_ja.md)

A BepInEx plugin for Koikatsu Sunshine that works around bugs in **ksPlug / ksPlugVR** (by Katarsys) and in related game code, mainly `NullReferenceException`s.
It does not change ksPlug's files; it patches the running code with Harmony.

Related: [ksPlug_BP_GuestBridge](https://github.com/KKTTSPJ/ksPlug_BP_GuestBridge) applies KKS_BetterPenetration to the couples invited with ksPlug / ksPlugVR (a separate plugin; use it together with this one if you use BP).

**For the ksPlug author:** [docs/KSPLUG_ISSUES.md](docs/KSPLUG_ISSUES.md) lists every issue with the exception stack, the cause, and a suggested fix inside ksPlug.
The patch and the document are MIT-licensed, so any part of them can be taken into ksPlug.

- Games: `KoikatsuSunshine` / `KoikatsuSunshine_VR` (not CharaStudio)
- ksPlug versions: 1.6.7 to 1.7.6 (normal and VR; for 1.7.4 to 1.7.6 the patched methods were checked to be unchanged from 1.7.3; 1.7.5 and 1.7.6 have not been run in the game)
- Tested in game: ksPlug 1.7.0 (normal, with measurements), ksPlug 1.7.3 (normal: H, outfit changes, invite menu, character shadows), ksPlugVR 1.7.3 (H, invite list, title menu, outfit changes, character and coordinate menus, character shadows).
- The workarounds added in 0.14.0 to 0.17.1 (controller reuse, guest footing, floor colliders, male guest voices) were tested in game with ksPlug 1.7.3 in normal mode, not in VR.
- 0.17.3 to 0.17.5 (BetterPenetration bones, the male-guest mute without the warning, the JOIN limit) were checked in game by a user with ksPlug 1.7.x in normal mode (BP works with `DisableGuestDynamicBones` on, no extra log lines, the third JOIN no longer overlaps); not in VR.
- Version: 0.17.5

## What it fixes

| Problem | Workaround |
|---|---|
| Orgasm repeats in H while the gauge is empty (game `ParentObjectCtrl` touches destroyed H items) | Skip destroyed items (game patch) |
| NRE every frame in H from ksPlug `ColDefsManager`, `BellyCtrl`, `CtrlBones` (references to a rebuilt body); belly inflation and bone offsets stop | Remove destroyed entries / find the bones again |
| Several GB of memory per free H (ksPlug's invite menu loads every card fully) | Keep a light card in the list and load the full card when inviting |
| Frame rate drops with many invited girls (DynamicBone) | Stop invited girls' DynamicBones and cap updates to 1 per frame |
| After a ksPlug swap, faces do not match the lines (face list not reloaded) | Reload the face list together with the voice list |
| NRE on facial expressions for characters without a face material | Skip only the material call |
| After "Return to title" from the config screen during H, invited girls stay in the story and the next H, and the next H cannot be ended (ksPlug keeps its H state) | Reset ksPlug's H state when the title is loaded (normal mode) |
| In service positions, the finish buttons, the end button and the position menu stop responding (game bug: `voiceWait` is left on) | Clear the stale `voiceWait` (game patch, normal mode) |
| Frame rate drops with many girls: DynamicBone collision checks recompute every collider for every particle (game) | Compute the colliders once per DynamicBone and reuse them; the results are the same as before (game patch) |
| Invite menu face images are kept at the full card size with a CPU copy (471 cards: about 486 MB GPU + 486 MB CPU) | Make them at the display size and drop the CPU copy |
| ksPlugVR: on the title screen, menus cannot be clicked where they overlap the title UI (the game's VRTK overwrites the ray) | Give the ksPlugVR menus the original ray (VR) |
| In H, old outfit textures stay in memory after each outfit change until H ends, and the VRAM can fill up (KKS game bug) | Optional: free them once together with the next outfit change (the game stops for about 0.5 to 1.6 s) |
| Normal ksPlug: two scene-wide searches every frame in H (H items, guests in a kiss) | Remember the objects and check only those; compare with the original search every 300 frames |
| Normal ksPlug: the invite menu makes a new GUI style for every card in every GUI event | Make the style once and reuse it |
| ksPlugVR: every H start reads every coordinate card fully for the coordinate menu, and old thumbnails are not freed | Reuse unchanged cards and read only new or changed ones (VR) |
| ksPlugVR: after a costume change with the character menu open, NRE every frame and the menu cannot be closed until H ends | Take the rebuilt bone again (VR) |
| Shadows of many characters cost GPU time in H | Turn off the shadow casting of invited girls during H (default; `All` = everyone, `Keep` = off) |
| Memory grows by about 600 MB per minute when H is left running (ksPlug's invited girls change their own motion and the game reloads a new copy of the motion controller each time) | Remember the controllers that were loaded and reuse them during H |
| Invited girls float up every time a position is chosen, up to above the ceiling, when KKS_ClothCycler is installed (ClothCycler's body colliders become the footing) | Add the name `ClothCyclerCollision` to the names ksPlug does not use as footing |
| Invited girls sink into the floor on maps whose floor mesh has no collider | Add a child with a MeshCollider of the same shape to the floor meshes that match the keywords (default: the station platform of Project DIVA H-Map Collection and the floor inside the bus) |
| Men invited with ksPlug speak with female voices | Mute the voices of invited men and stop their mouth movement (setting `[GuestBoyVoice] MuteGuestBoyVoices`). Since 0.17.4 this does not call `SetLipSync(null)`, so plugins that hook `SetLipSync` (KKS_KeyboardShortcuts 0.1.08) no longer log a warning |
| With `DisableGuestDynamicBones` on, KKS_BetterPenetration does nothing on invited girls (it needs the DynamicBones of the crotch `cf_J_Vagina`, belly `cf_J_Belly` and anus `cf_j_ana`) | Keep those three bones running (setting `[DynamicBonePerf] KeepBetterPenetrationBones`, default on) |
| More than two guests can JOIN the main H and the third one stands on the second one (ksPlug only checks the second slot) | Allow two JOINs at most (setting `[MainJoin] LimitMainJoin`, default on) |

With ksPlug 1.7.0 (normal mode): no more orgasm loop and 0 ksPlug exceptions (thousands per H before); invite menu Mono +7.6 GB → +77 to 117 MB; 7 girls 137 ms → 25 ms per frame.
With ksPlug 1.7.3 / ksPlugVR 1.7.3: 6 girls, DynamicBone about 24 → 10 ms per frame (no difference in about 2.26 million compared results); invite menu faces GPU 486 → 212 MB and the 486 MB CPU copy freed; repeated outfit changes in H no longer build up.
New in 0.11.0 to 0.13.0 (ksPlug / ksPlugVR 1.7.3): normal mode, 5 girls: `HCtrl.Update` 2.24 → 0.06 ms per frame (about +7% frame rate); invite menu open: 5.47 → 2.59 ms per frame.
VR coordinate menu with 134 cards: 1,565 ms at every H start → 541 ms the first time, 5 ms after that. VR character menu: 5,087 NREs → 0.
Character shadows (`Invited`): GPU about −4.3 ms per frame in normal mode (7 girls) and VR (6 girls); VR 28 → 31 fps. In normal mode the frame rate did not change because the CPU was the limit.
Added in 0.14.0 to 0.17.1 (ksPlug 1.7.3, normal mode): the memory growth of about 600 MB per minute is gone (275 controller requests, 4 actual loads); invited girls no longer float up with ClothCycler; they no longer sink into the platform (PDHM076) and the bus floor (MHM_REAL_001); male guests are silent.

## Install

1. Install ksPlug (optional: without ksPlug only the game-side fixes are active) and BepInEx 5.
2. Copy `ksPlugPatcher_NRE.dll` from the [Releases](../../releases) ZIP to `BepInEx\plugins\ksPlugPatcher_NRE\`.

Settings are in `BepInEx\config\kkttspj.kks.ksplugpatcher.nre.cfg` (each workaround can be turned off). See [README_ja.md](README_ja.md) §3 for the full list.
The settings file of 0.5.x (`com.your.kks.ksplugpatcher.nre.cfg`) is copied to the new name on the first start of 0.6.0.
The diagnostic logs (`HStallDiag`, `LogRaycastHits`, `EnableCharaLoadGCClearDiagnostics`) are off by default.
If the short stop of the outfit-change cleanup bothers you, set `[HOutfitCleanup] EnableHOutfitCleanup` to false (the textures are then freed when H ends).
To let a third guest JOIN anyway, set `[MainJoin] LimitMainJoin` to false; to stop the BetterPenetration bones with the other guest bones, set `[DynamicBonePerf] KeepBetterPenetrationBones` to false. To keep the invited men's voices, set `[GuestBoyVoice] MuteGuestBoyVoices` to false. To add floor meshes, edit `[MapFloorColliders] FloorMeshKeywords`; to change the footing filter, edit `[GuestFootingFilter] ExtraColliderFilters`; to turn off the controller reuse, set `[AnimatorControllerCache] EnableInH` to false.
To keep the shadows of invited girls, set `[CharacterShadows] CharacterShadowsVR` / `CharacterShadowsDesktop` to `Keep`.

## Build

Place this folder directly under the game folder and run `build_and_deploy.ps1` (needs the .NET SDK).
The project references `..\..\BepInEx\core\` and `..\..\KoikatsuSunshine_Data\Managed\`. It does not reference ksPlug; ksPlug types are found by reflection.
The DLL is copied to `..\Deploy\ksPlugPatcher_NRE\`.

## License

MIT ([LICENSE](LICENSE)). No warranty.
ksPlug is a separate work by its author and is not included here. Game files, BepInEx and other plugins are not included either.
