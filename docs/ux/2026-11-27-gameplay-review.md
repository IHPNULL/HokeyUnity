# PUCKBOTS: in-match gameplay feel and readability review

Date: 2026-11-27. Branch `refactor/structure`. Reviewer: game UX research.

There is no player feedback yet, so this is an expert review that stands in for the first round.
It comes from reading the code and data only. The game was not run. Each finding cites the code
and has a confidence level. "High" means the code alone shows what the player gets. "Medium" means
the code shows the cause but how much players feel it needs a playtest.

Scope: controls and turning, tools and their feedback, AI per difficulty, a stuck puck, the goal
moment, match pacing, switching robots, split screen, and how well teams read for colour-blind
players.

Key numbers used below (from the code):
- Turn rate: `mostradado.rotaao = 6` degrees per 50 Hz step = 300 deg/s at size 1 (`mostradado.cs:8`, `moverp1.cs:58,70`).
- Top speed: `mostradado.speed = 1400` units/s × robot speed (`mostradado.cs:9`, `moverp1.cs:59`). The big rink is about 3200 × 1480 units (`Rink.cs:10,18-21`).
- Keyboard axes are digital: gravity 100, sensitivity 1000 (`ProjectSettings/InputManager.asset`), so a key gives full input at once.
- Chase camera: a fixed child of each robot, 3.3 behind and 1.4 up in chassis units (330 × 140 world units at size 1), FOV 40 (`Assets/Prefab/qfull v3 Variant.prefab`, Camera (1)). No script moves the camera. `MatchManager.SetCameras` only switches cameras on and off (`MatchManager.cs:474-490`).

---

## Findings

### G1. The biggest goals get the least celebration, and the sudden death banner never shows
- **Severity:** major
- **Confidence:** high
- **What the player sees:** a normal goal gets a horn, a 2 s banner and a 2.2 s pause. But the goal
  that wins a period skips the pause: the "GOL DO AZUL!" banner is replaced in the same frame by
  "AZUL VENCE O 1º PERÍODO", and the horn and the buzzer play on top of each other. The goal that
  wins the match goes straight to the result screen, which hides the banner, the crowd and the
  scoreboard strobe. At the end of a tied period, the "MORTE SÚBITA!" banner is cleared in the same
  frame it is shown, because `Kickoff()` moves to Countdown at once. The most exciting moments of
  the match go by almost unseen.
- **Evidence:** `MatchManager.cs:383` calls `EndPeriod` right after the goal banner (`:381`).
  `EndPeriod` sends a new banner (`:413`) or goes to `State.Result` (`:410`) with no delay. In
  `EndPeriodOnTime` the banner (`:395`) is followed by `Kickoff()` (`:396`), which moves to
  Countdown. `GameUI.cs:431` clears the banner on Countdown and on Result.
- **Fix:** in `MatchManager.CheckGoals`, always go to `GoalPause` first. Store a "pending" outcome
  (next period, result, or none) and run it when `GoalPauseTime` ends. For deciding goals, make the
  pause longer: `GoalPauseTime = 2.2f`, `DecidingGoalPauseTime = 3.5f`. Play the buzzer when the
  pause ends, not together with the horn. For sudden death, show the banner during a 1.5 s
  `PeriodBreak`-style hold before `Kickoff()`, or stop `GameUI.Refresh` from clearing a banner that
  is less than 1 s old.
- **Acceptance check:** PlayMode test: set the blue goals to `goalsPerPeriod - 1`, score, then
  assert the state is `GoalPause` for at least 3 s, the banner reads "GOL DO AZUL!" for at least
  1.5 s, and only then `PeriodBreak` or `Result`. Second test: let the clock run out at 1-1 and
  assert that `bannerText` reads "MORTE SÚBITA!" for at least 1.5 s.
- **Effort:** S

### G2. The puck vanishes from the net at once; the goal has no visual payoff
- **Severity:** major
- **Confidence:** high
- **What the player sees:** the moment the puck touches the goal trigger, it is moved to centre
  ice. The player never sees the puck sit in the net. There is no goal camera, no slow motion and no
  goal burst effect. The view stays on the scorer's chase camera, which may be facing away. The
  payoff is the horn, the banner, the crowd roar and the scoreboard strobe, and nothing happens in
  the net itself.
- **Evidence:** `puck.cs:34-36` resets the puck in the same trigger callback that counts the goal.
  `FxPool` only has Sparks, Spray and Flash (`FxPool.cs:63,79,94`); none is called on a goal. The
  roadmap still lists "Goal explosion" as to do (`docs/roadmap.md` §2 VFX).
- **Fix:** in `puck.CheckGoal`, count the goal but don't call `ResetToCenter`. Damp the puck
  instead (`rb.linearVelocity *= 0.3f`) so it rests in the net, and let `MatchManager.Kickoff`
  reset it, which it already does. Add `FxPool.GoalBurst(pos, teamColor)`, about 60 particles,
  0.6 s. Add a 0.3 s time-scale dip (`Time.timeScale = 0.35` easing back to 1) on the goal. Later:
  a goal camera that blends to a fixed view behind the scored-on net for the pause.
- **Acceptance check:** a PlayMode test scores a goal and asserts that the puck is still inside the
  goal trigger bounds 0.5 s later and back at the face-off spot after `Kickoff`. Burst particle
  count > 0 one frame after the goal.
- **Effort:** M

### G3. No HUD for the tool: cooldown, ready state and "holding the puck" are invisible
- **Severity:** major
- **Confidence:** high
- **What the player sees:** the HUD shows only the score, the clock, the period and its dots. A
  player can't tell if the Turbo (3 s cooldown) or the Chutador (1 s) is ready. With the Garra, the
  claw grabs the puck by itself, with no sound or light, so the player only learns they hold it by
  watching the puck stick. On the Turbo, the flames show at the back during the boost, but nothing
  shows the cooldown.
