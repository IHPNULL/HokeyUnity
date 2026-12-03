using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 4 G2 (review finding G8): on Fácil the AI's no-delay keeper reflex only
// fires on half its chances and it races back at 0.7, so a beginner can carry the puck in.
public class AIFairnessTest
{
    [TearDown] public void TearDown() { Time.timeScale = 1f; RobotMotor.Frozen = false; }

    [Test]
    public void DifficultySetsReflexChanceAndSprint()
    {
        var go = new GameObject("ai"); var a = go.AddComponent<AIRobotInput>();
        try
        {
            a.SetDifficulty(GameConfig.Difficulty.Easy);
            Assert.AreEqual(0.5f, a.reflexChance); Assert.AreEqual(0.7f, a.sprintFraction); Assert.IsTrue(a.ownNetGuard, "Fácil never knocks the puck at its own net");
            a.SetDifficulty(GameConfig.Difficulty.Medium);
            Assert.AreEqual(0.8f, a.reflexChance); Assert.AreEqual(0.9f, a.sprintFraction); Assert.IsFalse(a.ownNetGuard);
            a.SetDifficulty(GameConfig.Difficulty.Hard);
            Assert.AreEqual(1f, a.reflexChance); Assert.AreEqual(0.9f, a.sprintFraction);
            Assert.AreEqual(0.97f, a.speedFraction, "Hard is as before");
        }
        finally { Object.DestroyImmediate(go); }
    }

    static IEnumerator LoadScene(GameConfig.Difficulty diff, int arena = 0)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = diff; GameConfig.goalsPerPeriod = 99; GameConfig.minutesPerPeriod = 99; GameConfig.arena = arena;
        GameConfig.blueRobots = new[] { "omega", "faisca", "trator" }; GameConfig.redRobots = new[] { "omega", "canhao", "ima" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
    }

    // The sim the decision asks for, as a shooting drill so both difficulties face the same shots:
    // the red AI starts upfield of the puck, the puck slides at its net (fixed seed, so the same 40
    // shots each time), and the red keeper reflex has its chance. Fácil fires on fewer of them, so
    // fewer keeper triggers per minute of drill.
    const int Shots = 40; const float PerShot = 1.5f;

    [UnityTest]
    public IEnumerator EasyKeeperFiresLessThanMediumOnTheSameShots()
    {
        var perMin = new Dictionary<GameConfig.Difficulty, float>();
        foreach (var diff in new[] { GameConfig.Difficulty.Easy, GameConfig.Difficulty.Medium })
        {
            yield return LoadScene(diff);
            var mm = MatchManager.Instance;   // stays in Menu: no match flow, a goal just resets the puck
            var red = mm.TeamRobots(Team.Red)[0]; var blue = mm.TeamRobots(Team.Blue)[0];
            var rrb = red.GetComponent<Rigidbody>(); var prb = mm.Puck.GetComponent<Rigidbody>();
            var rot = rrb.rotation;
            blue.GetComponent<RobotMotor>().enabled = false;
            var brb = blue.GetComponent<Rigidbody>(); brb.position = Rink.W(-250, 860, brb.position.y);
            var ra = red.GetComponent<AIRobotInput>() ?? red.AddComponent<AIRobotInput>();
            ra.puck = mm.Puck.transform; ra.blueTeam = false; ra.role = AIRobotInput.Role.Attack; ra.SetDifficulty(diff);
            var dice = new System.Random(99); ra.Roll = () => (float)dice.NextDouble();
            ra.enabled = true; red.GetComponent<RobotMotor>().input = ra;
            RobotMotor.Frozen = false;
            var rng = new System.Random(7);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            int goalsBefore = global::Puck.GoalsCounted;
            Time.timeScale = 4f;
            for (int i = 0; i < Shots; i++)
            {
                rrb.position = Rink.W(R(720, 880), R(250, 550), rrb.position.y); rrb.rotation = rot;
                rrb.linearVelocity = Vector3.zero; rrb.angularVelocity = Vector3.zero;
                var p = Rink.W(R(980, 1120), R(250, 550), prb.position.y);
                prb.position = p; prb.angularVelocity = Vector3.zero;
                var aim = Rink.RedGoal + new Vector3(0, 0, R(-200, 200)); aim.y = p.y;
                prb.linearVelocity = (aim - p).normalized * R(750, 1100);
                for (int s = 0; s < Mathf.RoundToInt(PerShot / Time.fixedDeltaTime); s++) yield return new WaitForFixedUpdate();
            }
            Time.timeScale = 1f;
            perMin[diff] = ra.KeeperTriggers / (Shots * PerShot / 60f); int letIn = global::Puck.GoalsCounted - goalsBefore;
            Debug.Log($"PROBE AI drill {diff}: red keeper fired {ra.KeeperTriggers} of {ra.KeeperChances} chances on {Shots} shots ({perMin[diff]:F1}/min); goals let in {letIn}");
            Assert.Greater(ra.KeeperChances, Shots / 2, "the drill gives the keeper chances");
        }
        Assert.Less(perMin[GameConfig.Difficulty.Easy], perMin[GameConfig.Difficulty.Medium], "Fácil's keeper reflex fires less often per minute than Médio's");
    }

