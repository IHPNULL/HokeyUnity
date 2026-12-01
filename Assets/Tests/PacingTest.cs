using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 4 G1 (review finding G16): match pacing. A 2 s countdown after a goal (3 s for a new
// period), the period break shows the score in periods, sudden death has a 90 s clock and ends on
// shots on goal (level shots: another 90 s from a face-off), and the online joiner gets all of it.
public class PacingTest
{
    MatchManager mm;
    readonly List<string> banners = new List<string>();
    readonly List<(string msg, byte[] bytes)> outbox = new List<(string, byte[])>();

    [TearDown]
    public void TearDown()
    {
        Time.timeScale = 1f;
        NetSession.TestOutbox = null;
        if (MatchManager.Instance && NetSession.IsClient) MatchManager.Instance.SetRemoteView(false);
        NetSession.SetTestRole(NetSession.Role.Offline, false);
        RobotMotor.Frozen = false;
    }

    IEnumerator Load(int goalsPerPeriod = 5, int minutes = 5)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.goalsPerPeriod = goalsPerPeriod; GameConfig.minutesPerPeriod = minutes; GameConfig.arena = 0;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm);
        banners.Clear();
        mm.Banner += (t, c) => banners.Add(t);
    }

    IEnumerator WaitState(MatchManager.State s, float max)
    {
        float t = 0, real = 0;
        while (mm.state != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, mm.state, "waiting for " + s);
    }

    // No robot moves: no goals or shots the test didn't make.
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

    static string BannerShown => Object.FindAnyObjectByType<GameUI>().BannerText;

    // Acceptance: goal -> Playing again in 4.2 s or less; the countdown after a goal is 2 s, a new
    // period's is 3 s.
    [UnityTest]
    public IEnumerator GoalToPlayIsQuickAndNewPeriodKeepsThreeSeconds()
    {
        yield return Load(goalsPerPeriod: 2);
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        Assert.AreEqual(MatchManager.CountdownTime, mm.CountdownLength, 1e-4f, "first face-off counts 3 s");

        mm.ScoreGoal(Team.Blue);
        Assert.AreEqual(MatchManager.State.GoalPause, mm.state);
        float t = 0, real = 0;
        while (mm.state != MatchManager.State.Playing && real < 20f)
        {
            if (mm.state == MatchManager.State.Countdown) Assert.AreEqual(MatchManager.GoalCountdownTime, mm.CountdownLength, 1e-4f, "after a goal: 2 s");
            yield return null; t += Time.deltaTime; real += Time.unscaledDeltaTime;
        }
        Debug.Log($"PROBE pacing: goal to play {t:F2}s");
        Assert.AreEqual(MatchManager.State.Playing, mm.state);
        Assert.LessOrEqual(t, 4.2f + 0.05f, "goal to Playing");
        Assert.AreEqual(2f, MatchManager.GoalCountdownTime);

        // The period-winning goal; the next period counts 3 s again.
        mm.ScoreGoal(Team.Blue);
        yield return WaitState(MatchManager.State.PeriodBreak, 6);
        yield return WaitState(MatchManager.State.Countdown, 6);
        Assert.AreEqual(MatchManager.CountdownTime, mm.CountdownLength, 1e-4f, "new period: 3 s");
        Assert.AreEqual(2, mm.period);
        mm.QuitToMenu();
    }

    // Acceptance: the period break banner contains "períodos" (blue first), after a period won on
    // time (winner banner, then the periods score) and after a deciding goal (periods score only).
    [UnityTest]
    public IEnumerator PeriodBreakShowsTheScoreInPeriods([Values(false, true)] bool byGoal)
    {
        yield return Load(goalsPerPeriod: byGoal ? 1 : 5);
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        mm.ScoreGoal(Team.Red);
        if (!byGoal)
        {
            yield return WaitState(MatchManager.State.Playing, 6);
            mm.SetClock(0.001f);
        }
        yield return WaitState(MatchManager.State.PeriodBreak, 6);
        string want = MatchManager.PeriodsText(0, 1);
        Assert.AreEqual("AZUL 0 × 1 VERMELHO em períodos", want, "blue first");
        float shown = 0, t = 0;
        while (mm.state == MatchManager.State.PeriodBreak && t < 6f)
        {
            if (BannerShown == want) shown += Time.deltaTime;
            yield return null; t += Time.deltaTime;
        }
        Debug.Log($"PROBE periods banner ({(byGoal ? "after a goal" : "on time")}): {string.Join(" | ", banners)}; shown {shown:F2}s of a {t:F2}s break");
        Assert.Contains(want, banners);
        StringAssert.Contains("períodos", want);
        Assert.GreaterOrEqual(shown, 1.5f, "periods score on screen in the break");
        if (!byGoal) Assert.Contains("VERMELHO VENCE O 1º PERÍODO", banners, "on time: who won it first");
        mm.QuitToMenu();
    }

    // Sudden death: a 90 s clock that runs; at time, level shots give another 90 s from a face-off,
    // more shots win the period. Acceptance: it ends by itself within 90 s (game time, sped up).
    [UnityTest]
    public IEnumerator SuddenDeathEndsOnShotsAfterNinetySeconds()
    {
        yield return Load();
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        mm.ScoreGoal(Team.Blue);
        yield return WaitState(MatchManager.State.Playing, 6);
        mm.ScoreGoal(Team.Red);
        yield return WaitState(MatchManager.State.Playing, 6);
        Assert.AreEqual(1, mm.ShotsBlue, "a goal is a shot on goal"); Assert.AreEqual(1, mm.ShotsRed);
        mm.SetClock(0.001f);
        yield return WaitState(MatchManager.State.Countdown, 1);
        Assert.IsTrue(mm.suddenDeath);
        Assert.AreEqual(MatchManager.SuddenDeathTime, mm.clock, 1e-3f, "90 s on the clock");
        yield return WaitState(MatchManager.State.Playing, 5);
        StillAll();

        // Nobody shoots: at 90 s the shots are level (1 × 1), so another round starts by itself.
        float t = 0; Time.timeScale = 8f;
        float lowest = mm.clock;
        while (mm.state == MatchManager.State.Playing && t < 100f) { yield return null; t += Time.deltaTime; lowest = Mathf.Min(lowest, mm.clock); }
        Time.timeScale = 1f;
        Debug.Log($"PROBE sudden death round 1 ended after {t:F1}s of play: {mm.state}, banners {string.Join(" | ", banners)}");
        Assert.LessOrEqual(t, MatchManager.SuddenDeathTime + 0.5f, "sudden death ends by itself within 90 s");
        Assert.Less(lowest, 1f, "the clock ran down");
        Assert.AreEqual(MatchManager.State.Countdown, mm.state, "level shots: a new face-off");
        Assert.IsTrue(mm.suddenDeath);
        Assert.AreEqual(2, mm.SuddenDeathRounds);
        Assert.AreEqual(MatchManager.SuddenDeathTime, mm.clock, 1e-3f, "another 90 s");
        Assert.Contains("CHUTES 1 × 1: MAIS 90 s", banners);
        Assert.AreEqual(0, mm.periodsBlue + mm.periodsRed);

        // Round 2: blue gets one more shot; at time blue wins the period on shots.
        yield return WaitState(MatchManager.State.Playing, 5);
        mm.SetShots(1, 2);
        mm.SetClock(0.001f);
        yield return WaitState(MatchManager.State.PeriodBreak, 1);
        Assert.AreEqual(1, mm.periodsBlue, "more shots win the period");
        Assert.Contains("AZUL VENCE NOS CHUTES 2 × 1", banners);
        yield return WaitState(MatchManager.State.Countdown, 6);
        Assert.Contains(MatchManager.PeriodsText(1, 0), banners);
        Assert.IsFalse(mm.suddenDeath, "next period is a normal one");
        Assert.AreEqual(0, mm.ShotsBlue + mm.ShotsRed, "shots count per period");
        mm.QuitToMenu();
    }

    // A match decided on shots holds its banner for a short break, then shows the result.
    [UnityTest]
    public IEnumerator MatchWonOnShotsShowsWhyBeforeTheResult()
    {
        yield return Load(goalsPerPeriod: 1);
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        mm.ScoreGoal(Team.Red);                                    // red takes period 1
        yield return WaitState(MatchManager.State.PeriodBreak, 6);
        yield return WaitState(MatchManager.State.Playing, 8);
        mm.SetClock(0.001f);                                       // 0-0: sudden death
        yield return WaitState(MatchManager.State.Countdown, 1);
        yield return WaitState(MatchManager.State.Playing, 6);
        mm.SetShots(4, 1);
        mm.SetClock(0.001f);
        yield return WaitState(MatchManager.State.PeriodBreak, 1);
        Assert.AreEqual(Team.Red, mm.matchWinner);
        Assert.AreEqual("VERMELHO VENCE NOS CHUTES 4 × 1", banners.Last());
        yield return WaitState(MatchManager.State.Result, 4);
        mm.QuitToMenu();
    }

    // Review frames (G_SHOT_DIR only): the period break banners through the game cameras, 1P and
    // 2P split, and sudden death (scoreboard clock, HUD) a few seconds in.
    [UnityTest]
    public IEnumerator PeriodBreakShots([Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        var dir = System.Environment.GetEnvironmentVariable("G_SHOT_DIR");
        if (dir == null) { Assert.Pass("no G_SHOT_DIR"); yield break; }
        yield return Load();
        GameConfig.players = players;
        string tag = players == GameConfig.Players.One ? "1p" : "2p";
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        StillAll();
        mm.ScoreGoal(Team.Blue);
        yield return WaitState(MatchManager.State.Playing, 6);
        StillAll();
        mm.SetClock(0.001f);
        yield return WaitState(MatchManager.State.PeriodBreak, 1);
        while (mm.stateTime < 0.6f) yield return null;
        GoalMomentShotsTest.Shot("g16_period_break_winner_" + tag, dir);
        while (mm.stateTime < MatchManager.PeriodsBannerAt + 0.6f) yield return null;
        GoalMomentShotsTest.Shot("g16_period_break_periods_" + tag, dir);
        yield return WaitState(MatchManager.State.Playing, 6);
        StillAll();
        mm.SetClock(0.001f);                                       // 0-0: sudden death
        yield return WaitState(MatchManager.State.Countdown, 1);
        yield return WaitState(MatchManager.State.Playing, 6);
        StillAll();
        float t = 0; while (t < 4f) { yield return null; t += Time.deltaTime; }
        GoalMomentShotsTest.Shot("g16_sudden_death_" + tag, dir);
        mm.SetClock(0.001f);                                       // 0 × 0 shots: another 90 s
        yield return null; yield return null;
        while (mm.stateTime < 0.5f) yield return null;
        GoalMomentShotsTest.Shot("g16_sudden_death_level_shots_" + tag, dir);
        mm.QuitToMenu();
    }

    // What counts as a shot on goal: the puck in front of a net, moving at it fast enough, on a line
    // between the posts. A wide shot, a slow puck, one moving away or from too far out don't count.
    [Test]
    public void ShotOnGoalDefinition()
    {
        var mouth = new Vector3(2000f, 0f, 400f); const float inward = -1f, hw = 90f;   // a net on the +x end
        bool Shot(Vector3 p, Vector3 v) => MatchManager.IsShotOnGoal(p, v, mouth, inward, hw);
        Assert.IsTrue(Shot(new Vector3(1700, 0, 400), new Vector3(1500, 0, 0)), "straight at it from the slot");
        Assert.IsTrue(Shot(new Vector3(1700, 0, 250), new Vector3(1500, 0, 700)), "on target from an angle");
        Assert.IsFalse(Shot(new Vector3(1700, 0, 400), new Vector3(1500, 0, 1400)), "wide");
        Assert.IsFalse(Shot(new Vector3(1700, 0, 400), new Vector3(300, 0, 0)), "too slow: a dribble");
        Assert.IsFalse(Shot(new Vector3(1700, 0, 400), new Vector3(-1500, 0, 0)), "moving away");
        Assert.IsFalse(Shot(new Vector3(1000, 0, 400), new Vector3(1500, 0, 0)), "from too far out");
        Assert.IsFalse(Shot(new Vector3(2100, 0, 400), new Vector3(1500, 0, 0)), "behind the goal line");
    }

    // In play: a shot that goes in counts once, a save counts, a wide one doesn't.
    [UnityTest]
    public IEnumerator ShotsOnGoalCountInPlay()
    {
        yield return Load();
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        StillAll();
        var prb = mm.Puck.GetComponent<Rigidbody>();
        var red = mm.TeamRobots(Team.Red)[0].GetComponent<Rigidbody>(); var blue = mm.TeamRobots(Team.Blue)[0].GetComponent<Rigidbody>();
        Assert.IsTrue(mm.NetMouth(Team.Red, out var mouth, out float inward, out float hw), "red net mouth");
        Debug.Log($"PROBE red net mouth {mouth} inward {inward} half width {hw:F0}");
        red.position = Rink.W(900, 860, red.position.y); blue.position = Rink.W(300, 860, blue.position.y);

        IEnumerator Fire(float z, Vector3 v)
        {
            prb.position = new Vector3(mouth.x + inward * 500f, prb.position.y, z); prb.linearVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            prb.linearVelocity = v;
            for (int i = 0; i < 40; i++) yield return new WaitForFixedUpdate();
        }

        // Wide: at the boards beside the net.
        yield return Fire(mouth.z, new Vector3(-inward * 1400f, 0, 1400f));
        Assert.AreEqual(0, mm.ShotsBlue, "wide is not a shot on goal");

        // Saved: red stands on the goal line.
        red.position = new Vector3(mouth.x + inward * 70f, red.position.y, mouth.z); red.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        yield return Fire(mouth.z, new Vector3(-inward * 1600f, 0, 0));
        Assert.AreEqual(0, mm.GoalsBlue, "saved");
        Assert.AreEqual(1, mm.ShotsBlue, "a save is a shot on goal");

        // In: counted once, not again for the goal.
        red.position = Rink.W(900, 860, red.position.y);
        yield return new WaitForFixedUpdate();
        yield return Fire(mouth.z, new Vector3(-inward * 1600f, 0, 0));
        Assert.AreEqual(1, mm.GoalsBlue, "scored");
        Assert.AreEqual(2, mm.ShotsBlue, "the goal is one more shot");
        Assert.AreEqual(0, mm.ShotsRed);
        mm.QuitToMenu();
    }

    // Online: the joiner gets the 2 s countdown (Ev.Faceoff), the period banners (Ev.Banner) and the
    // sudden death clock (snapshot) from the host.
    [UnityTest]
    public IEnumerator JoinerGetsTheCountdownBannersAndSuddenDeathClock()
    {
        yield return Load(goalsPerPeriod: 2);
        GameConfig.players = GameConfig.Players.One;
        outbox.Clear();
        NetSession.TestOutbox = (m, b) => outbox.Add((m, b));
        NetSession.SetTestRole(NetSession.Role.Host, true);
        mm.StartMatch();
        yield return WaitState(MatchManager.State.Playing, 5);
        mm.ScoreGoal(Team.Blue);
        yield return WaitState(MatchManager.State.Playing, 6);
        mm.ScoreGoal(Team.Blue);                                   // blue wins period 1
        yield return WaitState(MatchManager.State.PeriodBreak, 6);
        yield return WaitState(MatchManager.State.Playing, 8);
        mm.SetClock(0.001f);                                       // 0-0: sudden death
        yield return WaitState(MatchManager.State.Countdown, 1);
        yield return WaitState(MatchManager.State.Playing, 6);
        float t = 0; while (t < 0.5f) { yield return null; t += Time.deltaTime; }
        float hostClock = mm.clock;
        Assert.Less(hostClock, MatchManager.SuddenDeathTime, "the sudden death clock runs on the host");
        var snap = NetSession.SnapshotBytes(mm);

        var events = outbox.Where(o => o.msg == "hk.ev").Select(o => o.bytes).ToList();
        var faceoffs = events.Where(b => NetSession.EventType(b) == NetSession.Ev.Faceoff).ToList();
        var bannerEvents = events.Where(b => NetSession.EventType(b) == NetSession.Ev.Banner).ToList();
        Assert.GreaterOrEqual(faceoffs.Count, 4, "a face-off event for each countdown");

        // The joiner.
        NetSession.SetTestRole(NetSession.Role.Client, true);
        mm.SetRemoteView(true);
        mm.NetCountdown(3f);
        NetSession.DispatchEvent(faceoffs[1]);                     // the face-off after the first goal
        Assert.AreEqual(MatchManager.GoalCountdownTime, mm.CountdownLength, 1e-4f, "joiner counts 2 s after a goal");
        banners.Clear();
        foreach (var b in bannerEvents) NetSession.DispatchEvent(b);
        Debug.Log("PROBE joiner banners: " + string.Join(" | ", banners));
        Assert.Contains(MatchManager.PeriodsText(1, 0), banners, "periods score reaches the joiner");
        Assert.Contains("MORTE SÚBITA!", banners);
        mm.SetClock(0f);
        NetSession.ApplySnapshot(snap, mm);
        Assert.IsTrue(mm.suddenDeath);
        Assert.AreEqual(hostClock, mm.clock, 0.05f, "joiner shows the host's sudden death clock");
    }
}
