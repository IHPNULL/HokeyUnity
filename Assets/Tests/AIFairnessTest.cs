using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 4 G2 (review finding G8): on Fácil the AI's no-delay reflexes (keeper, own-goal dodge) only
// fire on half their chances and it races back at 0.7, so a beginner can carry the puck in.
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
            Assert.AreEqual(0.5f, a.reflexChance); Assert.AreEqual(0.7f, a.sprintFraction);
            a.SetDifficulty(GameConfig.Difficulty.Medium);
            Assert.AreEqual(0.8f, a.reflexChance); Assert.AreEqual(0.9f, a.sprintFraction);
            a.SetDifficulty(GameConfig.Difficulty.Hard);
            Assert.AreEqual(1f, a.reflexChance); Assert.AreEqual(0.9f, a.sprintFraction);
            Assert.AreEqual(0.97f, a.speedFraction, "Hard is as before");
        }
        finally { Object.DestroyImmediate(go); }
    }

    static IEnumerator LoadScene(GameConfig.Difficulty diff)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = diff; GameConfig.goalsPerPeriod = 99; GameConfig.minutesPerPeriod = 99; GameConfig.arena = 0;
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
}