    // The finding's free-play sim, shortened: a Hard blue AI against the red AI on Fácil, then on
    // Médio. Logged only (a few minutes of play is too noisy to assert): keeper triggers per minute
    // and blue goals per minute (the finding hopes for 2x on Fácil over Médio).
    const float SimMinutes = 3f, Speed = 12f;

    [UnityTest]
    public IEnumerator FreePlaySimAgainstAHardAI()
    {
        foreach (var diff in new[] { GameConfig.Difficulty.Easy, GameConfig.Difficulty.Medium })
        {
            Random.InitState(1234);
            yield return LoadScene(diff);
            var mm = MatchManager.Instance;
            mm.StartMatch();
            var blue = mm.TeamRobots(Team.Blue)[0]; var red = mm.TeamRobots(Team.Red)[0];
            var ba = blue.GetComponent<AIRobotInput>(); ba.SetDifficulty(GameConfig.Difficulty.Hard); ba.enabled = true;
            blue.GetComponent<RobotMotor>().input = ba;
            var ra = red.GetComponent<AIRobotInput>();
            Time.timeScale = Speed;
            float play = 0, real = 0;
            while (play < SimMinutes * 60f && real < 120f)
            {
                yield return null;
                if (mm.state == MatchManager.State.Playing) play += Time.deltaTime;
                real += Time.unscaledDeltaTime;
            }
            Time.timeScale = 1f;
            float min = play / 60f;
            Debug.Log($"PROBE AI sim {diff}: {min:F2} min of play in {real:F0}s real; red keeper {ra.KeeperTriggers} fired of {ra.KeeperChances} chances ({ra.KeeperTriggers / min:F1}/min); blue goals {mm.GoalsBlue} ({mm.GoalsBlue / min:F2}/min), red goals {mm.GoalsRed}");
            Assert.Greater(min, SimMinutes * 0.9f, "the sim ran");
            mm.QuitToMenu();
        }
    }

    // Sprint 6 A1: Fácil stays slow to react and to sprint, but never knocks the puck at its own net.
    // On Gelo (a third of the grip, the puck slides the length of the rink) the red AI starts on the
    // wrong side of a slow puck, between it and the net it attacks, and has to get around it. The
    // keeper reflex never fires (the dice always miss), so only the AI's own touches are tested: none
    // may send the puck toward its own net, and the puck never ends in it.
    const int AroundSetups = 30; const float PerSetup = 3.5f, OwnwardSpeed = 350f;

    // The puck's line reaches the goal line (x of the net) within MouthReach of the net's centre:
    // headed at the net, posts and a margin included.
    const float MouthReach = 300f;
    static bool AtMouth(Vector3 p, Vector3 v, Vector3 goal)
    {
        float dx = goal.x - p.x;
        if (Mathf.Abs(v.x) < 1f || Mathf.Sign(v.x) != Mathf.Sign(dx)) return false;
        return Mathf.Abs(p.z + v.z * dx / v.x - goal.z) < MouthReach;
    }