- **Evidence:** `GameUI.BuildHud` (`GameUI.cs:285-322`) has no tool widget, even though
  `RobotTools.Cooldown` and `Holding` exist (`RobotTools.cs:10-11`). Cooldowns are at
  `RobotTools.cs:22`. `Cradle()` sets `Holding` with no feedback (`RobotTools.cs:111`).
- **Fix:** add a tool chip per human player to `GameUI`, in the bottom corner of that player's
  viewport: the tool name and icon, plus a radial fill from `1 - Cooldown / cooldownTotal`. Flash it
  white for 0.15 s when it is ready again. For the Garra, light the chip and the jaw plates
  (`RobotParts.Fingers` glow ×2) while `Holding`, and play a short "clunk" (a low clink, pitch 0.7)
  when the claw grabs the puck. Expose the cooldown total from `RobotTools` (`CooldownTotal`).
- **Acceptance check:** PlayMode test: trigger the Turbo and assert the chip's fill is about 0 at
  once and 1 after 3 s. For the Garra, push the puck into the pocket while driving and assert the
  chip's "holding" state and that the grab sound played once.
- **Effort:** M

### G4. Trator (Pá) and Ímã (Ímãs) show a tool, but the tool key does nothing
- **Severity:** major
- **Confidence:** high
- **What the player sees:** the robot select screen lists "Pá" and "Ímãs" as the tool, the same way
  it lists "Turbo" and "Chutador". The README says the tool key does "kick, boost, release claw". A
  player who picks Trator or Ímã presses Space and gets nothing: no sound, no animation, no
  message. They will think the game is broken or that they pressed the wrong key.
- **Evidence:** `RobotTools.Trigger` handles only Booster, Kicker and Claw (`RobotTools.cs:63-75`).
  Plow and Magnets are passive stat changes (`RobotLoadout.cs:40-42`). The stats line adds the
  tool name (`RobotSpec.cs:80-81`). The AI has no case for them either (`AIRobotInput.cs:305-310`).
  Two of the five robots are affected, and the default teams include both (`GameConfig.cs:21-22`).
- **Fix (quick, S):** mark passive tools in the UI. Add `Tools.IsPassive(t)` (Plow, Magnets) and
  show "Pá (passiva)" / "Ímãs (passivo)" in `RobotCatalog.Stats` and on the robot card, plus one
  line on what it does ("aguenta empurrões", "não derrapa"). When the tool key is pressed on a
  passive robot, play a dull click so the press is at least acknowledged.
- **Fix (better, M):** give both an active move. Trator "Âncora": for 1.0 s the mass ×3 and the
  robot can't be stunned, cooldown 4 s. Ímã "Puxão": for 0.6 s, pull a puck within 260 units toward
  the pocket (force about 1500 units/s²), cooldown 4 s. Then add AI cases for them.
- **Acceptance check:** with the quick fix, a UI test asserts the Trator card text contains
  "passiva". With the better fix, a RobotsTest case for each tool, like the existing kicker and
  booster tests, asserts `Uses` goes up and the effect happens.
- **Effort:** S (label) / M (active tools)

### G5. The camera is welded to the robot: turns and hits whip the whole view
- **Severity:** major
- **Confidence:** medium (the code is clear; how much it bothers players needs a playtest)
- **What the player sees:** the camera has no lag or smoothing. A held turn key spins the whole
  screen at 300 deg/s, starting at full speed at once (digital keys). A hard robot-on-robot hit adds
  impact spin of up to 6 degrees per step, fading by 15 % per step, which adds up to about 40
  degrees in about 0.3 s, and the camera follows all of it. This is hard to read at speed (the puck
  leaves the frame), and it can make some players motion sick, worst in split screen. Switching
  robots (G6) is a hard cut. Robot size also scales the camera, so Faísca's view is 15 % closer and
  Trator's 25 % farther.
- **Evidence:** the camera is a child of the robot root in `Assets/Prefab/qfull v3 Variant.prefab`
  (Camera (1), local position (0, 3.3, 1.4)). Rotation comes through `b.MoveRotation` with the turn
  and the impact spin (`moverp1.cs:68-70`). The spin clamp and decay are at `moverp1.cs:68,97`. No
  camera follow script exists (searched `Assets/scripts`).
- **Fix:** unparent the camera at match start and add `ChaseCamera.cs` in `Assets/scripts/Game`:
  follow the robot's position with a damped spring (position half-life about 0.08 s). Follow yaw with
  a lag (half-life about 0.12 s). Ignore the impact spin: follow the yaw from the drive heading, or
  low-pass it harder. Look a little ahead of the robot toward the puck (about 20 % weight). Use a
  fixed distance for every robot size. On a robot switch, blend to the new robot over 0.25 s. Add a
  "camera shake" setting in options (the roadmap already plans a shake toggle).
- **Acceptance check:** PlayMode test: give a robot a 6 deg/step spin and assert the camera's yaw
  change in the first 0.1 s is under 50 % of the robot's. On a robot switch, the camera position
  moves continuously (no jump bigger than 15 % of the distance in one frame). Playtest: ask 5
  players "did the camera make you feel uneasy?" in split screen.
- **Effort:** M

