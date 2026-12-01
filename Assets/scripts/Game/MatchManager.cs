using System;
using UnityEngine;

// Runs a match: best of 3 periods. A period ends when its clock runs out or a team reaches
// GameConfig.goalsPerPeriod; the team with more goals wins it, a tie goes to sudden death: 90 s
// (SuddenDeathTime) on the clock, the next goal wins; at time the team with more shots on goal in
// the period wins, and level shots mean a new face-off and another 90 s.
// The first team to win 2 periods wins the match. The puck reports goals with ScoreGoal;
// GoalsRed / GoalsBlue hold the current period's goals.
public class MatchManager : MonoBehaviour
{
    public enum State { Menu, Countdown, Playing, GoalPause, PeriodBreak, Paused, Result }
    public enum Team { Red = 0, Blue = 1 }

    public static MatchManager Instance { get; private set; }

    public State state { get; private set; } = State.Menu;
    public int period { get; private set; }          // 1..3
    public int periodsRed { get; private set; }
    public int periodsBlue { get; private set; }
    public float clock { get; private set; }          // seconds left in the period
    public bool suddenDeath { get; private set; }
    public float stateTime { get; private set; }      // seconds since state changed
    public Team? matchWinner { get; private set; }
    public int GoalsRed { get; private set; }
    public int GoalsBlue { get; private set; }
    // Shots on goal in the current period (host; the sudden death tiebreak). See TrackShots.
    public int ShotsRed { get; private set; }
    public int ShotsBlue { get; private set; }
    public int SuddenDeathRounds { get; private set; }   // 90 s rounds started in this period's sudden death

    // UI hooks.
    public event Action<string, Color> Banner;
    public event Action StateChanged;
    public event Action<Team> GoalScored;   // after the score went up (any state; only Playing starts a goal pause)

    public static readonly Color RedColor = new Color(0.95f, 0.30f, 0.30f), BlueColor = new Color(0.30f, 0.58f, 1f);

    SceneRefs refs;
    GameObject jogando, red, blue, puckGo;
    Camera redCam, blueCam, menuCam;
    Rect redRect, blueRect;
    AIRobotInput ai;
    Vector3 redStart, blueStart; Quaternion redRot, blueRot;

    // 3x3: robots [0] are the scene's robots, [1] and [2] are copies. human[t] = index the
    // team's player drives (-1 = all AI, e.g. red in 1 Player).
    readonly GameObject[][] teams = new GameObject[2][];
    readonly int[] human = new int[2], attacker = { -1, -1 };
    Transform arena, placar; Vector3 placarPos; Light[] floods; Vector3[] floodPos;
    public int RobotsPerTeam => GameConfig.RobotsPerTeam;
    public GameObject[] TeamRobots(Team t) => teams[(int)t];
    public int HumanIndex(Team t) => human[(int)t];
    public GameObject Puck => puckGo;
    public void RaiseBanner(string text, Color c) => Banner?.Invoke(text, c);
    State beforePause;
    float menuAngle;
    AudioSource music; float musicVolume = 0.7f;
    int lastBeep;

    // A new period (and sudden death) counts 3 s; after a goal ("2, 1, VALENDO") and after the puck
    // left the rink the face-off counts 2 s.
    public const float CountdownTime = 3f, GoalCountdownTime = 2f, FaceoffCountdownTime = 2f;
    public const float SuddenDeathTime = 90f;
    // Period break: the winner's banner first, then the score in periods (both as Banner events, so
    // the online joiner gets them too).
    public const float PeriodsBannerAt = 1.5f;
    // Brand copy: scores take "x", blue first.
    public const string PeriodsPrefix = "PERÍODOS: ";
    public static string PeriodsText(int blue, int red) => PeriodsPrefix + "AZUL " + blue + " x " + red + " VERMELHO";
    const float GoalPauseTime = 2.2f, DecidingGoalPauseTime = 3.5f, PeriodBreakTime = 3.5f, AfterGoalBreakTime = 2.5f;
    // After a period-winning goal the celebration already happened in the goal pause: a shorter break.
    float periodBreak = PeriodBreakTime;
    public float PeriodBreakLength => periodBreak;
    // A goal that wins the period (or the match) still gets its goal pause, a longer one; the period
    // ends when the pause does, so the buzzer and the period banner don't land on top of the horn.
    Team? pendingWinner; float goalPause = GoalPauseTime;
    // Length of the current countdown (the HUD counts it down; the online joiner gets it from Ev.Faceoff).
    public float CountdownLength { get; private set; } = CountdownTime;
    public int Faceoffs { get; private set; }   // out-of-rink face-offs (tests)
    public const string PuckOutText = "DISCO FORA";

