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

    // Sprint 6 round 2 (own goals traced in the 1P release runs): three ways Fácil still scored on itself.

    // Red Fácil AI on its own, blue parked idle, in the menu (no match flow: a goal just resets the puck).
    static IEnumerator EasyRed(int arena, System.Action<GameObject, AIRobotInput> setup)
    {
        yield return LoadScene(GameConfig.Difficulty.Easy, arena);
        var mm = MatchManager.Instance;
        var red = mm.TeamRobots(Team.Red)[0]; var blue = mm.TeamRobots(Team.Blue)[0];
        blue.GetComponent<RobotMotor>().enabled = false;
        var brb = blue.GetComponent<Rigidbody>(); brb.position = Rink.W(-250, 860, brb.position.y);
        var ra = red.GetComponent<AIRobotInput>() ?? red.AddComponent<AIRobotInput>();
        ra.puck = mm.Puck.transform; ra.blueTeam = false; ra.role = AIRobotInput.Role.Attack; ra.SetDifficulty(GameConfig.Difficulty.Easy);
        ra.Roll = () => 1f;   // the keeper reflex never fires: only the AI's own play is tested
        ra.enabled = true; red.GetComponent<RobotMotor>().input = ra;
        RobotMotor.Frozen = false;
        setup(red, ra);
    }

    // A robot at `at`, nose along fwd, driving at speed.
    static void Place(GameObject robot, Vector3 at, Vector3 fwd, float speed)
    {
        var rrb = robot.GetComponent<Rigidbody>();
        Vector3 nose = rrb.rotation * Vector3.down; nose.y = 0;
        fwd.y = 0; fwd.Normalize();
        var rot = Quaternion.AngleAxis(Vector3.SignedAngle(nose, fwd, Vector3.up), Vector3.up) * rrb.rotation;   // a yaw: stays upright
        at.y = rrb.position.y; rrb.position = at; rrb.rotation = rot; robot.transform.SetPositionAndRotation(at, rot);
        rrb.linearVelocity = fwd * speed; rrb.angularVelocity = Vector3.zero;
    }

    // ...with the puck in its claw's cradle.
    static void InClaw(GameObject robot, Vector3 at, Vector3 fwd, float speed)
    {
        Place(robot, at, fwd, speed);
        var rrb = robot.GetComponent<Rigidbody>(); var tools = robot.GetComponent<RobotTools>();
        var prb = MatchManager.Instance.Puck.GetComponent<Rigidbody>();
        Vector3 spot = rrb.position + rrb.rotation * Vector3.Scale(new Vector3(0f, tools.CradleY, 0f), robot.transform.lossyScale); spot.y = prb.position.y;
        prb.position = spot; prb.transform.position = spot; prb.linearVelocity = rrb.linearVelocity; prb.angularVelocity = Vector3.zero;
    }

    // Turning round with the puck in the claw (it caught it facing its own net): at Fácil's top speed the
    // 0.15 crawl of a sharp turn is under the 120 units/s the cradle needs, so the puck dropped out, the
    // own-net guard steered on, the claw caught it again... and it drifted the puck down to its own net
    // (Fábrica: 90 s without a goal). It now carries it round and heads for the net it attacks.
    [UnityTest]
    public IEnumerator EasyTurnsRoundWithThePuckInTheClaw()
    {
        GameObject red = null; AIRobotInput ra = null;
        yield return EasyRed(2, (r, a) => { red = r; ra = a; });
        var tools = red.GetComponent<RobotTools>(); var rrb = red.GetComponent<Rigidbody>();
        var prb = MatchManager.Instance.Puck.GetComponent<Rigidbody>();
        Assert.AreEqual(RobotTool.Claw, tools.Tool, "red 1x1 robot (omega) has the claw");
        var start = Rink.W(700, 400);
        InClaw(red, start, Vector3.right, 300f);   // facing +x: its own net
        float x0 = prb.position.x, maxX = x0, t = 0; bool facing = false;
        Time.timeScale = 2f;
        while (t < 4f && !facing && tools.Uses == 0)
        {
            yield return new WaitForFixedUpdate(); t += Time.fixedDeltaTime;
            maxX = Mathf.Max(maxX, prb.position.x);
            Vector3 f = rrb.rotation * Vector3.down; f.y = 0;
            facing = Vector3.Angle(f, Vector3.left) < 30f && tools.Holding && Vector3.Distance(prb.position, rrb.position) < 200f;
        }
        Time.timeScale = 1f;
        Debug.Log($"PROBE Fácil claw turn: facing the net it attacks with the puck held after {t:F2}s ({facing}), shots {tools.Uses}, puck went {maxX - x0:F0} toward its own net, mode {ra.Mode}");
        Assert.IsTrue(facing, "turned round to the net it attacks with the puck still in the claw");
        Assert.Less(maxX - x0, 400f, "didn't carry the puck down toward its own net");
    }

    // Carrying the puck down beside the net it attacks: a shot from out wide hits the frame or the end boards
    // and the rebound ran the length of the rink into its own net. Fácil shoots from in front, not wide.
    [UnityTest]
    public IEnumerator EasyDoesNotShootFromBesideTheNet()
    {
        GameObject red = null; AIRobotInput ra = null;
        yield return EasyRed(0, (r, a) => { red = r; ra = a; });
        var tools = red.GetComponent<RobotTools>(); var rrb = red.GetComponent<Rigidbody>();
        Vector3 goal = Rink.BlueGoal; goal.y = 0;
        Vector3 axis = goal - Rink.Center; axis.y = 0;
        var at = Rink.W(-250, 760); at.y = 0;
        InClaw(red, at, goal - at, 300f);   // beside the net, already facing it
        Assert.Greater(Vector3.Angle(goal - at, axis), 55f, "starts out wide");
        float t = 0, worst = 0; int shots = 0;
        Time.timeScale = 2f;
        while (t < 6f && shots == 0)
        {
            yield return new WaitForFixedUpdate(); t += Time.fixedDeltaTime;
            if (tools.Uses > shots) { shots = tools.Uses; Vector3 me = rrb.position; me.y = 0; worst = Vector3.Angle(goal - me, axis); }
        }
        Time.timeScale = 1f;
        Debug.Log($"PROBE Fácil wide shot: {shots} shots in {t:F2}s, angle off the axis at the shot {worst:F0} deg, mode {ra.Mode}");
        Assert.Less(worst, 45f, "Fácil shot from out wide");
    }

    // A puck already sliding at the AI's own net with the AI behind it (the classic rebound off the far
    // boards). Seen 0.4 s late the puck looked behind it, so Fácil stopped to set up behind it, or shadowed
    // it from beside, and the puck slid into its own net. It now races it back (at its sprint 0.7) on a
    // line beside the puck's path and gets in front. Keeper reflex off, so this is the race alone.
    [UnityTest]
    public IEnumerator EasyRacesAPuckBackToItsNet([Values(0, 1, 2)] int arena)
    {
        GameObject red = null; AIRobotInput ra = null;
        yield return EasyRed(arena, (r, a) => { red = r; ra = a; });
        var prb = MatchManager.Instance.Puck.GetComponent<Rigidbody>();
        Vector3 own = Rink.RedGoal; own.y = 0;
        int goals = 0; var log = new System.Text.StringBuilder();
        var setups = new[] { (pz: 500f, sp: 550f, dz: 80f), (pz: 250f, sp: 600f, dz: -90f), (pz: 650f, sp: 500f, dz: 120f), (pz: 400f, sp: 650f, dz: 60f) };
        Time.timeScale = 3f;
        foreach (var su in setups)
        {
            var p = Rink.W(250, su.pz, prb.position.y);
            Vector3 dir = own - new Vector3(p.x, 0, p.z); dir.Normalize();
            var me = p - dir * 160f + Vector3.forward * su.dz;
            Place(red, me, dir, 500f);   // at the puck's back, going its way
            prb.position = p; prb.transform.position = p; prb.linearVelocity = dir * su.sp; prb.angularVelocity = Vector3.zero;
            int before = global::Puck.GoalsCounted; float t = 0; var trail = new Queue<string>();
            var rrb = red.GetComponent<Rigidbody>();
            while (t < 6f && global::Puck.GoalsCounted == before)
            {
                yield return new WaitForFixedUpdate(); t += Time.fixedDeltaTime;
                Vector3 m = rrb.position, pp = prb.position;
                if (Mathf.RoundToInt(t / Time.fixedDeltaTime) % 10 == 0) { trail.Enqueue($"{t:F1} {ra.Mode} me({m.x:F0},{m.z:F0}) d={ra.Drive:F2} tg({ra.Target.x:F0},{ra.Target.z:F0}) p({pp.x:F0},{pp.z:F0})"); if (trail.Count > 12) trail.Dequeue(); }
                if (Vector3.Dot(prb.linearVelocity, dir) < 150f && t > 1f) break;   // stopped or turned back: saved
            }
            if (global::Puck.GoalsCounted > before) { goals++; log.Append($" [puck z {su.pz} at {su.sp}: in after {t:F1}s, mode {ra.Mode}; " + string.Join(" | ", trail) + "]"); }
        }
        Time.timeScale = 1f;
        Debug.Log($"PROBE Fácil race back arena {arena}: {goals} of {setups.Length} slid into its own net{log}");
        Assert.AreEqual(0, goals, "pucks that slid into Fácil's own net with it racing back");
    }

    // Round 2, EasyGoesAroundThePuck... traced: the guard timed its brake from the closest approach of the
    // two centres, which comes ~0.4 s after the robot actually touches the puck, so it touched before it
    // braked; a dead-centre slide gave it no contact normal (no brake at all); and from a standstill with
    // its nose on the puck it pulled away straight into it. On Gelo, the puck between Fácil and its own net
    // (or drifting across its way), Fácil must stop short instead of knocking it at its net.
    [UnityTest]
    public IEnumerator EasyStopsShortOfThePuckOnItsNetSide()
    {
        GameObject red = null; AIRobotInput ra = null;
        yield return EasyRed(1, (r, a) => { red = r; ra = a; });
        Assert.Less(RobotMotor.Grip, 0.5f, "Gelo");
        var prb = MatchManager.Instance.Puck.GetComponent<Rigidbody>(); var rrb = red.GetComponent<Rigidbody>();
        Vector3 own = Rink.RedGoal; own.y = 0;
        // Robot offset from the puck, its nose and speed (along +x, at its own net), and the puck's drift.
        var setups = new[] {
            (name: "head on at 300", off: new Vector3(-175, 0, 0), fwd: Vector3.right, sp: 300f, pv: Vector3.zero),
            (name: "glancing at 300", off: new Vector3(-175, 0, 55), fwd: Vector3.right, sp: 300f, pv: Vector3.zero),
            (name: "nose on it, standing", off: new Vector3(-140, 0, 0), fwd: Vector3.right, sp: 0f, pv: Vector3.zero),
            (name: "puck drifting across", off: new Vector3(-150, 0, -150), fwd: Vector3.right, sp: 250f, pv: new Vector3(40, 0, -150)) };
        var bad = new List<string>();
        Time.timeScale = 2f;
        foreach (var su in setups)
        {
            var p = Rink.W(900, 420, prb.position.y);
            Place(red, p + su.off, su.fwd, su.sp);
            prb.position = p; prb.transform.position = p; prb.linearVelocity = su.pv; prb.angularVelocity = Vector3.zero;
            float t = 0, worst = 0; int before = global::Puck.GoalsCounted;
            while (t < 2f && global::Puck.GoalsCounted == before)
            {
                yield return new WaitForFixedUpdate(); t += Time.fixedDeltaTime;
                Vector3 v = prb.linearVelocity; v.y = 0; Vector3 pp = prb.position; pp.y = 0;
                worst = Mathf.Max(worst, Vector3.Dot(v, (own - pp).normalized));
            }
            Debug.Log($"PROBE Fácil stops short ({su.name}): puck's top speed at its own net {worst:F0}, mode {ra.Mode}");
            if (worst > 200f || global::Puck.GoalsCounted > before) bad.Add($"{su.name}: {worst:F0}");
        }
        Time.timeScale = 1f;
        Assert.IsEmpty(bad, "Fácil knocked the puck at its own net");
    }
}