### G6. 2x2 / 3x3: nothing marks which robot you drive, and teammates look the same
- **Severity:** major
- **Confidence:** high for the missing markers, medium for how lost players feel
- **What the player sees:** Tab or Shift hands you "the teammate nearest the puck", with no choice
  and no message, and the camera cuts at once. No ring, arrow or "P1" tag marks your robot. Robots
  have no numbers: `RobotLoadout.Detail` takes a `slot` argument but never uses it. So two teammates
  of the same type look exactly the same. In split screen, both players also have to work out which
  of the three blue or red robots is theirs after each switch.
- **Evidence:** `MatchManager.SwitchRobot` (`MatchManager.cs:244-258`), keys at `:319-320`.
  `RobotLoadout.cs:208` takes `slot`, and `:226` calls `RobotParts.Chassis(root, spec, p, fx)`
  without it. `docs/architecture.md` says the loadout sets a "number", but the code doesn't.
- **Fix:** (1) add a team-coloured ground ring under the human-driven robot (a flat disc 1.4× the
  robot's width, emissive, with a soft pulse), plus a small "P1" / "P2" tag above it.
  `MatchManager.Control` sets it. (2) Paint slot numbers 1-3 on the deck with the existing
  `PixelFont`. (3) On a switch, pulse the new ring for 0.5 s and use the 0.25 s camera blend
  from G5.
- **Acceptance check:** PlayMode test: in 3x3, after `SwitchRobot(Team.Blue)`, exactly one blue
  robot has an active "Player Ring" and it is `TeamRobots(Blue)[HumanIndex(Blue)]`. Each robot's
  loadout has a "Number" part that matches its slot.
- **Effort:** S-M

### G7. The difficulty setting also sets your own AI teammates
- **Severity:** major
- **Confidence:** high
- **What the player sees:** in 2x2 or 3x3 on Fácil, your AI teammates are also at 55 % speed with a
  0.4 s reaction time, so they are no help. On Difícil they are sharp. Difficulty should change the
  opponent, not your team. A new player who picks Fácil gets weak help, and the experience is worse
  than it needs to be.
- **Evidence:** `MatchManager.cs:186-192` calls `a.SetDifficulty(GameConfig.difficulty)` for every
  robot on both teams. The values are at `AIRobotInput.cs:89-94`.
- **Fix:** in `StartMatch`, set the human's team AI (blue in 1 Player) to Medium, or to
  `max(Medium, difficulty)`. Only the opponent team uses `GameConfig.difficulty`. In 2 Player mode,
  use Medium for both teams' AI teammates.
- **Acceptance check:** PlayMode test: 1 Player, 3x3, Easy. Assert the blue AI's `speedFraction`
  is 0.78 and the red AI's is 0.55.
- **Effort:** S

### G8. On Fácil the AI attacks slowly but still defends like a fast goalie
- **Severity:** minor
- **Confidence:** medium (needs a simulated or real playtest to measure)
- **What the player sees:** an Easy AI drives at 55 % speed and sees the puck 0.4 s late. But its
  "keeper" and "dodge" reflexes read the real puck position with no delay. When it races back to
  defend, it speeds up to 90 % (`Mathf.Max(speedFraction, 0.9f)`), which is 64 % faster than its
  normal speed. A beginner who dribbles the puck in slowly gets blocked by an AI that seemed slow a
  moment before. That feels unfair and teaches "you can't carry the puck in".
- **Evidence:** the keeper reflex uses `PuckPos` and `puckBody.linearVelocity`, not the delayed
  `seen` queue (`AIRobotInput.cs:246-258`). The own-goal dodge reflex does the same (`:226-241`).
  The sprint is at `:172,313`.
- **Fix:** add `reflexChance` and `sprintFraction` to `SetDifficulty`. Easy: keeper/dodge fire only
  when `Random.value < 0.5` per new chance (or after a 0.25 s delay), and sprint at 0.7. Medium:
  0.8 chance, sprint 0.9. Hard: as now.
- **Acceptance check:** an EditMode or PlayMode sim: a scripted Hard-level blue AI against an Easy
  red AI for 10 periods of 2 min. Blue should score at least 2× as often as against Medium. Log the
  keeper triggers per minute for each difficulty and check that Easy is lower.
- **Effort:** S

### G9. The brightest lights on a robot are its robot colour, not its team colour
- **Severity:** major
- **Confidence:** medium (needs a colour-blind simulation pass on screenshots)
- **What the player sees:** each robot has emissive "glow" parts (pocket bumper, blade, nozzles)
  in its own accent colour: white, yellow, orange, magenta or green. These glow at 2× and are the
  brightest parts of the robot. The team shows in the darker body paint and the LED strips. Worst
  case: the Ímã's magnet pads are always blue and pulse up to 1.5× brightness, even on the red team,
  and the default red team includes Ímã. So a red robot flashes blue. For deuteranopia and
  protanopia, Trator's orange accent on a blue robot reads close to the red team's colour. Red team
  paint `(0.78, 0.06, 0.08)` also turns very dark under protanopia. Red against blue is the safest
  hue pair, but brightness is the only extra cue here, and the accents weaken it.
- **Evidence:** `RobotLoadout.cs:125-142` (`glow = acc * 2.0`, `magnet` is a fixed blue).
  `RobotFx.cs:110-121` pulses the magnets. Accents are in `Assets/Resources/Robots/*.asset`. The
  default red team is at `GameConfig.cs:22`.
- **Fix:** (1) make every emissive part team-coloured. Keep the robot accent only as non-emissive
  trim (`accent` material, emission ≤ 0.25). (2) Tint the Ímã magnets with the team LED colour.
  (3) Add a second team cue that isn't colour: blue gets a white chevron on the deck pointing
  forward, red gets two white bars (or a stripe pattern). (4) Add a colour-blind palette option:
  blue `#4D94FF` vs orange `#FF9F1C` in place of red.
- **Acceptance check:** take screenshots of the red Ímã and the blue Trator in all three arenas. Run
  them through a deuteranopia/protanopia/tritanopia filter (for example Coblis or Unity's
  colour-blind post filter) and confirm that 5 testers name the team correctly in under 1 s, for
  all 10 robot/team pairs.
- **Effort:** S (team-coloured glow) / M (patterns and the palette option)

### G10. The HUD and the arena scoreboard show the teams on opposite sides
- **Severity:** minor
- **Confidence:** high
- **What the player sees:** the on-screen HUD shows red on the left and blue on the right. The
  jumbotron above the rink shows blue on the left and red on the right. A player who glances from
  one to the other can read the score the wrong way round.
- **Evidence:** HUD: `GameUI.cs:291-294` (red box at x 0-0.32, blue at 0.68-1). Jumbotron:
  `ScoreboardDisplay.cs:186` ("blue on the viewer's left") and `:202-203`.
- **Fix:** pick one order and use it everywhere. Blue left suits 1 Player, since the player is blue
  and reads left first. Swap the anchors in `GameUI.BuildHud` and the dot positions at
  `GameUI.cs:306-310`.
- **Acceptance check:** a UI test asserts that the blue box's `anchorMin.x` is below the red box's.
  Visual check: the jumbotron and the HUD match.
- **Effort:** S

### G11. Pressing reverse doesn't brake harder than letting go
- **Severity:** minor
- **Confidence:** medium (this may be on purpose; it is a feel question)
- **What the player sees:** at full speed, pressing S (reverse) slows the robot exactly as fast as
  releasing W, until it is almost stopped. On wood a robot needs about 0.45 s and about 300 units
  (3 robot lengths) to stop. On Gelo it needs about 1.1 s and about 770 units. Players expect
  "back" to be a brake, and a mushy brake makes defending feel late.
- **Evidence:** `moverp1.cs:80-81`: when the input is against the motion, `pushing` is false, so it
  uses `CoastDecel = 2.2` (`:38`), the same as no input.
- **Fix:** add `BrakeDecel = 3.5f` and use it when `drive` is against `vf`:
  `accel = (pushing ? DriveAccel… : braking ? BrakeDecel : CoastDecel) * vel * grip`. Keep coasting
  at 2.2 so a robot that gets hit still slides.
- **Acceptance check:** PlayMode test: from top speed on wood, the stop distance with reverse held
  is at least 30 % shorter than when coasting.
- **Effort:** S

### G12. A Chutador kick that misses still uses the cooldown, with no sound
- **Severity:** minor
- **Confidence:** high
- **What the player sees:** pressing kick when the puck is not quite in the pocket moves the plate
  for 0.12 s and starts the 1 s cooldown. There is no sound, so the player doesn't know a kick
  happened. Pressing again in the next second does nothing, often just as the puck arrives.
- **Evidence:** `RobotTools.cs:69-70`: `readyAt` is set before the `InPocket` check. The kick sound
  is only in `Shoot` (`:83`).
- **Fix:** on a miss, set a short cooldown (`readyAt = Time.time + 0.25f`) and play a dry "clack"
  (a short clank at low volume) so the press is heard.
- **Acceptance check:** RobotsTest: trigger with no puck, then put the puck in the pocket 0.3 s
  later and trigger again. The puck is kicked, and `Uses` is 2.
- **Effort:** S

### G13. Turning is all-or-nothing, which makes aiming shots coarse
- **Severity:** minor
- **Confidence:** medium
- **What the player sees:** keyboard input is digital and the turn rate is a flat 300 deg/s. The
  shortest tap is 1-2 physics steps, so 6-12 degrees. From 1500 units out, 6 degrees is about 160
  units sideways against a goal mouth about 540 wide. Small aim fixes overshoot, and players
  tap-wobble when lining up Chutador and Garra shots.
- **Evidence:** `moverp1.cs:58,70`. `ProjectSettings/InputManager.asset`: gravity 100,
  sensitivity 1000 on all four axes.
- **Fix:** add a turn ramp in `moverp1`: the turn input eases from 0.4 to 1.0 over the first 0.15 s
  of a hold (keep the current `rot` as the top rate). Gamepads (roadmap: new Input System) get
  analog turning with a response curve.
- **Acceptance check:** PlayMode test: a one-step turn tap rotates the robot by 3 degrees or less,
  and a held turn reaches 300 deg/s within 0.2 s.
- **Effort:** S

### G14. A puck that leaves the rink teleports to centre with no stop or message
- **Severity:** minor
- **Confidence:** high
- **What the player sees:** when a hard hit pops the puck out, it appears at centre ice while play
  goes on and the robots stay where they are. Whoever is nearest the centre gets a free puck. The
  players see the puck vanish and don't know why.
- **Evidence:** `puck.cs:49-51` calls `ResetToCenter()` mid-play.
- **Fix:** raise an event (`puck.OutOfPlay`). `MatchManager` shows the banner "DISCO FORA!" and
  calls `Kickoff()` (a full face-off with a short countdown; see G16).
- **Acceptance check:** PlayMode test: put the puck outside the bounds and assert that the state
  goes to `Countdown` and the banner text is "DISCO FORA!".
- **Effort:** S

### G15. Split screen: the scoreboard covers the top player, and nothing is per player
- **Severity:** minor
- **Confidence:** medium
- **What the player sees:** in 2 Player mode the screen is split top (red) and bottom (blue). The
  760 × 118 scoreboard sits at the top centre, inside red's view only, about 22 % of red's view
  height at 1080p. Banners and the countdown sit on the split line, across both views. Nothing in
  either view says "you are RED" or "you are BLUE" after the setup screen. Each view is a 32:9
  strip with a 40 degree vertical FOV, so there is little depth ahead.
- **Evidence:** `GameUI.cs:433-436` (board at the top), `:315-320` (banner and countdown anchors).
  The viewports are set in the scene and prefab (red y 0.5 h 0.5, blue y 0 h 0.5) and applied at
  `MatchManager.cs:487`. The only side hint is on the setup screen (`GameUI.cs:404-406`).
- **Fix:** in 2 Player mode, move the scoreboard to the split line (the centre of the screen) and
  make it smaller (height 80). Add a small team tag ("VERMELHO ▲" / "AZUL ▼") in each view's corner,
  next to the tool chip from G3. Raise the FOV to about 50 in split views. An off-screen puck arrow
  at the edge of each view would help most on the big rink.
- **Acceptance check:** a screenshot test at 1920 × 1080, 2P: the scoreboard rect doesn't overlap
  more than 5 % of either camera rect, and each view shows its own team tag.
- **Effort:** M

### G16. Pacing: 5 s of dead time per goal, a per-period score reset, and no end to sudden death
- **Severity:** minor
- **Confidence:** medium
- **What the player sees:** every goal is followed by 2.2 s of pause and then a full 3-2-1
  countdown, so about 5.2 s with no play. With 2 minute periods that is fine, but it feels slow
  after quick goals. The score resets to 0-0 each period (best of 3 periods). That is not how
  hockey fans read a score, and nothing on screen explains it apart from the period dots. Sudden
  death has no time limit, and the clock shows "∞".
- **Evidence:** `MatchManager.cs:55` (3 / 2.2 / 3.5 s), `:206` (goals reset per period),
  `:350-354` (no clock in sudden death). `GameUI.cs:486-488`.
- **Fix:** use a 2-second countdown ("2, 1, VALENDO") after a goal and keep 3 s for a new period.
  In the period break, show "AZUL 1 × 0 VERMELHO em períodos" for 3 s so the format is clear. Give
  sudden death a 90 s limit, after which the team with more shots wins, or replay the face-off. Or
  let `goalsPerPeriod` end it anyway.
- **Acceptance check:** PlayMode: the time from the goal to `Playing` again is 4.2 s or less. The
  period break banner contains "períodos". Sudden death ends by itself within 90 s.
- **Effort:** S

---

## Checked and looks fine (no finding)

- **Puck stuck in corners:** the corners are big arcs (radius about 477 units on the big rink,
  `RinkBuilder.cs:59`). The end boards stand only 57 units behind the goal line (`:12`), so there's
  no pocket behind the net. The AI has a "ram" rule for a pinned puck (`AIRobotInput.cs:142-147`).
  The puck's high depenetration speed (`puck.cs:15`) pushes it out of a robot. No stuck state is
  visible in the code. Still worth a 10-minute soak test that logs puck speed under 20 for more
  than 5 s.
- **AI own goals and stuck AI:** several guards exist: goal-side rules, the dodge reflex, a
  stop-before-the-goal-line brake (`AIRobotInput.cs:177-178,226-241,278-290`), and backing up after
  0.8 s stuck (`:293-297`).
- **Hard AI fairness:** 97 % speed, 0.06 s reaction, the same robot stats as the player
  (`AIRobotInput.cs:93`). That looks fair for an expert tier. It needs a playtest to confirm.
- **Stun feel:** a hit over 300 units/s cuts grip to 20 % for 0.15-0.45 s (`moverp1.cs:94`), with a
  metal clang, sparks over 400 units/s (`ImpactSound.cs:72`) and a body lean (`RobotFx`). The cues
  are good. The problem is the camera (G5).

---

## Top 5 by impact / effort

1. **G1** (major, S): deciding goals and sudden death lose their banner and pause. A small fix to
   the flow in `MatchManager.CheckGoals` / `EndPeriod` gives the best moments their payoff.
2. **G4** (major, S quick fix): Trator and Ímã have a "tool" that does nothing. Label them passive
   now, and give them active moves later.
3. **G7** (major, S): difficulty also weakens your own teammates. A two-line change in
   `MatchManager.StartMatch`.
4. **G3** (major, M): no tool chip, cooldown or "holding" cue. Players can't learn their robot
   without it.
5. **G6** (major, S-M): no marker for the robot you drive and no robot numbers in 2x2 / 3x3.

Next after these: G5 (the camera, M) and G9 (team-coloured glow, S), both major.

---

## Verification, 2026-11-27

Branch `ux/sprint-1`, worktree `.claude/worktrees/ux-sprint-1`, read with
`git diff refactor/structure...ux/sprint-1`. This is a code reading only: nothing was built or run,
and a developer was still fixing compile errors at the time. File:line references are in the
worktree. Each verdict is judged against that finding's own acceptance check above.

### Verdicts

- **G1, the goal pause and the sudden death banner: PASS.**
  - A deciding goal now goes to `GoalPause` for 3.5 s, and the period ends only when the pause
    does (`MatchManager.cs:55,431,458`). The horn plays at the goal and the buzzer 3.5 s later.
  - Countdown keeps a banner that still has more than 1 s left (`GameUI.cs:563`), so
    "MORTE SÚBITA!" stays.
  - Tests `DecidingGoalGetsItsGoalPause` (both period point and match point) and
    `SuddenDeathBannerShowsDuringCountdown` in `MatchTest.cs` match my acceptance check.
- **G3, the HUD tool chip: PARTIAL.**
  - Done: there is a chip per local player with the tool name, a cooldown bar, and the states
    PRONTO, RECARGA, DISCO PRESO, SEM DISCO and passiva (`GameUI.cs:388-444`). The `UITest`
    covers Turbo cooldown and Pá.
  - Missing: the white flash when the tool is ready again, the claw grab sound, and the jaw glow
    while holding. No test covers the Garra "holding" state.
  - On the online joiner, the chip shows only the name: `remote` hides the state and the bar
    (`GameUI.cs:432`).
- **G4, the "passiva" label: PASS** (the quick fix).
  - `Tools.IsPassive` and `Tools.Hint` (`RobotSpec.cs:44-55`) put "Pá em V: passiva" and "Ímãs:
    passivos" on the robot select screen and on the chip. The robot select hint line says that
    Trator and Ímã are passive. `UITest.cs:135-142` checks it.
  - Not done: the dull click when the tool key is pressed on a passive robot (it was optional).
- **G6, the player marker and robot numbers: PARTIAL.** The marker follows the robot you drive,
  the slot numbers are on the arm tops (`MatchManager.cs:300-317`, `RobotLoadout.cs:227,237`), and
  the test covers both. But the marker gets in the player's own view and the switch banner is too
  loud. See N1 and N2.
- **G7, AI teammates at Médio or above: PASS.**
  - The fix is at `MatchManager.cs:191-199`: a team with a human gets `max(Medium, difficulty)`,
    and only the all-AI opponent team gets the chosen difficulty.
  - `TeammateAIIsAtLeastMedium` tests every difficulty with 1 and 2 players.
- **G10, the team order: PARTIAL.**
  - The HUD now has blue on the left, and the period dots are swapped too (`GameUI.cs:356`).
    `UITest.cs:153` checks it.
  - The result screen still writes red first: `"Períodos " + periodsRed + " – " + periodsBlue`
    (`GameUI.cs:591`).
- **G12, the missed kick: PASS.**
  - A miss now gives a 0.25 s cooldown and the "whiff" clack (`RobotTools.cs:22,72`,
    `GameSfx.cs:28`). `KickerMissHasAShortCooldown` matches my acceptance check.
  - It brings two new issues, N4 and N5.

### New feel problems the change brought in

- **N1, must fix: the marker sits over the middle of the player's own view.**
  - The marker hovers 0.9 × size above the robot (about 90 to 150 world units up at size 1). It is
    50 × 60 units, emissive at 2.5×, and spins. It is drawn in every camera, including the chase
    camera of the robot it marks. That camera sits 330 behind and 140 up, pitched about 12.6°
    down (prefab local rotation X 102.6°).
  - From there the marker fills roughly 60-86 % of the screen height and the centre 13 % of the
    width. It also grows to 1.6× for 0.5 s after a switch.
  - That is where the far rink shows, so where the goal you attack and a puck you chase usually
    are. The player is always right in front of their own camera, so in their own view the marker
    is pure clutter.
  - Confidence: medium. The angles come from the prefab numbers, not a screenshot.
  - Fix: put each team's marker on its own layer ("Marker Blue" / "Marker Red"). The camera of
    the robot it marks culls that layer, so only the other split-screen view sees it. Or show it
    in the own view only for 0.6 s after a switch, small and below the camera's line of sight. Or
    use the ground ring from the original G6 fix.
  - Check: a screenshot from the blue chase camera in 3x3 shows no marker pixels in its own view.
- **N2, should fix: the "ROBÔ n" switch banner is too big and reaches the wrong player.**
  - Every switch fires the full-width 110 px banner for 2 s (`MatchManager.cs:270`). In 3x3 people
    switch every few seconds, so this text keeps covering the middle of the screen.
  - In 2 Player mode it shows across both halves. Online it is sent to the other player as well
    (`MatchManager.cs:64`).
  - Switching is allowed during Countdown, so a switch there replaces "MORTE SÚBITA!".
  - It can't cover the "GOL" banner: switching is blocked in GoalPause (`MatchManager.cs:388`).
  - Fix: drop the shared banner. Show "ROBÔ n" on that player's tool chip for 1 s, and don't send
    it over the network.
- **N3, minor: a deciding goal that is not the last now takes 10 s to get back to play.**
  - The time is 3.5 s pause + 3.5 s break + 3 s countdown. Before the change it was 6.5 s, and the
    test comment confirms the new total.
  - The match-winning goal is fine: 3.5 s, then the result screen.
  - Fix: after a deciding goal, shorten `PeriodBreakTime` to 2.5 s. The celebration already
    happened, so the total becomes 9 s. Or use the 2 s post-goal countdown from G16.
- **N4, minor: mashing the kick key now beats timing it.**
  - Only a new press fires the kick, and a miss costs 0.25 s. Mashing Space (about 4 presses per
    second) kicks within 0.25 s of the puck arriving, and the clack plays four times a second.
    There is no reason left to time the kick.
  - Fix: a miss cooldown of 0.4 s, or one that grows with misses in a row (0.25, then 0.5, then
    1.0 s, reset after a hit or after 1 s idle).
- **N5, minor (online): the wrong player hears a missed kick.**
  - `Whiff` is played only on the machine that plays it (`GameSfx.cs:28`). The host runs the
    tools, so the joiner's misses clack on the host's speakers (2D sound) and the joiner hears
    nothing.
  - Fix: add `NetSession.Ev.Whiff`, and play the sound only on the machine of the player who
    drives that robot.
- **N6, minor (online): the joiner's chip and marker have no state.**
  - The chip shows only the tool name on the joiner (`GameUI.cs:432`).
  - The marker never pulses on a switch there, because `switchedAt` is set only in `SwitchRobot`
    on the host.
  - Fix: add a cooldown fraction and a holding bit to `NetSession.RobotState` (it already sends
    `boost`). Set `switchedAt` when `NetApply` sees `human[]` change.
- **N7, minor: the Garra chip looks empty most of the match.**
  - "SEM DISCO" with an empty bar (`GameUI.cs:438`) reads as "not charged". In fact the claw just
    has nothing to release.
  - Fix: show a dim, full outline and no bar for the Garra unless it is holding or cooling down.
- **N8, minor: in 2 Player mode the red chip sits on the split line.**
  - The red chip anchors at `cam.rect.y` = 0.5 (`GameUI.cs:423`), so it covers about 52-60 % of
    the screen height. That overlaps the banner band (55-75 %) and the countdown band (30-60 %),
    which are full width.
  - Fix: anchor the red chip to the top-left of red's view (0, 1), below the scoreboard, or move
    the banner and countdown off the split line (see G15).

### Must fix before merge

1. **N1:** hide the marker from the robot's own camera (a layer per team, culled by the own
   camera).
