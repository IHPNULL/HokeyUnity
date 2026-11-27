# UX review: first-time player, menus, HUD, onboarding, copy, accessibility

Date: 2026-11-27. Branch `refactor/structure`. Reviewer: UX (expert review; we have no player data yet).
How: I read the code and traced each path by hand (launch → title → setup → robot select → countdown →
match → pause → result → rematch/menu, tournament, online host/join and failures). I did not run the
game. Each finding says how sure I am: **high** means the code clearly shows it, **medium** means it
depends on engine behavior I didn't watch happen, **low** is a judgment call.

Sources: `README.md`, `docs/architecture.md`, `docs/roadmap.md`, `Brand/brand-guide.md` (§1–4, 9),
`Brand/cmo/feedback-system.md` §0–1, `Brand/web/landing/index.html`, `Brand/cmo/asset-alignment/ui-identity.md`.
Code: `Assets/scripts/UI/GameUI.cs`, `Game/MatchManager.cs`, `Game/GameConfig.cs`, `Net/NetSession.cs`,
`Robots/RobotSpec.cs`, `Robots/RobotTools.cs`, `Resources/Robots/*.asset`, `ProjectSettings/InputManager.asset`.

What already works: you reach a first match in **3 clicks** (`1 JOGADOR` → `JOGAR` → `COMEÇAR`), with a
3-2-1 beep countdown and a `VALENDO!` banner. Back buttons exist on every menu screen. The tournament
retries the stage you lost (`TENTAR DE NOVO`). The copy is PT-BR with correct accents.

Note for whoever fixes these: tests find buttons by their label, for example `Find("1 JOGADOR Button")`
(`Tests/MatchTest.cs:60`) and `Find("PRÓXIMA PARTIDA Button")` (`:312`). `Btn()` names each object
`text + " Button"` (`GameUI.cs:531`). If you change a label, keep the old object name or update the test.

Pixel sizes below assume the canvas reference of 1920×1080 with match 0.5 (`GameUI.cs:65`). At 1280×720
the scale factor is 0.667, so a size of 18 in code shows as 12 px on screen.

---

## Findings

### U1. Online players can't pause or leave a match, and the HUD says "Esc: pausar"
- **Severity:** blocker (online). **Confidence:** high.
- **What the player sees:** in an online match, Esc and P do nothing. No other button leaves the match,
  so the only ways out are to finish the match (sudden death can go on with no limit) or to quit the
  app. The HUD still shows "Esc: pausar".
- **Evidence:** `MatchManager.cs:295` `if (NetSession.Online) return;   // no pausing someone else's game`.
  The HUD hint is fixed text: `GameUI.cs:319` `"Esc: pausar"`. The pause and result screens are the only
  places that call `ToMenu` (`GameUI.cs:331,345`).
- **Fix:** online, Esc opens the pause panel **without** freezing time. In `MatchManager.TogglePause`,
  when `NetSession.Online`, flip a local `overlayOpen` flag and raise `StateChanged`, but leave
  `Time.timeScale` and the state alone. In `GameUI.Refresh`, show `pause` when `overlayOpen`, and hide
  `CONTINUAR` behind a title `"MENU"`. Add a button `SAIR DA PARTIDA`. It calls `NetSession.Shutdown()`
  and then `mm.QuitToMenu()`; the peer already gets "O OUTRO JOGADOR SAIU". Online, change the HUD hint
  to `"Esc: menu"`.
- **Acceptance:** PlayMode NetTest: host plus client in `Playing`, the client sends Esc, then the
  `SAIR DA PARTIDA` button is clicked. Afterwards the client is `Offline` and on the online screen, and
  the host is on the online screen with the status "O outro jogador saiu. Aguardando…". The host's
  `Time.timeScale` stays 1 the whole time.
- **Effort:** M.

### U2. Arrow keys don't move through the menus, and WASD moves sideways
- **Severity:** major. **Confidence:** high (axis setup); medium (how it feels).
- **What the player sees:** keyboard-only players press ↑/↓ and nothing happens. W/S moves focus
  **right/left** and A/D moves it **down/up**.
- **Evidence:** `GameUI.cs:59` creates a default `StandaloneInputModule`, which reads the axes named
  `"Horizontal"` and `"Vertical"`. Those axes were repurposed for driving: `InputManager.asset:9-13`
  maps `Horizontal` to `s`/`w`, `:25-29` maps `Vertical` to `a`/`d`, and the arrows live on
  `Horizontal2`/`Vertical2` (`:41-61`). The menus never use those.
- **Fix:** in `GameUI.Build`, add two new Input Manager axes, `"UI Horizontal"` (left/right/a/d) and
  `"UI Vertical"` (down/up/s/w). Set `module.horizontalAxis = "UI Horizontal"` and
  `module.verticalAxis = "UI Vertical"`. Also accept Space as Submit: add `altPositiveButton: space`
  to the `Submit` axis, since only Return/Enter submit now (`InputManager.asset:281-287`). This goes
  away with the roadmap's new Input System, but the fix costs only minutes today.
- **Acceptance:** EditMode test: `EventSystem`'s module has `verticalAxis == "UI Vertical"` and that axis
  exists. Manual check: from the title, ↓ ↓ Enter opens ONLINE.
- **Effort:** S.

### U3. You can't see which button has keyboard focus
- **Severity:** major (keyboard-only). **Confidence:** medium-high.
- **What the player sees:** after moving focus, the selected button looks the same as the others, so
  keyboard players don't know where they are.