    void Awake()
    {
        Instance = this;
        if (!GetComponent<NetSession>()) gameObject.AddComponent<NetSession>();
        Banner += (t, c) => NetSession.SendEvent(NetSession.Ev.Banner, t, c);   // host -> joiner
        refs = SceneRefs.Current;
        if (!refs) throw new Exception("MatchManager: no SceneRefs in the scene (add one to 'Game' and run Puckbots > Wire Scene References)");
        refs.Require();
        jogando = refs.arenaRoot.gameObject;
        red = refs.redRobot; blue = refs.blueRobot; puckGo = refs.puck.gameObject;
        redCam = red.GetComponentInChildren<Camera>(true); blueCam = blue.GetComponentInChildren<Camera>(true);
        redRect = redCam.rect; blueRect = blueCam.rect;
        redStart = red.transform.position; redRot = red.transform.rotation;
        blueStart = blue.transform.position; blueRot = blue.transform.rotation;
        menuCam = refs.menuCamera;
        if (!red.TryGetComponent(out ai)) ai = red.AddComponent<AIRobotInput>();
        ai.puck = puckGo.transform;
        ai.enabled = false;
        arena = refs.arena;
        puckGo.transform.SetParent(jogando.transform, true);   // the rink stretches in 3x3, the puck doesn't
        if (refs.scoreboard) { placar = refs.scoreboard; placarPos = placar.position; }
        var lights = refs.lighting;
        floods = lights ? System.Array.FindAll(lights.GetComponentsInChildren<Light>(true), l => l.type == LightType.Spot) : new Light[0];
        floodPos = System.Array.ConvertAll(floods, l => l.transform.position);
        teams[0] = new[] { red, Clone(red, 2), Clone(red, 3) };
        teams[1] = new[] { blue, Clone(blue, 2), Clone(blue, 3) };
        for (int t = 0; t < 2; t++) markers[t] = MakeMarker(t);
        AudioListener.volume = GameConfig.volume;
        Rink.Scale = Vector2.one;               // arena decorations are built at the scene's size
        if (arena) arena.localScale = Vector3.one;
        SetupRealSizeGoals();
        ArenaTheme.Apply(GameConfig.arena);
        ApplyFormat();
        GameSfx.Init(gameObject);
        global::Puck.OutOfPlay += OnPuckOut;
        music = refs.music;
        if (music) { music.loop = true; musicVolume = music.volume; if (!music.isPlaying) music.Play(); }
        Settings.Changed += ApplyMusicVolume;
        EnterMenu();
    }

    void OnDestroy() { Settings.Changed -= ApplyMusicVolume; global::Puck.OutOfPlay -= OnPuckOut; if (Instance == this) Instance = null; RobotMotor.Frozen = false; Time.timeScale = 1f; }

    static GameObject Clone(GameObject src, int n)
    {
        var c = Instantiate(src, src.transform.parent);
        c.name = src.name + " " + n;
        c.SetActive(false);
        return c;
    }

    // 1x1, 2x2 or 3x3 robots a side, always on the big rink. Called on start, from the setup screen and per match.
    public void ApplyFormat()
    {
        Rink.Scale = Rink.BigScale;
        if (arena) arena.localScale = new Vector3(Rink.Scale.x, 1f, Rink.Scale.y);
        Rink.ApplyKeeps();
        RinkBuilder.Rebuild();
        // Scoreboard: hung from the roof above the far boards, facing the rink (no room for its pole).
        if (placar)
        {
            placar.gameObject.SetActive(true);
            var sb = placar.GetComponent<ScoreboardDisplay>();
            var hang = new Vector3(Rink.Center.x, ScoreboardDisplay.HangHeight, Rink.MaxZ + ScoreboardDisplay.HangOutside);
            if (sb) sb.HangAt(hang); else placar.position = placarPos;
        }
        for (int i = 0; i < floods.Length; i++) { var f = floodPos[i]; floods[i].transform.position = Rink.W(f.x, f.z, f.y); }
        for (int t = 0; t < 2; t++)
            for (int i = 1; i < 3; i++) teams[t][i].SetActive(i < RobotsPerTeam);
        ApplyLoadouts();
        ResetRobots(); ResetPuck();
    }

    // Goals keep their real size on the stretched rink: each scoring trigger moves under its goal
    // model, and the models undo the stretch. Board pieces fill the gap the stretched end-board
    // opening leaves beside a goal.
    void SetupRealSizeGoals()
    {
        foreach (var (vis, trig) in new[] { (refs.redGoalVisual, refs.redGoal.transform), (refs.blueGoalVisual, refs.blueGoal.transform) })
        {
            trig.SetParent(vis, true);
            Rink.KeepSize(vis);
        }
        // Rounded boards and floor, generated per rink size (the scene's stretched boards and
        // square floor are retired; the floor plane keeps only its collider).
        var boards = refs.boards; var plane = refs.floor;
        var boardsCol = boards.GetComponent<Collider>();
        RinkBuilder.Setup(jogando.transform, plane.sharedMaterial, boards.sharedMaterial, boardsCol.sharedMaterial);
        boards.enabled = false; boardsCol.enabled = false;
        plane.enabled = false;
    }

    // Robot picks (GameConfig.blueRobots / redRobots) -> stats, size and tool on each robot.
    public void ApplyLoadouts()
    {
        for (int t = 0; t < 2; t++)
        {
            var ids = GameConfig.Robots(t == 1);
            for (int i = 0; i < 3; i++) RobotLoadout.Apply(teams[t][i], RobotCatalog.Get(ids[i]), i);
        }
    }

    // ---- flow -------------------------------------------------------------------------------

