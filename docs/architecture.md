# Architecture

How the game's code fits together. It covers the state as of the "Online play, peer to peer by IP"
commit plus the robot effects work (`FxPool`, `RobotFx`).

## One scene, everything at runtime

The build has one scene, `Assets/Scenes/MENU.unity`. It holds:

- **`JOGANDO`**: the arena. Includes the rink (`arena`), the stands, the scoreboard, lights, the puck
  (`PUCK`) and one robot per team (`unidadeverm` = red, `Unidadeazul` = blue). Each robot has its own
  camera, used for split screen.
- **`Game`**: the root object holding `MatchManager` and `GameUI`, plus the orbiting `Menu Camera`.
- **`Audio Source`**: the music player. `MatchManager` finds it by name.

Menus, the HUD, the extra 2x2/3x3 robots, the rink's rounded boards and floor, the robot body kits, the
particle effects and every sound effect are built in code when the scene starts. The one-shot editor
scripts in `Assets/Editor` set the scene up once: `GameSetup`, `UrpLookSetup`, `GoalBuilder`,
`ColliderFix` and `UrpMigration`.

```
MENU.unity
├── Game ── MatchManager (match flow) ── NetSession (online, added at runtime)
│        └─ GameUI (menus + HUD, uGUI built in code)
├── JOGANDO (arena; also the menu backdrop)
│   ├── arena ── Plane (floor collider), policarbonato (old boards, hidden), gol / gol (1) (goal triggers)
│   ├── unidadeverm / Unidadeazul ── RobotMotor, RobotTools, Camera   (+ 2 clones each for 2x2/3x3)
│   ├── PUCK ── Puck.cs (scores goals)
│   └── Lighting, cenario externo/placar, stands (CrowdSpawner)
└── Audio Source (music)
```

## Match flow: `MatchManager`

A best-of-3-periods state machine (`Assets/scripts/Game/MatchManager.cs`):

```
Menu → Countdown → Playing ⇄ GoalPause
                      ↓
                 PeriodBreak → Countdown …     (any state ⇄ Paused)
                      ↓
                   Result → Rematch / next tournament match / Menu
```

- A period ends when its clock runs out or a team reaches `GameConfig.goalsPerPeriod`. A tie goes to
  sudden death: 90 s (`SuddenDeathTime`) on the clock and the next goal wins. If time runs out, the
  team with more shots on goal in the period (`ShotsRed` / `ShotsBlue`) wins it; level shots mean a
  new face-off and another 90 s. The first team to win 2 periods wins.
- A shot on goal is the puck in front of a net (within `ShotZoneDepth` of the mouth, from the net's
  trigger) moving at it faster than `MinShotSpeed` on a line between the posts, once per approach. A
  save is a shot; a goal always is one (`IsShotOnGoal`, `TrackShots`, host only).
- Countdowns: 3 s for a new period or sudden death, 2 s after a goal (`GoalCountdownTime`) and after
  the puck left the rink. The period break shows who won it, then "AZUL 1 × 0 VERMELHO em períodos".
- Goals are counted by the puck's trigger hits on a `Goal` (each net's trigger, `owner` = the team
  defending it). `Puck` calls `MatchManager.ScoreGoal(team)`, which owns `GoalsRed` / `GoalsBlue`,
  starts the goal pause during play and raises `GoalScored` (crowd, scoreboard).