- **Evidence:** `GameUI.cs:535-536`: `normalColor = 0.88`, `highlightedColor = selectedColor = white`,
  `colorMultiplier = 1.15`. The multiplier lifts normal to about 1.01 and selected to 1.15, and both
  land near or past full white on the fill. There's no outline and no scale change. Clicking empty space
  with the mouse also clears the selection, and keys can't bring it back (`Select()` runs only when a
  screen opens, `GameUI.cs:608`).
- **Fix:** in `Btn()`, set `colorMultiplier = 1` and `normalColor = new Color(0.80f,0.80f,0.80f)`. Add
  an `Outline` (Ciano Painel `#21D4ED`, 4 px) that a small `SelectionRing : MonoBehaviour,
  ISelectHandler, IDeselectHandler` turns on and off. In `GameUI.Update`, if
  `EventSystem.current.currentSelectedGameObject == null` and a nav key or Submit is pressed, call
  `Select(activeScreen)`.
- **Acceptance:** PlayMode test: select the title's second button, and its `Outline.enabled` is true
  while the others' are false. Set the selection to null, simulate a nav key, and the selection is no
  longer null.
- **Effort:** S.

### U4. The game never teaches controls or tools during play
- **Severity:** major. **Confidence:** high.
- **What the player sees:** the only control help is one grey line under the setup rows and one on the
  robot screen. Countdown, HUD and pause never show keys. In 2x2/3x3 nothing in a match says
  "Tab troca de robô". There is no COMO JOGAR screen, although the brand made six wordless rules panels
  for one (`Brand/brand-guide.md` §9; `Brand/images/ingame/rules_1_push … rules_6_match`; none are in
  `Assets/`).
- **Evidence:** `GameUI.cs:404-406` (setup hint), `:392-394` (robot hint), `:319` (the HUD shows only
  "Esc: pausar"), `:329-331` (pause has only CONTINUAR / SAIR). The roadmap lists a tutorial for later
  (`docs/roadmap.md:96`).
- **Fix (cheap now, before the tutorial):**
  1. **Countdown card.** In `BuildHud`, add a `controlsCard` under the countdown number. Show it in
     `Countdown` state, during the first match of each session only, and again in every countdown
     until the player has used the tool once. Strings:
     - 1P: `"W A S D ou setas: dirigir  ·  Espaço: {ferramenta}  ·  Esc: pausar"` (+ `"  ·  Tab: trocar de robô"` in 2x2/3x3)
     - 2P, under each half of the split screen: `"AZUL: W A S D · Espaço: {ferramenta} · Tab: trocar"` and `"VERMELHO: setas · Enter: {ferramenta} · Shift direito: trocar"`
     - `{ferramenta}` per robot: Ômega `"soltar a garra"`, Faísca `"turbo"`, Canhão `"chutar"`, Trator `"(passiva: pá em V)"`, Ímã `"(passiva: ímãs)"`.
  2. **Pause.** Add a `COMO JOGAR` button that opens a panel with the same lines, plus the six
     `rules_*_480.png` panels once they are imported to `Resources/UI/Rules/`.
  3. **Title.** Add `COMO JOGAR` under ONLINE, opening the same panel.
- **Acceptance:** PlayMode test: start 1P 1x1 with Faísca, and during `Countdown` the `controlsCard` is
  active and its text contains "Espaço: turbo". Pause shows a `COMO JOGAR Button`.
- **Effort:** M.

### U5. Robot select doesn't explain tools, and two tools don't respond to the key the hint names
- **Severity:** major. **Confidence:** high.
- **What the player sees:** each robot gets one dense line, `"Vel 125%  ·  Peso 6 kg  ·  Tam 85%  ·
  Força 85%  ·  Turbo"`, at size 22 in grey (about 15 px at 720p). The description written for each
  robot never shows. The hint says `"Ferramenta: Espaço ou Enter"`, but for **Trator (Pá)** and **Ímã
  (Ímãs)** the key does nothing, because those tools are passive. **Ômega's** key works only while the
  puck is held in the claw, and **Canhão's** only when the puck is in the pocket. A new player presses
  Space, sees nothing happen, and thinks the game is broken.
- **Evidence:** `RobotSpec.cs:80-81` (the stats string), `GameUI.cs:162-163` (stats label 22, `Dim`).
  `description` is defined in `RobotSpec.cs:13` and read nowhere else (grep). `RobotTools.Trigger`
  (`RobotTools.cs:63-75`) handles only Booster, Kicker and Claw. Plow and Magnets only change grip
  (`RobotLoadout.cs:40-42`). Hint: `GameUI.cs:394`.
- **Fix:** in `BuildRobots`, under each slot row, show **two** lines:
  line 1 is the tool sentence (Inter/Legacy 26, white), line 2 is the stats (22, `Dim`). Add
  `public string toolHint` to `RobotSpec` (or a switch in `Tools`), with these PT-BR strings:
  - Ômega: `"Garra: segura o disco. Espaço solta um chute."`
  - Faísca: `"Turbo: Espaço dá uma arrancada (recarga 3 s)."`
  - Trator: `"Pá em V: passiva. Empurra tudo, quase não é empurrado."`
  - Canhão: `"Chutador: com o disco no bolso, Espaço dispara."`
  - Ímã: `"Ímãs: passivos. Gruda no chão, ótimo no gelo."`
  Stats in words: `"Velocidade 125% · Peso 6 kg · Tamanho 85% · Força 85%"`. Change the hint to
  `"Espaço: usar a ferramenta (Trator e Ímã são passivos)"`.
