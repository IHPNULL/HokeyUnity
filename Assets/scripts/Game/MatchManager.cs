using System;
using UnityEngine;

// Runs a match: best of 3 periods. A period ends when its clock runs out or a team reaches
// GameConfig.goalsPerPeriod; the team with more goals wins it, a tie goes to sudden death: 90 s
// (SuddenDeathTime) on the clock, the next goal wins; at time the team with more shots on goal in
// the period wins, and level shots mean a new face-off and another 90 s.
// The first team to win 2 periods wins the match. The puck reports goals with ScoreGoal;
// GoalsRed / GoalsBlue hold the current period's goals.
// The pieces a match uses live in their own classes (Game/Match): TeamRoster (robots, who drives,
// AI roles), PlayerMarkers, MatchCameras, ArenaLayout (rink size), MatchMusic and RemoteView
// (online joiner). This class runs the flow and keeps the public API the UI, net and tests use.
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

    // Team colours live in TeamPalette (Padrão / Daltonismo); these forward to it.
    public static Color RedColor => TeamPalette.Red;
    public static Color BlueColor => TeamPalette.Blue;

    SceneRefs refs;
    GameObject jogando, puckGo;
    TeamRoster roster;
    PlayerMarkers markers;
    MatchCameras cams;
    ArenaLayout layout;
    MatchMusic music;
    RemoteView remote;

    public int RobotsPerTeam => TeamRoster.PerTeam;
    public GameObject[] TeamRobots(Team t) => roster.Robots(t);
    public int HumanIndex(Team t) => roster.Human((int)t);
    public GameObject Puck => puckGo;
    public void RaiseBanner(string text, Color c) => Banner?.Invoke(text, c);
    State beforePause;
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
    // The puck barely moved for PuckStuckTime of play (robots pinning it on the boards or in a
    // corner): a face-off, like DISCO FORA. "Barely" = it stayed within PuckStuckRadius of where it
    // stopped; a held puck that is carried around keeps moving. Not near a net: a scramble at the
    // net or beside it is an attack (they often end in a goal), not a stall. The net area is a circle
    // cut to NetAreaHalfWidth across the rink, so the corners of the big rink stay outside it.
    public const string PuckStuckText = "DISCO PRESO";
    public const float PuckStuckRadius = 120f, NetAreaRadius = 450f, NetAreaHalfWidth = 300f;
    public const float DefaultPuckStuckTime = 5f;
    public static float PuckStuckTime = DefaultPuckStuckTime;   // tests may shorten it
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => PuckStuckTime = DefaultPuckStuckTime;   // Play Mode without a domain reload
    public int StuckFaceoffs { get; private set; }   // tests
    // A player holding the puck still in a claw isn't a stall: while a human-driven robot has the
    // puck in its claw (RobotTools.InClaw) the stuck timer stops. Only for HeldPuckPause seconds at
    // one spot, so a held puck still faces off after HeldPuckPause + PuckStuckTime (13 s); letting
    // go and grabbing it again at the same spot doesn't restart that. AI robots get no pause.
    public const float HeldPuckPause = 8f;
    Vector3 stuckAt; float stuckFor, heldFor;
    public float StuckFor => stuckFor;                      // seconds the puck has been still so far (tests)
    public float HeldFor => heldFor;                        // seconds a player has held it still at this spot (tests)
    public static float StuckTime => PuckStuckTime;

    void Awake()
    {
        Instance = this;
        if (!GetComponent<NetSession>()) gameObject.AddComponent<NetSession>();
        Banner += (t, c) => NetSession.SendEvent(NetSession.Ev.Banner, t, c);   // host -> joiner
        refs = SceneRefs.Current;
        if (!refs) throw new Exception("MatchManager: no SceneRefs in the scene (add one to 'Game' and run Puckbots > Wire Scene References)");
        refs.Require();
        jogando = refs.arenaRoot.gameObject;
        puckGo = refs.puck.gameObject;
        cams = new MatchCameras(refs.menuCamera, refs.redRobot, refs.blueRobot);
        puckGo.transform.SetParent(jogando.transform, true);   // the rink stretches in 3x3, the puck doesn't
        layout = new ArenaLayout(refs);
        roster = new TeamRoster(refs.redRobot, refs.blueRobot, puckGo.transform);
        markers = new PlayerMarkers(transform);
        remote = new RemoteView(roster, puckGo);
        AudioListener.volume = GameConfig.volume;
        layout.Setup();
        ArenaTheme.Apply(GameConfig.arena);
        ApplyFormat();
        GameSfx.Init(gameObject);
        global::Puck.OutOfPlay += OnPuckOut;
        music = new MatchMusic(refs.music);
        Settings.Changed += ApplyMusicVolume;
        EnterMenu();
    }

    void OnDestroy() { Settings.Changed -= ApplyMusicVolume; global::Puck.OutOfPlay -= OnPuckOut; if (Instance == this) Instance = null; RobotMotor.Frozen = false; Time.timeScale = 1f; }

    // 1x1, 2x2 or 3x3 robots a side, always on the big rink. Called on start, from the setup screen and per match.
    public void ApplyFormat()
    {
        layout.Apply();
        roster.ApplyFormat();
        ApplyLoadouts();
        roster.ResetPositions(); ResetPuck();
    }

    // Robot picks (GameConfig.blueRobots / redRobots) -> stats, size and tool on each robot.
    public void ApplyLoadouts() => roster.ApplyLoadouts();

    // ---- flow -------------------------------------------------------------------------------

    public void EnterMenu()
    {
        Time.timeScale = 1f;
        jogando.SetActive(true);              // the arena (and crowd) is the menu backdrop
        roster.ResetPositions(); ResetPuck();
        ResetScore();
        pendingWinner = null;
        RobotMotor.Frozen = true;
        roster.DisableAi();
        cams.Set(menu: true, roster);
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
        roster.Setup(onePlayer: GameConfig.players == GameConfig.Players.One && !NetSession.Online);
        cams.Set(menu: false, roster);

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
        stuckFor = heldFor = 0f;
        roster.ResetPositions(); ResetPuck();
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

    internal static bool NearNet(Vector3 p) => InNetArea(p, Rink.BlueGoal) || InNetArea(p, Rink.RedGoal);
    static bool InNetArea(Vector3 p, Vector3 goal) =>
        Mathf.Abs(p.z - goal.z) < NetAreaHalfWidth && Vector3.Distance(new Vector3(p.x, 0f, p.z), new Vector3(goal.x, 0f, goal.z)) < NetAreaRadius;

    void TrackStuckPuck()
    {
        var p = puckGo.transform.position; p.y = 0f;
        if (NearNet(p)) { stuckFor = 0f; heldFor = 0f; return; }
        if (stuckFor <= 0f || Vector3.Distance(p, stuckAt) > PuckStuckRadius) { stuckAt = p; stuckFor = Time.fixedDeltaTime; heldFor = 0f; return; }
        if (HumanHoldsPuck() && heldFor < HeldPuckPause) { heldFor += Time.fixedDeltaTime; return; }
        stuckFor += Time.fixedDeltaTime;
        if (stuckFor < PuckStuckTime) return;
        StuckFaceoffs++;
        Banner?.Invoke(PuckStuckText, Color.white);
        Kickoff(FaceoffCountdownTime);
    }

    // A robot a player drives (keyboard, or the online joiner's on the host) has the puck in its claw.
    bool HumanHoldsPuck()
    {
        for (int t = 0; t < 2; t++)
        {
            int h = roster.Human(t);
            if (h < 0 || h >= RobotsPerTeam) continue;
            var r = roster.Robot(t, h);
            if (r.activeInHierarchy && r.TryGetComponent(out RobotTools tl) && tl.InClaw) return true;
        }
        return false;
    }

    // Online joiner: the host's countdown length.
    public void NetCountdown(float seconds) { if (seconds > 0f) CountdownLength = seconds; }

    // 3x3: Tab (blue) / right Shift (red) hands the player the teammate nearest the puck.
    public void SwitchRobot(Team team)
    {
        if (RobotsPerTeam < 2 || roster.Human((int)team) < 0) return;
        bool changed = roster.SwitchToNearest((int)team);
        cams.Set(menu: false, roster);
        // Local only: the marker pulses and that player's tool chip reads "ROBÔ n" for a moment
        // (no shared banner, nothing sent to the online peer).
        if (changed) markers.Switched((int)team);
    }

    // ---- player marker (2x2 / 3x3), see PlayerMarkers -----------------------------------------
    public Transform PlayerMarker(Team t) => markers.Marker(t);
    public static int MarkerLayer(Team t) => PlayerMarkers.Layer(t);
    public float SwitchedAt(Team t) => markers.SwitchedAt(t);   // the HUD chip shows "ROBÔ n" for a moment

    void LateUpdate()
    {
        markers.Follow(show: state != State.Menu && state != State.Result && RobotsPerTeam >= 2, roster);
    }

    void FixedUpdate()
    {
        if (state != State.Playing && state != State.Countdown) return;
        roster.AssignRoles(0); roster.AssignRoles(1);
        if (state == State.Playing && !NetSession.IsClient)
        {
            TrackShots();
            if (!(puckGo.TryGetComponent(out global::Puck pk) && pk.InNet)) TrackStuckPuck();
        }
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
        if (NetSession.IsClient && remote.On) { remote.Smooth(); if (state != State.Menu) return; }
        if (state != State.Paused) stateTime += Time.deltaTime;

        switch (state)
        {
            case State.Menu:
                cams.OrbitMenu(dt);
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
        music.OnState(s);
        if (s == State.Countdown) lastBeep = 0;
        if (!keepTime) stateTime = 0f;
        StateChanged?.Invoke();
    }

    void ApplyMusicVolume() => music.ApplyVolume(state);

    void ResetPuck()
    {
        var pos = global::Puck.originalPos != Vector3.zero ? global::Puck.originalPos : new Vector3(668.3125f, 67.53125f, 390.6067f);
        TeamRoster.Place(puckGo, pos, puckGo.transform.rotation);
        if (puckGo.TryGetComponent(out global::Puck pk)) pk.Rearm();   // out of the net, scoring again
    }

    // ---- online: the joiner shows the host's snapshots (RemoteView) ------------------------------

    public float RemoteImpactYaw(Transform robot) => remote.ImpactYaw(robot);

    // Joiner: robots and puck stop simulating and follow the host.
    public void SetRemoteView(bool on)
    {
        remote.Set(on);
        if (on) { RobotMotor.Frozen = true; roster.SetHumans(0, 0); cams.Set(menu: false, roster); }
    }

    public void NetApply(State s, float sTime, float clk, int per, int pr, int pb, int gr, int gb, bool sudden, Team? winner,
                         int hr, int hb, NetSession.RobotState[] robots, Vector3 puckPos, Quaternion puckRot)
    {
        // A switch on the host: the marker pulses and the chip names the robot here too (N6).
        if (remote.HasPose && hr != roster.Human(0) && hr >= 0) markers.Switched(0);
        if (remote.HasPose && hb != roster.Human(1) && hb >= 0) markers.Switched(1);
        bool camChange = roster.SetHumans(hr, hb);
        clock = clk; period = per; periodsRed = pr; periodsBlue = pb; suddenDeath = sudden; matchWinner = winner;
        SetScore(gr, gb);
        if (s != state) { SetState(s); camChange = true; }
        stateTime = sTime;
        remote.Apply(robots, puckPos, puckRot);
        if (camChange) cams.Set(menu: s == State.Menu, roster);
    }
}