- A goal during play leaves the puck in the net (`Puck.InNet`, damped to rest) for the goal pause,
  and no second goal counts until `Kickoff` puts it back on the spot (`Puck.Rearm`). The goal plays
  `FxPool.GoalBurst` (flat paper confetti in the scorer's colour) and `FxPool.GoalFrameFlash`.
- A puck that leaves the rink during play raises `Puck.OutOfPlay`: the "DISCO FORA" banner and a
  face-off with a 2 s countdown (`MatchManager.CountdownLength`).
- Robot lights: every emissive part is the team colour, under the bloom threshold (flat, no halo);
  the robot's accent is trim. The deck carries a white mark: a chevron for blue, two bars for red.
- `RobotMotor.Frozen` holds every robot still during menus, countdowns and goal pauses.
- UI hooks: the `StateChanged` and `Banner` events. Banners are also sent to the online peer.

`GameConfig` (static) holds every menu choice: players, quick match or tournament, 1x1, 2x2 or 3x3,
difficulty, arena, period length, goals per period, volume, robot picks and the tournament `Ladder`.

## Rink geometry: `Rink` and `RinkBuilder`

The scene's rink is stretched around its center to ×1.6/1.45 (`Rink.BigScale`). Every format plays on
this big rink. The scoreboard hangs from the roof above the far boards (`ScoreboardDisplay.HangAt`).
Gameplay code writes positions in the scene's original coordinates and maps them with
`Rink.W(x, z)`. Goals, pillars and round markings keep their real size through
`Rink.KeepSize` / `ApplyKeeps`. `RinkBuilder` generates rounded boards and the floor for the
current size. `MatchManager.ApplyFormat` re-runs all of this whenever the format changes.

## Robots

| Piece | File | Role |
|---|---|---|
| Data | `Robots/RobotSpec.cs`, `Resources/Robots/*.asset` | id, name, stats (speed, weight, size, strength), tool, body kit, accent color, optional model |
| Catalog | `RobotCatalog` (in `RobotSpec.cs`) | Loads every spec from `Resources/Robots`, sorted by `order`. Team weight budget: 30 kg for 3x3, 20 kg for 2x2 (`BudgetFor`) |
| Apply | `Robots/RobotLoadout.cs` | Takes a spec and sets the robot's mass, scale, motor multipliers, team paint, body kit, number and lights |
| Tools | `Robots/RobotTools.cs` | Claw (cradle + shoot), Booster, Plow, Kicker, Magnets. Cooldowns |
| Movement | `scripts/Robots/RobotMotor.cs` | Tank drive with momentum, grip, impact spin and stun. Reads an `IRobotInput` |
| Input | `Game/IRobotInput.cs`, `Game/AIRobotInput.cs`, `NetSession.RemoteInput` | Keyboard, AI or network input behind one interface |
| Effects | `Robots/FxPool.cs`, `Robots/RobotFx.cs` | Shared particle pools (sparks, skid spray, kick flash) and per-robot effects |

**To add a robot**, create a new asset with *Create > Hockey > Robot* in `Assets/Resources/Robots`.
No code is needed.

The AI (`AIRobotInput`) is hand-written steering: it gets behind the puck on the line to the goal,
then charges. Difficulty sets its top speed, reaction delay, how far it lets the puck drift, and
how often its no-delay keeper reflex fires (`reflexChance`: 0.5 / 0.8 / 1 per chance)
and how fast it races back (`sprintFraction`: 0.7 / 0.9 / 0.9). In
2x2 and 3x3, `MatchManager.AssignRoles` makes one robot per team the attacker and the others defenders. The
human player switches robots with Tab or Shift.

## Arenas: `ArenaTheme`

`ArenaTheme.Names` (`Game/ArenaTheme.cs`) lists Clássica, Gelo and Fábrica. `ArenaThemeImpl.cs`
re-skins the one rink at runtime. It swaps the floor material and physics material, light colors,
ambient light, color grading, puck drag and robot grip (`RobotMotor.Grip`). It also turns the ice
lines and pillars on or off. The roadmap replaces this with data assets (`ArenaDef`).

## Online: `NetSession`

Peer to peer by IP with Netcode for GameObjects and Unity Transport, on UDP port 7777. No
NetworkObjects are used. Everything goes through named custom messages:

| Message | Direction | Content |
|---|---|---|
| Config | host → client | match settings |
| Pick | both | robot picks |
| Input | client → host | drive, turn, action |
| Switch | client → host, reliable | a robot switch request; the host checks it (in play, 2x2 / 3x3) and switches red |
| Snapshot | host → client, 25/s | robot and puck positions, clock, score, human robots; v2 adds per robot the tool cooldown, claw holding and impact yaw (250 bytes) |
| Event | host → client | banner, horn, buzzer, beep, kick, missed kick (only for the joiner's robot), claw grab, impact sounds, goal effects, face-off countdown length |

The host is authoritative: it runs the physics, the AI and the score, and plays blue. The client
plays red, and between snapshots it smooths the remote state (`MatchManager.SmoothRemote`). The
joiner's chase camera only filters that already smoothed pose lightly, and leaves out the impact
spin the snapshot carries. Tests can't run two `NetworkManager`s in one process, so
`NetSession.SetTestRole` and `NetSession.TestOutbox` let them drive the message handlers directly.

## UI: `GameUI`

All screens are built in code with uGUI: title, setup, robot select, online, HUD, pause and
result. They scale with a `CanvasScaler`. The text uses Unity's built-in `LegacyRuntime.ttf` font,
and the rounded sprites are generated at runtime.

Menus move with the arrows or WASD and submit with Enter or Space. They read their own Input
Manager axes, `UI Horizontal` and `UI Vertical`, because `Horizontal` and `Vertical` drive the
robots. `SelectionRing` shows an outline on the focused button. Online, Esc opens the pause panel
as a menu over the running match (`MatchManager.OverlayOpen`), so time doesn't stop for the other
player. When the other player leaves, the menu opens on the online screen and shows the reason
(`NetSession.LastDropReason`). Tab and Shift don't switch robots while that overlay is open
(`MatchManager.SwitchKeysLive`).

In 2 Player split screen each view gets its own banner and countdown, inside that view's upper
part, and the scoreboard sits smaller on the split line. The top view's tool chip is in its
top-left corner, so nothing but the scoreboard touches the split line.

Each countdown shows a controls card under the number (one per view in 2P): the keys and what this
robot's tool key does. It shows in every countdown of the first match of a run, then only until that
player has used their tool once. `COMO JOGAR` (title and pause) explains the goal, the keys and every
robot's tool in words. Quitting from pause or the online `MENU` asks "Sair da partida?" (`SIM` /
`NÃO`, focus on `NÃO`, Esc is `NÃO`). The result screen lists the goals per period (`GameUI` reads
them off the score when each period ends) and `TROCAR ROBÔS` opens robot select, whose button then
starts the rematch (or the next tournament match after a win); it is hidden online. The online
screen shows errors in Centelha (`NetSession.StatusIsError`), a `CANCELAR` button while creating,
connecting or waiting, and the host's code or one LAN IP in large type.

`OPÇÕES` (from the title and the pause menu) sets the master, music and effects volumes and the
goal camera shake. `Settings` saves them with `PlayerPrefs` on every change and loads them before
the first scene. Esc on `OPÇÕES` goes back (`MatchManager.PauseKeyTaken` keeps it from also
unpausing).

## Audio

Sound effects are synthesized at startup, with no audio files. `GameSfx` makes the horn, buzzer and
beeps, `ImpactSound` makes metal hits, and `CrowdSpawner` makes the crowd murmur and roar. Music
comes from the scene's `Audio Source`. `AudioListener.volume` is the master volume; `Settings.Music`
scales the music source and `Settings.Effects` scales the other three.

## Tests (`Assets/Tests`)

| Test | Covers |
|---|---|
| `GameplayTest` | Puck stays on the rink, goals score |
| `MatchTest` | Menu and setup screens, best of 3 with sudden death, 1 Player vs AI, 2x2 and 3x3 robot switching |
| `PacingTest` | 2 s countdown after a goal, period break banners, the 90 s sudden death and its shots tiebreak, shots on goal, the online joiner's view of them |
| `AIFairnessTest` | Reflex chance and sprint per difficulty; a shooting drill and a free-play sim against a Hard AI |
| `RobotsTest` | Catalog covers every tool, loadouts change mass/size/stats, kicker, booster, team-coloured lights and deck marks |
| `ArenaSizeTest` | Bigger rinks keep goals, pillars and markings at real size |
| `PhysicsProbeTest` | Puck vs robot hull, goal posts, boards; fast robots don't pass through boards |
| `ImpactSoundTest` | Puck hits and robot crashes make sounds |
| `CrowdTest` | Crowd fills the stands and cheers for the scorer |
| `NetTest` | Hosting opens the port, online screen, a bad IP is refused |
| `OnlineParityTest` | Joiner tool state from the snapshot, miss and grab events, joiner robot switch request, joiner camera smoothing and impact spin |
| `CameraArmTest` | Chase camera spring arm against the boards and robots, long robot switch cuts |
| `UITest` | Menu axes and focus ring, title name, robot select tool lines, HUD tool chip and team order, online pause menu, leaving and drop reasons |
| `ScreensTest` | 2P banners, countdowns and chips inside their own view and off the split line, saved settings, `OPÇÕES` back paths, the online overlay note and no switching under it |
| `OnboardingTest` | Countdown controls card (1P, 2P per view, stops after the tool is used), `COMO JOGAR`, title captions and setup labels, online errors in PT-BR, busy state and `CANCELAR`, one shareable IP, result goals per period and `TROCAR ROBÔS` (1P, 2P, tournament, online host), the quit question, copy rules |
| `InputBackendTest` | The legacy Input Manager is enabled (will change with the new Input System) |