- **Acceptance:** PlayMode test: on the robot screen, set blue slot 0 to `trator`, and a visible label
  contains "passiva". Every `RobotSpec` has a non-empty `toolHint` (EditMode).
- **Effort:** S.

### U6. The HUD doesn't show tool readiness or which robot you control
- **Severity:** major. **Confidence:** high.
- **What the player sees:** no turbo or kick cooldown, no "disco preso" state for the claw, no marker
  on your own robot in 2x2/3x3 (three robots of the same color, and only the camera tells you which one
  is yours), and no reminder of the period goal limit.
- **Evidence:** `RobotTools.Cooldown` and `Holding` exist (`RobotTools.cs:10-11`), and nothing in
  `GameUI` reads them. The HUD has only score, clock, period and dots (`GameUI.cs:285-321`). The brand
  guide asks for a "controlled-robot ring" (`brand-guide.md` §9 rule 5).
- **Fix:** (a) In `BuildHud`, add a tool chip at bottom-left (1P/online) or bottom-left of each half
  (2P). It shows the tool name and a fill bar from `1 - Cooldown / maxCooldown`, with text `"PRONTO"`
  or `"RECARGA"`. For the claw it shows `"DISCO PRESO"` while `Holding`. Passive tools show the name
  only. Expose `public float MaxCooldown` in `RobotTools`. (b) Draw a flat ring decal in the team color
  under `teams[t][human[t]]`, and move it in `MatchManager.SwitchRobot`. (c) Under the clock: `"PERÍODO
  1 DE 3 · 3 GOLS FECHA"`. The `"3 GOLS"` part comes from `GameConfig.goalsPerPeriod`.
- **Acceptance:** PlayMode test: Faísca triggers its boost, and the chip text reads `"RECARGA"`; after
  3 s it reads `"PRONTO"`. In 3x3, after `SwitchRobot(Blue)` the ring's parent is the newly controlled
  robot.
- **Effort:** M.

### U7. When the other player leaves, the next screen gives no reason
- **Severity:** major. **Confidence:** high (client), medium-high (host).
- **What the player sees:**
  - *Client, host drops mid-match:* you land on the **title screen**. The text "Conexão com o anfitrião
    perdida" is set but sits on the hidden online screen.
  - *Host, client drops mid-match:* the banner "O OUTRO JOGADOR SAIU" is raised on a HUD that was just
    hidden, so you never see it. You land on the title while **still hosting**, with the code and
    connection still open.
- **Evidence:** `NetSession.cs:196` calls `QuitToMenu()` and then `RaiseBanner(...)`. `QuitToMenu` →
  `SetState(Menu)` → `GameUI.Refresh`, which clears the banner and hides the HUD (`GameUI.cs:426,431`)
  and shows `title` because no menu screen is active (`:423`). Client: `NetSession.cs:201-205` →
  `QuitToMenu` → same `:423` path. Compare with `ToMenu` (`GameUI.cs:368`), which shows `online` on
  purpose.
- **Fix:** in `GameUI.Refresh`, when entering `Menu` and `NetSession.Status` was set by a disconnect
  (add `NetSession.LastDropReason`), show `online` instead of `title`. Put the reason in `onlineStatus`
  using an **error color** (U9). Host: also hide the title's other buttons while hosting, or call
  `Shutdown()`. Strings:
  - client: `"O anfitrião saiu da partida. Entre de novo com um código novo."`
  - host: `"O outro jogador saiu. Seu código continua valendo: K7Q2XA"` (or `"…Seu IP continua valendo."`)
- **Acceptance:** NetTest: client disconnects mid-`Playing`, then the host's active screen is `Online`
  and `onlineStatus.text` contains "saiu". Host shuts down mid-match, then the client's active screen is
  `Online` (not `Title`) and the status contains "anfitrião".
- **Effort:** S.

### U8. Esc on the host's setup screen goes to the title without closing the session
- **Severity:** major. **Confidence:** high.
- **What the player sees:** the host presses Esc on `ONLINE · ANFITRIÃO` setup and gets the title
  screen, but the session stays open and the client keeps waiting on "aguardando o anfitrião começar…".
  If the host then clicks `1 JOGADOR`, a local game is set up while online. The `VOLTAR` button handles
  this correctly; Esc doesn't.
- **Evidence:** `GameUI.cs:507` `if (setup.activeSelf && Input.GetKeyDown(KeyCode.Escape)) { setup.SetActive(false); title.SetActive(true); ... }`.
  Compare the button at `:123` (`if (NetSession.Online) { LeaveOnline(); return; }`).
- **Fix:** make every Esc handler call the same method as that screen's VOLTAR button. Extract
  `BackFromSetup()`, `BackFromRobots()` and `BackFromOnline()` and use them in both places. Better
  still, map Esc to the UI `Cancel` axis and call the active screen's back action.
- **Acceptance:** NetTest: the host is on setup with a peer connected, Esc is pressed, and then
  `NetSession.Online == false` and the online screen is active.
- **Effort:** S.

### U9. Online error messages are raw English exceptions and don't say what to do
- **Severity:** major. **Confidence:** high (text), medium (exact Relay error types).
- **What the player sees:**
  - Wrong code or no internet: `"Código inválido ou sem conexão: <English exception text, up to 90 chars>"`.
    One message covers two different problems.
  - Host failure: `"Falha ao criar a partida: <English text>"`.
  - `"IP inválido"`, `"Falha ao conectar"`, `"Não foi possível abrir a porta 7777"`: none says what to
    try next.
  - Empty field + ENTRAR: the game calls the Relay service with an empty code (`"Entrando com o código …"`)
    and then fails.
  - IP join to a machine that isn't hosting: after a timeout you get `"Conexão com o anfitrião perdida"`,
    although you never connected.
  - Every status line, errors included, uses the same cyan as success (`GameUI.cs:202`).