2. **N2:** replace the shared full-width "ROBÔ n" banner with a note on that player's own chip,
   and don't send it over the network.

Should fix in this sprint, all small:
- G10's result line (blue first)
- the G3 claw grab sound, which was in my acceptance check
- N5's whiff network event

---

## Sprint 2 verification, 2026-11-27

Branch `ux/sprint-2`, worktree `.claude/worktrees/ux-sprint-2`, at `e3df532`. This is a code
reading plus the rendered frames in the session scratchpad (`sprint2/`). Nothing was edited or
run. Each verdict is judged against that finding's own acceptance check and the art rules in
`Brand/cmo/art-direction-v3.md`.

Frames:
- The `c1_*`, `c4_*` and `d_*` frames show what they should.
- The four `merged_*` frames (17:52) show only the HUD on a flat `#314D79` background. That colour
  is the robot camera's clear colour from the prefab, so a camera renders but draws no scene. It
  could be the capture harness, or a real bug in the merged build: the camera is on but culled or
  posed wrong. **Not verified. Render again before merging.** If it reproduces in the editor, it is
  a blocker.

### Verdicts

- **G2, the goal payoff: PASS** against the acceptance check. New issues: S1, S3, S4.
  - The puck now rests in the net: `puck.cs` sets `InNet`, damps it by 0.8 per step and counts
    the goal once, and `Rearm` runs at kickoff. `d_puck_resting_in_net.png` and
    `d_goal_burst_*.png` show it.
  - Confetti: 90 flat quads with a 2 px ink outline, unlit, in the team colour, with every fifth
    one plain paper (`FxPool.GoalBurst`). That follows art rules 2 and 3: no glow, one loud colour.
  - The goal frame blinks Centelha as a flat colour swap with no emission (`FxTicker.cs`).
  - The goal camera eases to the scored net in both 1P and 2P (`c4_goal_*`).
  - Tests: `PuckRestsInNetCountsOnceAndConfettiInScorerColour` and
    `GoalCameraLooksAtTheScoredGoal`.
  - Not done: the 0.3 s time-scale dip (it was optional).
