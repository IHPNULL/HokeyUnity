using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 2, track D: the goal moment. The puck rests in the net through the goal pause and is
// reset at kickoff (D1), the goal confetti (D2), the out-of-rink face-off (D3) and the tool chip's
// ready flash and the claw's neutral state (D4).
// With PROBE_DIR set, the goal and DISCO FORA frames are saved as PNGs (d_*.png).
public class GoalMomentTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);
    static float Flat(Vector3 d) => new Vector2(d.x, d.z).magnitude;   // the puck settles a little onto the ice

    MatchManager mm; GameUI ui;
    string State => mm.state.ToString();
    string[] savedBlue;

    IEnumerator Load(GameConfig.Players players = GameConfig.Players.Two)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        GameConfig.players = players; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        savedBlue = (string[])GameConfig.Robots(true).Clone();
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        ui = mm.GetComponent<GameUI>();
        Assert.IsNotNull(mm, "MatchManager missing");
    }

    [TearDown]
    public void Restore()
    {
        if (savedBlue != null) { var b = GameConfig.Robots(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i]; }
        Time.timeScale = 1f;
    }

    IEnumerator WaitState(string s, float max)
    {
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    // Renders the top camera (with the HUD canvas moved onto it for the shot) into a PNG. In batch
    // mode WaitForEndOfFrame never resumes, so ScreenCapture can't be used here.
    static IEnumerator Shot(string name)
    {
        var dir = System.Environment.GetEnvironmentVariable("PROBE_DIR");
        if (dir == null) yield break;
        var cam = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled).OrderByDescending(c => c.depth).FirstOrDefault();
        if (!cam) yield break;
        const int w = 1600, h = 900;
        var canvas = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).FirstOrDefault(c => c.name == "UI Canvas");
        var mode = canvas ? canvas.renderMode : RenderMode.ScreenSpaceOverlay;
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        var prevT = cam.targetTexture; var prevR = cam.rect;
        cam.targetTexture = rt; cam.rect = new Rect(0, 0, 1, 1);
        if (canvas) { canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = cam; canvas.planeDistance = cam.nearClipPlane + 1f; Canvas.ForceUpdateCanvases(); }
        cam.Render();
        if (canvas) { canvas.renderMode = mode; canvas.worldCamera = null; }
        cam.targetTexture = prevT; cam.rect = prevR;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
    }

    // A test-only camera on the scored net, from the rink side and a little above (the game's
    // cameras are left alone: the goal camera belongs to track C).
    static Camera NetCam(Vector3 net)
    {
        if (System.Environment.GetEnvironmentVariable("PROBE_DIR") == null) return null;
        var cam = new GameObject("Probe Net Cam").AddComponent<Camera>();
        cam.transform.position = net + new Vector3(-620f, 300f, -420f);
        cam.transform.LookAt(net + Vector3.up * 120f);
        cam.depth = 100; cam.fieldOfView = 50; cam.nearClipPlane = 5; cam.farClipPlane = 10000;
        return cam;
    }

    // Robots parked by the side boards, out of the shot lane.
    void ParkRobots()
    {
        foreach (var t in new[] { Team.Red, Team.Blue })
            foreach (var r in mm.TeamRobots(t).Where(r => r.activeInHierarchy))
            {
                var rb = r.GetComponent<Rigidbody>();
                rb.position = W(t == Team.Red ? 900 : 300, 860, rb.position.y); rb.linearVelocity = Vector3.zero;
            }
    }

    // ---- D1 + D2 ------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator PuckRestsInNetCountsOnceAndConfettiInScorerColour()
    {
        yield return Load();
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        ParkRobots();
        var prb = mm.Puck.GetComponent<Rigidbody>(); var pk = mm.Puck.GetComponent<Puck>();
        var net = SceneRefs.Current.redGoal;   // "gol": blue scores here
        var trigger = net.GetComponent<Collider>().bounds;
        prb.position = W(1250, 400, prb.position.y); prb.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        int counted = Puck.GoalsCounted, bursts = FxPool.GoalBursts;
        int poolChildren = Find("Fx Pool").transform.childCount;
        prb.linearVelocity = new Vector3(1600, 0, 0);
        float t = 0; while (mm.GoalsBlue == 0 && t < 4f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(1, mm.GoalsBlue, "the shot scored");
        yield return null;
        Assert.AreEqual("GoalPause", State);
        Assert.IsTrue(pk.InNet, "puck held in the net");
        var cam = NetCam(net.transform.position);

        // D2: the burst is out one frame after the goal, in blue, from the pool.
        Assert.Greater(FxPool.ConfettiCount, 50, "confetti burst");
        Assert.AreEqual(bursts + 1, FxPool.GoalBursts, "one burst per goal");
        Assert.IsTrue(FxPool.FrameFlashing, "goal frame blinks");
        // S1: the GOL banner is white on an ink plate with a team-colour bar, readable over confetti.
        Assert.AreEqual("GOL DO AZUL!", ui.BannerText);
        Assert.IsTrue(ui.BannerOnPlate, "banner on its ink plate");
        Assert.AreEqual(Color.white, ui.BannerTextColor, "white banner text");
        var bar = ui.BannerBarColor; Assert.AreEqual(MatchManager.BlueColor.b, bar.b, 0.01f); Assert.AreEqual(MatchManager.BlueColor.r, bar.r, 0.01f);
        Assert.Greater(ui.BannerRect.rect.width, 400f, "the plate covers the text");
        var ps = FxPool.Confetti;
        var parts = new ParticleSystem.Particle[ps.main.maxParticles];
        int n = ps.GetParticles(parts);
        static bool Near(Color32 a, Color b) => Mathf.Abs(a.r / 255f - b.r) < 0.02f && Mathf.Abs(a.g / 255f - b.g) < 0.02f && Mathf.Abs(a.b / 255f - b.b) < 0.02f;
        int blue = parts.Take(n).Count(p => Near(p.startColor, MatchManager.BlueColor));
        int red = parts.Take(n).Count(p => Near(p.startColor, MatchManager.RedColor));
        int paper = parts.Take(n).Count(p => Near(p.startColor, FxPool.PaperColor));
        Debug.Log($"PROBE goal confetti: {n} pieces, {blue} blue, {paper} paper, {red} red; trigger {trigger.center} size {trigger.size}");
        Assert.AreEqual(n, blue + paper, "only the scorer's colour and plain paper");
        Assert.Greater(blue, n * 0.7f, "mostly the scoring team's colour");
        Assert.AreEqual(0, red);

        // Frames of the goal moment: 0.1, 0.5 and 1.2 s after the goal.
        foreach (var (at, name) in new[] { (0.1f, "d_goal_burst_0.1s"), (0.5f, "d_goal_burst_0.5s"), (1.2f, "d_goal_burst_1.2s") })
        {
            while (mm.stateTime < at) yield return null;
            yield return Shot(name);
            if (at == 0.5f)
            {
                // D1: still in the net half a second later, and resting.
                var p = prb.position;
                var box = trigger; box.Expand(new Vector3(10f, 40f, 10f));
                Debug.Log($"PROBE puck in net at 0.5 s: {p} speed {prb.linearVelocity.magnitude:F0}");
                Assert.IsTrue(box.Contains(p), $"puck {p} inside the goal {trigger}");
                Assert.Less(new Vector2(prb.linearVelocity.x, prb.linearVelocity.z).magnitude, 60f, "puck settles in the net");
            }
        }

        // Rattle it out of the trigger and back in during the pause: still one goal.
        var rest = prb.position;
        prb.position = new Vector3(trigger.min.x - 60f, rest.y, trigger.center.z); prb.linearVelocity = new Vector3(1500, 0, 0);
        yield return new WaitForSeconds(0.3f);
        Assert.AreEqual(1, mm.GoalsBlue, "a puck sitting in the net doesn't score again");
        Assert.AreEqual(counted + 1, Puck.GoalsCounted, "counted once");
        Debug.Log($"PROBE rattle: puck back at {prb.position}, in trigger {trigger.Contains(prb.position)}");
        yield return new WaitForSeconds(0.3f);
        yield return Shot("d_puck_resting_in_net");
        if (cam) Object.Destroy(cam.gameObject);

        // Kickoff: the puck is back on the face-off spot and can score again.
        yield return WaitState("Countdown", 3f);
        yield return new WaitForFixedUpdate();
        Assert.Less(Flat(prb.position - Puck.originalPos), 1f, "puck at centre after kickoff");
        Assert.IsFalse(pk.InNet);
        Assert.AreEqual(1, mm.GoalsBlue);

        // The confetti is recycled: it dies away and the next goal reuses the same pooled particles.
        float wait = 0; while (FxPool.ConfettiCount > 0 && wait < FxPool.GoalBurstLife + 1f) { wait += Time.deltaTime; yield return null; }
        Assert.AreEqual(0, FxPool.ConfettiCount, "confetti gone after its life");
        Assert.IsFalse(FxPool.FrameFlashing, "frame back to normal");
        mm.PlayGoalFx(Team.Red);
        yield return null;
        Assert.AreSame(ps, FxPool.Confetti, "same pooled system");
        Assert.AreEqual(poolChildren, Find("Fx Pool").transform.childCount, "no new objects per burst");
        n = ps.GetParticles(parts);
        Assert.Greater(n, 50);
        Assert.AreEqual(0, parts.Take(n).Count(p => Near(p.startColor, MatchManager.BlueColor)), "red goal: no blue pieces");
        mm.QuitToMenu();
    }

    // ---- D3 -----------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator PuckOutOfRinkGivesNoteAndFaceoff()
    {
        yield return Load();
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        var blue = mm.TeamRobots(Team.Blue)[0]; var red = mm.TeamRobots(Team.Red)[0];
        Vector3 blueSpot = blue.transform.position, redSpot = red.transform.position;
        ParkRobots();
        yield return new WaitForFixedUpdate();
        var prb = mm.Puck.GetComponent<Rigidbody>();
        int outs = Puck.OutOfPlayCount;
        prb.position = new Vector3(Rink.Center.x, prb.position.y, Rink.MaxZ + 500f);   // over the side boards
        yield return new WaitForFixedUpdate(); yield return null;
        Assert.AreEqual(outs + 1, Puck.OutOfPlayCount);
        Assert.AreEqual("Countdown", State, "a face-off, not a silent reset");
        Assert.AreEqual(1, mm.Faceoffs);
        Assert.AreEqual(MatchManager.PuckOutText, ui.BannerText, "DISCO FORA note");
        for (int i = 0; i < ui.ViewCount; i++)   // 2P split: every view has its own note, in that view's top third
        {
            var v = ui.ViewRect(i);
            Assert.GreaterOrEqual((ui.BannerPlate(i).anchorMin.y - v.y) / v.height, 0.7f, "S5: the note sits in the top third, clear of the face-off spot (view " + i + ")");
            Assert.AreEqual(MatchManager.PuckOutText, ui.BannerTextIn(i), "note in view " + i);
        }
        Assert.AreEqual(MatchManager.FaceoffCountdownTime, mm.CountdownLength, 1e-4f, "short countdown");
        Assert.Less(Vector3.Distance(blue.transform.position, blueSpot), 5f, "blue back on its spot");
        Assert.Less(Vector3.Distance(red.transform.position, redSpot), 5f, "red back on its spot");
        Assert.Less(Flat(prb.position - Puck.originalPos), 1f, "puck on the face-off spot");
        yield return new WaitForSeconds(0.3f);
        yield return Shot("d_disco_fora");
        Assert.AreEqual(MatchManager.PuckOutText, ui.BannerText, "note still up during the countdown");
        float t = mm.stateTime;
        yield return WaitState("Playing", 3f);
        Debug.Log($"PROBE out-of-rink face-off: countdown {t:F2}+ s, back to play");
        mm.QuitToMenu();
    }

    // The menu backdrop has no match: a puck leaving the rink just goes back on the spot.
    [UnityTest]
    public IEnumerator PuckOutOfRinkInMenuJustResets()
    {
        yield return Load();
        var prb = mm.Puck.GetComponent<Rigidbody>();
        prb.position = new Vector3(Rink.Center.x, prb.position.y, Rink.MaxZ + 500f);
        yield return new WaitForFixedUpdate(); yield return null;
        Assert.AreEqual("Menu", State);
        Assert.AreEqual(0, mm.Faceoffs);
        Assert.Less(Flat(prb.position - Puck.originalPos), 1f);
    }

    // ---- stuck puck ---------------------------------------------------------------------------
    // A puck that barely moves for PuckStuckTime of play (pinned on the boards) gets a face-off.

    [UnityTest]
    public IEnumerator PuckThatStopsMovingGivesFaceoff()
    {
        yield return Load();
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        ParkRobots();   // nobody touches the puck: it sits still at centre ice
        var prb = mm.Puck.GetComponent<Rigidbody>();
        prb.linearVelocity = Vector3.zero;
        float t = 0;
        while (State == "Playing" && t < MatchManager.PuckStuckTime + 2f) { t += Time.deltaTime; yield return null; }
        Debug.Log($"PROBE stuck puck: face-off after {t:F2} s");
        Assert.AreEqual("Countdown", State, "a face-off");
        Assert.GreaterOrEqual(t, MatchManager.PuckStuckTime - 0.1f, "not before the stuck time");
        Assert.AreEqual(1, mm.StuckFaceoffs);
        Assert.AreEqual(0, mm.Faceoffs, "not counted as DISCO FORA");
        Assert.AreEqual(MatchManager.PuckStuckText, ui.BannerText, "DISCO PRESO note");
        Assert.AreEqual(MatchManager.FaceoffCountdownTime, mm.CountdownLength, 1e-4f, "short countdown");
        Assert.Less(Flat(prb.position - Puck.originalPos), 1f, "puck on the face-off spot");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator MovingPuckIsNotStuck()
    {
        yield return Load();
        MatchManager.PuckStuckTime = 1f;
        try
        {
            mm.StartMatch();
            yield return WaitState("Playing", 5);
            ParkRobots();
            var prb = mm.Puck.GetComponent<Rigidbody>();
            var start = prb.position;
            // Nudged along every 0.5 s, more than the stuck radius each time: always "moving".
            for (int i = 0; i < 6; i++)
            {
                prb.position = start + new Vector3((i % 2 == 0 ? 1f : -1f) * (MatchManager.PuckStuckRadius + 30f), 0f, 0f);
                prb.linearVelocity = Vector3.zero;
                yield return new WaitForSeconds(0.5f);
                Assert.AreEqual("Playing", State, "no face-off while the puck moves (step " + i + ")");
            }
            Assert.AreEqual(0, mm.StuckFaceoffs);
            // Then it stops: face-off after the (shortened) stuck time.
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(1, mm.StuckFaceoffs, "stopped puck");
            mm.QuitToMenu();
        }
        finally { MatchManager.PuckStuckTime = MatchManager.DefaultPuckStuckTime; }
    }

    // Sprint 6 A2: a player holding the puck still in the claw isn't a stall. The stuck timer stops
    // while a human-driven robot has the puck in its claw, for HeldPuckPause at one spot; then it
    // runs again, so holding it forever still ends in DISCO PRESO. An AI robot's claw gets no pause.
    static void PuckInClaw(GameObject robot, Rigidbody prb)
    {
        var tools = robot.GetComponent<RobotTools>();
        Assert.AreEqual(RobotTool.Claw, tools.Tool, robot.name + " has the claw");
        var rb = robot.GetComponent<Rigidbody>(); rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
        var spot = robot.transform.TransformPoint(new Vector3(0f, tools.CradleY, 0f)); spot.y = prb.position.y;
        prb.position = spot; prb.linearVelocity = Vector3.zero; prb.angularVelocity = Vector3.zero;
    }

    [UnityTest]
    public IEnumerator PlayerHoldingThePuckInTheClawIsNotStuck()
    {
        yield return Load();   // 2 players: both robots are driven by people
        GameConfig.Robots(true)[0] = "omega";   // the claw
        MatchManager.PuckStuckTime = 1f;
        try
        {
            mm.StartMatch();
            yield return WaitState("Playing", 5);
            ParkRobots();
            var blue = mm.TeamRobots(Team.Blue)[mm.HumanIndex(Team.Blue)];
            var brb = blue.GetComponent<Rigidbody>(); brb.position = W(400, 400, brb.position.y);
            var prb = mm.Puck.GetComponent<Rigidbody>();
            yield return new WaitForFixedUpdate();
            PuckInClaw(blue, prb);
            float t = 0;
            // Held still (no keys pressed) for well past the stuck time: no face-off, the timer stays at its start.
            while (t < 4f * MatchManager.PuckStuckTime) { t += Time.deltaTime; yield return null; }
            Assert.IsTrue(blue.GetComponent<RobotTools>().InClaw, "the puck is still in the claw");
            Assert.AreEqual("Playing", State, "no face-off while a player holds the puck");
            Assert.AreEqual(0, mm.StuckFaceoffs);
            Assert.Less(mm.StuckFor, 0.1f, "the stuck timer doesn't run");
            Assert.Greater(mm.HeldFor, 3f * MatchManager.PuckStuckTime);
            // Holding forever: after HeldPuckPause the timer runs again and the face-off comes.
            while (State == "Playing" && t < MatchManager.HeldPuckPause + MatchManager.PuckStuckTime + 2f) { t += Time.deltaTime; yield return null; }
            Debug.Log($"PROBE held puck: DISCO PRESO after {t:F2} s held");
            Assert.AreEqual(1, mm.StuckFaceoffs, "held for good: DISCO PRESO");
            Assert.GreaterOrEqual(t, MatchManager.HeldPuckPause + MatchManager.PuckStuckTime - 0.2f, "not before the pause and the stuck time");
            Assert.AreEqual(MatchManager.PuckStuckText, ui.BannerText);
            mm.QuitToMenu();
        }
        finally { MatchManager.PuckStuckTime = MatchManager.DefaultPuckStuckTime; }
    }

    [UnityTest]
    public IEnumerator AIHoldingThePuckInTheClawGetsNoPause()
    {
        yield return Load(GameConfig.Players.One);   // red is the AI (its robot 0 is the built-in Omega, a claw)
        MatchManager.PuckStuckTime = 1f;
        try
        {
            mm.StartMatch();
            yield return WaitState("Playing", 5);
            Assert.Less(mm.HumanIndex(Team.Red), 0, "red has no player");
            ParkRobots();
            var red = mm.TeamRobots(Team.Red)[0];
            red.GetComponent<RobotMotor>().enabled = false;   // it just sits there with the puck
            var rrb = red.GetComponent<Rigidbody>(); rrb.position = W(900, 400, rrb.position.y);
            var prb = mm.Puck.GetComponent<Rigidbody>();
            yield return new WaitForFixedUpdate();
            PuckInClaw(red, prb);
            float t = 0;
            while (t < 0.3f) { t += Time.deltaTime; yield return null; }
            Assert.IsTrue(red.GetComponent<RobotTools>().InClaw, "the puck is in the AI's claw");
            while (State == "Playing" && t < MatchManager.PuckStuckTime + 2f) { t += Time.deltaTime; yield return null; }
            Assert.AreEqual(1, mm.StuckFaceoffs, "an AI holding the puck still faces off at the normal time");
            Assert.Less(t, MatchManager.PuckStuckTime + 1f);
            mm.QuitToMenu();
        }
        finally { MatchManager.PuckStuckTime = MatchManager.DefaultPuckStuckTime; }
    }

    // A scramble at a net (or beside it) is an attack, not a stall: no face-off there.
    [UnityTest]
    public IEnumerator PuckStillBesideANetIsNotStuck()
    {
        yield return Load();
        MatchManager.PuckStuckTime = 1f;
        try
        {
            mm.StartMatch();
            yield return WaitState("Playing", 5);
            ParkRobots();
            var prb = mm.Puck.GetComponent<Rigidbody>();
            var spot = Rink.BlueGoal + new Vector3(0f, prb.position.y, -260f);   // beside the net, by the end boards
            Assert.IsTrue(MatchManager.NearNet(spot));
            Assert.IsFalse(MatchManager.NearNet(Rink.Center));
            // Corners where the 3x3 AI test once stalled: not the net area, so they face off.
            Assert.IsFalse(MatchManager.NearNet(Rink.BlueGoal + new Vector3(120f, 0f, 414f)), "corner in front of the goal line");
            Assert.IsFalse(MatchManager.NearNet(Rink.RedGoal + new Vector3(8f, 0f, 352f)), "end boards beside the net");
            for (int i = 0; i < 25; i++) { prb.position = spot; prb.linearVelocity = Vector3.zero; yield return new WaitForSeconds(0.1f); }
            Assert.AreEqual("Playing", State, "no face-off at the net");
            Assert.AreEqual(0, mm.StuckFaceoffs);
            mm.QuitToMenu();
        }
        finally { MatchManager.PuckStuckTime = MatchManager.DefaultPuckStuckTime; }
    }

    // ---- D4 -----------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator ToolChipFlashesOnceWhenReady()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.Robots(true)[0] = "faisca";   // Turbo, 3 s cooldown
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        yield return null; yield return null;
        Assert.AreEqual("PRONTO", ui.ChipStatus(Team.Blue));
        Assert.AreEqual(0, ui.ChipFlashes(Team.Blue), "no flash at the start");
        Find("Unidadeazul").GetComponent<RobotTools>().Trigger();
        yield return null; yield return null;
        Assert.AreEqual("RECARGA", ui.ChipStatus(Team.Blue));
        float t = 0, maxAlpha = 0, readyAt = -1;
        while (t < 4f)
        {
            t += Time.deltaTime;
            if (readyAt < 0 && ui.ChipStatus(Team.Blue) == "PRONTO") readyAt = t;
            if (readyAt < 0) Assert.AreEqual(0, ui.ChipFlashes(Team.Blue), "no flash while cooling down");
            maxAlpha = Mathf.Max(maxAlpha, ui.ChipFlashAlpha(Team.Blue));
            yield return null;
        }
        Debug.Log($"PROBE chip ready at {readyAt:F2} s, flash peak alpha {maxAlpha:F2}");
        Assert.Greater(readyAt, 2.5f);
        Assert.AreEqual(1, ui.ChipFlashes(Team.Blue), "one flash when ready");
        Assert.Greater(maxAlpha, 0.5f, "the flash shows");
        Assert.AreEqual(0f, ui.ChipFlashAlpha(Team.Blue), "and fades");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator ClawChipReadsReadyNotEmpty()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.Robots(true)[0] = "omega";
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        ParkRobots();
        yield return null; yield return null;
        var tools = Find("Unidadeazul").GetComponent<RobotTools>();
        Assert.AreEqual(RobotTool.Claw, tools.Tool);
        Assert.IsFalse(tools.Holding);
        Assert.AreEqual("PRONTA", ui.ChipStatus(Team.Blue), "an empty claw is ready to grab");
        Assert.AreEqual(1f, ui.ChipFill(Team.Blue), 1e-4f, "full bar, not an empty one");
        Assert.AreEqual(0, ui.ChipFlashes(Team.Blue));
        mm.QuitToMenu();
    }
}