- **Evidence:** `NetSession.cs:113,133,137,80,150,153,203`. `JoinAuto` doesn't check for an empty field
  (`:140-144`). The brand rule: "Errors that say what to do: *Não deu para conectar. Confira o código e
  tente de novo.*" (`brand-guide.md` §2 Tone).
- **Fix:** in `NetSession`, keep the exception only in `Debug.LogWarning` and map it to PT-BR. Catch
  `Unity.Services.Relay.RelayServiceException` and check `Reason` for a join code that wasn't found
  (please check the exact enum name in the installed package), and treat
  `Unity.Services.Core.RequestFailedException` with a transport/network error code as no internet.
  Add `public static bool StatusIsError`, and have `RefreshOnline` color the label Centelha `#FFE14D`
  when it's set (the guide allows short warning text in Centelha) or white otherwise. Track
  `everConnected` on the client to tell a failed connect from a drop. Strings:
  - empty field: `"Digite o código que o anfitrião mostrou (6 letras e números)."`
  - code not found: `"Código não encontrado. Confira as 6 letras com o anfitrião e tente de novo."`
  - no internet: `"Sem conexão com a internet. Confira o Wi-Fi e tente de novo."`
  - host failed: `"Não deu para criar a partida agora. Tente de novo em alguns segundos."`
  - bad IP: `"IP inválido. Use o formato 192.168.0.10, ou entre com o código."`
  - port busy: `"A porta 7777 está em uso. Feche outra cópia do jogo ou use HOSPEDAR (CÓDIGO)."`
  - IP timeout (never connected): `"Ninguém respondeu nesse IP. Confira se o anfitrião clicou em HOSPEDAR NA REDE."`
  - full: keep `"Partida cheia"` → `"Essa partida já tem dois jogadores."`
- **Acceptance:** NetTest (extends "a bad IP is refused"): `JoinAuto("")` sets a status containing
  "Digite o código" without calling Relay, and `StatusIsError` is true. `Join("999.1.1.1")` gives the bad
  IP string. No status string contains ASCII-only English words such as "Exception", "Not Found" or
  "Request".
- **Effort:** M.

### U10. Online setup and robot hints describe split-screen controls
- **Severity:** minor. **Confidence:** high.
- **What the player sees:** online, the host's setup hint reads `"AZUL (embaixo): W A S D · VERMELHO (em
  cima): setas"`, and the robot screen reads `"Ferramenta: AZUL Espaço · VERMELHO Enter"`. Online there
  is no split screen, and each player drives with WASD **or** the arrows and uses Space **or** Enter.
- **Evidence:** `OnNetChanged` sets `GameConfig.players = Two` (`GameUI.cs:259`), so `RefreshSetup` takes
  the 2P branches (`:394, :404-406`). Online input uses both key sets (`MatchManager.cs:222-223`,
  `NetSession.cs:369-371`).
- **Fix:** in `RefreshSetup`, add an `NetSession.Online` branch before the others:
  `setupHint = "Online: cada um no seu computador · dirija com W A S D ou setas · Espaço: ferramenta"`,
  and the robot hint (host) `"Espaço ou Enter: ferramenta"`. Client: `"Arena: Gelo · 2 x 2 · 2 min ·
  3 gols por período · aguardando o anfitrião começar…"` (add minutes and goals, which the client never
  sees now).
- **Acceptance:** NetTest: host setup hint contains "Online" and not "embaixo".
- **Effort:** S.

### U11. The title screen shows the old name and an inaccurate subtitle
- **Severity:** major (first thing every player and every screenshot shows). **Confidence:** high.
- **What the player sees:** `OMEGA` / `HOCKEY` in big letters, and the subtitle `"Robôs no gelo · melhor
  de 3 períodos"`. Only one of the three arenas is ice (Clássica, Gelo, Fábrica), and the game is
  PUCKBOTS.
- **Evidence:** `GameUI.cs:78-80`. Brand: `brand-guide.md` §1, which requires PUCKBOTS with the subtitle
  "Hóquei de robôs" under it on the title screen. Already prepared in
  `Brand/cmo/asset-alignment/ui-identity.patch` (priority 1 in `ui-identity.md` §7).
- **Fix:** apply that patch's title part: `"PUCKBOTS"` (or the logo image when it's final), the subtitle
  `"Hóquei de robôs"`, and a third line in `Dim`: `"Vença 2 de 3 períodos."` (matches the landing page's
  "vença 2 de 3 períodos").
- **Acceptance:** MatchTest `MenuThenSetupScreens`: no `Text` under `Title` contains "OMEGA" or "gelo";
  one contains "PUCKBOTS".
- **Effort:** S (the patch exists).

### U12. Setup shows raw tuning numbers to new players
- **Severity:** minor. **Confidence:** medium (judgment).
- **What the player sees:** `Velocidade 1400` (range 600–2600 in steps of 100) and `Rotação 6`
  (range 2–12) have no units or meaning. They sit beside Volume and the match rules in one 9-row panel
  before the first match.
- **Evidence:** `GameUI.cs:113-114`, defaults `mostradado.cs:8-9`. Also flagged in `ui-identity.md` §7
  "Setup knobs as words or bars".