- **G3 / N7, the tool chip: PASS** offline; online is still open.
  - The chip flashes flat white for 0.2 s when the tool is ready again, and a switch or new
    loadout doesn't count as "ready again" (`GameUI.cs`, `sameTool`). The empty claw now reads
    PRONTA with a full bar. The claw grab sound is wired (`RobotTools.cs:115` →
    `GameSfx.Grab`).
  - Tests: `ToolChipFlashesOnceWhenReady` and `ClawChipReadsReadyNotEmpty`.
  - Still open from N6: on the online joiner the chip shows no state.
- **G5, the camera: PARTIAL.**
  - The acceptance numbers pass. Impact spin is taken out of the yaw the camera follows
    (`moverp1.ImpactYawNow`, `RobotCameraRig.cs:95`). A switch blends over 0.25 s with a
    smoothstep, so the largest single-frame step is about 10 % of the distance.
  - Tests: `ImpactSpinMovesTheViewMuchLessThanTheRobot`, `SwitchBlendsInAQuarterSecond` and
    `FollowIsDampedAndCatchesUp`.
  - But the yaw damping brings a new aiming problem, S2. The playtest question on unease is still
    open.
- **G11, the reverse brake: PASS.** `BrakeDecel = 3.5` when the input is against the motion
  (`moverp1.cs`). That stops in 2.2 / 3.5 = 63 % of the coasting distance, so 37 % shorter.
  `ReverseBrakesHarderThanCoasting` asserts at least 30 %.