    [UnityTest]
    public IEnumerator EasyGoesAroundThePuckWithoutKnockingItAtItsOwnNet()
    {
        yield return LoadScene(GameConfig.Difficulty.Easy, arena: 1);
        var mm = MatchManager.Instance;   // Menu: no match flow
        var red = mm.TeamRobots(Team.Red)[0]; var blue = mm.TeamRobots(Team.Blue)[0];
        var rrb = red.GetComponent<Rigidbody>(); var prb = mm.Puck.GetComponent<Rigidbody>();
        var rot = rrb.rotation;
        blue.GetComponent<RobotMotor>().enabled = false;
        var brb = blue.GetComponent<Rigidbody>(); brb.position = Rink.W(-250, 860, brb.position.y);
        var ra = red.GetComponent<AIRobotInput>() ?? red.AddComponent<AIRobotInput>();
        ra.puck = mm.Puck.transform; ra.blueTeam = false; ra.role = AIRobotInput.Role.Attack; ra.SetDifficulty(GameConfig.Difficulty.Easy);
        ra.Roll = () => 1f;   // the keeper reflex never fires
        ra.enabled = true; red.GetComponent<RobotMotor>().input = ra;
        var tools = red.GetComponent<RobotTools>();
        RobotMotor.Frozen = false;
        Assert.Less(RobotMotor.Grip, 0.5f, "Gelo");
        var rng = new System.Random(11);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        Vector3 own = Rink.RedGoal; own.y = 0f;   // red defends +x
        int ownward = 0, ownGoals = 0, touches = 0; var log = new System.Text.StringBuilder();
        Time.timeScale = 4f;
        for (int i = 0; i < AroundSetups; i++)
        {
            var p = Rink.W(R(150, 1100), R(150, 650), prb.position.y);
            prb.position = p; prb.angularVelocity = Vector3.zero;
            float a = R(0f, 360f) * Mathf.Deg2Rad;
            prb.linearVelocity = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * R(0f, 300f);
            // Upfield of the puck (toward the net it attacks), facing anywhere.
            var rp = RinkBuilder.ClampInside(p + new Vector3(-R(130f, 380f), 0f, R(-220f, 220f)), 90f); rp.y = rrb.position.y;
            rrb.position = rp; rrb.rotation = Quaternion.Euler(0f, R(0f, 360f), 0f) * rot;
            rrb.linearVelocity = Vector3.zero; rrb.angularVelocity = Vector3.zero;
            yield return new WaitForFixedUpdate();
            Vector3 lastV = prb.linearVelocity; lastV.y = 0f; var trail = new Queue<string>();
            for (int s = 0; s < Mathf.RoundToInt(PerSetup / Time.fixedDeltaTime); s++)
            {
                yield return new WaitForFixedUpdate();
                Vector3 v = prb.linearVelocity; v.y = 0f;
                Vector3 pp = prb.position; pp.y = 0f; Vector3 me = rrb.position; me.y = 0f;
                Vector3 toOwn = (own - pp).normalized;
                var rv0 = rrb.linearVelocity; trail.Enqueue($"{ra.Mode} me({me.x:F0},{me.z:F0}) v({rv0.x:F0},{rv0.z:F0}) d={ra.Drive:F2} tg({ra.Target.x:F0},{ra.Target.z:F0}) p({pp.x:F0},{pp.z:F0})"); if (trail.Count > 20) trail.Dequeue();
                if ((v - lastV).magnitude > 150f && Vector3.Distance(me, pp) < 190f && !tools.Holding)   // a knock, not a claw catch
                {
                    touches++;
                    float vOwn = Vector3.Dot(v, toOwn), before = Vector3.Dot(lastV, toOwn);
                    if (vOwn > OwnwardSpeed && vOwn - before > 200f && AtMouth(pp, v, own))
                    { ownward++; log.Append($" [setup {i} t={s * Time.fixedDeltaTime:F2}s {ra.Mode} me({me.x:F0},{me.z:F0}) puck({pp.x:F0},{pp.z:F0}) v->own {before:F0}->{vOwn:F0}] TRAIL " + string.Join(" | ", trail)); }
                }
                lastV = v;
                if (pp.x > own.x - 60f && Mathf.Abs(pp.z - own.z) < 220f) { ownGoals++; log.Append($" [setup {i}: own goal]"); break; }
            }
        }
        Time.timeScale = 1f;
        Debug.Log($"PROBE Fácil around on Gelo: {AroundSetups} setups, {touches} touches, {ownward} sent the puck at its own net, {ownGoals} own goals{log}");
        Assert.AreEqual(0, ownward, "Fácil touches that send the puck toward its own net");
        Assert.AreEqual(0, ownGoals, "own goals");
    }
}
