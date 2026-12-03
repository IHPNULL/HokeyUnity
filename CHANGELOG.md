# Changelog

## v1.6.0 (unreleased): pacing, team colours, learning to play

Online play is not compatible with v1.5.0: both players need the same version.

### Match
- **Quicker restarts.** The countdown after a goal is 2 s ("2, 1, VALENDO"); a new period still
  starts with 3 s.
- **The period break shows the score in periods**, blue first: "AZUL 1 x 0 VERMELHO em períodos".
- **Sudden death lasts 90 s**, with a clock on the HUD and a "CHUTES A GOL" line. When time runs
  out, the team with more shots on goal wins the period. Level shots: another face-off and
  another 90 s. The result screen marks periods won on shots.
- **DISCO PRESO:** if the puck barely moves for 5 s of play (pinned on the side boards or idle in
  open ice), there's a short face-off. A scramble at a net doesn't count: that's an attack.
  Holding the puck still in your claw doesn't count either, for up to 8 s.
- **Fairer Fácil.** On Easy the AI goalkeeper reacts less often and sprints less. It never knocks
  the puck toward its own net: it goes round the puck on the net side, or slows down and waits,
  and it holds its shot while a robot stands in the way. It shoots only from in front of the net
  (a shot from beside it rebounded the length of the rink), races a puck that is sliding at its own
  net back to the front of the net instead of trailing it, turns round with the puck in its
  claw instead of dropping it, and stops before it bumps a puck toward its own net.

### Robots
- **Team colour on every robot:** all lights and the Ímã magnets are in the team colour, the
  robot's own colour is trim only, and the deck carries a shape as well as a colour (blue: a
  forward chevron, red: two bars).
- Matte paint: no more cyan reflections on the bodywork.
- A robot's own trim colour turns grey when it could be mistaken for the other team, and the deck
  marks sit on a dark plate so they read at a glance.

### Menus and HUD
- **Learn the controls:** a controls card during the countdown (one per view in 2 players), and
  a COMO JOGAR panel on the title and in pause.
- **Result screen:** the score for each period, and TROCAR ROBÔS to pick new robots before the
  rematch.
- **Leaving a match asks first** ("Sair da partida?"), with NÃO selected.
- "2 JOGADORES" says it's split screen on one keyboard; the setup button no longer says JOGAR
  when it doesn't start the match; copy uses "x" for scores.
- Banners shrink to fit; the periods banner stays up for 3 s.