    public void EnterMenu()
    {
        Time.timeScale = 1f;
        jogando.SetActive(true);              // the arena (and crowd) is the menu backdrop
        ResetRobots(); ResetPuck();
        ResetScore();
        pendingWinner = null;
        RobotMotor.Frozen = true;
        foreach (var tm in teams) foreach (var r in tm) if (r.TryGetComponent(out AIRobotInput a)) a.enabled = false;
        SetCameras(menu: true);
        SetState(State.Menu);
        if (NetSession.IsHost && NetSession.Instance) NetSession.Instance.SendConfig();
    }

    public void StartMatch()
    {
        if (GameConfig.kind == GameConfig.Kind.Tournament)
        {
            var s = GameConfig.Ladder[Mathf.Clamp(GameConfig.stage, 0, GameConfig.Ladder.Length - 1)];
            GameConfig.arena = s.arena; GameConfig.difficulty = s.diff;
        }
        ArenaTheme.Apply(GameConfig.arena);
        AudioListener.volume = GameConfig.volume;

        ApplyFormat();
        if (NetSession.IsClient) return;   // the host runs the match
        bool onePlayer = GameConfig.players == GameConfig.Players.One && !NetSession.Online;
        human[0] = onePlayer ? -1 : 0; human[1] = 0;
        attacker[0] = attacker[1] = -1;
        // Difficulty is for the opponent: a player's own AI teammates are at least Médio.
        var diff = GameConfig.difficulty;
        var mates = diff < GameConfig.Difficulty.Medium ? GameConfig.Difficulty.Medium : diff;
        for (int t = 0; t < 2; t++)
            for (int i = 0; i < 3; i++)
            {
                var r = teams[t][i];
                var a = Ai(r); a.puck = puckGo.transform; a.blueTeam = t == 1; a.role = AIRobotInput.Role.Attack;
                a.SetDifficulty(human[t] >= 0 ? mates : diff);
            }
        for (int t = 0; t < 2; t++) Control(t, human[t]);
        SetCameras(menu: false);

        periodsRed = periodsBlue = 0; period = 0; matchWinner = null;
        NextPeriod();
        if (NetSession.IsHost && NetSession.Instance) NetSession.Instance.SendConfig();
    }

    void NextPeriod()
    {
        period++;
        suddenDeath = false; pendingWinner = null; SuddenDeathRounds = 0;
        clock = GameConfig.minutesPerPeriod * 60f;
        ResetScore();
        ShotsRed = ShotsBlue = 0; shotLatch[0] = shotLatch[1] = false;
        Kickoff();
    }

    void Kickoff(float countdown = CountdownTime)
    {
        ResetRobots(); ResetPuck();
        RobotMotor.Frozen = true;
        CountdownLength = countdown;
        NetSession.SendEvent(NetSession.Ev.Faceoff, v: countdown);
        SetState(State.Countdown);
    }

    // The puck left the rink during play: say so, and face off again (robots back on their spots,
    // a short countdown) instead of dropping the puck at centre ice while play goes on.
    void OnPuckOut()
    {
        if (NetSession.IsClient || state != State.Playing) return;   // outside play the puck just goes back on the spot
        Faceoffs++;
        Banner?.Invoke(PuckOutText, Color.white);
        Kickoff(FaceoffCountdownTime);
    }

    // Online joiner: the host's countdown length.
    public void NetCountdown(float seconds) { if (seconds > 0f) CountdownLength = seconds; }

    AIRobotInput Ai(GameObject r) => r.TryGetComponent(out AIRobotInput a) ? a : r.AddComponent<AIRobotInput>();

    IRobotInput Keys(int t)
    {
        if (NetSession.IsHost && t == 0 && NetSession.Instance) return NetSession.Instance.Remote;   // the joiner
        if (GameConfig.players == GameConfig.Players.One || NetSession.Online)
            return new KeyboardRobotInput(new[] { "Horizontal", "Horizontal2" }, new[] { "Vertical", "Vertical2" }, new[] { KeyCode.Space, KeyCode.Return, KeyCode.KeypadEnter });
        var m = teams[t][0].GetComponent<RobotMotor>();
        // Tool key: blue Space, red Enter (Mac keyboards have no right Ctrl).
        var keys = t == 1 ? new[] { KeyCode.Space } : new[] { KeyCode.Return, KeyCode.KeypadEnter, KeyCode.RightControl };
        return new KeyboardRobotInput(new[] { m.horizontal }, new[] { m.vertical }, keys);
    }

    // Team t's player takes robot h (-1 = none); every other active robot of the team is AI.
    void Control(int t, int h)
    {
        human[t] = h;
        for (int i = 0; i < RobotsPerTeam; i++)
        {
            var r = teams[t][i]; var m = r.GetComponent<RobotMotor>(); var a = Ai(r);
            bool me = i == h;
            a.enabled = !me;
            m.input = me ? Keys(t) : a;
        }
    }

    // 3x3: Tab (blue) / right Shift (red) hands the player the teammate nearest the puck.
    public void SwitchRobot(Team team)
    {
        int t = (int)team;
        if (RobotsPerTeam < 2 || human[t] < 0) return;
        int prev = human[t], best = prev; float bd = float.MaxValue;
        for (int i = 0; i < RobotsPerTeam; i++)
        {
            if (i == human[t]) continue;
            float d = Vector3.Distance(teams[t][i].transform.position, puckGo.transform.position);
            if (d < bd) { bd = d; best = i; }
        }
        Control(t, best);
        if (attacker[t] == best) attacker[t] = -1;
        SetCameras(menu: false);
        // Local only: the marker pulses and that player's tool chip reads "ROBÔ n" for a moment
        // (no shared banner, nothing sent to the online peer).
        if (best != prev) switchedAt[t] = Time.unscaledTime;
    }

