using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

// Robot roster: specs load, loadouts change the robot, each tool does its job, 3x3 weight budget.
public class RobotsTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);   // scene -> stretched rink

    MatchManager mm;
    string State => mm.state.ToString();
    static string[] Picks(bool blue) => GameConfig.Robots(blue);

    IEnumerator Load(GameConfig.Players players = GameConfig.Players.Two, GameConfig.Format format = GameConfig.Format.OneVsOne)
    {
        Time.timeScale = 1f;
        GameConfig.format = format; GameConfig.players = players; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        GameConfig.blueRobots = new[] { "omega", "faisca", "trator" }; GameConfig.redRobots = new[] { "omega", "canhao", "ima" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
    }

    IEnumerator StartAndPlay()
    {
        mm.StartMatch();
        float t = 0; while (State != "Playing" && t < 5) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual("Playing", State);
    }

    static RobotTools Tools(GameObject r) => r.GetComponent<RobotTools>();
    static void Trigger(GameObject r) => Tools(r).Trigger();

    // Puck at the robot's cradle spot (the pocket between the arms).
    static void PuckInPocket(GameObject robot, Rigidbody prb)
    {
        var rb = robot.GetComponent<Rigidbody>();
        float y = robot.GetComponent<RobotTools>().CradleY;
        var spot = rb.position + rb.rotation * Vector3.Scale(new Vector3(0, y, 0), robot.transform.lossyScale);
        prb.position = new Vector3(spot.x, prb.position.y, spot.z); prb.linearVelocity = Vector3.zero;
    }

    [UnityTest]
    public IEnumerator CatalogHasRobotsCoveringEveryTool()
    {
        yield return Load();
        var all = RobotCatalog.All;
        Assert.GreaterOrEqual(all.Length, 5);
        var tools = all.Select(r => r.tool.ToString()).ToList();
        foreach (var t in new[] { "Claw", "Booster", "Plow", "Kicker", "Magnets" }) Assert.Contains(t, tools, "robot with " + t);
        Assert.AreEqual(all.Length, all.Select(r => r.id).Distinct().Count(), "unique ids");
    }

    [UnityTest]
    public IEnumerator LoadoutChangesMassSizeStatsAndTool()
    {
        yield return Load();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>(); var m = blue.GetComponent<RobotMotor>();
        Picks(true)[0] = "trator"; mm.ApplyLoadouts(); yield return null;
        Assert.AreEqual(13f, rb.mass, 0.01f);
        Assert.AreEqual(125f, blue.transform.lossyScale.x, 0.5f);
        Assert.AreEqual(0.8f, m.speedMul, 0.001f);
        var blade = Part("Unidadeazul", "Blade");
        Assert.IsNotNull(blade, "plow blade"); Assert.IsNotNull(Part("Unidadeazul", "Blade Collider").GetComponent<Collider>(), "blade is solid");

        Picks(true)[0] = "omega"; mm.ApplyLoadouts(); yield return null;
        Assert.AreEqual(8f, rb.mass, 0.01f);
        Assert.AreEqual(100f, blue.transform.lossyScale.x, 0.5f);
        Assert.IsNull(Part("Unidadeazul", "Blade"), "old tool removed");
        Assert.IsNotNull(Part("Unidadeazul", "Finger"), "claw fingers");
    }

    [UnityTest]
    public IEnumerator KickerShootsThePuckInItsPocket()
    {
        yield return Load();
        Picks(true)[0] = "canhao";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var prb = Find("PUCK").GetComponent<Rigidbody>();
        PuckInPocket(blue, prb);
        yield return new WaitForFixedUpdate();
        Trigger(blue);
        yield return new WaitForFixedUpdate();
        var fwd = -blue.transform.up; fwd.y = 0; fwd.Normalize();
        var v = prb.linearVelocity; v.y = 0;
        Debug.Log($"PROBE kick: puck speed {v.magnitude:F0} along nose {Vector3.Dot(v.normalized, fwd):F2}");
        Assert.Greater(v.magnitude, 1500f, "kick speed");
        Assert.Greater(Vector3.Dot(v.normalized, fwd), 0.9f, "kicked out of the nose");
        Assert.AreEqual(1, Tools(blue).Uses);
        Trigger(blue);
        Assert.AreEqual(1, Tools(blue).Uses, "kicker cooldown");
    }

    [UnityTest]
    public IEnumerator BoosterGivesASpeedBurst()
    {
        yield return Load();
        Picks(true)[0] = "faisca";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>(); var m = blue.GetComponent<RobotMotor>();
        Trigger(blue);
        Assert.IsTrue(m.Boosting);
        rb.position = new Vector3(rb.position.x, rb.position.y, 150f);   // clear lane (the puck sits at center)
        float peak = 0;
        for (int i = 0; i < 30; i++) { yield return new WaitForFixedUpdate(); var v = rb.linearVelocity; v.y = 0; peak = Mathf.Max(peak, v.magnitude); }
        float top = GameConfig.speed * 1.25f;
        Debug.Log($"PROBE boost: peak {peak:F0} (normal top {top:F0})");
        Assert.Greater(peak, top * 1.2f, "faster than its normal top speed");
        yield return new WaitForSeconds(0.4f);
        Assert.IsFalse(m.Boosting, "burst ends");
    }

    // QA-02: a stop (goal, buzzer) ends a running boost; the frozen robot doesn't charge on.
    [UnityTest]
    public IEnumerator FreezeStopsABoost()
    {
        yield return Load();
        Picks(true)[0] = "faisca";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>(); var m = blue.GetComponent<RobotMotor>();
        rb.position = new Vector3(rb.position.x, rb.position.y, 150f);   // clear lane
        Trigger(blue);
        for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
        RobotMotor.Frozen = true;
        yield return new WaitForFixedUpdate();
        Assert.IsFalse(m.Boosting, "the stop ends the boost");
        Assert.AreEqual(0f, m.Horizontal, "no drive while frozen");
        for (int i = 0; i < 20; i++) yield return new WaitForFixedUpdate();
        var v = rb.linearVelocity; v.y = 0;
        Assert.Less(v.magnitude, 20f, "the frozen robot comes to rest");
        RobotMotor.Frozen = false;
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator ClawCarriesThePuckAndShootsIt()
    {
        yield return Load();
        Picks(true)[0] = "omega";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>(); var prb = Find("PUCK").GetComponent<Rigidbody>();
        blue.GetComponent<RobotMotor>().enabled = false;   // stand in for a player driving straight
        rb.position = new Vector3(200, rb.position.y, 400);
        yield return new WaitForFixedUpdate();
        PuckInPocket(blue, prb);
        var fwd = -blue.transform.up; fwd.y = 0; fwd.Normalize();
        for (int i = 0; i < 50; i++) { rb.linearVelocity = fwd * 700f; yield return new WaitForFixedUpdate(); }
        var rel = prb.position - rb.position; rel.y = 0;
        Debug.Log($"PROBE claw: puck {rel.magnitude:F0} from robot center after 1 s at 700, holding={Tools(blue).Holding}");
        Assert.IsTrue(Tools(blue).Holding, "puck held");
        Assert.Less(rel.magnitude, 80f, "puck carried in the pocket");
        Trigger(blue);
        yield return new WaitForFixedUpdate();
        var v = prb.linearVelocity; v.y = 0;
        Assert.Greater(Vector3.Dot(v, fwd), 1300f, "claw shot");
        Assert.IsFalse(Tools(blue).Holding);
    }

    // The pocket only takes half the puck: drive nose-first into it, then turn, and the puck rolls
    // out instead of being carried (it used to fit whole in the U and stay there).
    [UnityTest]
    public IEnumerator PuckRollsOutOfThePocketOnATurn()
    {
        yield return Load();
        Picks(true)[0] = "faisca";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>(); var prb = Find("PUCK").GetComponent<Rigidbody>();
        blue.GetComponent<RobotMotor>().enabled = false;
        Find("unidadeverm").SetActive(false);
        rb.position = new Vector3(200, rb.position.y, 400);
        yield return new WaitForFixedUpdate();
        var fwd = -blue.transform.up; fwd.y = 0; fwd.Normalize();
        var start = rb.position + fwd * 260f;
        prb.position = new Vector3(start.x, prb.position.y, start.z); prb.linearVelocity = Vector3.zero; prb.angularVelocity = Vector3.zero;
        var tools = Tools(blue);
        bool In() => tools.InPocket(prb.position, 1f);
        // Push it gently (no bounce away) along the nose, then turn hard while still driving.
        for (int i = 0; i < 30; i++) { fwd = -blue.transform.up; fwd.y = 0; rb.linearVelocity = fwd.normalized * 350f; yield return new WaitForFixedUpdate(); }
        int held = 0;
        for (int i = 0; i < 50; i++)
        {
            fwd = -blue.transform.up; fwd.y = 0;
            rb.linearVelocity = fwd.normalized * 350f; rb.angularVelocity = new Vector3(0, 3.5f, 0);
            yield return new WaitForFixedUpdate();
            if (In()) held++;
        }
        var rel = prb.position - rb.position; rel.y = 0;
        Debug.Log($"PROBE pocket turn: puck in pocket {held}/50 frames while turning, ends {rel.magnitude:F0} from robot");
        Assert.Less(held, 20, "puck carried around the turn in the pocket");
        Assert.Greater(rel.magnitude, 150f, "puck left the robot");
    }

    [UnityTest]
    public IEnumerator HeavyTeamOverBudgetCannotStart()
    {
        yield return Load(GameConfig.Players.One, GameConfig.Format.ThreeVsThree);
        GameConfig.blueRobots = new[] { "trator", "trator", "trator" };
        Assert.IsFalse(GameConfig.WithinBudget(true));
        Find("1 JOGADOR Button").GetComponent<UnityEngine.UI.Button>().onClick.Invoke(); yield return null;
        Find("JOGAR Button").GetComponent<UnityEngine.UI.Button>().onClick.Invoke(); yield return null;
        Assert.IsTrue(Find("Robots").activeInHierarchy, "robot screen");
        var start = Find("COMEÇAR Button").GetComponent<UnityEngine.UI.Button>();
        Assert.IsFalse(start.interactable, "start disabled over budget");
        start.onClick.Invoke(); yield return null;
        Assert.AreEqual("Menu", State, "match did not start");
        // Lighter teammates (13 + 6 + 6 = 25 kg); the slot buttons (› then ‹) refresh the screen.
        Picks(true)[1] = "faisca"; Picks(true)[2] = "faisca";
        var slot = Find("Azul 1").GetComponentsInChildren<UnityEngine.UI.Button>();
        slot[1].onClick.Invoke(); slot[0].onClick.Invoke(); yield return null;
        Assert.AreEqual("trator", Picks(true)[0]);
        Assert.IsTrue(start.interactable, "within budget");
        yield return new WaitForSeconds(0.3f);
        var dir = System.Environment.GetEnvironmentVariable("PROBE_DIR");
        if (dir != null) { yield return new WaitForEndOfFrame(); System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "ui_robots.png"), ScreenCapture.CaptureScreenshotAsTexture().EncodeToPNG()); }
        start.onClick.Invoke(); yield return null;
        Assert.AreNotEqual("Menu", State, "match started");
        Assert.AreEqual(13f, Find("Unidadeazul").GetComponent<Rigidbody>().mass, 0.01f);
    }

    [UnityTest]
    public IEnumerator AIUsesItsKickerAndScores()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.difficulty = GameConfig.Difficulty.Medium; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        Picks(false)[0] = "canhao";
        yield return StartAndPlay();
        var red = Find("unidadeverm"); var blue = Find("Unidadeazul");
        blue.GetComponent<RobotMotor>().enabled = false;
        var brb = blue.GetComponent<Rigidbody>(); brb.position = W(600, 850, brb.position.y);
        Time.timeScale = 3f;
        float t = 0; int score() => MatchManager.Instance.GoalsRed;
        while (score() == 0 && t < 90f) { t += Time.deltaTime; yield return null; }
        Time.timeScale = 1f;
        Debug.Log($"PROBE AI kicker: scored after {t:F1}s, kicks {Tools(red).Uses}");
        Assert.Greater(score(), 0, "AI with a kicker scores");
        Assert.Greater(Tools(red).Uses, 0, "AI used the kicker");
    }

    static Transform Part(string robot, string part) => Find(robot).transform.Find("Loadout").GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == part);

    [UnityTest]
    public IEnumerator DetailsBodyworkNumbersWheelsAndPaint()
    {
        yield return Load(GameConfig.Players.Two, GameConfig.Format.ThreeVsThree);
        mm.ApplyLoadouts(); yield return null;
        Assert.IsNotNull(Part("Unidadeazul", "Claw Piston"), "Ômega claw pistons");
        Assert.IsNotNull(Part("Unidadeazul 2", "Fin"), "Faísca fin"); Assert.IsNotNull(Part("Unidadeazul 2", "Spoiler"), "Faísca spoiler");
        Assert.IsNotNull(Part("Unidadeazul 3", "Armor Plate"), "Trator armor"); Assert.IsNotNull(Part("Unidadeazul 3", "Roll Bar"), "Trator roll bar");
        Assert.IsNotNull(Part("unidadeverm 2", "Barrel"), "Canhão barrel");
        Assert.IsNotNull(Part("unidadeverm 3", "Coil"), "Ímã coils");
        Assert.IsNull(Part("Unidadeazul 3", "Number Plate"), "no square plate on top");
        Assert.IsFalse(Find("Unidadeazul").transform.Find("Cube").GetComponent<Renderer>().enabled, "small square block hidden");
        foreach (var r in new[] { "Unidadeazul", "unidadeverm 3" })
            Assert.AreEqual(2, Find(r).transform.Find("Loadout").GetComponentsInChildren<Transform>(true).Count(t => t.name == "Wheel Pivot"), r + " wheels");
        var bluePaint = Find("Unidadeazul").transform.Find("Body1 1").GetComponent<Renderer>().sharedMaterial.GetColor("_BaseColor");
        var redPaint = Find("unidadeverm").transform.Find("Body1 1").GetComponent<Renderer>().sharedMaterial.GetColor("_BaseColor");
        Assert.Greater(bluePaint.b, bluePaint.r, "blue paint"); Assert.Greater(redPaint.r, redPaint.b, "red paint");

        // Wheels roll while driving.
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var rb = blue.GetComponent<Rigidbody>();
        blue.GetComponent<RobotMotor>().enabled = false;
        var fx = blue.GetComponent<RobotFx>();
        float a0 = fx.WheelAngle;
        var fwd = -blue.transform.up; fwd.y = 0; fwd.Normalize();
        for (int i = 0; i < 25; i++) { rb.linearVelocity = fwd * 800f; yield return new WaitForFixedUpdate(); }
        float a1 = fx.WheelAngle;
        Debug.Log($"PROBE wheels: rolled {a1 - a0:F0} deg in 0.5 s at 800");
        Assert.Greater(Mathf.Abs(a1 - a0), 300f, "wheels spin with speed");

        // Hard stop: the body dives forward. Wait on game time, not on frames: batch mode renders a
        // frame in under 1 ms, so 20 frames used to end before a single physics step saw the stop.
        float maxPitch = 0;
        for (float t = 0; t < 0.4f; t += Time.deltaTime) { rb.linearVelocity = Vector3.zero; yield return null; maxPitch = Mathf.Max(maxPitch, fx.Tilt.x); }
        Debug.Log($"PROBE tilt: nose dive {maxPitch:F1} deg on a hard stop");
        Assert.Greater(maxPitch, 2f, "body tilts on braking");
    }

    [UnityTest]
    public IEnumerator CrashesThrowSparksAndBoosterFlames()
    {
        yield return Load();
        Picks(true)[0] = "faisca";
        yield return StartAndPlay();
        var red = Find("unidadeverm"); var blue = Find("Unidadeazul");
        var rrb = red.GetComponent<Rigidbody>(); var brb = blue.GetComponent<Rigidbody>();
        rrb.position = new Vector3(634, rrb.position.y, 400); rrb.linearVelocity = Vector3.zero;
        brb.position = new Vector3(634, brb.position.y, 160);
        yield return new WaitForFixedUpdate();
        brb.linearVelocity = new Vector3(0, 0, 1600);
        // Up to 0.6 s of game time (not a frame count: batch mode frames take under 1 ms, and 40 of
        // them ended with the robots still 200 units apart).
        int sparks = 0;
        for (float t = 0; t < 0.6f && sparks == 0; t += Time.deltaTime) { yield return null; sparks = FxPool.SparkCount; }
        Debug.Log("PROBE sparks: " + sparks);
        Assert.Greater(sparks, 0, "robot crash throws sparks");

        Trigger(blue);
        yield return new WaitForSeconds(0.25f);
        var boost = Part("Unidadeazul", "Boost Particles").GetComponent<ParticleSystem>();
        Debug.Log("PROBE boost particles: " + boost.particleCount);
        Assert.Greater(boost.particleCount, 0, "booster flames");
    }

    // Screenshot only (PROBE_DIR): the five robots lined up, from the front and from behind.
    [UnityTest]
    public IEnumerator RobotShowcase()
    {
        var dir = System.Environment.GetEnvironmentVariable("PROBE_DIR");
        if (dir == null) { Assert.Pass("no PROBE_DIR"); yield break; }
        yield return Load(GameConfig.Players.Two, GameConfig.Format.ThreeVsThree);
        GameConfig.redRobots = new[] { "canhao", "ima", "omega" };
        mm.ApplyLoadouts(); yield return null;
        Find("UI Canvas").SetActive(false);
        var names = new[] { "Unidadeazul", "Unidadeazul 2", "Unidadeazul 3", "unidadeverm", "unidadeverm 2" };
        for (int i = 0; i < names.Length; i++)
        {
            var r = Find(names[i]); var rb = r.GetComponent<Rigidbody>();
            var pos = new Vector3(634 + (i - 2) * 260f, rb.position.y, 400);
            var rot = Quaternion.FromToRotation(-r.transform.up, Vector3.back) * r.transform.rotation;   // nose toward -z (camera side)
            rb.position = pos; rb.rotation = rot; r.transform.SetPositionAndRotation(pos, rot);
        }
        var cam = new GameObject("Probe Cam").AddComponent<Camera>(); cam.depth = 100; cam.fieldOfView = 40; cam.farClipPlane = 10000;
        foreach (var (name, p) in new[] { ("robots_front", new Vector3(634, 300, -450)), ("robots_back", new Vector3(634, 340, 1150)) })
        {
            cam.transform.position = p; cam.transform.LookAt(new Vector3(634, 20, 400));
            yield return new WaitForSeconds(0.2f);
            yield return new WaitForEndOfFrame();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), ScreenCapture.CaptureScreenshotAsTexture().EncodeToPNG());
        }
        Object.Destroy(cam.gameObject);
    }

    // G12: a kick with no puck in the pocket clacks and only costs a short cooldown (0.4 s), so a
    // kick 0.45 s later still fires.
    [UnityTest]
    public IEnumerator KickerMissHasAShortCooldown()
    {
        yield return Load();
        Picks(true)[0] = "canhao";
        yield return StartAndPlay();
        var blue = Find("Unidadeazul"); var prb = Find("PUCK").GetComponent<Rigidbody>(); var tl = Tools(blue);
        var prev = GameSfxHook.Whiff;
        int whiffs = 0;
        GameSfxHook.Whiff = p => { whiffs++; prev?.Invoke(p); };
        try
        {
            Assert.IsFalse(tl.InPocket(prb.position, 1.25f), "puck starts out of the pocket");
            Trigger(blue);
            Assert.AreEqual(1, tl.Uses);
            Assert.AreEqual(1, whiffs, "miss makes a sound");
            float cd = tl.Cooldown;
            Assert.Greater(cd, 0.3f, "mashing doesn't beat timing"); Assert.LessOrEqual(cd, 0.401f, "short cooldown after a miss");
            Trigger(blue);
            Assert.AreEqual(1, tl.Uses, "no second try inside the miss cooldown");

            yield return new WaitForSeconds(0.45f);
            PuckInPocket(blue, prb);
            yield return new WaitForFixedUpdate();
            Trigger(blue);
            yield return new WaitForFixedUpdate();
            var v = prb.linearVelocity; v.y = 0;
            Assert.AreEqual(2, tl.Uses, "second kick fired");
            Assert.Greater(v.magnitude, 1500f, "puck kicked");
            Assert.AreEqual(1, whiffs, "a hit doesn't clack");
        }
        finally { GameSfxHook.Whiff = prev; }
    }

    // G9 (1)-(3): every light on every robot is its team colour, no light blooms (flat, under the
    // 1.0 bloom threshold), the accent is trim only (emission <= 0.25), the Ímã's magnets are in the
    // team colour, and the deck carries a white mark that isn't colour: blue a chevron, red two bars.
    [UnityTest]
    public IEnumerator RobotLightsAreTeamColouredWithDeckMarks()
    {
        yield return Load(GameConfig.Players.Two, GameConfig.Format.ThreeVsThree);
        GameConfig.blueRobots = new[] { "trator", "faisca", "ima" }; GameConfig.redRobots = new[] { "ima", "canhao", "omega" };
        mm.ApplyLoadouts(); yield return null;
        int lights = 0;
        foreach (var team in new[] { MatchManager.Team.Red, MatchManager.Team.Blue })
        {
            bool red = team == MatchManager.Team.Red;
            var want = red ? MatchManager.RedColor : MatchManager.BlueColor;
            var wantDir = new Vector3(want.r, want.g, want.b).normalized;
            foreach (var robot in mm.TeamRobots(team))
            {
                var loadout = robot.transform.Find("Loadout");
                var fx = robot.GetComponent<RobotFx>();
                var mats = loadout.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials.Select(m => (r.name, m)))
                    .Append(("Brake On", fx.brakeOn)).Append(("Brake Off", fx.brakeOff));
                foreach (var (part, m) in mats)
                {
                    if (!m || !m.IsKeywordEnabled("_EMISSION")) continue;
                    var e = m.GetColor("_EmissionColor");
                    string where = $"{robot.name} {part}";
                    Assert.LessOrEqual(e.maxColorComponent * (part == "Magnet" ? 1.5f : 1f), RobotLoadout.MaxEmission + 1e-3f, where + ": no glow halo");
                    if (e.maxColorComponent <= RobotLoadout.TrimLevel + 1e-3f) continue;   // trim (accent, marks, numbers, headlights)
                    lights++;
                    Assert.Greater(Vector3.Dot(new Vector3(e.r, e.g, e.b).normalized, wantDir), 0.995f, where + ": light in the team colour, was " + e);
                }
                Assert.IsNull(Part(robot.name, "Chevrons"), robot.name + ": no accent chevrons");
                var mark = Part(robot.name, red ? RobotLoadout.RedMarkName : RobotLoadout.BlueMarkName);
                Assert.IsNotNull(mark, robot.name + ": team mark on the deck");
                Assert.IsNull(Part(robot.name, red ? RobotLoadout.BlueMarkName : RobotLoadout.RedMarkName), robot.name + ": not the other team's mark");
                var mc = mark.GetComponent<Renderer>().sharedMaterial.GetColor("_BaseColor");
                Assert.Greater(Mathf.Min(mc.r, mc.g, mc.b), 0.85f, "mark is white");
            }
        }
        // The Ímã on each team: its magnet pads are that team's colour.
        foreach (var (robot, red) in new[] { ("unidadeverm", true), ("Unidadeazul 3", false) })
        {
            var pads = Find(robot).transform.Find("Loadout").GetComponentsInChildren<Renderer>(true).Where(r => r.name == "Magnet").ToArray();
            Assert.AreEqual(4, pads.Length, robot + " magnets");
            var e = pads[0].sharedMaterial.GetColor("_EmissionColor");
            if (red) Assert.Greater(e.r, e.b * 2f, "red Ímã magnets are red"); else Assert.Greater(e.b, e.r * 2f, "blue Ímã magnets are blue");
        }
        Debug.Log($"PROBE team lights: {lights} lit materials checked");
        Assert.Greater(lights, 20);
    }

    // G9 review frames (G_SHOT_DIR only): the red Ímã and the blue Trator side by side in the arena,
    // from above (deck marks) and low from the front (team glow). RenderTexture shots: batch mode
    // never resumes WaitForEndOfFrame.
    [UnityTest]
    public IEnumerator TeamColourShots([Values(0, 1, 2)] int arena, [Values("ima/trator", "canhao/faisca", "faisca/canhao")] string pair)
    {
        var dir = System.Environment.GetEnvironmentVariable("G_SHOT_DIR");
        if (dir == null) { Assert.Pass("no G_SHOT_DIR"); yield break; }
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = arena;
        // red/blue in robot 0 of each team: Ímã and Trator (G9), and Faísca and Canhão on both teams (their arm chevrons are gone).
        string redBot = pair.Split('/')[0], blueBot = pair.Split('/')[1];
        GameConfig.blueRobots = new[] { blueBot, "faisca", "omega" }; GameConfig.redRobots = new[] { redBot, "canhao", "omega" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        ArenaTheme.Apply(arena);
        mm.ApplyLoadouts(); yield return null;
        Find("UI Canvas").SetActive(false);
        var c = Rink.Center;
        foreach (var (name, x) in new[] { ("unidadeverm", -170f), ("Unidadeazul", 170f) })
        {
            var r = Find(name); var rb = r.GetComponent<Rigidbody>();
            var pos = new Vector3(c.x + x, rb.position.y, c.z);
            var rot = Quaternion.FromToRotation(-r.transform.up, Vector3.back) * r.transform.rotation;   // nose toward -z (camera side)
            rb.position = pos; rb.rotation = rot; r.transform.SetPositionAndRotation(pos, rot);
        }
        { var prb = Find("PUCK").GetComponent<Rigidbody>(); var pp = new Vector3(c.x, prb.position.y, c.z - 420f); prb.position = pp; prb.transform.position = pp; }
        foreach (var cam0 in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) cam0.gameObject.SetActive(false);
        var cam = new GameObject("Probe Cam").AddComponent<Camera>(); cam.depth = 100; cam.fieldOfView = 35; cam.farClipPlane = 20000;
        foreach (var (shot, p, look) in new[] {
            ("front", new Vector3(c.x, 230, c.z - 820), new Vector3(c.x, 40, c.z)),
            ("above", new Vector3(c.x, 620, c.z + 160), new Vector3(c.x, 0, c.z - 20)),
            ("chase", new Vector3(c.x, 260, c.z + 700), new Vector3(c.x, 40, c.z)) })
        {
            cam.transform.position = p; cam.transform.LookAt(look);
            yield return new WaitForSeconds(0.3f);
            GoalMomentShotsTest.Shot($"g9_{redBot}_red_{blueBot}_blue_arena{arena}_{shot}", dir);
        }
        Object.Destroy(cam.gameObject);
    }
}