### Options
- **Cores dos times: Padrão / Daltonismo.** Daltonismo turns the red team orange (brand Laranja
  Trator #F28C1A) on the HUD, robots, arena lights, scoreboard and markers, the fans' shirts in
  the stands, the goals' light strips and the red lines on the Gelo ice. The change shows at once,
  even mid-match. Grey fans and the white boards stay as they are. The team names stay AZUL and
  VERMELHO.
- **Tela cheia: Ligada / Desligada**, saved and applied at launch.
- The match setup (mode, format, rink, difficulty, robots) is remembered between launches.

### Cameras
- **2 players:** each half of the split screen has a wider view, so the puck ahead stays in sight.
- **At the boards** the camera no longer looks straight down: the far boards stay in view.
  Sliding or bumping along the boards no longer makes the view zoom in and out: it holds the wide
  view for a moment, then eases back.

### Online
- **Clear connection errors** in Portuguese that say what to do, a busy state and a cancel
  button while connecting.
- Your IP is shown only when you host, and COPIAR copies exactly what the join field accepts.

### Under the hood
- `MatchManager` split into smaller parts (team roster, player markers, cameras, arena layout,
  music, online view).
- Fixed the sparks and tilt tests and the flaky AI match tests; the full PlayMode suite passes.

## v1.5.0: PUCKBOTS, game feel, split screen, options

Online play is not compatible with v1.4.x: both players need v1.5.0.

### Match
- **Every goal gets its goal pause.** Goals that decide a period hold longer, and the horn and
  buzzer no longer overlap. The "MORTE SÚBITA!" banner now shows.
- **The puck stays in the net** during the goal pause, with a paper-confetti burst in the scorer's
  colour and a flash on the goal frame. It goes back to the spot at the face-off.
- **Puck out of the rink:** a short "DISCO FORA" note and a face-off instead of a silent reset.
- Your own AI teammates play at least at Médio.

### Fixes (QA report)
- A puck that slides into the net after the buzzer, during a pause or on the result screen no
  longer changes the score.
- A boosting robot stops when play stops, instead of charging on through a goal or the buzzer.
- Online: if the joiner's keys stop arriving for half a second, their robot lets go instead of
  driving on the last keys.

### Controls and camera
- **Smooth chase camera:** it follows with damping, hits twist the robot and not the view, a
  robot switch blends (long switches cut), and the camera pulls in instead of clipping into the
  boards or other robots. It turns toward the net on a goal, with an optional screen shake.
- **Finer aiming:** a quick tap turns a little; holding the key ramps up to full turn speed.
- Reverse while moving forward brakes harder than letting go.
- In 2x2 and 3x3, a team-coloured marker shows the robot you drive, and robots carry their number.
- A Chutador kick that misses has a short cooldown and a miss sound.

### Menus and HUD
- The title reads **PUCKBOTS**.
- Menus work with the arrow keys and WASD, and the selected button is clearly marked.
- Robot select shows each robot's description; passive tools are marked "passiva".
- HUD tool chip: name, cooldown, PRONTO flash when ready, and the claw's held-puck state.
- HUD team order matches the arena scoreboard.
- **New OPÇÕES screen** (title and pause): master, music and effects volume and screen shake,
  saved between launches.
- **Split screen:** each view has its own banners, and nothing sits on the split line.

### Online
- **Leave a match:** Esc opens a menu over the running game with SAIR DA PARTIDA (the match
  keeps going for the other player). Why a session ended is shown on the title.
- The joiner can switch robots, sees the tool cooldowns, and hears kick misses and claw grabs.
- The host's switch keys only ever switch the host's own team.

## v1.4.1: hotfix

### Fixes
- **Puck no longer sticks to the floor.** In v1.4.0 the puck lost its low friction and
  bounce, so it stopped dead and didn't rebound off the boards. The puck and boards physics
  materials are now saved properly, and a test checks their values.
- **AI no longer circles behind the goal.** When it carried the puck past the goal line,
  it couldn't turn to aim and kept circling. It now backs out in front of the net first.
- **Fewer AI own goals on ice.** The AI brakes in time on the slippery surface instead of
  sliding into its own net, and gives the puck more room when it swings around behind it.

### Tests
- Steadier AI and countdown tests (they count game time, and ice gets a longer budget).

## v1.4.0: neon arena, new robots, 2x2

### Modes
- **New 2x2 mode**: two robots a side, with a 20 kg team weight limit (3x3 keeps 30 kg).
- **Every match plays on the big rink.** The small rink is gone; 1x1, 2x2 and 3x3 all use the
  same arena.

### Robots
- **All five robots rebuilt** in a neon esports style from clean faceted parts, about
  1,800 to 2,500 triangles each:
  - Ômega: hydraulic claw pistons, mandible tips, sensor crown
  - Faísca: low cockpit, glowing fin, rear wing, booster nozzles
  - Trator: armored skirts with hazard stripes, roll cage with beacons, V-blade
  - Canhão: hex turret and a big glowing cannon
  - Ímã: copper coils, reactor core, magnet pads that pulse in Ímã's own green
- Spoked wheels with tread blocks and LED rings, team paint, neon strips, headlights and
  brake lights on every robot.
- **New hitboxes** that match the new bodies. The puck pocket is now truly open (the old
  hitbox had an invisible wall across it), so the claw and kicker catch the puck where you
  see it. Pillars and boards can no longer wedge into the pocket.

### Animation
- **No more jelly.** The body lean reads speed from the physics engine and uses a firm,
  damped suspension, so robots don't wobble when they accelerate. Hard stops and crashes
  give one clean nose dive (a head-on crash used to tip the nose up).

### Arena
- **Neon LED scoreboard**: live score, period clock, current period and periods won, built
  as LED digits on both faces. The scoring team's half of the frame flashes after a goal.
  It hangs from the roof above the far boards.
- **Darker stadium** so the neon stands out, with team LED strips along the boards (blue
  half and red half), ad panels with LED lettering, light trusses and hanging team banners.
- **Puck** with a thin glowing rim so it's easier to follow.
- **Goals** with neon frames in team colors.
- Each arena has its own accent: Clássica cool white, Gelo cyan, Fábrica amber.

### Tests
- New: 2x2 match, live scoreboard.
- Updated for the big rink and the open pocket. 59 of 59 pass.

## Unreleased: Phase 0 (foundation)

- Docs: `README.md`, `docs/architecture.md`, `docs/licenses.md` (asset license audit),
  `docs/performance.md` (targets + first baseline), `docs/roadmap.md` (commercial roadmap).
- Fix: robot visual parts were copied again on every match (`RobotLoadout.Apply`), so draw
  calls grew each rematch (375 → 764 after one rematch). Regression test `LoadoutReapplyTest`.
- CI: `.github/workflows/unity.yml` (generated by `unity ci init`) runs the tests and a Linux
  smoke build on every push. It needs the repository secrets `UNITY_SERVICE_ACCOUNT_ID`,
  `UNITY_SERVICE_ACCOUNT_SECRET` and `UNITY_LICENSE_SERIAL`.
