using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 6 track B: does the pinned camera "pump" (zoom / tilt in and out) when a robot drives
// into the boards, slides or bumps along them, and drives away? The chase camera's field of view
// and pitch are logged every frame, in 1 Player and 2 Players, and checked against:
// - at most PumpMaxReversals direction reversals (turning points of more than Hysteresis degrees)
//   in any 3 s window while sliding along the boards;
// - a field of view that never changes faster than MaxFovRate degrees per second (over 0.1 s), and
//   a pitch never faster than MaxPitchRate, in any phase (the teleports between phases are cuts).
// With CAMERA_PROBE_DIR set, each run's frames go to camera_pump_<1p|2p>.csv there.
// With S6_SHOT_DIR set: s6_slide_<1p|2p>.png mid-slide, and s6_2p_fov50/55.png (2P open ice).
public class CameraPumpTest
{
    public const int PumpMaxReversals = 2;      // per 3 s window, sliding along the boards
    public const float MaxFovRate = 30f;        // deg/s, over a 0.1 s window
    public const float MaxPitchRate = 60f;      // deg/s: the tilt onto a pinned robot is one ramp (~50 deg/s peak; 90 before sprint 6)
    public const float Hysteresis = 0.5f;       // deg of field of view: a smaller wiggle is not a reversal
    public const float PitchHysteresis = 1f;    // deg of pitch (the chassis itself rocks ~1.5 deg turning)
    const float RateWindow = 0.1f, ReversalWindow = 3f;

    MatchManager mm;

    class Pad : IRobotInput { public float drive, turn; public float Drive => drive; public float Turn => turn; public bool Action => false; }

    struct Sample { public float t, fov, pitch, armIn; public string phase; public Vector3 pos; }

    [TearDown] public void TearDown() { RobotMotor.Frozen = false; MatchManager.PuckStuckTime = MatchManager.DefaultPuckStuckTime; }

    IEnumerator Load(GameConfig.Players players)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.players = players; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = GameConfig.Difficulty.Medium; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        GameConfig.blueRobots = new[] { "omega", "faisca", "trator" }; GameConfig.redRobots = new[] { "omega", "canhao", "ima" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm, "MatchManager missing");
        MatchManager.PuckStuckTime = 1e6f;   // the parked puck must not call a DISCO PRESO face-off mid-probe
        mm.StartMatch();
        float t = 0; while (mm.state != MatchManager.State.Playing && t < 6f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(MatchManager.State.Playing, mm.state);
    }

