using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 3 track F: online joiner parity (F1 tool state, F2 miss / grab sounds, F3 robot switch,
// F4 joiner camera). Host and joiner can't both run in one process (one NetworkManager), so these
// drive the message handlers directly: the test sets NetSession's role by hand, catches the host's
// outgoing messages (NetSession.TestOutbox) and feeds those bytes to the joiner's handlers.
public class OnlineParityTest
{
    MatchManager mm;
    readonly List<(string msg, byte[] bytes)> outbox = new List<(string, byte[])>();

    class Pad : IRobotInput { public float drive, turn; public float Drive => drive; public float Turn => turn; public bool Action => false; }

    [TearDown]
    public void TearDown()
    {
        NetSession.TestOutbox = null;
        if (MatchManager.Instance && NetSession.IsClient) MatchManager.Instance.SetRemoteView(false);
        NetSession.SetTestRole(NetSession.Role.Offline, false);
        RobotMotor.Frozen = false;
    }

    // Load the scene and start a match as the host of an online game (the joiner plays red).
    IEnumerator HostMatch(GameConfig.Format format, string[] red, string[] blue)
    {
        Time.timeScale = 1f;
        GameConfig.format = format; GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = GameConfig.Difficulty.Medium; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        GameConfig.redRobots = red; GameConfig.blueRobots = blue;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm, "MatchManager missing");
        outbox.Clear();
        NetSession.TestOutbox = (m, b) => outbox.Add((m, b));
        NetSession.SetTestRole(NetSession.Role.Host, true);
        mm.StartMatch();
        float t = 0; while (mm.state != MatchManager.State.Playing && t < 6f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(MatchManager.State.Playing, mm.state);
        Assert.AreEqual(0, mm.HumanIndex(Team.Red), "online the joiner drives red");
    }

    // Everyone stands still except what the test moves (no AI, no keys).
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

    static void PuckInPocket(GameObject robot, Rigidbody prb)
    {
        var rb = robot.GetComponent<Rigidbody>();
        float y = robot.GetComponent<RobotTools>().CradleY;
        var spot = rb.position + rb.rotation * Vector3.Scale(new Vector3(0, y, 0), robot.transform.lossyScale);
        prb.position = new Vector3(spot.x, prb.position.y, spot.z); prb.linearVelocity = Vector3.zero;
    }

    // The claw of this robot catches the puck (it drives straight with the puck in its pocket).
    static IEnumerator Catch(GameObject robot, Rigidbody prb, Vector3 at)
    {
        var rb = robot.GetComponent<Rigidbody>();
        rb.position = new Vector3(at.x, rb.position.y, at.z);
        yield return new WaitForFixedUpdate();
        PuckInPocket(robot, prb);
        var fwd = -robot.transform.up; fwd.y = 0; fwd.Normalize();
        for (int i = 0; i < 25; i++) { rb.linearVelocity = fwd * 700f; yield return new WaitForFixedUpdate(); }
    }

    IEnumerable<GameObject> All => mm.TeamRobots(Team.Red).Concat(mm.TeamRobots(Team.Blue));

    // F1: the joiner's tools get the host's cooldown and claw holding from one snapshot.
    [UnityTest]
    public IEnumerator JoinerToolStateMatchesHostWithinOneSnapshot()
    {
        yield return HostMatch(GameConfig.Format.TwoVsTwo, new[] { "faisca", "omega", "ima" }, new[] { "omega", "canhao", "trator" });
        StillAll();
        var red0 = mm.TeamRobots(Team.Red)[0]; var blue0 = mm.TeamRobots(Team.Blue)[0];
        var prb = mm.Puck.GetComponent<Rigidbody>();
        yield return Catch(blue0, prb, new Vector3(200, 0, 400));
        red0.GetComponent<RobotTools>().Trigger();   // the joiner's Faísca boosts: 3 s cooldown
        Assert.IsTrue(blue0.GetComponent<RobotTools>().Holding, "host: blue's claw holds the puck");
        Assert.Greater(red0.GetComponent<RobotTools>().Cooldown, 2.5f, "host: red's booster is cooling down");

        var hostCd = All.Select(r => r.GetComponent<RobotTools>().Cooldown).ToArray();
        var hostHold = All.Select(r => r.GetComponent<RobotTools>().Holding).ToArray();
        var snap = NetSession.SnapshotBytes(mm);
        Debug.Log($"PROBE snapshot v{NetSession.SnapshotVersion}: {snap.Length} bytes; host cooldowns {string.Join(" ", hostCd.Select(c => c.ToString("F2")))} holding {string.Join(" ", hostHold)}");
        Assert.AreEqual(252, snap.Length, "snapshot size: 226 (v1) + 4 per robot (v2) + 2 shots (v3)");

        // Now the joiner: tools stop running here, their state is wiped, then one snapshot arrives.
        NetSession.SetTestRole(NetSession.Role.Client, true);
        mm.SetRemoteView(true);
        foreach (var r in All) r.GetComponent<RobotTools>().SetNetState(0f, false);
        Assert.AreEqual(0f, red0.GetComponent<RobotTools>().Cooldown);
        NetSession.ApplySnapshot(snap, mm);
        var tools = All.Select(r => r.GetComponent<RobotTools>()).ToArray();
        for (int i = 0; i < tools.Length; i++)
        {
            Assert.AreEqual(hostCd[i], tools[i].Cooldown, NetSession.CooldownStep + 0.001f, "cooldown of robot " + i);
            Assert.AreEqual(hostHold[i], tools[i].Holding, "holding of robot " + i);
        }
        Assert.AreEqual(0, mm.HumanIndex(Team.Red));
        // Between snapshots the cooldown runs down on its own, like on the host.
        float cd0 = tools[0].Cooldown; float t = 0; while (t < 0.5f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(cd0 - t, tools[0].Cooldown, 0.05f, "the joiner's cooldown counts down between snapshots");
    }

    // F2: a miss by the joiner's robot clacks on the joiner, not the host; the host's own miss stays
    // on the host; a claw grab is heard on both.
    [UnityTest]
    public IEnumerator MissAndGrabEventsReachTheJoiner()
    {
        yield return HostMatch(GameConfig.Format.TwoVsTwo, new[] { "canhao", "omega", "ima" }, new[] { "canhao", "omega", "trator" });
        StillAll();
        var red0 = mm.TeamRobots(Team.Red)[0]; var blue0 = mm.TeamRobots(Team.Blue)[0]; var blue1 = mm.TeamRobots(Team.Blue)[1];
        var prb = mm.Puck.GetComponent<Rigidbody>();
        prb.position = Rink.W(634f, -60f, prb.position.y); prb.linearVelocity = Vector3.zero;   // nowhere near a pocket
        yield return new WaitForFixedUpdate();

        int w0 = GameSfx.Whiffs, g0 = GameSfx.Grabs;
        outbox.Clear();
        red0.GetComponent<RobotTools>().Trigger();
        var events = outbox.Where(o => o.msg == "hk.ev").Select(o => o.bytes).ToList();
        Assert.AreEqual(w0, GameSfx.Whiffs, "the host doesn't play the joiner's miss");
        var whiff = events.Where(b => NetSession.EventType(b) == NetSession.Ev.Whiff).ToList();
        Assert.AreEqual(1, whiff.Count, "the joiner's miss is sent");

        outbox.Clear();
        blue0.GetComponent<RobotTools>().Trigger();
        Assert.AreEqual(w0 + 1, GameSfx.Whiffs, "the host hears its own miss");
        Assert.IsFalse(outbox.Any(o => o.msg == "hk.ev" && NetSession.EventType(o.bytes) == NetSession.Ev.Whiff), "...and doesn't send it");

        outbox.Clear();
        yield return Catch(blue1, prb, new Vector3(200, 0, 400));
        Assert.Greater(blue1.GetComponent<RobotTools>().Grabs, 0, "the claw caught the puck");
        Assert.AreEqual(g0 + 1, GameSfx.Grabs, "the host hears the grab");
        var grab = outbox.Where(o => o.msg == "hk.ev" && NetSession.EventType(o.bytes) == NetSession.Ev.Grab).Select(o => o.bytes).ToList();
        Assert.AreEqual(1, grab.Count, "the grab is sent");

        // The joiner plays what arrives.
        int w1 = GameSfx.Whiffs, g1 = GameSfx.Grabs;
        NetSession.SetTestRole(NetSession.Role.Client, true);
        NetSession.DispatchEvent(whiff[0]);
        NetSession.DispatchEvent(grab[0]);
        Assert.AreEqual(w1 + 1, GameSfx.Whiffs, "the joiner hears its miss");
        Assert.AreEqual(g1 + 1, GameSfx.Grabs, "the joiner hears the grab");
    }

    // F3: the joiner's switch request goes to the host, the host switches red's robot, and the
    // next snapshot gives the joiner the new human[] (camera, marker pulse).
    [UnityTest]
    public IEnumerator JoinerSwitchRequestChangesHumanOnHostAndJoiner()
    {
        yield return HostMatch(GameConfig.Format.ThreeVsThree, new[] { "omega", "canhao", "ima" }, new[] { "omega", "faisca", "trator" });
        RobotMotor.Frozen = true;
        var reds = mm.TeamRobots(Team.Red);
        var prb = mm.Puck.GetComponent<Rigidbody>();
        var near = reds[2].transform.position; prb.position = new Vector3(near.x - 150f, prb.position.y, near.z); prb.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        int expect = Vector3.Distance(reds[1].transform.position, prb.position) < Vector3.Distance(reds[2].transform.position, prb.position) ? 1 : 2;
        int blueBefore = mm.HumanIndex(Team.Blue);
        var before = NetSession.SnapshotBytes(mm);

        // The joiner presses Tab: one reliable request goes out.
        NetSession.SetTestRole(NetSession.Role.Client, true);
        outbox.Clear();
        NetSession.Instance.RequestSwitch();
        var req = outbox.Where(o => o.msg == "hk.sw").Select(o => o.bytes).ToList();
        Assert.AreEqual(1, req.Count, "one switch request sent");
        Assert.AreEqual(0, mm.HumanIndex(Team.Red), "the joiner doesn't predict the switch");

        // The host checks and applies it.
        NetSession.SetTestRole(NetSession.Role.Host, true);
        Assert.IsTrue(NetSession.HandleSwitchRequest(req[0]), "host switched");
        Assert.AreEqual(expect, mm.HumanIndex(Team.Red), "the red teammate nearest the puck");
        Assert.AreSame(NetSession.Instance.Remote, reds[expect].GetComponent<RobotMotor>().input, "the joiner's keys drive the new robot");
        Assert.IsTrue(reds[0].GetComponent<AIRobotInput>().enabled, "the old robot is AI again");
        Assert.AreEqual(blueBefore, mm.HumanIndex(Team.Blue), "blue untouched");
        var after = NetSession.SnapshotBytes(mm);

        // Outside play the host refuses.
        RobotMotor.Frozen = false;
        mm.QuitToMenu();
        Assert.IsFalse(NetSession.HandleSwitchRequest(req[0]), "no switch in the menu");

        // The joiner gets the snapshots.
        NetSession.SetTestRole(NetSession.Role.Client, true);
        mm.SetRemoteView(true);
        NetSession.ApplySnapshot(before, mm);
        Assert.AreEqual(0, mm.HumanIndex(Team.Red));
        float now = Time.unscaledTime;
        NetSession.ApplySnapshot(after, mm);
        Assert.AreEqual(expect, mm.HumanIndex(Team.Red), "the joiner sees the switch");
        Assert.GreaterOrEqual(mm.SwitchedAt(Team.Red), now, "the marker pulses and the chip names the robot on the joiner too");
        Assert.IsTrue(reds[expect].GetComponentInChildren<Camera>(true).gameObject.activeSelf, "the joiner's view moved to the new robot");
        Assert.IsFalse(reds[0].GetComponentInChildren<Camera>(true).gameObject.activeSelf, "the old robot's camera is off");
    }

    // F1 on screen: the joiner's tool chip (GameUI no longer gates it for the joiner) shows RECARGA
    // and DISCO PRESO straight from the host's snapshots.
    [UnityTest]
    public IEnumerator JoinerChipShowsToolStateFromSnapshots()
    {
        yield return HostMatch(GameConfig.Format.OneVsOne, new[] { "omega", "faisca", "ima" }, new[] { "faisca", "canhao", "trator" });
        StillAll();
        var red0 = mm.TeamRobots(Team.Red)[0]; var prb = mm.Puck.GetComponent<Rigidbody>();
        var redTools = red0.GetComponent<RobotTools>();
        Assert.AreEqual(RobotTool.Claw, redTools.Tool, "red (the joiner) has the claw");
        var ui = mm.GetComponent<GameUI>();

        // Host: the claw holds the puck -> snapshot B; the claw cooling down after a release -> snapshot A.
        yield return Catch(red0, prb, new Vector3(200, 0, 400));
        Assert.IsTrue(redTools.Holding, "host: red's claw holds the puck");
        var holding = NetSession.SnapshotBytes(mm);
        redTools.SetNetState(2f, false);
        var cooling = NetSession.SnapshotBytes(mm);

        NetSession.SetTestRole(NetSession.Role.Client, true);
        mm.SetRemoteView(true);
        foreach (var r in All) r.GetComponent<RobotTools>().SetNetState(0f, false);
        NetSession.ApplySnapshot(cooling, mm);
        yield return null; yield return null;
        Assert.AreEqual("RECARGA", ui.ChipStatus(Team.Red), "joiner chip: cooldown from the snapshot");
        Assert.AreEqual("", ui.ChipStatus(Team.Blue), "no chip for the host's robot on the joiner");
        NetSession.ApplySnapshot(holding, mm);
        yield return null; yield return null;
        Assert.AreEqual("DISCO PRESO", ui.ChipStatus(Team.Red), "joiner chip: claw holding from the snapshot");
    }

    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
    static float CamYaw(Quaternion q) { var f = q * Vector3.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

    // F4: the joiner's camera follows the (already eased) robot with only a short filter, so its lag
    // behind the shown robot is far less than the host camera's, and the impact spin sent in the
    // snapshot is left out of the view like on the host.
    [UnityTest]
    public IEnumerator JoinerCameraIsNotSmoothedTwice()
    {
        const float Rate = 200f;   // deg/s, a held turn
        yield return HostMatch(GameConfig.Format.OneVsOne, new[] { "omega", "canhao", "ima" }, new[] { "omega", "faisca", "trator" });
        NetSession.SetTestRole(NetSession.Role.Offline, false);   // the host's own camera, as offline
        StillAll();

        // Host: the blue robot turns at Rate; its camera trails by the rig's own damping.
        var blue = mm.TeamRobots(Team.Blue)[0]; var brb = blue.GetComponent<Rigidbody>();
        brb.isKinematic = true; brb.interpolation = RigidbodyInterpolation.None;
        var bRig = blue.GetComponentInChildren<RobotCameraRig>(true);
        Assert.IsTrue(bRig.isActiveAndEnabled);
        Quaternion bBase = blue.transform.rotation;
        // A coroutine resumes after Update and before LateUpdate: the camera read here was placed in the
        // previous frame's LateUpdate, so it is compared with the rest pose the robot had then.
        float hostLag = 0; int hn = 0; float t = 0; Quaternion seen = bRig.RestRotation;
        while (t < 1.2f)
        {
            yield return null; t += Time.deltaTime;
            if (t > 0.6f) { hostLag += Mathf.Abs(Mathf.DeltaAngle(CamYaw(bRig.transform.rotation), CamYaw(seen))); hn++; }
            blue.transform.rotation = Quaternion.AngleAxis(Rate * t, Vector3.up) * bBase;   // this frame's LateUpdate sees it
            seen = bRig.RestRotation;
        }
        hostLag /= Mathf.Max(1, hn);

        // Joiner: red turns at Rate on the host; snapshots arrive 25 times a second.
        NetSession.SetTestRole(NetSession.Role.Client, true);
        mm.SetRemoteView(true);
        var red = mm.TeamRobots(Team.Red)[0];
        var rRig = red.GetComponentInChildren<RobotCameraRig>(true);
        Assert.IsTrue(rRig.isActiveAndEnabled, "the joiner sees red's camera");
        Quaternion baseRot = red.transform.rotation; Vector3 basePos = red.transform.position;
        float yaw = 0, impact = 0, nextSnap = 0; t = 0;
        float camVsShown = 0, shownVsHost = 0; int jn = 0;
        void Snap()
        {
            var st = new NetSession.RobotState[6];
            for (int i = 0; i < 6; i++)
            {
                var r = mm.TeamRobots((Team)(i / 3))[i % 3];
                st[i] = new NetSession.RobotState { active = r.activeSelf, pos = r.transform.position, rot = r.transform.rotation };
            }
            st[0].pos = basePos; st[0].rot = Quaternion.AngleAxis(yaw, Vector3.up) * baseRot; st[0].impactYaw = impact;
            mm.NetApply(MatchManager.State.Playing, 5f, 200f, 1, 0, 0, 0, 0, false, null, 0, 0, st, mm.Puck.transform.position, mm.Puck.transform.rotation);
        }
        Snap(); Quaternion seenR = rRig.RestRotation;
        while (t < 1.2f)
        {
            yield return null; t += Time.deltaTime;
            yaw = Rate * t;
            if (t > 0.6f)
            {
                // Camera (last LateUpdate) vs the robot it saw then; the shown robot (this Update) vs the host's.
                camVsShown += Mathf.Abs(Mathf.DeltaAngle(CamYaw(rRig.transform.rotation), CamYaw(seenR)));
                shownVsHost += Mathf.Abs(Mathf.DeltaAngle(Heading(red.transform.rotation), Heading(Quaternion.AngleAxis(yaw, Vector3.up) * baseRot)));
                jn++;
            }
            if (t >= nextSnap) { nextSnap += 0.04f; Snap(); }
            seenR = rRig.RestRotation;
        }
        camVsShown /= Mathf.Max(1, jn); shownVsHost /= Mathf.Max(1, jn);
        Debug.Log($"PROBE joiner camera at {Rate} deg/s: host camera lag {hostLag:F1} deg; joiner camera vs shown robot {camVsShown:F1} deg, shown robot vs host {shownVsHost:F1} deg (snapshots + SmoothRemote), total {camVsShown + shownVsHost:F1}");
        Assert.Greater(hostLag, 3f, "the host camera trails a held turn");
        Assert.Less(camVsShown, 0.5f * hostLag, "no second full smoothing on the joiner");
        Assert.Less(camVsShown + shownVsHost, hostLag + 0.08f * Rate, "joiner lag stays near the host's (plus the snapshot pipeline)");

        // Impact spin: the robot is knocked 30 deg; the snapshot says that's impact spin.
        float settle = 0; while (settle < 0.5f) { settle += Time.deltaTime; Snap(); yield return null; }
        float c0 = CamYaw(rRig.transform.rotation), r0 = Heading(red.transform.rotation);
        yaw += 30f; impact = 30f; Snap();
        float k = 0; while (k < 0.15f) { k += Time.deltaTime; yield return null; }
        float dr = Mathf.Abs(Mathf.DeltaAngle(r0, Heading(red.transform.rotation))), dc = Mathf.Abs(Mathf.DeltaAngle(c0, CamYaw(rRig.transform.rotation)));
        Debug.Log($"PROBE joiner impact spin: robot turned {dr:F1} deg, the view {dc:F1} deg");
        Assert.Greater(dr, 20f, "the knock shows on the joiner's robot");
        Assert.Less(dc, 0.3f * dr, "the joiner's view leaves the impact spin out");
    }
}
