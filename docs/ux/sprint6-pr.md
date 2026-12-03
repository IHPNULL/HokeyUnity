# Sprint 6: fairer Fácil, claw pause, steady camera at the boards, Daltonismo everywhere

`release/sprint6` → `refactor/structure` (c3896f5). Draft: not pushed, version not bumped (still 1.5.0
in `ProjectSettings`; CHANGELOG keeps v1.6.0 as unreleased).

## What changed

Three tracks, each merged with `--no-ff` (one merge commit each). Full notes per track:
`docs/ux/2026-12-03-sprint-6.md`.

### A. AI and match rules (`fix/ai-sprint6` @ 42a4f63, merge 71518c2)
- **Fácil own-net guard** (`AIRobotInput.ownNetGuard`, Fácil only). If a touch would send the puck
  toward Fácil's own net, the robot goes round the puck on the net side, eases off or brakes. It also
  slows down when it reaches its setup spot behind a still puck, and holds a claw or kicker shot while
  a robot is in the lane.
- **DISCO PRESO paused while a player holds the puck in the claw** (`RobotTools.InClaw`), for up to
  8 s at one spot (`MatchManager.HeldPuckPause`). After that the 5 s stuck timer runs, so a held puck
  faces off after 13 s at most. AI robots get no pause. Host-only logic.
- Tests: `AIFairnessTest.EasyGoesAroundThePuckWithoutKnockingItAtItsOwnNet`,
  `GoalMomentTest.PlayerHoldingThePuckInTheClawIsNotStuck`, `GoalMomentTest.AIHoldingThePuckInTheClawGetsNoPause`.

### B. Camera (`fix/camera-sprint6` @ 945397e, merge 80e3f46)
- **Pinned-camera zoom hysteresis** in `RobotCameraRig`. The zoom keeps the deepest pull-in and lets
  go only after the arm has been farther out for 0.6 s, then eases back with a capped rate. FOV
  changes at most 25°/s (1P) and 10°/s (2P), down from 176°/s and 70°/s. The spring arm still pulls
  in at once, so there is no clipping.
- Test: `CameraPumpTest.PinnedCameraDoesNotPumpAlongTheBoards(One|Two)` (≤ 2 reversals per 3 s,
  FOV ≤ 30°/s, pitch ≤ 60°/s).

### C. Colour and accessibility (`fix/colour-sprint6` @ 4ff6bd6, merge 8926dcc)
- `TeamPalette.Shirt()` / `Line()`. Daltonismo red team is now brand **Laranja Trator `#F28C1A`**
  (was the off-brand `#FF9F1C`).
- Crowd shirts (`CrowdSpawner`, runtime copies of the fan materials), the goals' light strip
  (`ArenaDressing`) and the red Gelo ice lines (`ArenaThemeImpl`, burnt orange `#CC5400` in
  Daltonismo) follow the palette, live.
- Test: `TeamColoursTest.CrowdAndRinkMarkingsFollowDaltonismo`; `Sprint6ReviewShots` (only with
  `S6_SHOT_DIR`); `tools/cvd.py`, `tools/cvd_review.py`; review sheets in `docs/ux/screens/sprint6/`.

### Integration
- Conflict: `docs/ux/2026-12-03-sprint-6.md` was added by all three branches. Combined into one
  doc: a short intro, then tracks A, B, C in order, each section unchanged.
- `CHANGELOG.md` v1.6.0 merged without conflict (A and C edit different lines; nothing to dedupe).
  The camera branch had no changelog line, so one was added under Cameras (commit 2de529d).
- No code conflicts. The branches touch different files (A: AIRobotInput, MatchManager, RobotTools;
  B: RobotCameraRig; C: TeamPalette, CrowdSpawner, ArenaDressing, ArenaThemeImpl, a RobotLoadout comment).

## Test results

**Full PlayMode suite on `release/sprint6`: 197 / 197 pass** (19 min, batch mode via the Unity binary).
Easy farCorner in that run: Clássica 4.4 s, Gelo 21.9 s, Fábrica 12.9 s; 3x3 goal at 50.4 s.

**5 solo reruns** (one editor launch per rerun, each running only the 6 tests below):

| Test (limit) | full | 1 | 2 | 3 | 4 | 5 | Result |
|---|---|---|---|---|---|---|---|
| Easy farCorner Clássica (90 s) | 4.4 | **FAIL** 90.0, 1 own goal | 39.6 | 28.2 | 16.2 | 64.0 (1 own goal) | 4/5 reruns pass |
| Easy farCorner Gelo (120 s) | 21.9 | 18.4 | 72.0 | 32.9 | 21.3 | 27.4 | 5/5 |
| Easy farCorner Fábrica (90 s) | 12.9 | 38.2 | 38.9 | **FAIL** 90.0, no goal | 62.1 (1 own goal) | 28.3 | 4/5 reruns pass |
| `ThreeVsThreeBigRinkSwitchAndPlay` (120 s) | 50.4 | 9.4 | 12.7 | **FAIL** 120.0, no goal (2 stuck face-offs) | 28.7 | 3.3 | 4/5 reruns pass |
| `CameraPumpTest` One | pass | pass | pass | pass | pass | pass | 5/5 |
| `CameraPumpTest` Two | pass | pass | pass | pass | pass | pass | 5/5 |

Times are seconds until the AI scored. The test allows one own goal (the idle test player can't
defend).

