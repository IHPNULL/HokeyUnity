using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Match flow: menu, best-of-3 periods, sudden death, 1P camera, AI opponent.
public class MatchTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);   // scene -> stretched rink

    MatchManager mm;
    string State => mm.state.ToString();
    GameUI ui => mm.GetComponent<GameUI>();

    [TearDown]
    public void TearDown()
    {
        NetSession.TestOutbox = null;
        if (MatchManager.Instance && NetSession.IsClient) MatchManager.Instance.SetRemoteView(false);
        NetSession.SetTestRole(NetSession.Role.Offline, false);
        RobotMotor.Frozen = false; Time.timeScale = 1f;
    }

    static int RedGoals => MatchManager.Instance.GoalsRed;
    static int BlueGoals => MatchManager.Instance.GoalsBlue;
    static void Blue() => MatchManager.Instance.ScoreGoal(Team.Blue);
    static void Red() => MatchManager.Instance.ScoreGoal(Team.Red);

    IEnumerator Load()
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm, "MatchManager missing");
    }

    IEnumerator Shot(string name)
    {
        var dir = System.Environment.GetEnvironmentVariable("PROBE_DIR");
        if (dir == null) yield break;
        yield return new WaitForEndOfFrame();
        var tex = ScreenCapture.CaptureScreenshotAsTexture();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
    }

    IEnumerator WaitState(string s, float max)
    {
        // States advance on game time; counting real time made the 3 s countdown flaky whenever loading hitches
        // (frames over Time.maximumDeltaTime) slowed game time. A real-time cap still catches a stuck game.
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    [UnityTest]
    public IEnumerator MenuThenSetupScreens()
    {
        yield return Load();
        Assert.AreEqual("Menu", State);
        Assert.IsTrue(Find("Menu Camera").activeInHierarchy, "menu camera");
        Assert.IsTrue(Find("Title").activeInHierarchy, "title screen");
        yield return new WaitForSeconds(0.5f);
        yield return Shot("ui_title");
        Find("1 JOGADOR Button").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        yield return null;
        Assert.IsTrue(Find("Setup").activeInHierarchy, "setup screen");
        yield return Shot("ui_setup_1p");
        Find("Modo").GetComponentsInChildren<UnityEngine.UI.Button>()[1].onClick.Invoke(); // -> tournament
        yield return null;
        Assert.IsFalse(Find("Arena").activeInHierarchy, "arena is set by the ladder in a tournament");
        yield return Shot("ui_setup_tournament");
        Find("Modo").GetComponentsInChildren<UnityEngine.UI.Button>()[1].onClick.Invoke();
    }

    [UnityTest]
    public IEnumerator BestOfThreeWithSuddenDeath()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 2; GameConfig.minutesPerPeriod = 1;
        mm.StartMatch();
        Assert.IsFalse(Find("Menu Camera").activeInHierarchy);
        yield return WaitState("Playing", 5);
        Assert.AreEqual(1, mm.period);
        yield return Shot("ui_hud_2p");

        // Period 1: blue reaches 2 goals.
        Blue(); yield return null;
        yield return WaitState("GoalPause", 1);
        yield return WaitState("Playing", 8);
        Blue(); yield return null;
        Assert.AreEqual("GoalPause", State, "a period-winning goal gets its goal pause first");
        yield return WaitState("PeriodBreak", 5);
        Assert.AreEqual(1, mm.periodsBlue, "blue won period 1");
        yield return WaitState("Playing", 10);
        Assert.AreEqual(2, mm.period);
        Assert.AreEqual(0, mm.GoalsBlue, "period score resets");

        // Period 2: tied at the buzzer -> sudden death, red scores.
        Red(); yield return null;
        yield return WaitState("Playing", 8);
        Blue(); yield return null;
        yield return WaitState("Playing", 8);
        mm.SetClock(0.001f);
        for (int i = 0; i < 4; i++) yield return null;
        Assert.IsTrue(mm.suddenDeath, "tie at time -> sudden death");
        yield return WaitState("Playing", 8);
        Red(); yield return null;
        yield return WaitState("PeriodBreak", 5);
        Assert.AreEqual(1, mm.periodsRed, "sudden-death goal wins the period");
        yield return WaitState("Playing", 10);
        Assert.AreEqual(3, mm.period);

        // Period 3: clock runs out with red ahead -> red wins the match 2-1.
        Red(); yield return null;
        yield return WaitState("Playing", 8);
        mm.SetClock(0.001f);
        yield return WaitState("Result", 2);
        Assert.AreEqual("Red", mm.matchWinner.ToString());
        Assert.AreEqual(2, mm.periodsRed); Assert.AreEqual(1, mm.periodsBlue);
        yield return new WaitForSeconds(0.2f);
        yield return Shot("ui_result");
        mm.QuitToMenu();
        Assert.AreEqual("Menu", State);
    }

    [UnityTest]
    public IEnumerator OnePlayerFullScreenAndAIScores([Values("Easy", "Medium", "Hard")] string diff, [Values("center", "ownCorner", "farCorner")] string spot, [Values(0, 1, 2)] int arena)
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.difficulty = (GameConfig.Difficulty)System.Enum.Parse(typeof(GameConfig.Difficulty), diff);
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = arena;
        mm.StartMatch();
        var red = Find("unidadeverm"); var blue = Find("Unidadeazul");
        Assert.IsFalse(red.GetComponentInChildren<Camera>(true).gameObject.activeInHierarchy, "red camera off in 1P");
        Assert.AreEqual(new Rect(0, 0, 1, 1), blue.GetComponentInChildren<Camera>(true).rect, "blue camera full screen");
        yield return WaitState("Playing", 5);
        if (spot == "center" && diff == "Medium") yield return Shot("arena_" + arena);

        // Idle player parked out of the way; the AI must score.
        blue.GetComponent<RobotMotor>().enabled = false;
        var brb = blue.GetComponent<Rigidbody>(); brb.position = W(600, 850, brb.position.y);
        var prb = Find("PUCK").GetComponent<Rigidbody>();
        if (spot == "ownCorner") prb.position = W(1500, 60, prb.position.y);     // deep in the AI's own end
        if (spot == "farCorner") prb.position = W(-250, 820, prb.position.y);    // corner beside the target goal
        prb.linearVelocity = Vector3.zero;
        Time.timeScale = 3f;
        var trace = new System.Text.StringBuilder();
        float t = 0, minX = 1e9f, maxX = -1e9f, minZ = 1e9f, maxZ = -1e9f;
        // Gelo (arena 1) is slow on purpose: a third of the grip, so setting up and controlling the puck takes the
        // AI longer (measured 4-69 s, Easy slowest). Wood and steel score well inside 90 s.
        float limit = arena == 1 ? 120f : 90f;
        while (RedGoals == 0 && t < limit)
        {
            t += Time.deltaTime;
            var p = red.transform.position;
            if ((int)(t * 2) != (int)((t - Time.deltaTime) * 2) && t < 40)
            {
                var ai = red.GetComponent<AIRobotInput>();
                var tg = ai.Target; var f = -red.transform.up; var rv = red.GetComponent<Rigidbody>().linearVelocity;
                trace.Append($" [{t:F1}s r({p.x:F0},{p.z:F0}) f({f.x:F1},{f.z:F1}) v({rv.x:F0},{rv.z:F0}) tg({tg.x:F0},{tg.z:F0}) d={ai.Drive:F2} p({prb.position.x:F0},{prb.position.z:F0}) {ai.Mode}{(red.GetComponent<RobotTools>() is RobotTools rt && rt.Holding ? " H" : "")}]");
            }
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            yield return null;
        }
        Time.timeScale = 1f;
        Debug.Log($"AI {diff} {spot} arena{arena}: scored={RedGoals} after {t:F1}s, stuck face-offs {mm.StuckFaceoffs}, x {minX:F0}..{maxX:F0} z {minZ:F0}..{maxZ:F0}, blue goals {BlueGoals}" + (RedGoals == 0 || BlueGoals > 0 ? trace.ToString() : ""));
        // A puck rebounding off the far post or boards can occasionally beat the AI back to its own net.
        Assert.LessOrEqual(BlueGoals, 1, "AI own goals");   // a missed shot can rebound the length of the rink once in a while (the test player is idle)
        Assert.Greater(RedGoals, 0, $"AI did not score within {limit:F0} s");
        // Inside the rink; it may skid into its own net mouth on ice (then the exit rule drives it out).
        Assert.Greater(minX, W(-450, 0).x); Assert.Less(maxX, W(1656, 0).x + 230f); Assert.Greater(minZ, W(0, -180).z); Assert.Less(maxZ, W(0, 980).z);
        mm.QuitToMenu();
    }

    GameObject[] Robots(Team team) => mm.TeamRobots(team);

    [UnityTest]
    public IEnumerator ThreeVsThreeBigRinkSwitchAndPlay()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.difficulty = GameConfig.Difficulty.Medium;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0; GameConfig.format = GameConfig.Format.ThreeVsThree;
        mm.StartMatch();
        var reds = Robots(Team.Red); var blues = Robots(Team.Blue);
        Assert.AreEqual(3, reds.Count(r => r.activeInHierarchy)); Assert.AreEqual(3, blues.Count(r => r.activeInHierarchy));
        Assert.Greater(Find("gol Visual").transform.position.x, 2200f, "3x3 rink is longer");
        Assert.Greater(Find("PUCK").transform.lossyScale.x, 59f); Assert.Less(Find("PUCK").transform.lossyScale.x, 61f);
        yield return WaitState("Playing", 5);
        yield return new WaitForSeconds(0.5f);
        yield return Shot("three_v_three");

        // Switch: the player takes another robot and its camera.
        var team = Team.Blue;
        mm.SwitchRobot(team);
        int h = mm.HumanIndex(team);
        Assert.AreNotEqual(0, h, "switched robot");
        Assert.IsTrue(blues[h].GetComponentInChildren<Camera>(true).gameObject.activeInHierarchy, "camera follows the switch");
        Assert.IsFalse(blues[0].GetComponentInChildren<Camera>(true).gameObject.activeInHierarchy);

        // The player idles; five AIs play. Someone scores and nobody leaves the rink.
        Time.timeScale = 3f;
        float t = 0, minX = 1e9f, maxX = -1e9f, minZ = 1e9f, maxZ = -1e9f;
        var puckT = Find("PUCK").transform; var path = new System.Text.StringBuilder();
        while (RedGoals + BlueGoals == 0 && t < 120f)
        {
            t += Time.deltaTime;
            if ((int)(t * 4) != (int)((t - Time.deltaTime) * 4)) path.Append($" {t:F1}:({puckT.position.x:F0},{puckT.position.z:F0})");
            foreach (var r in reds.Concat(blues)) { var p = r.transform.position; minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            yield return null;
        }
        Time.timeScale = 1f;
        Debug.Log($"3x3: red {RedGoals} blue {BlueGoals} after {t:F1}s, stuck face-offs {mm.StuckFaceoffs}, x {minX:F0}..{maxX:F0} z {minZ:F0}..{maxZ:F0} puck{path}");
        Assert.Greater(RedGoals + BlueGoals, 0, "no goal in 120 s of 3x3");
        Assert.Greater(minX, W(-400, 0).x - 230f); Assert.Less(maxX, W(1656, 0).x + 230f); Assert.Greater(minZ, W(0, -180).z); Assert.Less(maxZ, W(0, 980).z);   // rink incl. the nets

        mm.QuitToMenu();
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
        Assert.IsFalse(reds[1].activeInHierarchy, "extra robots hidden in 1x1");
        Assert.Greater(Find("gol Visual").transform.position.x, 2200f, "1x1 also plays on the big rink");
    }

    [UnityTest]
    public IEnumerator TwoVsTwoOnBigRinkPlays()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.difficulty = GameConfig.Difficulty.Medium;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0; GameConfig.format = GameConfig.Format.TwoVsTwo;
        mm.StartMatch();
        var reds = Robots(Team.Red); var blues = Robots(Team.Blue);
        Assert.AreEqual(2, reds.Count(r => r.activeInHierarchy), "two red robots"); Assert.AreEqual(2, blues.Count(r => r.activeInHierarchy), "two blue robots");
        Assert.Greater(Find("gol Visual").transform.position.x, 2200f, "2x2 plays on the big rink");
        Assert.Greater(Mathf.Abs(reds[0].transform.position.z - reds[1].transform.position.z), 100f, "teammates start side by side");
        Assert.IsTrue(Find("placar").activeInHierarchy, "scoreboard shown on the big rink");
        yield return WaitState("Playing", 5);

        var team = Team.Blue;
        mm.SwitchRobot(team);
        Assert.AreEqual(1, mm.HumanIndex(team), "switch to the teammate");

        Time.timeScale = 3f;
        float t = 0, minX = 1e9f, maxX = -1e9f, minZ = 1e9f, maxZ = -1e9f;
        while (RedGoals + BlueGoals == 0 && t < 120f)
        {
            t += Time.deltaTime;
            foreach (var r in reds.Concat(blues).Where(r => r.activeInHierarchy)) { var p = r.transform.position; minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            yield return null;
        }
        Time.timeScale = 1f;
        Debug.Log($"2x2: red {RedGoals} blue {BlueGoals} after {t:F1}s, x {minX:F0}..{maxX:F0} z {minZ:F0}..{maxZ:F0}");
        Assert.Greater(RedGoals + BlueGoals, 0, "no goal in 120 s of 2x2");
        Assert.Greater(minX, W(-400, 0).x - 230f); Assert.Less(maxX, W(1656, 0).x + 230f); Assert.Greater(minZ, W(0, -180).z); Assert.Less(maxZ, W(0, 980).z);
        mm.QuitToMenu();
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    [UnityTest]
    public IEnumerator RobotsCanBeShoved()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.arena = 0;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        var red = Find("unidadeverm"); var blue = Find("Unidadeazul");
        var rrb = red.GetComponent<Rigidbody>(); var brb = blue.GetComponent<Rigidbody>();
        var start = new Vector3(634, rrb.position.y, 400);
        rrb.position = start; rrb.linearVelocity = Vector3.zero;
        brb.position = new Vector3(634, brb.position.y, 160); brb.rotation = Quaternion.AngleAxis(-90, Vector3.up) * brb.rotation;
        yield return new WaitForFixedUpdate();
        brb.linearVelocity = new Vector3(0, 0, 1500);   // blue rams red side-on
        var tr = new System.Text.StringBuilder();
        for (int i = 0; i < 40; i++) { yield return new WaitForFixedUpdate(); if (i % 3 == 0) tr.Append($" b{brb.position.z:F0}/{brb.linearVelocity.z:F0} r{rrb.position.z:F0}/{rrb.linearVelocity.z:F0}"); }
        var moved = rrb.position - start; moved.y = 0;
        Debug.Log("PROBE shove: red moved " + moved.magnitude.ToString("F0") + " " + moved.ToString("F0") + tr);
        Assert.Greater(moved.z, 60f, "a hit robot should be shoved, not stop dead");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator ArenasChangeFloorPhysicsAndObstacles()
    {
        yield return Load();
        var floor = Find("Rink Floor").GetComponent<Renderer>();
        var puckRb = Find("PUCK").GetComponent<Rigidbody>();
        string[] mats = new string[3]; float[] drag = new float[3]; bool[] pillars = new bool[3]; float[] grip = new float[3];
        for (int i = 0; i < 3; i++)
        {
            ArenaTheme.Apply(i);
            yield return null;
            mats[i] = floor.sharedMaterial.name; drag[i] = puckRb.linearDamping;
            pillars[i] = Find("Fabrica Pillars").activeInHierarchy;
            grip[i] = RobotMotor.Grip;
            Debug.Log($"ARENA {i}: floor={mats[i]} drag={drag[i]} pillars={pillars[i]} grip={grip[i]}");
        }
        Assert.AreNotEqual(mats[0], mats[1]); Assert.AreNotEqual(mats[0], mats[2]); Assert.AreNotEqual(mats[1], mats[2]);
        Assert.Less(drag[1], drag[0], "ice: puck glides further");
        Assert.Less(grip[1], 1f, "ice: robots skid");
        Assert.IsFalse(pillars[0]); Assert.IsFalse(pillars[1]); Assert.IsTrue(pillars[2], "factory pillars");
        ArenaTheme.Apply(0);
        Assert.AreEqual(mats[0], floor.sharedMaterial.name, "back to the classic floor");
        Assert.AreEqual(1f, RobotMotor.Grip);
    }

    [UnityTest]
    public IEnumerator TournamentAdvancesOnWin()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.Tournament; GameConfig.stage = 0; GameConfig.goalsPerPeriod = 1; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        Assert.AreEqual(0, ArenaTheme.Current, "match 1 in Clássica");
        Assert.AreEqual("Easy", GameConfig.difficulty.ToString());
        for (int period = 0; period < 2; period++)
        {
            yield return WaitState("Playing", 15);   // a deciding goal: 3.5 s pause + 3.5 s break + 3 s countdown
            Blue(); yield return null;
        }
        yield return WaitState("Result", 6);
        Assert.IsTrue(mm.TournamentNextAvailable, "next match offered after a win");
        Assert.IsTrue(Find("PRÓXIMA PARTIDA Button").activeInHierarchy);
        mm.NextTournamentMatch();
        Assert.AreEqual(1, GameConfig.stage);
        Assert.AreEqual(1, ArenaTheme.Current, "match 2 in Gelo");
        Assert.AreEqual("Medium", GameConfig.difficulty.ToString());
        Assert.AreEqual(0, mm.periodsBlue, "fresh match");
        mm.QuitToMenu();
        GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.stage = 0;
        ArenaTheme.Apply(0);
    }

    static string BannerText() => Object.FindAnyObjectByType<GameUI>().BannerText;

    // G1: the goal that wins a period (or the match) still gets a long goal pause with its banner,
    // and only then the period break or the result screen.
    [UnityTest]
    public IEnumerator DecidingGoalGetsItsGoalPause([Values(false, true)] bool matchPoint)
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 1; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        if (matchPoint)
        {
            // Blue takes period 1, so the next blue goal wins the match.
            Blue(); yield return null;
            yield return WaitState("PeriodBreak", 5);
            yield return WaitState("Playing", 10);
        }
        int before = mm.periodsBlue;
        Assert.AreEqual(matchPoint ? 1 : 0, before);

        Blue(); yield return null;   // with goalsPerPeriod = 1, every goal decides the period
        Assert.AreEqual("GoalPause", State, "deciding goal enters GoalPause first");
        float pause = 0, banner = 0;
        while (State == "GoalPause" && pause < 10f)
        {
            pause = mm.stateTime;
            if (BannerText() == "GOL DO AZUL!") banner += Time.deltaTime;
            Assert.AreEqual(before, mm.periodsBlue, "period not ended during the pause");
            yield return null;
        }
        Debug.Log($"PROBE deciding goal (match point {matchPoint}): pause {pause:F2}s, banner {banner:F2}s, then {State}");
        Assert.GreaterOrEqual(pause, 3f, "deciding goal pause");
        Assert.GreaterOrEqual(banner, 1.5f, "goal banner shown");
        Assert.AreEqual(matchPoint ? "Result" : "PeriodBreak", State);
        Assert.AreEqual(before + 1, mm.periodsBlue);
        if (!matchPoint)
        {
            // The celebration already happened: a shorter break before the next period.
            Assert.AreEqual(2.5f, mm.PeriodBreakLength, 1e-4f);
            float brk = 0; while (State == "PeriodBreak" && brk < 10f) { brk = mm.stateTime; yield return null; }
            Debug.Log($"PROBE period break after a goal: {brk:F2}s");
            Assert.AreEqual("Countdown", State);
            Assert.Less(brk, 2.8f, "period break after a deciding goal");
        }
        mm.QuitToMenu();
    }

    // QA-01: a puck that slides in after the buzzer (period break, result) or during a pause scores nothing.
    [UnityTest]
    public IEnumerator GoalsOutsidePlayDontCount()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 1; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Blue(); yield return null;                       // blue takes period 1
        yield return WaitState("PeriodBreak", 5);
        Assert.IsFalse(mm.ScoreGoal(Team.Red), "period break");
        Assert.AreEqual(0, RedGoals);
        Assert.AreEqual("PeriodBreak", State);
        yield return WaitState("Countdown", 5);
        Assert.IsFalse(mm.ScoreGoal(Team.Red), "countdown");
        yield return WaitState("Playing", 5);
        mm.TogglePause();
        Assert.AreEqual("Paused", State);
        Assert.IsFalse(mm.ScoreGoal(Team.Red), "paused");
        mm.TogglePause();
        Blue(); yield return null;                       // blue wins the match 2 x 0
        yield return WaitState("Result", 6);
        int blueGoals = BlueGoals;
        Assert.IsFalse(mm.ScoreGoal(Team.Red), "result");
        Assert.AreEqual(0, RedGoals); Assert.AreEqual(blueGoals, BlueGoals);
        Assert.AreEqual("Blue", mm.matchWinner.ToString());
        mm.QuitToMenu();
    }

    // G1: the MORTE SÚBITA! banner survives the switch to the countdown.
    [UnityTest]
    public IEnumerator SuddenDeathBannerShowsDuringCountdown()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 3; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        mm.SetClock(0.001f);
        yield return WaitState("Countdown", 1);
        Assert.IsTrue(mm.suddenDeath);
        float shown = 0;
        while (BannerText() == "MORTE SÚBITA!" && shown < 3f) { shown += Time.unscaledDeltaTime; yield return null; }
        Debug.Log($"PROBE sudden death banner: {shown:F2}s");
        Assert.GreaterOrEqual(shown, 1.5f, "MORTE SÚBITA! banner visible after the countdown starts");
        mm.QuitToMenu();
    }

    // G7: difficulty sets the opponent; the player's own AI teammates are never below Médio.
    [UnityTest]
    public IEnumerator TeammateAIIsAtLeastMedium([Values(GameConfig.Difficulty.Easy, GameConfig.Difficulty.Medium, GameConfig.Difficulty.Hard)] GameConfig.Difficulty diff,
                                                 [Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        yield return Load();
        GameConfig.players = players; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.difficulty = diff; GameConfig.format = GameConfig.Format.ThreeVsThree;
        mm.StartMatch();
        static float Speed(GameObject r) => r.GetComponent<AIRobotInput>().speedFraction;
        float want = diff == GameConfig.Difficulty.Easy ? 0.55f : diff == GameConfig.Difficulty.Medium ? 0.78f : 0.97f;
        float mate = Mathf.Max(0.78f, want);
        bool one = players == GameConfig.Players.One;
        var blues = Robots(Team.Blue); var reds = Robots(Team.Red);
        for (int i = 1; i < 3; i++) Assert.AreEqual(mate, Speed(blues[i]), 1e-4f, "blue teammate " + i);
        for (int i = one ? 0 : 1; i < 3; i++) Assert.AreEqual(one ? want : mate, Speed(reds[i]), 1e-4f, "red AI " + i);
        mm.QuitToMenu();
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    // G6: in 3x3 the robot you drive carries a team-coloured marker, every robot shows its slot
    // number, and a switch moves the marker and shows a short banner.
    [UnityTest]
    public IEnumerator PlayerMarkerAndSlotNumbers()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.difficulty = GameConfig.Difficulty.Medium;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0; GameConfig.format = GameConfig.Format.ThreeVsThree;
        mm.StartMatch();
        var blues = Robots(Team.Blue); var reds = Robots(Team.Red);
        foreach (var tm in new[] { blues, reds })
            for (int i = 0; i < 3; i++)
            {
                var nums = tm[i].transform.Find("Loadout").GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Number ")).Select(t => t.name).ToArray();
                Assert.AreEqual(new[] { "Number " + (i + 1) }, nums, tm[i].name + " slot number");
            }
        yield return WaitState("Playing", 5);
        yield return null;

        static GameObject[] Markers() => Resources.FindObjectsOfTypeAll<GameObject>().Where(g => g.name == "Player Marker" && g.scene.IsValid() && g.activeInHierarchy).ToArray();
        static void OnlyOver(GameObject robot)
        {
            var m = Markers();
            Assert.AreEqual(1, m.Length, "one active marker");
            var d = m[0].transform.position - robot.transform.position;
            Assert.Less(new Vector2(d.x, d.z).magnitude, 80f, "marker over " + robot.name);
            Assert.Greater(d.y, 30f, "marker above the robot");
            // ...but never in the camera of the robot it marks.
            var cam = robot.GetComponentInChildren<Camera>(true);
            Assert.IsTrue(cam.gameObject.activeInHierarchy, "the marked robot's camera is on");
            Assert.AreNotEqual(0, m[0].layer, "marker on its own layer");
            Assert.AreEqual(0, cam.cullingMask & (1 << m[0].layer), "own camera culls its marker");
        }
        OnlyOver(blues[mm.HumanIndex(Team.Blue)]);
        var ui = Object.FindAnyObjectByType<GameUI>();
        StringAssert.DoesNotContain("ROBÔ", ui.ChipTitle(Team.Blue));
        string bannerBefore = BannerText();

        mm.SwitchRobot(Team.Blue);
        yield return null; yield return null;
        int h = mm.HumanIndex(Team.Blue);
        Assert.AreNotEqual(0, h, "switched");
        Assert.AreEqual("ROBÔ " + (h + 1), ui.ChipTitle(Team.Blue), "the chip names the new robot");
        Assert.AreEqual(bannerBefore, BannerText(), "no shared banner for a switch");
        OnlyOver(blues[h]);
        Assert.AreSame(Markers()[0].transform, mm.PlayerMarker(Team.Blue));
        float t = 0; while (t < GameUI.SwitchNoteTime + 0.2f) { t += Time.unscaledDeltaTime; yield return null; }
        StringAssert.DoesNotContain("ROBÔ", ui.ChipTitle(Team.Blue), "the note goes away after about 1 s");

        mm.QuitToMenu();
        yield return null;
        Assert.AreEqual(0, Markers().Length, "no marker in the menu");
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }
    // N1: in 2 Player 3x3 each half hides its own team's marker and still shows the other team's.
    [UnityTest]
    public IEnumerator SplitScreenHidesOwnMarkerShowsTheOther()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0; GameConfig.format = GameConfig.Format.ThreeVsThree;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        yield return null;
        var blueCam = Robots(Team.Blue)[mm.HumanIndex(Team.Blue)].GetComponentInChildren<Camera>(true);
        var redCam = Robots(Team.Red)[mm.HumanIndex(Team.Red)].GetComponentInChildren<Camera>(true);
        int blueLayer = mm.PlayerMarker(Team.Blue).gameObject.layer, redLayer = mm.PlayerMarker(Team.Red).gameObject.layer;
        Assert.IsTrue(mm.PlayerMarker(Team.Blue).gameObject.activeInHierarchy && mm.PlayerMarker(Team.Red).gameObject.activeInHierarchy, "both markers");
        Assert.AreNotEqual(blueLayer, redLayer);
        Assert.AreEqual(0, blueCam.cullingMask & (1 << blueLayer), "blue view hides the blue marker");
        Assert.AreNotEqual(0, blueCam.cullingMask & (1 << redLayer), "blue view shows the red marker");
        Assert.AreEqual(0, redCam.cullingMask & (1 << redLayer), "red view hides the red marker");
        Assert.AreNotEqual(0, redCam.cullingMask & (1 << blueLayer), "red view shows the blue marker");
        mm.QuitToMenu();
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    // G10: the result line puts blue first ("Você" in 1 Player), with the brand's x.
    [UnityTest]
    public IEnumerator ResultLineShowsBlueFirst([Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        yield return Load();
        GameConfig.players = players; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 1; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Blue(); yield return null;                       // blue takes period 1
        yield return WaitState("Playing", 12);
        Red(); yield return null;                        // red takes period 2
        yield return WaitState("Playing", 12);
        Blue(); yield return null;                       // blue wins 2 x 1
        yield return WaitState("Result", 6);
        string line = Find("Result").GetComponentsInChildren<UnityEngine.UI.Text>().Select(t => t.text).First(t => t.StartsWith("Períodos"));
        Assert.AreEqual(players == GameConfig.Players.One ? "Períodos: Você 2 x 1 Computador" : "Períodos: AZUL 2 x 1 VERMELHO", line);
        mm.QuitToMenu();
    }

    // N1 (menus): Space/Enter are Submit and the tool keys, so a fresh result screen ignores Submit
    // for a moment; after that it works.
    [UnityTest]
    public IEnumerator ResultIgnoresSubmitRightAfterItOpens()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.goalsPerPeriod = 1; GameConfig.minutesPerPeriod = 5;
        mm.StartMatch();
        for (int p = 0; p < 2; p++) { yield return WaitState("Playing", 12); Blue(); yield return null; }
        yield return WaitState("Result", 6);
        static void Submit()
        {
            var sel = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            Assert.IsNotNull(sel, "a result button has the focus");
            UnityEngine.EventSystems.ExecuteEvents.Execute(sel, new UnityEngine.EventSystems.BaseEventData(UnityEngine.EventSystems.EventSystem.current), UnityEngine.EventSystems.ExecuteEvents.submitHandler);
        }
        float t = 0; while (t < 0.1f) { t += Time.unscaledDeltaTime; yield return null; }
        Submit(); yield return null;
        Assert.AreEqual("Result", State, "Submit 0.1 s after the result opens is ignored");
        while (t < GameUI.SubmitGuardTime + 0.1f) { t += Time.unscaledDeltaTime; yield return null; }
        Submit(); yield return null;
        Assert.AreNotEqual("Result", State, "after the guard the button works");
        mm.QuitToMenu();
    }

    // ---- Sprint 5 track I ----------------------------------------------------------------------
    // With I_SHOT_DIR set, these save i_*.png there.

    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }   // nose = -up
    static Quaternion Facing(Quaternion r, float h) => Quaternion.AngleAxis(h - Heading(r), Vector3.up) * r;
    static void Place(GameObject g, Vector3 pos, Quaternion rot)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        rb.position = pos; rb.rotation = rot; g.transform.SetPositionAndRotation(pos, rot);
    }
    void StillAll()
    {
        foreach (var t in new[] { Team.Red, Team.Blue })
            foreach (var r in mm.TeamRobots(t))
            {
                r.GetComponent<RobotMotor>().enabled = false;
                if (r.TryGetComponent(out AIRobotInput a)) a.enabled = false;
                var rb = r.GetComponent<Rigidbody>(); if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            }
    }
    static float Flat(Vector3 d) => new Vector2(d.x, d.z).magnitude;

    // Slide a robot along `dir` (flat) until its hull is `gap` from the puck's centre.
    static IEnumerator NoseOnPuck(GameObject robot, Rigidbody prb, Vector3 dir, float gap)
    {
        float h = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        var rot = Facing(robot.transform.rotation, h);
        Vector3 start = prb.position - dir * 400f; start.y = robot.transform.position.y;
        Place(robot, start, rot);
        yield return new WaitForFixedUpdate();
        var cols = robot.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger && c.enabled).ToArray();
        float d = cols.Min(c => Flat(c.ClosestPoint(prb.position) - prb.position));
        Place(robot, robot.transform.position + dir * (d - gap), rot);
        yield return new WaitForFixedUpdate();
    }

    // I1: a puck pinned on the boards by a robot for StuckTime of play: DISCO PRESO, robots back
    // on their spots, the 2 s countdown. Online the joiner gets the banner and the countdown length
    // through the existing Ev.Banner / Ev.Faceoff events.
    [UnityTest]
    public IEnumerator FrozenPuckOnTheBoardsFacesOff([Values(false, true)] bool online)
    {
        yield return Load();
        GameConfig.players = online ? GameConfig.Players.One : GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        var outbox = new List<(string msg, byte[] bytes)>();
        if (online) { NetSession.TestOutbox = (m, b) => outbox.Add((m, b)); NetSession.SetTestRole(NetSession.Role.Host, true); }
        mm.StartMatch();
        var red = Robots(Team.Red)[0]; var blue = Robots(Team.Blue)[0];
        Vector3 redSpot = red.transform.position, blueSpot = blue.transform.position;
        yield return WaitState("Playing", 5);
        StillAll();
        Place(red, W(200, 120, red.transform.position.y), red.transform.rotation);   // out of the way

        // The puck against the +z side boards, blue's nose on it.
        var prb = mm.Puck.GetComponent<Rigidbody>();
        Vector3 probe = new Vector3(Rink.Center.x + 250f, 60f, Rink.Center.z);
        Assert.IsTrue(Physics.Raycast(probe, Vector3.forward, out var wall, 5000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "boards found");
        Vector3 pinned = new Vector3(probe.x, prb.position.y, wall.point.z - 45f);
        prb.position = pinned; prb.linearVelocity = Vector3.zero;
        yield return NoseOnPuck(blue, prb, Vector3.forward, 40f);
        outbox.Clear();

        int outs = mm.Faceoffs;
        float s0 = mm.StuckFor;   // the clock already ran while blue was put on the puck
        float t0 = Time.time, real = 0, maxStuck = 0f; bool shot = false;
        while (State == "Playing" && Time.time - t0 < MatchManager.StuckTime + 2f && real < 30f)
        {
            real += Time.unscaledDeltaTime;
            maxStuck = Mathf.Max(maxStuck, mm.StuckFor);
            float t = Time.time - t0;
            if (!shot && t > 0.5f) { shot = true; yield return TestShots.Shot("I_SHOT_DIR", "i_pinned_puck" + (online ? "_online" : "")); }
            yield return null;
        }
        float took = Time.time - t0;
        Debug.Log($"PROBE frozen puck: clock at {s0:F2} s when pinned, face-off after {took:F2} s more of play, stuck clock reached {maxStuck:F2}");
        Assert.AreEqual("Countdown", State, "a frozen puck gives a face-off");
        Assert.GreaterOrEqual(s0 + took, MatchManager.StuckTime - 0.05f, "only after StuckTime of a stuck puck");
        Assert.LessOrEqual(s0 + took, MatchManager.StuckTime + 0.2f, "...and right then");
        Assert.Greater(maxStuck, MatchManager.StuckTime - 0.2f, "the stuck clock ran up to StuckTime");
        Assert.AreEqual(1, mm.StuckFaceoffs);
        Assert.AreEqual(outs, mm.Faceoffs, "not counted as a DISCO FORA");
        Assert.AreEqual(MatchManager.PuckStuckText, ui.BannerText, "DISCO PRESO banner");
        for (int i = 0; i < ui.ViewCount; i++) Assert.AreEqual(MatchManager.PuckStuckText, ui.BannerTextIn(i), "banner in view " + i);
        Assert.AreEqual(MatchManager.FaceoffCountdownTime, mm.CountdownLength, 1e-4f, "2 s countdown");
        Assert.Less(Vector3.Distance(blue.transform.position, blueSpot), 5f, "blue back on its spot");
        Assert.Less(Vector3.Distance(red.transform.position, redSpot), 5f, "red back on its spot");
        Assert.Less(Flat(prb.position - Puck.originalPos), 1f, "puck on the face-off spot");
        Assert.AreEqual(0f, mm.StuckFor, "the stuck clock starts over");
        yield return new WaitForSeconds(0.3f);
        yield return TestShots.Shot("I_SHOT_DIR", "i_disco_preso" + (online ? "_online" : ""));

        if (online)
        {
            // The joiner: the host's banner and face-off events arrive.
            var evs = outbox.Where(o => o.msg == "hk.ev").Select(o => o.bytes).ToList();
            Assert.AreEqual(1, evs.Count(b => NetSession.EventType(b) == NetSession.Ev.Banner), "the banner is sent");
            Assert.AreEqual(1, evs.Count(b => NetSession.EventType(b) == NetSession.Ev.Faceoff), "the face-off is sent");
            NetSession.SetTestRole(NetSession.Role.Client, true);
            mm.SetRemoteView(true);
            mm.RaiseBanner("TESTE", Color.white); mm.NetCountdown(MatchManager.CountdownTime);
            Assert.AreEqual("TESTE", ui.BannerText);
            foreach (var b in evs) NetSession.DispatchEvent(b);
            Assert.AreEqual(MatchManager.PuckStuckText, ui.BannerText, "the joiner sees DISCO PRESO");
            Assert.AreEqual(MatchManager.FaceoffCountdownTime, mm.CountdownLength, 1e-4f, "the joiner counts 2 s");
            mm.SetRemoteView(false); NetSession.SetTestRole(NetSession.Role.Offline, false);
        }
        else
        {
            yield return WaitState("Playing", 3f);
            Assert.Less(mm.StuckFor, 0.1f);
        }
        mm.QuitToMenu();
    }

    // I1: a puck lying alone on open ice isn't stuck (somebody is on the way), and the stuck clock
    // doesn't run in a goal pause or a countdown.
    [UnityTest]
    public IEnumerator LonePuckAndGoalPauseAreNotStuck()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        StillAll();
        Time.timeScale = 2f;
        float t = 0; while (t < MatchManager.StuckTime + 1.5f) { t += Time.deltaTime; yield return null; }
        Time.timeScale = 1f;
        Assert.AreEqual("Playing", State, "a lone puck at rest doesn't face off");
        Assert.AreEqual(0, mm.StuckFaceoffs);
        Assert.AreEqual(0f, mm.StuckFor, "no robot on it: the clock doesn't run");

        // A robot on it: the clock runs...
        var prb = mm.Puck.GetComponent<Rigidbody>();
        yield return NoseOnPuck(Robots(Team.Blue)[0], prb, Vector3.right, 40f);
        t = 0; while (t < 1f) { t += Time.deltaTime; yield return null; }
        Assert.Greater(mm.StuckFor, 0.5f, "a robot on a still puck: the clock runs");
        // ...but a goal stops it, and nothing counts through the goal pause and the countdown.
        Blue(); yield return null;
        Assert.AreEqual("GoalPause", State);
        t = 0;
        while (State != "Playing" && t < 20f) { t += Time.deltaTime; Assert.AreEqual(0, mm.StuckFaceoffs); yield return null; }
        Assert.AreEqual("Playing", State);
        Assert.Less(mm.StuckFor, 0.1f, "the kickoff started the clock over");
        Assert.AreEqual(0, mm.StuckFaceoffs);
        mm.QuitToMenu();
    }

    // I3: 2 Players splits the screen into wide, short halves: the chase view opens up so a puck
    // 8 m ahead of the robot is in view. 1 Player keeps the prefab's field of view.
    [UnityTest]
    public IEnumerator SplitScreenSeesThePuckAhead()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        var blueCam = Robots(Team.Blue)[0].GetComponentInChildren<Camera>(true);
        float prefabFov = blueCam.GetComponent<RobotCameraRig>().PrefabFov;
        Assert.AreEqual(40f, prefabFov, 1e-3f, "the robot prefab's chase camera");
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Assert.AreEqual(prefabFov, blueCam.fieldOfView, 1e-3f, "1P: the prefab's field of view");
        PuckAhead(Team.Blue, 800f);
        yield return Settle();
        Vector3 vp1 = Viewport(blueCam);
        mm.QuitToMenu();

        GameConfig.players = GameConfig.Players.Two;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        foreach (var team in new[] { Team.Blue, Team.Red })
        {
            var cam = Robots(team)[0].GetComponentInChildren<Camera>(true);
            Assert.IsTrue(cam.isActiveAndEnabled);
            Assert.Greater(cam.aspect, 2.5f, "2P: a wide, short view");
            Assert.AreEqual(MatchCameras.SplitFov, cam.fieldOfView, 1e-3f, "2P: the wider field of view");
            PuckAhead(team, 800f);
            yield return Settle();
            Vector3 vp = Viewport(cam);
            cam.fieldOfView = prefabFov; Vector3 before = Viewport(cam);
            if (team == Team.Blue) yield return TestShots.Shot("I_SHOT_DIR", "i_2p_fov_before");
            cam.fieldOfView = MatchCameras.SplitFov;
            if (team == Team.Blue) yield return TestShots.Shot("I_SHOT_DIR", "i_2p_fov_after");
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            var b = mm.Puck.GetComponent<Collider>().bounds;
            Debug.Log($"PROBE 2P fov {team}: puck 8 m ahead at viewport ({vp.x:F2}, {vp.y:F2}, z {vp.z:F0}) with {cam.fieldOfView:F0} deg, ({before.x:F2}, {before.y:F2}) with {prefabFov:F0}; 1P ({vp1.x:F2}, {vp1.y:F2}); aspect {cam.aspect:F2}");
            Assert.IsTrue(GeometryUtility.TestPlanesAABB(planes, b), "the puck 8 m ahead is inside the view frustum (" + team + ")");
            Assert.That(vp.y, Is.InRange(0.05f, 0.95f), "and not on the edge (y)");
            Assert.That(vp.x, Is.InRange(0.05f, 0.95f), "and not on the edge (x)");
        }
        mm.QuitToMenu();
        GameConfig.players = GameConfig.Players.One;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Assert.AreEqual(prefabFov, blueCam.fieldOfView, 1e-3f, "back to 1P: the prefab's field of view again");
        mm.QuitToMenu();
    }

    // The team's driven robot in open ice facing the other net, the puck `ahead` units in front of its nose.
    void PuckAhead(Team team, float ahead)
    {
        RobotMotor.Frozen = true;
        StillAll();
        var r = Robots(team)[mm.HumanIndex(team)];
        var other = Robots(team == Team.Blue ? Team.Red : Team.Blue)[0];
        float h = team == Team.Blue ? 90f : -90f;   // blue attacks +x
        var rot = Facing(r.transform.rotation, h);
        Vector3 at = W(team == Team.Blue ? 100 : 1170, 400, 0); at.y = r.transform.position.y;
        Place(r, at, rot);
        var op = W(634, 860, 0); op.y = other.transform.position.y;
        Place(other, op, other.transform.rotation);
        Vector3 nose = Quaternion.Euler(0, h, 0) * Vector3.forward;
        var prb = mm.Puck.GetComponent<Rigidbody>();
        Vector3 p = at + nose * ahead; p.y = prb.position.y;
        prb.position = p; prb.linearVelocity = Vector3.zero; mm.Puck.transform.position = p;
    }
    static IEnumerator Settle() { float t = 0; while (t < 0.6f) { t += Time.deltaTime; yield return null; } }
    Vector3 Viewport(Camera cam) => cam.WorldToViewportPoint(mm.Puck.transform.position);
}