- **G13, the turn ramp: PASS.**
  - The first held step turns at 0.4 × 6 = 2.4° (my check: 3° or less), and full rate comes after
    0.15 s.
  - AI is excluded (`RampsTurn`). The online remote input does get the ramp, which is right.
  - Test: `QuickTapTurnsLessThanAHold`.
- **G14, the face-off: PASS.**
  - `puck.OutOfPlay` → `MatchManager.OnPuckOut` shows the banner, then runs
    `Kickoff(FaceoffCountdownTime = 2)`. The 2 s length reaches the joiner through `Ev.Faceoff`.
    The banner survives the countdown, because it still has more than 1 s left.
  - Tests: `PuckOutOfRinkGivesNoteAndFaceoff` and `PuckOutOfRinkInMenuJustResets`.
  - Small differences: the text is "DISCO FORA" without the "!". The banner covers the puck; see S5.

### New feel problems

- **S1, must fix: the confetti hides the "GOL DO AZUL!" banner.**
  - The confetti rises 125-280 units out of the net (speed 450-1000, drag 3.6). The goal camera
    looks at the net from 270 units up, so the confetti lands in the upper-middle of the screen.
    That is the banner's band (anchors 0.55-0.75).
  - The banner text is the team colour (`BlueColor`) with a thin black outline. On blue confetti,
    over a red and blue crowd, it breaks up: in `d_goal_burst_0.5s.png` "GOL" and "AZUL!" are cut
    by the chips.
  - Fix (art v3: flat, ink): put the banner on a solid ink plate (`#050F1F`, about 85 % opacity,
    24 px padding) with white text and a team-colour bar. Or set the confetti on a sorting layer
    under the UI and aim it lower (up-speed range 0.6-1.1).
  - Check: in the 0.5 s goal frame, the banner letters keep at least 4.5:1 contrast against the
    plate.