    // ---- player marker (2x2 / 3x3) -----------------------------------------------------------
    // A team-coloured arrow hovering over the robot each player drives (also on the online joiner,
    // which gets human[] from the snapshots). It pulses a little for 0.5 s after a switch. Each
    // team's marker has its own layer, and that team's cameras cull it: the player never sees their
    // own marker, only the other split-screen view does.
    readonly Transform[] markers = new Transform[2];
    readonly float[] switchedAt = { -10f, -10f };
    public Transform PlayerMarker(Team t) => markers[(int)t];
    public static int MarkerLayer(Team t) { int l = LayerMask.NameToLayer(t == Team.Blue ? "Marker Blue" : "Marker Red"); return l >= 0 ? l : 0; }
    public float SwitchedAt(Team t) => switchedAt[(int)t];   // the HUD chip shows "ROBÔ n" for a moment

    Transform MakeMarker(int t)
    {
        var mesh = RobotParts.M("player marker", f =>
        {
            var tip = Vector3.zero; var c = new Vector3(0, 0.6f, 0);
            var q = new[] { new Vector3(-0.5f, 1f, -0.5f), new Vector3(0.5f, 1f, -0.5f), new Vector3(0.5f, 1f, 0.5f), new Vector3(-0.5f, 1f, 0.5f) };
            for (int i = 0; i < 4; i++) f.Poly(c, tip, q[i], q[(i + 1) % 4]);
            f.Poly(c, q);
        });
        var col = t == 1 ? BlueColor : RedColor;
        var go = new GameObject("Player Marker", typeof(MeshFilter), typeof(MeshRenderer));
        go.layer = MarkerLayer((Team)t);
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = RobotLoadout.Mat(col, 0f, 0.5f, col * 2.5f);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.SetActive(false);
        return go.transform;
    }