- **Fix:** show words. Velocidade: 1000 `"Lenta"`, 1400 `"Normal"`, 1800 `"Rápida"`, 2200 `"Turbo"`.
  Rotação: 4 `"Suave"`, 6 `"Normal"`, 9 `"Rápida"`. Step between those presets. Move Velocidade,
  Rotação and Volume to an `OPÇÕES` screen (U14) so setup shows only Modo, Formato, Arena,
  Dificuldade, Minutos and Gols.
- **Acceptance:** setup row values match `^(Lenta|Normal|Rápida|Turbo)$`. The setup panel has at most
  6 rows plus the hint.
- **Effort:** S.

### U13. Pause has two options and quits with no confirmation
- **Severity:** minor. **Confidence:** high.
- **What the player sees:** `PAUSADO` with only `CONTINUAR` and `SAIR PARA O MENU`. One press (Enter on
  a stray focus) throws away the match, or the whole tournament run. There is no restart, controls or
  volume option.
- **Evidence:** `GameUI.cs:323-332`. `ToMenu` doesn't ask first (`:366-370`).
- **Fix:** buttons `CONTINUAR`, `REINICIAR PARTIDA` (`mm.Rematch()` after unpausing), `COMO JOGAR` (U4),
  `OPÇÕES` (U14) and `SAIR PARA O MENU`. The last one asks inline: the label turns into `"CONFIRMAR:
  SAIR?"` for 3 s and a second press quits. In a tournament, use `"SAIR? O torneio volta para a partida 1."`
- **Acceptance:** PlayMode test: pause, press `SAIR PARA O MENU` once, and the state is still `Paused`;
  press again and it's `Menu`.
- **Effort:** S.

### U14. No settings screen, and nothing is saved between launches
- **Severity:** minor (major before a Steam demo). **Confidence:** high.
- **What the player sees:** volume is one master row on the setup screen and can't be reached during a
  match. Every launch resets volume, format, robots and difficulty. There are no music/SFX sliders, no
  fullscreen/resolution option, no rebinding, no gamepad.
- **Evidence:** `GameConfig.cs:11-21` (static defaults). The only `PlayerPrefs` use is `lastHostIP`
  (`GameUI.cs:200,211`). The roadmap plans settings (`docs/roadmap.md:99-101`), and the feedback plan
  wants an `OPÇÕES` screen (`feedback-system.md` §0 table, ticket T3).
- **Fix (now):** add an `OPÇÕES` screen reached from the title and pause. Rows: `Volume geral`,
  `Música`, `Efeitos` (the mixer `MusicVol.mixer` exists), `Tela cheia` (Sim/Não), `Tremer a tela`
  (when shake exists). Save `GameConfig` choices and volumes with `PlayerPrefs` in
  `GameConfig.Save()/Load()`, called on screen close and in `MatchManager.Awake`.
- **Acceptance:** PlayMode test: set the volume to 30 %, reload the scene, and `GameConfig.volume == 0.3`.
- **Effort:** M.

### U15. Text is small and some of it fails contrast at 1280×720
- **Severity:** minor. **Confidence:** high (sizes), medium (live contrast over the 3D scene).
- **What the player sees, at 720p:** robot stats 22 → **15 px**, HUD team labels `VERMELHO`/`AZUL`
  18 → **12 px**, white at 85 % opacity on red and blue (3.5:1 and 3.0:1, which fail AA per
  `brand-guide.md` §3), period text 20 → 13 px, the `Esc: pausar` hint 22 → 15 px at **55 %** white with
  no backing, over a bright floor on Gelo. The join field placeholder is 35 % white.
- **Evidence:** `GameUI.cs:162, 298-299, 303, 319, 197`. The brand guide sets the HUD tag minimum at
  18–22 and caption 18 at reference size, and says the HUD labels must switch to Marinho.
- **Fix:** HUD labels 22, color Marinho `#0A1221` (as in `ui-identity.patch`). Period text 24. Put the
  hint on a small `Bg` pill at 85 % white. Stats 24. Placeholder 60 % white. Lowest size anywhere in
  `GameUI`: 22.
- **Acceptance:** EditMode/PlayMode check over every `Text` under `UI Canvas`: `fontSize >= 22`, and no
  `Text` with alpha < 0.6. Screenshot at 1280×720 on Gelo is readable (PROBE_DIR shots already exist in
  MatchTest).
- **Effort:** S.

### U16. Robot select doesn't fit 4:3 screens
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** on 4:3 or 5:4 displays (1024×768, some projectors), the robot screen's
  1760-wide panel is cut off at the sides. 16:9 and 16:10 (Steam Deck 1280×800) fit.
- **Evidence:** `GameUI.cs:132` (panel 1760 wide). At 1024×768 with match 0.5 the visible reference
  width is about 1663.
- **Fix:** set `scaler.matchWidthOrHeight = 1` when `Screen.width / (float)Screen.height < 1.6f`, or make
  the panel 1600 wide with team columns at 740.
- **Acceptance:** Game view at 1024×768: both team columns and the buttons are fully on screen.
- **Effort:** S.

### U17. "2 JOGADORES" doesn't say it means split screen on one keyboard
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** the landing page promises "um amigo na tela dividida", but the title says
  only `2 JOGADORES`. Online players may click it by mistake, because `ONLINE` is also two players.
