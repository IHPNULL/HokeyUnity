using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 2 track C: the chase camera rig (follow damping, impact spin, switch blend, goal view)
// and the handling changes (turn ramp for keys, reverse brakes).
public class CameraHandlingTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);

    MatchManager mm;
    string State => mm.state.ToString();

    // A scripted player: what RobotMotor reads each physics step. Counts the reads (= steps).
    class Pad : IRobotInput
    {
        public float drive, turn; public int turnSteps = -1;   // -1 = hold the turn
        public int reads;
        public float Drive => drive;
        public float Turn { get { reads++; if (turnSteps >= 0 && reads > turnSteps) return 0f; return turn; } }
        public bool Action => false;
    }

    IEnumerator Load(GameConfig.Players players, GameConfig.Format format = GameConfig.Format.OneVsOne)
    {
        Time.timeScale = 1f;
        GameConfig.format = format; GameConfig.players = players; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = GameConfig.Difficulty.Medium; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        GameConfig.blueRobots = new[] { "omega", "faisca", "trator" }; GameConfig.redRobots = new[] { "omega", "canhao", "ima" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm, "MatchManager missing");
        mm.StartMatch();
        yield return WaitState("Playing", 6);
    }

    IEnumerator WaitState(string s, float max)
    {
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    IEnumerator Wait(float s) { float t = 0; while (t < s) { t += Time.deltaTime; yield return null; } }

    // PNGs for the UX review (PROBE_DIR set). In batch mode WaitForEndOfFrame never resumes, so
    // ScreenCapture can't be used: render every active game camera (with its split-screen rect)
    // into one texture instead. The HUD canvas isn't in these frames.
    static IEnumerator Shot(string name)
    {
        var dir = System.Environment.GetEnvironmentVariable("PROBE_DIR");
        if (dir == null) yield break;
        const int w = 1600, h = 900;
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled && c.targetTexture == null).OrderBy(c => c.depth))
        {
            cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
        }
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
    }

    static float Flat(Vector3 v) { v.y = 0; return v.magnitude; }

    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
    static float CamYaw(Transform c) { var f = c.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

    GameObject Blue => mm.TeamRobots(Team.Blue)[Mathf.Max(0, mm.HumanIndex(Team.Blue))];
    static RobotCameraRig Rig(GameObject robot) => robot.GetComponentInChildren<RobotCameraRig>(true);

    // Only the blue player's robot moves: red parked off to the side, puck in a far corner.
    Pad Isolate()
    {
        foreach (var r in mm.TeamRobots(Team.Red).Where(r => r.activeInHierarchy))
        {
            r.GetComponent<RobotMotor>().enabled = false;
            var rrb = r.GetComponent<Rigidbody>(); rrb.linearVelocity = Vector3.zero; rrb.position = W(1300, 900, rrb.position.y);
        }
        var prb = Find("PUCK").GetComponent<Rigidbody>(); prb.linearVelocity = Vector3.zero; prb.position = W(1500, -60, prb.position.y);
        var pad = new Pad();
        Blue.GetComponent<RobotMotor>().input = pad;
        return pad;
    }

    // C1: the camera trails a driving robot (damped) and settles on the rest pose once it stops.
    [UnityTest]
    public IEnumerator FollowIsDampedAndCatchesUp()
    {
        yield return Load(GameConfig.Players.One);
        var pad = Isolate(); var robot = Blue; var rig = Rig(robot); var cam = rig.transform;
        Assert.IsTrue(rig.isActiveAndEnabled, "the player's camera has the rig");
        yield return Wait(0.5f);
        Assert.Less((cam.position - rig.RestPosition).magnitude, 2f, "standing still: camera at its rest pose");

        pad.drive = 1f;
        float maxLag = 0, t = 0;
        while (t < 0.7f) { t += Time.deltaTime; maxLag = Mathf.Max(maxLag, (cam.position - rig.RestPosition).magnitude); yield return null; }
        pad.drive = 0f;
        float settle = 0;
        while (settle < 2f && ((cam.position - rig.RestPosition).magnitude > 3f || Flat(robot.GetComponent<Rigidbody>().linearVelocity) > 5f)) { settle += Time.deltaTime; yield return null; }
        float err = (cam.position - rig.RestPosition).magnitude;
        Debug.Log($"PROBE follow: max lag {maxLag:F0} units while driving, settled to {err:F1} in {settle:F2}s after letting go (robot speed {Flat(robot.GetComponent<Rigidbody>().linearVelocity):F1})");
        Assert.Greater(maxLag, 30f, "the camera trails the robot (damped, not welded)");
        Assert.Less(maxLag, 260f, "...but not by much");
        Assert.Less(settle, 1.5f, "the camera catches up within 1.5 s of letting go");
        Assert.Less(Quaternion.Angle(cam.rotation, rig.RestRotation), 1f, "and faces the rest direction");
    }

    // C1: a 6 deg/step impact spin twists the robot; the view turns much less (G5: < 50 % in 0.1 s).
    [UnityTest]
    public IEnumerator ImpactSpinMovesTheViewMuchLessThanTheRobot()
    {
        yield return Load(GameConfig.Players.One);
        Isolate(); var robot = Blue; var rig = Rig(robot); var cam = rig.transform; var rb = robot.GetComponent<Rigidbody>();
        yield return Wait(0.4f);
        float r0 = Heading(rb.rotation), c0 = CamYaw(cam);
        typeof(RobotMotor).GetField("spin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(robot.GetComponent<RobotMotor>(), 6f);
        yield return Wait(0.1f);
        float dr = Mathf.Abs(Mathf.DeltaAngle(r0, Heading(robot.transform.rotation))), dc = Mathf.Abs(Mathf.DeltaAngle(c0, CamYaw(cam)));
        Debug.Log($"PROBE impact spin: robot turned {dr:F1} deg in 0.1 s, the view {dc:F1} deg");
        Assert.Greater(dr, 10f, "the hit spins the robot");
        Assert.Less(dc, 0.3f * dr, "the view turns much less than the robot");
        yield return Wait(1.6f);
        Assert.Less(Quaternion.Angle(cam.rotation, rig.RestRotation), 2.5f, "the view settles behind the robot again");
    }

    // C1: a robot switch blends from the old view to the new one in about 0.25 s (no hard cut).
    [UnityTest]
    public IEnumerator SwitchBlendsInAQuarterSecond()
    {
        yield return Load(GameConfig.Players.One, GameConfig.Format.TwoVsTwo);
        var blues = mm.TeamRobots(Team.Blue);
        var oldCam = Rig(blues[mm.HumanIndex(Team.Blue)]).transform;
        RobotMotor.Frozen = true;   // everyone holds still (no scrum bumping the new robot): only the switch moves the view
        yield return Wait(0.6f);
        Vector3 from = oldCam.position;
        mm.SwitchRobot(Team.Blue);
        float t0 = Time.time - Time.deltaTime;   // the rig counts this frame's step too
        int h = mm.HumanIndex(Team.Blue);
        Assert.AreNotEqual(0, h, "switched");
        var rig = Rig(blues[h]); var cam = rig.transform;
        yield return null;
        float dist = (rig.RestPosition - from).magnitude;
        float first = (cam.position - from).magnitude;
        Assert.Greater(dist, 100f, "the two views are apart");
        Assert.Less(first, 0.35f * dist, "the first frame after a switch is still near the old view (no cut)");
        Assert.IsTrue(rig.Blending, "blending");
        bool shot = false; Vector3 last = cam.position; float lastT = Time.time, maxStep = 0; int frames = 1;
        while (rig.Blending && Time.time - t0 < 1f)
        {
            if (!shot && Time.time - t0 > 0.1f) { shot = true; yield return Shot("c1_switch_blend_mid"); }
            yield return null; frames++;
            // Share of the distance covered per second of game time since the last sample (smoothstep
            // over 0.25 s peaks at 6/s plus the robot's own motion; a cut is ~100 % in one short frame).
            float rate = (cam.position - last).magnitude / dist / Mathf.Max(Time.time - lastT, 1e-4f);
            maxStep = Mathf.Max(maxStep, rate); last = cam.position; lastT = Time.time;
        }
        float t = Time.time - Time.deltaTime - t0;   // the blend ended in the previous frame's LateUpdate
        Debug.Log($"PROBE switch: blend {t:F2}s over {dist:F0} units in {frames} frames, peak {maxStep:F1} x the distance per second");
        Assert.Greater(t, 0.2f, "the blend isn't a cut"); Assert.Less(t, 0.36f, "the blend takes about 0.25 s");
        Assert.Less(maxStep, 15f, "the camera moves continuously (a cut shows as hundreds per second)");
        yield return Shot("c1_switch_just_after");
        yield return Wait(0.8f);
        // The new robot may still be rolling or getting bumped: allow the follow lag for its speed.
        float speed = Flat(blues[h].GetComponent<Rigidbody>().linearVelocity), err = (cam.position - rig.RestPosition).magnitude;
        Debug.Log($"PROBE switch: 0.8 s later {err:F0} units off the rest pose at speed {speed:F0}");
        Assert.Less(err, 20f + 0.15f * speed, "then the camera follows the new robot");
        RobotMotor.Frozen = false;
        mm.QuitToMenu(); GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    // C2: with keys, a one-step tap turns a few degrees; a hold reaches the full rate within 0.2 s.
    [UnityTest]
    public IEnumerator QuickTapTurnsLessThanAHold()
    {
        yield return Load(GameConfig.Players.One);
        var pad = Isolate(); var robot = Blue; var rb = robot.GetComponent<Rigidbody>(); var m = robot.GetComponent<RobotMotor>();
        Assert.IsTrue(m.RampsTurn, "the player's input ramps");
        Assert.IsFalse(mm.TeamRobots(Team.Red)[0].GetComponent<RobotMotor>().RampsTurn, "AI robots don't");
        yield return Wait(0.3f);
        float full = GameConfig.rotation * m.turnMul * Time.fixedDeltaTime / 0.02f;   // deg per step at the top rate

        float h0 = Heading(rb.rotation);
        pad.turn = 1f; pad.turnSteps = 1; pad.reads = 0;
        for (int i = 0; i < 6; i++) yield return new WaitForFixedUpdate();
        float tap = Mathf.Abs(Mathf.DeltaAngle(h0, Heading(rb.rotation)));

        pad.turnSteps = -1; pad.reads = 0;
        var steps = new System.Collections.Generic.List<float>(); float prev = Heading(rb.rotation);
        int n = Mathf.CeilToInt(0.3f / Time.fixedDeltaTime);
        for (int i = 0; i < n; i++) { yield return new WaitForFixedUpdate(); float hh = Heading(rb.rotation); steps.Add(Mathf.Abs(Mathf.DeltaAngle(prev, hh))); prev = hh; }
        pad.turn = 0f;
        int at02 = Mathf.CeilToInt(0.2f / Time.fixedDeltaTime) - 1;
        Debug.Log($"PROBE turn ramp: tap {tap:F2} deg, hold steps {string.Join(" ", steps.Take(12).Select(s => s.ToString("F1")))} (full {full:F1}/step)");
        Assert.LessOrEqual(tap, 3f, "a one-step tap turns 3 deg or less");
        Assert.Less(tap, 0.5f * full, "a tap turns less than a held step");
        Assert.Greater(steps[at02], 0.97f * full, "a hold reaches the full rate within 0.2 s");
        Assert.Less(steps[0], 0.6f * full, "the hold starts slow");
    }

    // C3: from speed, holding reverse stops the robot in a clearly shorter distance than letting go.
    [UnityTest]
    public IEnumerator ReverseBrakesHarderThanCoasting()
    {
        yield return Load(GameConfig.Players.One);
        var pad = Isolate(); var robot = Blue; var rb = robot.GetComponent<Rigidbody>();
        Vector3 start = rb.position; Quaternion startRot = rb.rotation;
        float[] dist = new float[2];
        for (int run = 0; run < 2; run++)
        {
            rb.position = start; rb.rotation = startRot; rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            pad.drive = 0f;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            pad.drive = 1f;
            int n = Mathf.CeilToInt(0.6f / Time.fixedDeltaTime);
            for (int i = 0; i < n; i++) yield return new WaitForFixedUpdate();
            var fwd = robot.transform.rotation * Vector3.down; fwd.y = 0; fwd.Normalize();
            Vector3 from = rb.position;
            float v0 = Vector3.Dot(rb.linearVelocity, fwd);
            pad.drive = run == 0 ? 0f : -1f;
            int guard = 0;
            while (Vector3.Dot(rb.linearVelocity, fwd) > 10f && guard++ < 500) yield return new WaitForFixedUpdate();
            pad.drive = 0f;
            dist[run] = Vector3.Dot(rb.position - from, fwd);
            Debug.Log($"PROBE stop ({(run == 0 ? "coast" : "reverse")}): from {v0:F0} units/s in {dist[run]:F0} units");
        }
        Assert.Greater(dist[0], 50f, "the robot was moving");
        Assert.Less(dist[1], 0.7f * dist[0], "reverse stops at least 30 % shorter than coasting");
    }

    // C4: in GoalPause each view turns to the net the puck went in (1P and 2P split), then back.
    [UnityTest]
    public IEnumerator GoalCameraLooksAtTheScoredGoal([Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        yield return Load(players);
        yield return Wait(0.3f);
        var views = new[] { Team.Blue, Team.Red }.Select(t => mm.TeamRobots(t)[Mathf.Max(0, mm.HumanIndex(t))])
                    .Select(Rig).Where(r => r.isActiveAndEnabled).ToArray();
        Assert.AreEqual(players == GameConfig.Players.One ? 1 : 2, views.Length, "views");
        bool blueScores = players == GameConfig.Players.One;   // 1P: blue scores; 2P: red scores
        mm.ScoreGoal(blueScores ? Team.Blue : Team.Red);
        yield return null;
        Assert.AreEqual("GoalPause", State);
        yield return null;
        Assert.AreEqual(blueScores ? Team.Blue : Team.Red, RobotCameraRig.Goals.LastScorer, "the scoring side is read from the counters");
        Vector3 net = RobotCameraRig.Goals.NetCenter(RobotCameraRig.Goals.LastScorer);
        Vector3 other = RobotCameraRig.Goals.NetCenter(blueScores ? Team.Red : Team.Blue);
        string tag = players == GameConfig.Players.One ? "1p" : "2p";
        float t = 0; int frame = 0; float[] at = { 0.12f, 0.45f, 1.1f };
        // A coroutine resumes after Update and before LateUpdate, so the pose read here was set in the
        // previous frame's LateUpdate: its move is divided by that frame's deltaTime.
        var lastPos = views.Select(v => v.transform.position).ToArray(); var fast = new int[views.Length];
        var speeds = new System.Text.StringBuilder(); float prevDt = Time.deltaTime;
        while (t < 1.2f)
        {
            if (frame < at.Length && t >= at[frame]) { yield return Shot($"c4_goal_{tag}_{frame + 1}_{(int)(at[frame] * 1000)}ms"); frame++; }
            yield return null; t += Time.deltaTime;
            for (int i = 0; i < views.Length; i++)
            {
                var p = views[i].transform.position;
                float v = prevDt > 0f ? (p - lastPos[i]).magnitude / prevDt : 0f;
                if (v > 2500f) { fast[i]++; speeds.Append($" [{views[i].transform.parent.name} {t:F2}s {v:F0}/s over {(p - lastPos[i]).magnitude:F0}]"); }
                lastPos[i] = p;
            }
            prevDt = Time.deltaTime;
        }
        Debug.Log("PROBE goal view fast frames:" + speeds);
        // S3: no swoop across the rink. A far goal view is one cut frame; a near one eases slower than 2500 units/s.
        for (int i = 0; i < views.Length; i++) Assert.LessOrEqual(fast[i], 1, "goal view flies too fast (frames over 2500 units/s)");
        foreach (var v in views)
        {
            var c = v.transform;
            float toNet = Vector3.Angle(c.forward, net - c.position), toOther = Vector3.Angle(c.forward, other - c.position);
            Debug.Log($"PROBE goal view {v.transform.parent.name}: {toNet:F1} deg off the scored net (other net {toOther:F0}), weight {v.GoalWeight:F2}, {(c.position - net).magnitude:F0} units away");
            Assert.Greater(v.GoalWeight, 0.95f, "the goal view is in");
            Assert.Less(toNet, 8f, "the view looks at the scored net");
            Assert.Greater(toOther, 60f, "not at the other net");
        }
        // Back to the chase view for the kickoff.
        yield return WaitState("Countdown", 4);
        yield return Wait(RobotCameraRig.GoalOutTime + 0.7f);   // a longer way back eases slower (GoalMaxSpeed)
        foreach (var v in views)
        {
            Assert.AreEqual(0f, v.GoalWeight, "goal view eased out");
            Assert.Less((v.transform.position - v.RestPosition).magnitude, 5f, "back behind the robot for the kickoff");
        }
    }

    // C1 look check: a frame in the middle of a held turn at speed (for the UX review).
    [UnityTest]
    public IEnumerator MidTurnFrame()
    {
        yield return Load(GameConfig.Players.One);
        var pad = Isolate();
        pad.drive = 1f; yield return Wait(0.3f);
        pad.turn = 1f; yield return Wait(0.35f);
        yield return Shot("c1_mid_turn_1p");
        var rig = Rig(Blue);
        float off = Quaternion.Angle(rig.transform.rotation, rig.RestRotation);
        Debug.Log($"PROBE mid turn: view trails the nose by {off:F1} deg");
        Assert.Greater(off, 2f, "the view trails a held turn a little");
        Assert.LessOrEqual(off, RobotCameraRig.MaxYawLag + 1f, "but by 13 deg at most, so the nose stays in view");
        pad.drive = 0f; pad.turn = 0f;
    }
}