    void LateUpdate()
    {
        bool show = state != State.Menu && state != State.Result && RobotsPerTeam >= 2;
        for (int t = 0; t < 2; t++)
        {
            var mk = markers[t]; if (!mk) continue;
            int h = human[t];
            var r = show && h >= 0 && h < RobotsPerTeam ? teams[t][h] : null;
            bool on = r && r.activeInHierarchy;
            if (mk.gameObject.activeSelf != on) mk.gameObject.SetActive(on);
            if (!on) continue;
            float size = Mathf.Abs(r.transform.lossyScale.x);   // 100 per chassis unit
            float pulse = 1f + 0.25f * Mathf.Clamp01(1f - (Time.unscaledTime - switchedAt[t]) / 0.5f);
            mk.SetPositionAndRotation(r.transform.position + Vector3.up * (size * (0.9f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f))),
                                      Quaternion.Euler(0, Time.unscaledTime * 90f, 0));
            mk.localScale = new Vector3(0.5f, 0.6f, 0.5f) * size * pulse;
        }
    }

    // 3x3 roles: the AI nearest the puck attacks (unless the player is nearer), the AI nearest
    // our net defends, the last one supports. A little hysteresis stops the roles flickering.
    void AssignRoles(int t)
    {
        int n = RobotsPerTeam; if (n < 2) return;
        Vector3 p = puckGo.transform.position; p.y = 0;
        Vector3 own = t == 1 ? Rink.BlueGoal : Rink.RedGoal;
        float D(int i) { var q = teams[t][i].transform.position; q.y = 0; return Vector3.Distance(q, p); }
        int near = 0; for (int i = 1; i < n; i++) if (D(i) < D(near)) near = i;
        int cur = attacker[t];
        if (cur < 0 || cur == human[t] || D(near) < D(cur) - 120f) cur = near;
        if (cur == human[t]) cur = -1;
        attacker[t] = cur;
        int defender = -1; float dd = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (i == cur || i == human[t]) continue;
            float d = Vector3.Distance(teams[t][i].transform.position, own);
            if (d < dd) { dd = d; defender = i; }
        }
        for (int i = 0; i < n; i++)
        {
            if (i == human[t]) continue;
            Ai(teams[t][i]).role = i == cur ? AIRobotInput.Role.Attack : i == defender ? AIRobotInput.Role.Defend : AIRobotInput.Role.Support;
        }
    }

    void FixedUpdate()
    {
        if (state != State.Playing && state != State.Countdown) return;
        AssignRoles(0); AssignRoles(1);
        if (state == State.Playing && !NetSession.IsClient) TrackShots();
    }

    // ---- shots on goal -----------------------------------------------------------------------
    // A shot on goal: the puck is in front of a net, within ShotZoneDepth of its mouth, moving at it
    // faster than MinShotSpeed on a line that crosses the mouth (between the posts). It counts as it
    // comes in, so a shot the keeper stops is a shot; a goal always counts as one. One per approach:
    // that net counts again only after the puck has left the zone or turned away (a save, a rebound).
    public const float ShotZoneDepth = 600f, MinShotSpeed = 450f, PuckRadius = 30f;
    readonly bool[] shotLatch = new bool[2];   // per net, by owner team

    // Pure check, for tests too. mouth: centre of the goal line; inward: x direction toward the rink
    // centre (+1 or -1); halfWidth: half the mouth along z.
    internal static bool IsShotOnGoal(Vector3 puck, Vector3 vel, Vector3 mouth, float inward, float halfWidth)
    {
        float dist = (puck.x - mouth.x) * inward;              // in front of the line, toward the rink
        float vIn = -vel.x * inward;                            // speed toward the line
        if (dist < -PuckRadius || dist > ShotZoneDepth || vIn < MinShotSpeed) return false;
        float zAt = puck.z + vel.z * Mathf.Max(dist, 0f) / vIn;
        return Mathf.Abs(zAt - mouth.z) <= halfWidth + PuckRadius;
    }

    // The mouth of the net that team owner defends, from its scoring trigger.
    internal bool NetMouth(Team owner, out Vector3 mouth, out float inward, out float halfWidth)
    {
        var g = owner == Team.Red ? refs.redGoal : refs.blueGoal;
        mouth = default; inward = 1f; halfWidth = 0f;
        if (!g || !g.TryGetComponent(out Collider c) || !c.enabled) return false;
        var b = c.bounds;
        inward = Mathf.Sign(Rink.Center.x - b.center.x);
        mouth = new Vector3(b.center.x + inward * b.extents.x, 0f, b.center.z);
        halfWidth = b.extents.z;
        return true;
    }

    void TrackShots()
    {
        var prb = puckGo.GetComponent<Rigidbody>();
        if (!prb || (puckGo.TryGetComponent(out global::Puck pk) && pk.InNet)) return;
        Vector3 p = prb.position, v = prb.linearVelocity;
        for (int owner = 0; owner < 2; owner++)
        {
            if (!NetMouth((Team)owner, out var mouth, out float inward, out float hw)) continue;
            float dist = (p.x - mouth.x) * inward, vIn = -v.x * inward;
            if (shotLatch[owner]) { if (dist > ShotZoneDepth + 50f || vIn < 100f) shotLatch[owner] = false; continue; }   // out of the zone, stopped or turned away
            if (IsShotOnGoal(p, v, mouth, inward, hw)) { shotLatch[owner] = true; CountShot(owner == 0 ? Team.Blue : Team.Red); }
        }
    }

    void CountShot(Team shooter) { if (shooter == Team.Red) ShotsRed++; else ShotsBlue++; }

    // Tests: set the shot counts.
    internal void SetShots(int red, int blue) { ShotsRed = red; ShotsBlue = blue; }

    // Online the game can't stop for the other player: Esc opens the pause menu as an overlay
    // (time and state go on) so the player can still leave the match.
    public bool OverlayOpen { get; private set; }
    public void CloseOverlay() => OverlayOpen = false;

    public void TogglePause()
    {
        if (NetSession.Online)
        {
            bool inMatch = state != State.Menu && state != State.Result;
            if (OverlayOpen || inMatch) { OverlayOpen = !OverlayOpen && inMatch; StateChanged?.Invoke(); }
            return;
        }
        if (state == State.Paused) { Time.timeScale = 1f; SetState(beforePause, keepTime: true); }
        else if (state == State.Playing || state == State.Countdown || state == State.GoalPause)
        { beforePause = state; Time.timeScale = 0f; SetState(State.Paused, keepTime: true); }
    }

    public void QuitToMenu() { OverlayOpen = false; EnterMenu(); }

    // The UI's own screens over pause (OPÇÕES) use Esc as back: they take the key this frame.
    public static Func<bool> PauseKeyTaken;
    // Tab / Shift switch robots in play, but not under the online menu overlay.
    public bool SwitchKeysLive => (state == State.Playing || state == State.Countdown) && !OverlayOpen;

    // Tests: jump the period clock.
    public void SetClock(float seconds) => clock = seconds;

    // Result screen buttons.
    public bool TournamentNextAvailable => GameConfig.kind == GameConfig.Kind.Tournament && matchWinner == Team.Blue && GameConfig.stage < GameConfig.Ladder.Length - 1;
    public bool TournamentWon => GameConfig.kind == GameConfig.Kind.Tournament && matchWinner == Team.Blue && GameConfig.stage >= GameConfig.Ladder.Length - 1;
    public void NextTournamentMatch() { GameConfig.stage++; StartMatch(); }
    public void Rematch() => StartMatch();

    // ---- per frame ---------------------------------------------------------------------------

    void Update()
    {
        if ((Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.P)) && !(PauseKeyTaken?.Invoke() ?? false)) TogglePause();
        // Switch keys. The online joiner's keys go to the host as a request (NetSession.RequestSwitch);
        // online the host's keys only ever switch blue; nothing under the online menu overlay.
        if (SwitchKeysLive && !NetSession.IsClient)
        {
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.LeftShift)) SwitchRobot(Team.Blue);
            if (Input.GetKeyDown(KeyCode.RightShift)) SwitchRobot(GameConfig.players == GameConfig.Players.One || NetSession.Online ? Team.Blue : Team.Red);
        }
        float dt = Time.unscaledDeltaTime;
        if (NetSession.IsClient && remoteView) { SmoothRemote(); if (state != State.Menu) return; }
        if (state != State.Paused) stateTime += Time.deltaTime;

        switch (state)
        {
            case State.Menu:
                if (menuCam)
                {
                    // Slow pendulum over the far side and both ends (the scoreboard pole stands on the near side).
                    menuAngle += dt;
                    float a = 180f + 105f * Mathf.Sin(menuAngle * 0.07f);
                    var c = Rink.Center + Vector3.up * 10f;
                    var off = Quaternion.Euler(0, a, 0) * new Vector3(0, 0, -900f * Mathf.Max(Rink.Scale.x, Rink.Scale.y));
                    menuCam.transform.position = c + off + Vector3.up * 820f;
                    menuCam.transform.LookAt(c + Vector3.up * 40f);
                }
                break;

            case State.Countdown:
                int n = Mathf.CeilToInt(CountdownLength - stateTime);
                if (n != lastBeep && n > 0) { lastBeep = n; GameSfx.Beep(); }
                if (stateTime >= CountdownLength) { RobotMotor.Frozen = false; lastBeep = 0; GameSfx.Go(); SetState(State.Playing); Banner?.Invoke("VALENDO!", Color.white); }
                break;

            case State.Playing:
                clock -= Time.deltaTime;   // sudden death runs its own 90 s clock
                if (clock <= 0f) { clock = 0f; if (suddenDeath) EndSuddenDeathOnTime(); else EndPeriodOnTime(); }
                break;

            case State.GoalPause:
                if (stateTime >= goalPause)
                {
                    if (pendingWinner is Team w) { pendingWinner = null; periodBreak = AfterGoalBreakTime; EndPeriod(w); }
                    else Kickoff(GoalCountdownTime);
                }
                break;

            case State.PeriodBreak:
                if (breakBanner != null && stateTime >= PeriodsBannerAt) { Banner?.Invoke(breakBanner, breakColor); breakBanner = null; }
                if (stateTime >= periodBreak) { if (matchWinner.HasValue) SetState(State.Result); else NextPeriod(); }
                break;

            case State.Result:
                break;
        }
    }

    // The puck calls this when it enters a net. In a match only Playing scores: a puck still sliding
    // after the buzzer (period break, result) or during a pause changes nothing (QA-01). On the menu
    // backdrop it only counts (the crowd cheers; the score is reset when a match starts).
    // Returns whether the goal counted.
    public bool ScoreGoal(Team scorer)
    {
        if (state != State.Playing && state != State.Menu) return false;
        if (scorer == Team.Red) GoalsRed++; else GoalsBlue++;
        if (state == State.Playing)
        {
            int net = scorer == Team.Red ? 1 : 0;   // owner of the net scored in
            if (!shotLatch[net]) CountShot(scorer);  // a goal is always a shot on goal
            shotLatch[net] = true;
            OnGoal(scorer);
        }
        GoalScored?.Invoke(scorer);
        return true;
    }

    // Online joiner (the host's snapshot) and tests: set the score without a goal moment.
    public void SetScore(int red, int blue) { GoalsRed = red; GoalsBlue = blue; }

    void ResetScore() => SetScore(0, 0);

    void OnGoal(Team scorer)
    {
        int r = GoalsRed, b = GoalsBlue;
        GameSfx.Horn();
        PlayGoalFx(scorer);
        NetSession.SendEvent(NetSession.Ev.Goal, a: (byte)scorer);
        Banner?.Invoke(scorer == Team.Red ? "GOL DO VERMELHO!" : "GOL DO AZUL!", scorer == Team.Red ? RedColor : BlueColor);

        bool deciding = suddenDeath || r >= GameConfig.goalsPerPeriod || b >= GameConfig.goalsPerPeriod;
        pendingWinner = deciding ? scorer : (Team?)null;
        goalPause = deciding ? DecidingGoalPauseTime : GoalPauseTime;
        RobotMotor.Frozen = true;
        SetState(State.GoalPause);
    }

    // The goal moment in the net: flat paper confetti in the scorer's colour out of the scored-on
    // net, and its frame blinks. Host and online joiner (Ev.Goal) both play it. No camera work here.
    public void PlayGoalFx(Team scorer)
    {
        var net = scorer == Team.Blue ? refs.redGoal : refs.blueGoal;
        var frame = scorer == Team.Blue ? refs.redGoalVisual : refs.blueGoalVisual;
        if (!net) return;
        var at = net.transform.position;
        var outward = Rink.Center - at; outward.y = 0;
        FxPool.GoalBurst(at, outward, scorer == Team.Red ? RedColor : BlueColor);
        if (frame) FxPool.GoalFrameFlash(frame);
    }

    static readonly Color SuddenColor = new Color(1f, 0.8f, 0.2f);

    void EndPeriodOnTime()
    {
        int r = GoalsRed, b = GoalsBlue;
        if (r == b) { StartSuddenDeath("MORTE SÚBITA!"); return; }
        periodBreak = PeriodBreakTime;
        EndPeriod(r > b ? Team.Red : Team.Blue);
    }

    // Tied at the buzzer, or level shots when sudden death runs out: 90 s more from a face-off.
    void StartSuddenDeath(string banner)
    {
        GameSfx.Buzzer();
        suddenDeath = true; SuddenDeathRounds++;
        clock = SuddenDeathTime;
        Banner?.Invoke(banner, SuddenColor);
        Kickoff();
    }

    // Sudden death ran out with no goal: more shots on goal in the period wins it.
    void EndSuddenDeathOnTime()
    {
        if (ShotsRed == ShotsBlue) { StartSuddenDeath("EMPATE NOS CHUTES (" + ShotsBlue + " x " + ShotsRed + "): MAIS 90 s"); return; }
        var w = ShotsRed > ShotsBlue ? Team.Red : Team.Blue;
        int most = Mathf.Max(ShotsRed, ShotsBlue), least = Mathf.Min(ShotsRed, ShotsBlue);
        periodBreak = PeriodBreakTime;
        EndPeriod(w, (w == Team.Red ? "VERMELHO" : "AZUL") + " VENCE NOS CHUTES A GOL " + most + " x " + least);
    }

    string breakBanner; Color breakColor;

    // The period break shows who won it (or why: shots), then the score in periods ("PERÍODOS: AZUL 1 x 0
    // VERMELHO"). After a deciding goal the goal pause already celebrated it, so the
    // shorter break shows the periods score only. A match won on shots holds a short break on its
    // banner before the result, so the reason is seen.
    void EndPeriod(Team winner, string reason = null)
    {
        if (winner == Team.Red) periodsRed++; else periodsBlue++;
        RobotMotor.Frozen = true;
        GameSfx.Buzzer();
        var col = winner == Team.Red ? RedColor : BlueColor;
        breakBanner = null;
        if (periodsRed >= 2 || periodsBlue >= 2)
        {
            matchWinner = periodsRed >= 2 ? Team.Red : Team.Blue;
            if (reason == null) { SetState(State.Result); return; }
            Banner?.Invoke(reason, col);
            periodBreak = AfterGoalBreakTime;
            SetState(State.PeriodBreak);
            return;
        }
        string periods = PeriodsText(periodsBlue, periodsRed);
        if (periodBreak >= PeriodBreakTime)
        {
            Banner?.Invoke(reason ?? (winner == Team.Red ? "VERMELHO" : "AZUL") + " VENCE O " + period + "º PERÍODO", col);
            breakBanner = periods; breakColor = col;
        }
        else Banner?.Invoke(periods, col);
        SetState(State.PeriodBreak);
    }

    // ---- helpers -----------------------------------------------------------------------------

    void SetState(State s, bool keepTime = false)
    {
        state = s;
        if (music)
        {
            bool calm = s == State.Menu || s == State.Result;
            ApplyMusicVolume();
            // Menu track in the menus, the match track while playing (free Asset Store music).
            var bank = SoundBank.Get();
            var want = bank ? (calm ? bank.menuMusic : bank.matchMusic) : null;
            if (want && music.clip != want && s != State.Paused) { music.clip = want; music.Play(); }
        }
        if (s == State.Countdown) lastBeep = 0;
        if (!keepTime) stateTime = 0f;
        StateChanged?.Invoke();
    }

    // Quieter under play; OPÇÕES Música scales both.
    void ApplyMusicVolume()
    {
        if (!music) return;
        bool calm = state == State.Menu || state == State.Result;
        music.volume = (calm ? musicVolume : musicVolume * 0.45f) * Settings.Music;
    }

    // Kickoff spots in 1x1 coordinates (mapped onto the rink with Rink.W): [0] center forward, wings behind.
    static readonly Vector2[] RedSpots3 = { new Vector2(1343f, 400f), new Vector2(1470f, 160f), new Vector2(1470f, 640f) };
    static readonly Vector2[] RedSpots2 = { new Vector2(1343f, 270f), new Vector2(1343f, 530f) };

    void ResetRobots()
    {
        if (teams[0] == null) { Place(red, redStart, redRot); Place(blue, blueStart, blueRot); return; }
        var spots = RobotsPerTeam == 3 ? RedSpots3 : RobotsPerTeam == 2 ? RedSpots2 : null;
        for (int i = 0; i < RobotsPerTeam; i++)
        {
            Vector3 rp = Rink.W(redStart.x, redStart.z, redStart.y), bp = Rink.W(blueStart.x, blueStart.z, blueStart.y);
            if (spots != null)
            {
                var s = spots[i];
                rp = Rink.W(s.x, s.y, redStart.y);
                bp = Rink.W(2f * Rink.Center.x - s.x, 2f * Rink.Center.z - s.y, blueStart.y);
            }
            Place(teams[0][i], rp, redRot); Place(teams[1][i], bp, blueRot);
        }
    }

    static void Place(GameObject g, Vector3 pos, Quaternion rot)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (rb && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        if (rb) { rb.position = pos; rb.rotation = rot; }
        g.transform.SetPositionAndRotation(pos, rot);
    }

    void ResetPuck()
    {
        var pos = global::Puck.originalPos != Vector3.zero ? global::Puck.originalPos : new Vector3(668.3125f, 67.53125f, 390.6067f);
        Place(puckGo, pos, puckGo.transform.rotation);
        if (puckGo.TryGetComponent(out global::Puck pk)) pk.Rearm();   // out of the net, scoring again
    }

    // Each robot carries its own chase camera; the ones of the robots the players drive are on.
    void SetCameras(bool menu)
    {
        if (menuCam) menuCam.gameObject.SetActive(menu);
        bool online = NetSession.Online;
        bool one = GameConfig.players == GameConfig.Players.One || online;   // one full-screen view
        int myTeam = NetSession.IsClient ? 0 : 1;
        for (int t = 0; t < 2; t++)
            for (int i = 0; i < 3; i++)
            {
                var cam = teams[t][i].GetComponentInChildren<Camera>(true); if (!cam) continue;
                bool teamShown = online ? t == myTeam : (t == 1 || !one);
                bool on = !menu && i == human[t] && teamShown;
                cam.gameObject.SetActive(on);
                int mine = MarkerLayer((Team)t);
                if (mine != 0) cam.cullingMask &= ~(1 << mine);   // never the own team's marker
                cam.rect = one ? new Rect(0, 0, 1, 1) : t == 1 ? blueRect : redRect;
            }
        blueCam = teams[1][Mathf.Max(0, human[1])].GetComponentInChildren<Camera>(true);
    }

    // ---- online: the joiner shows the host's snapshots ---------------------------------------

    bool remoteView;
    readonly Vector3[] netPos = new Vector3[7]; readonly Quaternion[] netRot = new Quaternion[7];
    // Impact spin in each robot's heading: the latest from the host, and eased with the same rate as
    // the pose, so the camera (RobotCameraRig) takes out exactly the spin the shown pose has.
    readonly float[] netImpactYaw = new float[6], shownImpactYaw = new float[6];
    bool netHasPose;

    // Joiner: the impact spin in this robot's shown heading (0 if it isn't one of the six).
    public float RemoteImpactYaw(Transform robot)
    {
        for (int i = 0; i < 6; i++) if (teams[i / 3][i % 3].transform == robot) return shownImpactYaw[i];
        return 0f;
    }

    // Joiner: robots and puck stop simulating and follow the host.
    public void SetRemoteView(bool on)
    {
        remoteView = on; netHasPose = false;
        foreach (var tm in teams)
            foreach (var r in tm)
            {
                var rb = r.GetComponent<Rigidbody>();
                rb.isKinematic = on; rb.interpolation = on ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
                foreach (var b in new Behaviour[] { r.GetComponent<RobotMotor>(), r.GetComponent<RobotTools>() }) if (b) b.enabled = !on;
                if (r.TryGetComponent(out AIRobotInput a)) a.enabled = false;
            }
        var prb = puckGo.GetComponent<Rigidbody>();
        prb.isKinematic = on; prb.interpolation = on ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
        if (puckGo.TryGetComponent(out global::Puck pk)) pk.enabled = !on;
        if (on) { RobotMotor.Frozen = true; human[0] = 0; human[1] = 0; SetCameras(menu: false); }
    }

    public void NetApply(State s, float sTime, float clk, int per, int pr, int pb, int gr, int gb, bool sudden, Team? winner,
                         int hr, int hb, NetSession.RobotState[] robots, Vector3 puckPos, Quaternion puckRot)
    {
        bool camChange = hr != human[0] || hb != human[1];
        // A switch on the host: the marker pulses and the chip names the robot here too (N6).
        if (netHasPose && hr != human[0] && hr >= 0) switchedAt[0] = Time.unscaledTime;
        if (netHasPose && hb != human[1] && hb >= 0) switchedAt[1] = Time.unscaledTime;
        human[0] = hr; human[1] = hb;
        clock = clk; period = per; periodsRed = pr; periodsBlue = pb; suddenDeath = sudden; matchWinner = winner;
        SetScore(gr, gb);
        if (s != state) { SetState(s); camChange = true; }
        stateTime = sTime;
        for (int i = 0; i < 6; i++)
        {
            var r = teams[i / 3][i % 3];
            if (r.activeSelf != robots[i].active) r.SetActive(robots[i].active);
            netPos[i] = robots[i].pos; netRot[i] = robots[i].rot;
            if (r.TryGetComponent(out RobotTools tl))
            {
                if (tl.flames != null) foreach (var f in tl.flames) if (f) f.gameObject.SetActive(robots[i].boost);
                tl.SetNetState(robots[i].cooldown, robots[i].holding);   // the HUD chip reads these
            }
            netImpactYaw[i] = robots[i].impactYaw;
        }
        netPos[6] = puckPos; netRot[6] = puckRot;
        if (!netHasPose) { netHasPose = true; SmoothRemote(1f); }
        if (camChange) SetCameras(menu: s == State.Menu);
    }

    // Ease toward the latest snapshot (snapshots arrive ~25/s; frames are faster).
    void SmoothRemote(float k = -1f)
    {
        if (!netHasPose) return;
        if (k < 0) k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
        for (int i = 0; i < 7; i++)
        {
            var tr = i < 6 ? teams[i / 3][i % 3].transform : puckGo.transform;
            tr.SetPositionAndRotation(Vector3.Lerp(tr.position, netPos[i], k), Quaternion.Slerp(tr.rotation, netRot[i], k));
            if (i < 6) shownImpactYaw[i] = Mathf.Lerp(shownImpactYaw[i], netImpactYaw[i], k);
        }
    }
}