- **Evidence:** `GameUI.cs:82-84`; landing `Brand/web/landing/index.html` ("Contra a IA · um amigo na
  tela dividida · online com código").
- **Fix:** add a small second line under each title button (`Dim`, 22): `1 JOGADOR` → `"contra o
  computador"`, `2 JOGADORES` → `"mesmo teclado, tela dividida"`, `ONLINE` → `"com um código"`.
- **Acceptance:** title has three captions visible.
- **Effort:** S.

### U18. "JOGAR" on setup doesn't start a match
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** `JOGAR` opens another screen. Then `COMEÇAR` starts. Two "go" words in a
  row make the second screen look like a mistake.
- **Evidence:** `GameUI.cs:124` (`"JOGAR"` → `OpenRobots`), `:176` (`"COMEÇAR"` → `Play`).
- **Fix:** setup button `"ESCOLHER ROBÔS"`. Robot button `"COMEÇAR PARTIDA"`. Keep the old object names
  for tests or update them.
- **Acceptance:** setup screen has no button labeled `JOGAR`.
- **Effort:** S.

### U19. Result screen is thin, and there's no way to change robots for a rematch
- **Severity:** minor. **Confidence:** high.
- **What the player sees:** `VITÓRIA!` and then `"Períodos   1  –  2"` (red first, even though in 1P
  you are blue), then arena and difficulty. No goals per period, no way to change robots before
  `JOGAR DE NOVO`, which reuses the same picks. To change robots you go `MENU` → title → setup → robots
  (3 more clicks). An online client sees only `MENU`, with no "the host can start a rematch" message.
- **Evidence:** `GameUI.cs:459, 467-470`. `Rematch()` → `StartMatch()` (`MatchManager.cs:310`).
- **Fix:** subtitle `"Períodos: Você 2 x 1 Computador"` (1P), `"AZUL 2 x 1 VERMELHO"` (2P/online), using
  the brand's `x` rule (§2). Add one line per period: `"1º 3 x 1 · 2º 0 x 3 · 3º 2 x 1"` (store goals per
  period in `MatchManager.EndPeriod`). Add a `TROCAR ROBÔS` button that opens `robots`. Online client
  line: `"Aguardando o anfitrião: ele pode começar a revanche."`
- **Acceptance:** after a 2-1 match in 1P, `resultSub.text` contains `" x "` and "Você".
- **Effort:** S.

### U20. The status line shows IPs too early, and "COPIAR IP" can copy a string the join field rejects
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** opening ONLINE immediately shows `"Seu IP: 192.168.0.5 / 10.211.55.2"`
  before the player has picked anything. With more than one network adapter (VPN, VM), `COPIAR IP`
  copies `"a / b"`. Pasted on the other machine, that isn't a valid IP, so it's treated as a code and
  fails. The code itself is small text inside a sentence.
- **Evidence:** `GameUI.cs:219`. `NetSession.LocalIP()` joins addresses with `" / "`
  (`NetSession.cs:404`). `ShareText` copies it as is (`GameUI.cs:242`). `JoinAuto` uses
  `IPAddress.TryParse` (`NetSession.cs:143`).
- **Fix:** start with an empty status, or `"Crie uma partida ou digite um código."` Copy only the first
  private IPv4 (prefer 192.168.*, then 10.*). Show the join code alone in a large label (size 72,
  white, letters spaced), with `"Passe este código para o outro jogador."` under it. Have `JoinAuto`
  trim at the first space or `/`.
- **Acceptance:** with `LocalIP()` stubbed to return two addresses, `ShareText()` returns one parseable
  IP.
- **Effort:** S.

### U21. Online connecting has no cancel or busy state
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** after `ENTRAR` or `HOSPEDAR (CÓDIGO)`, the buttons look the same and clicks
  are ignored without feedback while `Busy`. Waiting on `"Conectando a 1.2.3.4…"` has no `CANCELAR`.
  VOLTAR works, but it leaves the screen.
- **Evidence:** `NetSession.cs:99,119` (`if (Busy) return;`). `GameUI.RefreshOnline` doesn't read `Busy`
  (`GameUI.cs:230-239`).
- **Fix:** in `RefreshOnline`, set the host and join buttons' `interactable = !NetSession.Busy &&
  !NetSession.Online`. While connecting, show a `CANCELAR` button that calls `Shutdown()` and sets the
  status to `"Cancelado."`. Animate the dots on `"Conectando…"`.
- **Acceptance:** while `Busy`, the `ENTRAR Button` is not interactable.
- **Effort:** S.

### U22. Copy and tone are slightly off the brand guide
- **Severity:** minor. **Confidence:** high.
- **Evidence and fixes:**
  - The period score uses an en dash: `"Períodos   1  –  2"` (`GameUI.cs:459`). The brand rule is
    "3 x 2". → `"Períodos: 1 x 2"` (see U19).
  - The status `"Conectado! Escolha seus robôs (VERMELHO)."` (`NetSession.cs:186`) spends an
    exclamation mark on a non-moment. → `"Conectado. Você é o VERMELHO: escolha seus robôs."`
  - `"Jogador conectado"` (`NetSession.cs:183`) → `"Jogador conectado. Ajuste a partida e clique em ESCOLHER ROBÔS."`
  - `"O outro jogador saiu. Aguardando…"` → see U7.
  - `"Torneio"` in game vs `"Campeonato"` on the landing page. Pick one (suggest **Torneio** in both).
  - Over-limit warning uses hard-coded `#ff6b6b` (red team color as "danger", which `brand-guide.md` §3
    forbids): `GameUI.cs:169` → Centelha text `"Peso do time: 23 / 20 kg. Troque um robô mais pesado."`
  - `"Robôs no gelo"` → see U11.
  - Ômega's description reads `"Espaço/Enter chuta"` (`omega.asset:17`), but the claw releases and
    shoots only while holding the puck. Align it with U5.