**3 failures in 30 rerun results; all of them AI match tests, none in the camera tests.** To check this isn't
an integration mistake, the same tests (no CameraPumpTest there) were rerun 5 times on
`fix/ai-sprint6` alone (42a4f63):

| Test (limit) | 1 | 2 | 3 | 4 | 5 | Result |
|---|---|---|---|---|---|---|
| Easy farCorner Clássica (90 s) | **FAIL** 48.0, 2 own goals | **FAIL** 90.0, 3 own goals | 48.8 (1 own goal) | 48.8 (1 own goal) | 64.6 (1 own goal) | 3/5 |
| Easy farCorner Gelo (120 s) | 24.0 | 43.9 (1 own goal) | **FAIL** 82.0, 2 own goals | 24.0 | 6.6 | 4/5 |
| Easy farCorner Fábrica (90 s) | **FAIL** 90.0, no goal | 41.3 | 31.1 | 64.8 | 42.2 | 4/5 |
| `ThreeVsThreeBigRinkSwitchAndPlay` (120 s) | 51.1 | 26.7 | 97.9 | 82.3 | 38.4 | 5/5 |

That is 4 failures in 20, so the flakiness comes from the AI branch itself, not from the merge. The
merged branch did no worse (3 in 30). The track A note reported 5/5 for Gelo and "0 to 2 of 18" across
rinks; Clássica is clearly weaker than that. Fácil still scores own goals there (up to 3 in one run),
and the guard doesn't stop them all. 3x3 can still go the full 120 s without a goal.

## Mac Release build

`BuildMac.Release` → `Builds/HockeyUnity.app` (121 MB, `CFBundleShortVersionString` 1.5.0), built
from `release/sprint6`. Verified outside the editor, with the screen locked (so no screenshots: 
`screencapture` returned the lock screen). Settings were changed in the standalone PlayerPrefs plist
(`com.DefaultCompany.HOCKEY`, via `defaults write`), not through OPÇÕES. Window size was read from
the CoreGraphics window list (calibrated: a saved 1920x1080 px window reads 960x568 pt), the player
log's Metal surface size, and the screen mode Unity saves on quit.

| Launch | Saved `opt.fullscreen` | Start state | Result |
|---|---|---|---|
| 1 | none (default on) | windowed 960x540 | full screen: Unity mode 1, surface 3420x2148 (native, below the notch) |
| 2 | 0 (Desligada) | full screen | windowed (mode 3), but the window is 1710x1075 pt, as big as the screen |
| 3 | 0 | windowed 3420x2094 | stays windowed at the same size (by design, a saved window is kept) |
| 4 | 0 | windowed 1920x1080 | windowed 960x568 pt |
| 5 | 1 (Ligada) | windowed 1920x1080 | full screen: mode 1, surface 3420x2148 |

The saved match setup (`setup.format`, `arena`, `difficulty`, `blue`) was still in prefs, unchanged,
after 4 relaunches and quits. The app was not driven through the menu (no accessibility access), so the
menu showing the loaded setup was not seen. `TeamColoursTest.MatchSetupIsRememberedBetweenLaunches`
and `FullscreenRowIsSavedAndAppliedAtLaunch` cover it in PlayMode. The original prefs were restored
afterwards.

## Needs a human

1. **Fácil feel.** Does going round the puck, or waiting, look smart or timid? Do players miss its
   point-blank shots?
2. **8 s claw pause.** Playtest in 2 players and online. Is 13 s too long to camp with the puck?
3. **Camera hold "stickiness".** After a bounce off the boards the wide view holds about 0.6 s, then
   eases back over about 1 s. Does it feel sticky?
4. **2P FOV 50 vs 55.** `docs/ux/screens/sprint6/s6_2p_fov50_vs_55.png`. `SplitFov` stays at 55.
5. **Crowd too dark.** Fans render at about 10 % brightness in the darkened stands, so team
   shirts stay under ΔE 20 in every arena, even in Daltonismo (12.9 to 18.0). Art call: more light on
   the stands, or flat shirts, or accept it as decoration.
6. **Grey trims sign-off.** `docs/ux/screens/sprint6/sheet_robots_std.jpg` / `sheet_robots_cb.jpg`.
   Canhão (both teams) and red Ímã lose most of their own colour; in Daltonismo red Trator's trim is
   the team colour.
7. **Laranja Trator second role.** Brand director to note in `Brand/brand-guide.md` §3 that Laranja
   Trator is also the red team in Daltonismo (the guide is untracked, so it was not edited).
8. **Board neon yellow in Daltonismo.** Open from the colour track: decide whether the board's neon
   yellow stays as it is next to the new orange team.
9. **Full screen off after full screen (new finding).** Launch 2 above: switching from full screen to
   windowed at launch gave a screen-sized window, not the 3/4 window `Settings.ApplyScreen` asks for.
   This was seen with the screen locked, so check it on an unlocked Mac. `Settings.cs` is unchanged
   in sprint 6, so this is from sprint 5 if it is real.
10. **AI match test flakiness (AI track follow-up).** See the two rerun tables. Easy farCorner failed
    6 times in 33 runs overall (merged and baseline), from own goals or no goal within 90 s, mostly on Clássica and Fábrica. 3x3 once went 120 s
    without a goal. This needs a decision: more Fácil work, or wider test limits.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