    static void Place(GameObject g, Vector3 pos, Quaternion rot)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        rb.position = pos; rb.rotation = rot; g.transform.SetPositionAndRotation(pos, rot);
    }

    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
    static Quaternion Facing(Quaternion r, float h) => Quaternion.AngleAxis(h - Heading(r), Vector3.up) * r;

    // A positive turn input spins the robot about its local Z (RobotMotor): heading up if Z points up.
    static float TurnSign(GameObject robot) => Vector3.Dot(robot.transform.forward, Vector3.up) >= 0f ? 1f : -1f;

    // Down is positive.
    static float Pitch(Transform cam) => Mathf.Asin(Mathf.Clamp(-cam.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

    // Turning points: a value that ran one way and then came back more than h.
    public static List<float> Reversals(IList<float> ts, IList<float> vs, float h)
    {
        var at = new List<float>();
        if (vs.Count == 0) return at;
        int dir = 0; float ext = vs[0];
        for (int i = 1; i < vs.Count; i++)
        {
            float v = vs[i];
            if (dir == 0) { if (v - ext >= h) { dir = 1; ext = v; } else if (ext - v >= h) { dir = -1; ext = v; } }
            else if (dir > 0) { if (v > ext) ext = v; else if (ext - v >= h) { at.Add(ts[i]); dir = -1; ext = v; } }
            else { if (v < ext) ext = v; else if (v - ext >= h) { at.Add(ts[i]); dir = 1; ext = v; } }
        }
        return at;
    }

    // The most reversals in any window of w seconds.
    public static int MostInWindow(List<float> at, float w)
    {
        int best = 0;
        for (int i = 0, j = 0; i < at.Count; i++) { while (at[i] - at[j] > w) j++; best = Mathf.Max(best, i - j + 1); }
        return best;
    }

    // The fastest change over any span of at least w seconds (deg/s).
    public static float MaxRate(IList<float> ts, IList<float> vs, float w)
    {
        float best = 0;
        for (int i = 0, j = 0; i < vs.Count; i++)
        {
            while (j + 1 < i && ts[i] - ts[j + 1] >= w) j++;
            float span = ts[i] - ts[j];
            if (span >= w) best = Mathf.Max(best, Mathf.Abs(vs[i] - vs[j]) / span);
        }
        return best;
    }

    // Into the boards, along them (steady and bumping), and away, with FOV and pitch logged each frame.
    [UnityTest]
    public IEnumerator PinnedCameraDoesNotPumpAlongTheBoards([Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        yield return Load(players);
        string tag = players == GameConfig.Players.One ? "1p" : "2p";
        var red = mm.TeamRobots(Team.Red)[0];
        red.GetComponent<RobotMotor>().enabled = false; red.GetComponent<AIRobotInput>().enabled = false;
        Place(red, Rink.W(1300, 100, red.transform.position.y), red.transform.rotation);
        var prb = mm.Puck.GetComponent<Rigidbody>(); prb.position = Rink.W(1500, -60, prb.position.y); prb.linearVelocity = Vector3.zero;

        var blue = mm.TeamRobots(Team.Blue)[0];
        var rig = blue.GetComponentInChildren<RobotCameraRig>(true); var cam = rig.transform; var c = rig.GetComponent<Camera>();
        Assert.IsTrue(c.isActiveAndEnabled, "blue's chase camera is on");
        float baseFov = players == GameConfig.Players.One ? 40f : MatchCameras.SplitFov;
        Assert.AreEqual(baseFov, rig.ViewFov, 1e-3f, "the view's own field of view (baseline)");
        var pad = new Pad(); blue.GetComponent<RobotMotor>().input = pad;

        Vector3 probe = new Vector3(Rink.Center.x, 60f, Rink.Center.z);
        Assert.IsTrue(Physics.Raycast(probe, Vector3.forward, out var wall, 5000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "boards found");
        float wallZ = wall.point.z, y = blue.transform.position.y;

        var log = new List<Sample>();
        float t0 = Time.time;
        IEnumerator Run(string phase, float secs, System.Action<float> drive)
        {
            float t = 0;
            while (t < secs)
            {
                drive?.Invoke(t);
                yield return null; t += Time.deltaTime;
                log.Add(new Sample { t = Time.time - t0, fov = c.fieldOfView, pitch = Pitch(cam), armIn = rig.ArmIn, phase = phase, pos = blue.transform.position });
            }
        }

        // 1. Into the boards: reverse at full speed from 450 out, nose away from the glass.
        Place(blue, new Vector3(Rink.Center.x, y, wallZ - 450f), Facing(blue.transform.rotation, 180f));
        yield return Run("settle", 0.4f, null);
        yield return Run("into", 1.6f, _ => { pad.drive = -1f; pad.turn = 0f; });
        // 2. Away: drive out, coast.
        yield return Run("away", 0.8f, _ => pad.drive = 1f);
        yield return Run("coast", 1.4f, _ => pad.drive = 0f);

        // 3. Slide: backing along the boards at 50 deg into them, half throttle (a 3.5 s run fits the
        //    rink). Back = heading 40 (toward +x and the +z boards), so the nose is at 220.
        const float slideNose = 220f;
        Vector3 start = new Vector3(Rink.Center.x - 800f * Rink.Scale.x, y, wallZ - 160f);
        bool shot = false;
        IEnumerator Slide(string phase, float secs, System.Func<float, (float drive, float turn)> input)
        {
            Place(blue, start, Facing(blue.transform.rotation, slideNose));
            yield return Run("settle", 0.5f, _ => { pad.drive = 0f; pad.turn = 0f; });
            float t = 0;
            while (t < secs)
            {
                (pad.drive, pad.turn) = input(t);
                yield return null; t += Time.deltaTime;
                log.Add(new Sample { t = Time.time - t0, fov = c.fieldOfView, pitch = Pitch(cam), armIn = rig.ArmIn, phase = phase, pos = blue.transform.position });
                if (!shot && phase == "slide" && t > 1.5f) { shot = true; yield return TestShots.Shot("S6_SHOT_DIR", "s6_slide_" + tag); }
            }
            pad.drive = 0f; pad.turn = 0f;
        }
        // Steady.
        yield return Slide("slide", 3.5f, _ => (-0.5f, 0f));
        // Wiggling along: the angle into the boards swings 35..65 deg ~0.8 times a second (a player
        // steering while pinned), so the arm keeps changing length.
        yield return Slide("wiggle", 3.5f, t =>
        {
            float want = slideNose + 15f * Mathf.Sin(t * 2f * Mathf.PI * 0.8f);
            return (-0.5f, Mathf.Clamp(Mathf.DeltaAngle(Heading(blue.transform.rotation), want) / 10f, -1f, 1f) * TurnSign(blue));
        });
        // Bumping along: back into the boards for 0.45 s, off them for 0.25 s, over and over.
        yield return Slide("bump", 3.5f, t => (t % 0.7f < 0.45f ? -0.6f : 0.8f, 0f));
        // 5. Away from the boards again.
        yield return Run("away2", 0.8f, _ => pad.drive = 1f);
        yield return Run("coast2", 2.2f, _ => pad.drive = 0f);
        bool blockedAtEnd = rig.ArmBlocked; float fovAtEnd = c.fieldOfView;

        if (players == GameConfig.Players.Two)
        {
            // 55 vs 50 for the playtest call: the same open-ice view at both.
            float keep = rig.ViewFov;
            try
            {
                foreach (var f in new[] { 50f, 55f }) { rig.ViewFov = f; yield return null; yield return TestShots.Shot("S6_SHOT_DIR", "s6_2p_fov" + f.ToString("F0")); }
            }
            finally { rig.ViewFov = keep; }
        }

        // ---- numbers -------------------------------------------------------------------
        var dir = System.Environment.GetEnvironmentVariable("CAMERA_PROBE_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            var sb = new StringBuilder("t,phase,fov,pitch,armIn,x,z\n");
            foreach (var s in log) sb.AppendLine($"{s.t:F4},{s.phase},{s.fov:F3},{s.pitch:F3},{s.armIn:F4},{s.pos.x:F1},{s.pos.z:F1}");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "camera_pump_" + tag + ".csv"), sb.ToString());
        }
        var fails = new List<string>();
        foreach (var phase in new[] { "into", "away", "coast", "slide", "wiggle", "bump", "away2", "coast2" })
        {
            var ps = log.Where(s => s.phase == phase).ToList();
            var ts = ps.Select(s => s.t).ToList(); var fov = ps.Select(s => s.fov).ToList(); var pit = ps.Select(s => s.pitch).ToList();
            float fovRate = MaxRate(ts, fov, RateWindow), pitRate = MaxRate(ts, pit, RateWindow);
            int fovRev = MostInWindow(Reversals(ts, fov, Hysteresis), ReversalWindow), pitRev = MostInWindow(Reversals(ts, pit, PitchHysteresis), ReversalWindow);
            Debug.Log($"PROBE pump {tag} {phase}: fov {fov.Min():F1}..{fov.Max():F1} max {fovRate:F1} deg/s, {fovRev} reversals/3 s; pitch {pit.Min():F1}..{pit.Max():F1} max {pitRate:F1} deg/s, {pitRev} reversals/3 s; {ps.Count} frames over {(ts.Count > 0 ? ts[ts.Count - 1] - ts[0] : 0):F2} s");
            if (phase == "slide" || phase == "wiggle" || phase == "bump")
            {
                if (fovRev > PumpMaxReversals) fails.Add($"{phase}: fov {fovRev} reversals in 3 s");
                if (pitRev > PumpMaxReversals) fails.Add($"{phase}: pitch {pitRev} reversals in 3 s");
            }
            if (fovRate > MaxFovRate) fails.Add($"{phase}: fov changes at {fovRate:F0} deg/s");
            if (pitRate > MaxPitchRate) fails.Add($"{phase}: pitch changes at {pitRate:F0} deg/s");
        }
        Assert.IsFalse(blockedAtEnd, "open ice at the end");
        Assert.AreEqual(baseFov, fovAtEnd, 0.5f, "back to the view's own field of view");
        var slid = log.Where(s => s.phase == "slide").ToList();
        Assert.Greater(slid.Average(s => s.armIn), 0.3f, "the slide really is along the boards (arm in)");
        Assert.IsEmpty(fails, "camera pumps: " + string.Join("; ", fails));
    }
}