- **Acceptance:** grep under `Assets/scripts`: no `" – "` between digits in UI strings, no `#ff6b6b`, and
  at most one `!` per non-shout string.
- **Effort:** S.

### U23. Team identity and period dots depend on color
- **Severity:** minor. **Confidence:** medium.
- **What the player sees:** the period-won dots (`GameUI.cs:306-310`) are 16-unit circles told apart only
  by color and by which side of the clock they sit. Red and blue differ by 1.18:1 in luminance
  (`brand-guide.md` §3), and the guide says they must never be told apart by color alone.
- **Fix:** put the dots inside the team boxes, under the score, or draw them as hollow vs filled.
  Add a small `"PERÍODOS"` label. Long term: a colorblind team-color option (roadmap).
- **Acceptance:** grayscale screenshot: you can still tell how many periods each side has won.
- **Effort:** S.

---

## Top 5 by impact for the effort

1. **U2 + U3, keyboard menus (S + S).** Arrow keys do nothing in menus, and focus can't be seen. One
   short change fixes navigation for every keyboard-only player.
2. **U5, explain tools in robot select (S).** Show the written descriptions and a one-line tool sentence,
   and say Trator and Ímã are passive. This stops "Space doesn't work" on the first match.
3. **U1, way out of an online match (M).** Right now the only exit is quitting the app, and the HUD
   suggests Esc works.
4. **U7 + U8 + U9, online drop paths and errors (S + S + M).** Players should always land on the online
   screen with a PT-BR reason and a next step, never a raw English exception or a silent title screen.
5. **U4, controls card on the countdown plus COMO JOGAR (M).** This teaches controls in the moment the
   player needs them, using the rules panels the brand team already drew.

Close runner-up: **U11** (title says OMEGA HOCKEY). The patch already exists, so it is nearly free.

---

## Verification, 2026-11-27 (Sprint 1, branch `ux/sprint-1`)

How: I read `git diff refactor/structure...ux/sprint-1` in `.claude/worktrees/ux-sprint-1` and the new
`Assets/Tests/UITest.cs`. I didn't build, run Unity or run the tests, because a dev was fixing compile
errors at the time. A PASS means the code meets my acceptance check and a test covers it. Line numbers
refer to the `ux/sprint-1` files.

| Finding | Verdict | Evidence |
|---|---|---|
| U1 leave an online match | **PASS** | Online, `TogglePause` opens and closes a non-pausing overlay (`MatchManager.cs:362`). The pause panel becomes `MENU` with `SAIR DA PARTIDA`, and `SAIR PARA O MENU` is hidden online (`GameUI.cs:455,557-559`). The HUD hint reads `"Esc: menu"` online (`:559`). `LeaveMatchOnline` shuts the session down and lands on the online screen (`:253-260`). Driving keys stop while the menu is open (`IRobotInput.cs:18-21`, `NetSession.cs:377`). Test: `UITest.OnlineEscOpensMenuWithoutStoppingAndLeaves`. |
| U2 arrow/WASD menu keys | **PASS** | Two new axes, `UI Horizontal` (arrows + a/d) and `UI Vertical` (arrows + w/s), plus Space added as a second `Submit` axis (`InputManager.asset` tail, `:349`). The input module uses them (`GameUI.cs:75`). Tests: `MenuAxesExist`, `MenusUseTheirOwnAxesAndShowFocus`. |
| U3 visible focus | **PASS** | `colorMultiplier = 1` and normal color 0.8 (`GameUI.cs:684`). A 4 px ring (white on cyan buttons, cyan on the others) plus a 1.04 scale, shown only on the selected button (`:687`, `SelectionRing.cs`). Any nav or Submit key restores a lost selection (`GameUI.cs:647`, `RestoreSelection`). Test covers it. |
| U5 tools explained | **PASS** | A tool line on every slot (`GameUI.cs:180`) from `Tools.Hint` (`RobotSpec.cs:47-55`), with Pá and Ímãs marked passive. Stats are now in words. The hint is now `"Espaço: usar a ferramenta (Trator e Ímã são passivos)"` (`GameUI.cs:518`). Tests: `EveryRobotHasAToolHint`, `RobotSelectShowsToolLineAndPassiveLabel`. Copy nit N3. |
| U6 (tool part) HUD tool chip | **PASS** (local and host) | One chip per local player, in the bottom-left of that player's view. It shows the tool name and PRONTO / RECARGA / DISCO PRESO / SEM DISCO / passiva, with a fill bar (`GameUI.cs:385-444`). Test: `ToolChipShowsCooldownAndPassive`. The online client sees only the tool name, with no status or bar, because the host runs the tools (`:436`). OK for now; noted as N6. |
| U7 drop reason shown | **PASS** | `LastDropReason` is set by `OnDisconnected` for both host and client (`NetSession.cs:197,206-208`). `Refresh` sends you to the online screen with that reason shown as a warning (`GameUI.cs:541`, `ShowDropReason :295`). The host keeps hosting and sees `"Seu código continua valendo: …"`. A failed connect now says `"Não deu para conectar. Confira o código ou o IP e tente de novo."` Tests: `HostSeesWhyTheMatchEnded`, `ClientSeesThatTheHostLeft`. |
| U8 Esc on host setup | **PASS** | Esc and VOLTAR call the same `BackFromSetup` / `BackFromRobots` / `BackFromOnline` (`GameUI.cs:263-282,641-645`). Test: `EscOnHostSetupClosesTheSession` (it calls `BackFromSetup` directly, not a real key press). |
| U11 title | **PASS** | `"PUCK<color=#21D4ED>BOTS</color>"`, `"Hóquei de robôs"`, `"Vença 2 de 3 períodos."` (`GameUI.cs:95-97`). Test: `TitleShowsPuckbots`. Brand nit N5. |
| G4 (label) passive tools | **PASS** | `"passiva"` / `"passivos"` in robot select and on the chip (`RobotSpec.cs:51,53`, `GameUI.cs:434`). Case nit N4. |
| G10 HUD order matches the scoreboard | **PARTIAL** | The HUD now has blue on the left and red on the right, period dots included (`GameUI.cs:353-371`), matching `ScoreboardDisplay` ("blue on the viewer's left"). Robot select already had blue first. **The result screen still puts red first:** `"Períodos   " + mm.periodsRed + "  –  " + mm.periodsBlue` (`GameUI.cs:591`). After the change the player sees blue–red during the match and red–blue at the end. |