- **S2, must fix: the view trails the nose by about 30° in a held turn.**
  - The steady yaw lag is the turn rate × the time constant. The time constant is
    YawHalfLife / ln 2 = 0.07 / 0.693 = 0.10 s.
  - At 300°/s that gives about 30° (26° for Trator). Full-screen horizontal FOV is about 66°, so
    the edge is 33° from centre.
  - So in a held turn, the nose points almost at the screen edge. The player can't see what they
    are turning toward. After they let go, the view keeps turning for about 0.3 s, so shots get
    lined up by trial and error. `c1_mid_turn_1p.png` shows the robot about 30° off the view,
    with its pocket pointing out of frame.
  - Fix: set `YawHalfLife = 0.03` (lag about 13°), or keep 0.07 and cap the lag at 12°
    (`followYaw = target - Clamp(DeltaAngle(followYaw, target), -12, 12)` after the damping).
    Keep leaving out the impact spin.
  - Check: in a held 300°/s turn, `|DeltaAngle(cam yaw, robot yaw)|` stays at 13° or less.
- **S3, should fix: the goal view swoops across the rink.**
  - Over 0.7 s (smoothstep) the camera flies from the chase pose to the net. If the player was at
    the far end, that is about 3000 units: an average of 4300 units/s and a peak of about 6400.
  - The shake (1.4°, 22 Hz, 0.45 s) runs during the flight. In 2P both views fly together. This
    big move, which the player doesn't control, is the main motion sickness risk added in this
    sprint.
  - Fix: if the distance is over 1500 units, cut to the goal view (a hard cut or a 0.15 s fade to
    ink). Otherwise ease as now. Start the shake only when the view arrives (`goalAmt ≥ 0.9`). Put
    the existing `RobotCameraRig.ShakeOn` in the options menu.
  - Check: the camera's speed stays under 2500 units/s in every frame of the goal view.