### Must fix before merge
1. **G10 result order (S).** `GameUI.cs:591` → `resultSub.text = "Períodos: AZUL " + mm.periodsBlue + " x " + mm.periodsRed + " VERMELHO";`
   This also applies the brand's `x` rule (U19, U22). In 1P: `"Períodos: Você " + periodsBlue + " x " + periodsRed + " Computador"`.
   Check: after a 2-1 blue win, `resultSub.text` starts with `"Períodos: AZUL 2 x 1"` or `"Períodos: Você 2 x 1"`.
2. **N1, Space is now Submit, and Space is also the tool key (S).** When `Result` opens, focus goes to
   `PRÓXIMA PARTIDA` / `JOGAR DE NOVO` (`GameUI.cs:562`). A player tapping turbo or kick at the end
   restarts at once and never reads the result. Enter, red's tool key, already had this problem. Fix: in
   `Refresh` when entering `Result`, make the result buttons non-interactable for 0.8 s of unscaled time
   (or wait to call `Select(result)` until then). Do the same for `pause` when it opens online, because
   the match keeps running under the overlay. Check: PlayMode test sends Submit 0.1 s after `Result` and
   the state stays `Result`.

### New issues (should fix, not blocking)
- **N2: switch banner spam (minor, S).** Every Tab or Shift shows `"ROBÔ 2"` / `"AZUL · ROBÔ 2"` as the
  110 px center banner for 2 s (`MatchManager.cs:270`). In 3x3 people switch often, so this covers the
  middle of the screen and can replace a `GOL` banner that is still showing. Move it to a small tag on the
  player's tool chip (for example `"ROBÔ 2"` on the chip for 1 s), or use a smaller label at the bottom.
- **N3: 2P robot select says "Espaço" for red (minor, S).** The tool lines (`RobotSpec.cs:49-52`) always
  name Espaço, but red uses Enter in 2P (`GameUI.cs:519`). Pass the key in: `Tools.Hint(tool, key)`, where
  `key` is `"Enter"` for red in 2P and `"Espaço"` otherwise.
- **N4: chip case (minor, S).** The status words are caps (`PRONTO`, `RECARGA`, `DISCO PRESO`) next to
  lowercase `passiva` / `passivos` (`GameUI.cs:434`). Use `"PASSIVA"` / `"PASSIVOS"`, which needs a
  matching test change in `ToolChipShowsCooldownAndPassive`.
- **N5: title split color (minor, nit).** `BOTS` in Ciano reads as a two-part name. The brand guide also
  keeps Ciano for the puck and doesn't allow splitting the typed name (§1, §3). Until the logo image
  arrives, use white `"PUCKBOTS"` as one word.
- **N6: online client chip (minor, M).** The client sees only the tool name. Add the tool state (cooldown
  fraction, holding) to the snapshot so the chip works for the joiner. That can wait for a later sprint.
- **N7: overlay gives no warning that the match goes on (minor, S).** Under the `MENU` title add
  `"A partida continua. Seu robô fica parado."` (Dim, 24). This matters because driving input is zeroed
  while the menu is open. Also, Tab/Shift still switch robots under the overlay (`NetSession.cs:227`,
  `MatchManager.cs:388`); skip both while `OverlayOpen`.
- **N8: one Esc leaves the session on the client's robot screen (minor, judgment).** `BackFromRobots`
  now runs on Esc for the client and drops them online at once. That's consistent with VOLTAR, but one
  stray key ends the session. Fine to keep. Revisit if playtests show accidental leaves.
- **N9: client drop text mentions a code after an IP game (minor, S).** `"Entre de novo com um código
  novo."` (`NetSession.cs:207`) is wrong after an IP join. Use `"O anfitrião saiu da partida. Peça um
  código novo (ou o IP) e entre de novo."`. The host's `"Seu IP continua valendo: a / b"` still shows
  several addresses (U20).

Checked with no problem found: 3x3 robot select fits. Per column: 48 head + 3 × (64 row + 30 tool +
28 stats) + 40 budget + 60 spacing = 514 of 570. The panel column needs 824 of 840. The longest tool line
(about 57 characters at size 24) and stats line (about 66 characters at size 22) fit in the 800-wide
column at 16:9 and 16:10; 4:3 is still U16. Typing in the code field doesn't trigger menu navigation:
while the field has focus it consumes the update event, so the module doesn't send move or submit. Esc
handling no longer chains through two screens in one frame (one `if/else` at `GameUI.cs:641-645`).