- **S4, should fix: the goal frame blink is over before the view arrives.**
  - The blink is 0.36 s in total (on 0.12, off 0.12, on 0.12, in `FxTicker.cs`). The goal camera
    takes 0.7 s to arrive, so most players never see it.
  - Fix: start the blink at 0.5 s, or do 3 blinks of 0.15 s spread over about 1.0 s.
- **S5, should fix: the "DISCO FORA" banner covers the face-off spot.**
  - In `d_disco_fora.png` the puck on centre ice sits right behind the letters "O F". In a 2 s
    countdown, the puck is the one thing the player needs to see.
  - Fix: for this banner only, move it to the top third (anchors 0.70-0.85) and make it smaller
    (72 px). Or show the note on the countdown line ("DISCO FORA · 2").
- **S6, should fix: the camera sits inside other robots in a scrum, and on the far side of the
  boards.**
  - The rig has no collision check. The yaw trail swings the camera up to about 165 units sideways
    at its 330 distance. Near the boards or in a scrum it can end up inside another robot or
    behind the dasher boards.
  - This was there before, but S2 makes it worse. Confidence: medium. There are no frames of it.
  - Fix: sphere-cast (radius 20) from the robot to the wanted camera spot, ignoring the robot's own
    colliders, and pull the camera in to the hit point (a spring arm). Ease it back out with a
    0.15 s half-life.
- **S7, minor (online): the joiner's camera is smoothed twice.**
  - On the joiner, `moverp1` is disabled, so `ImpactYawNow` is not used and the impact spin is
    *not* left out (`RobotCameraRig.cs:95`).
  - The robot pose is already eased by `SmoothRemote` (rate 18/s, so a time constant of about
    0.055 s). The rig's 0.10 s comes on top, so the yaw lag is about 45° plus network delay.
  - Fix: on the joiner, use a `YawHalfLife` of 0.02 s and send `impactYaw` in `RobotState`.
- **S8, minor: the switch blend is very fast across the rink.**
  - It covers up to about 2000 units in 0.25 s, a peak of about 12 000 units/s. It is short, so it
    is likely fine, but watch for it in the playtest.
  - Option: cut instead of blending when the cameras are more than 1500 units apart.
- **Art check:**
  - New in this sprint, all within the v3 rules: the confetti (paper, ink outline, unlit), the
    flat Centelha blink, and the flat white chip flash.
  - Not from this sprint: the arena's neon cyan and red board strips and the cyan puck rim, which
    can be seen in every frame, still break rule 2 ("no glow"). Leave that for the art pass.

### Must fix before merge

1. Render the `merged_*` frames again. A scene-less robot camera has to be explained before
   merging.
2. **S1:** give the goal banner an ink plate, or keep the confetti out of the banner band.
3. **S2:** limit the camera's yaw lag to about 13° or less.

Should fix this sprint, all small: S3 (cut on long goal views, shake on arrival), S4 (blink
timing), S5 (where the DISCO FORA banner sits).
