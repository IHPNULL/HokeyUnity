using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Sprint 3 track F: the chase camera's spring arm (F5) and the long-switch cut (F6).
// With CAMERA_SHOT_DIR set, the boards test also saves F_camera_at_boards.png there.
public class CameraArmTest
{
    MatchManager mm;

    class Pad : IRobotInput { public float drive, turn; public float Drive => drive; public float Turn => turn; public bool Action => false; }

    [TearDown] public void TearDown() { RobotMotor.Frozen = false; }

    IEnumerator Load(GameConfig.Format format)
    {
        Time.timeScale = 1f;
        GameConfig.format = format; GameConfig.players = GameConfig.Players.One; GameConfig.kind = GameConfig.Kind.QuickMatch;
        GameConfig.difficulty = GameConfig.Difficulty.Medium; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5; GameConfig.arena = 0;
        GameConfig.blueRobots = new[] { "omega", "faisca", "trator" }; GameConfig.redRobots = new[] { "omega", "canhao", "ima" };
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        Assert.IsNotNull(mm, "MatchManager missing");
        mm.StartMatch();
        float t = 0; while (mm.state != MatchManager.State.Playing && t < 6f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(MatchManager.State.Playing, mm.state);
    }

    static IEnumerator Wait(float s) { float t = 0; while (t < s) { t += Time.deltaTime; yield return null; } }

    static void Place(GameObject g, Vector3 pos, Quaternion rot)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        rb.position = pos; rb.rotation = rot; g.transform.SetPositionAndRotation(pos, rot);
    }

    static float Heading(Quaternion r) { var f = r * Vector3.down; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
    // The robot's rotation turned so its nose points along heading h (deg).
    static Quaternion Facing(Quaternion r, float h) => Quaternion.AngleAxis(h - Heading(r), Vector3.up) * r;
    static RobotCameraRig Rig(GameObject robot) => robot.GetComponentInChildren<RobotCameraRig>(true);

    // F5: a robot backing into the side boards: its camera comes in and stays on the rink side of
    // the glass, without jitter, then eases back out when the robot drives away.
    [UnityTest]
    public IEnumerator CameraStaysInFrontOfTheBoardsWhenBackingIntoThem()
    {
        yield return Load(GameConfig.Format.OneVsOne);
        var red = mm.TeamRobots(Team.Red)[0];
        red.GetComponent<RobotMotor>().enabled = false; red.GetComponent<AIRobotInput>().enabled = false;
        Place(red, Rink.W(1300, 100, red.transform.position.y), red.transform.rotation);
        var prb = mm.Puck.GetComponent<Rigidbody>(); prb.position = Rink.W(1500, -60, prb.position.y); prb.linearVelocity = Vector3.zero;

        var blue = mm.TeamRobots(Team.Blue)[0]; var rig = Rig(blue); var cam = rig.transform;
        var pad = new Pad(); blue.GetComponent<RobotMotor>().input = pad;
        // The +z side boards: find the glass face straight out from centre ice.
        Vector3 probe = new Vector3(Rink.Center.x, 60f, Rink.Center.z);
        Assert.IsTrue(Physics.Raycast(probe, Vector3.forward, out var wall, 5000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "boards found");
        float wallZ = wall.point.z;
        // Nose toward -z (camera side toward the boards), 450 from the glass.
        Place(blue, new Vector3(Rink.Center.x, blue.transform.position.y, wallZ - 450f), Facing(blue.transform.rotation, 180f));
        yield return Wait(0.4f);
        Assert.IsFalse(rig.ArmBlocked, "open ice: the arm is out");
        float rest = (cam.position - rig.RestPosition).magnitude;
        Assert.Less(rest, 3f, "open ice: the camera is at its chase spot");

        pad.drive = -1f;   // reverse into the boards
        float t = 0, maxOver = float.MinValue;
        while (t < 1.6f) { t += Time.deltaTime; yield return null; maxOver = Mathf.Max(maxOver, cam.position.z - wallZ); }
        // Pinned against the glass, still pushing: watch for jitter.
        Vector3 last = cam.position; float maxStep = 0; t = 0;
        while (t < 0.5f) { t += Time.deltaTime; yield return null; maxStep = Mathf.Max(maxStep, (cam.position - last).magnitude); last = cam.position; maxOver = Mathf.Max(maxOver, cam.position.z - wallZ); }
        var bp = blue.transform.position;
        float restBeyond = rig.RestPosition.z - wallZ;
        Debug.Log($"PROBE spring arm: robot {wallZ - bp.z:F0} from the glass (y {bp.y:F0}), chase spot would be {restBeyond:F0} past it; camera at most {maxOver:F0} past the glass face, arm {rig.ArmLength:F0}, biggest step pinned {maxStep:F2}");
        Assert.Greater(restBeyond, 0f, "without the arm the camera would be behind the glass");
        Assert.IsTrue(rig.ArmBlocked, "the boards block the arm");
        Assert.Less(maxOver, 0f, "the camera never goes past the glass");
        Assert.Less(maxStep, 4f, "no jitter while pinned");
        // Pulled in, the camera rises and looks down: the robot stays in frame (not floor and arm tips).
        var c = rig.GetComponent<Camera>();
        var rends = blue.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer) && !(r is TrailRenderer)).ToArray();
        var bounds = rends[0].bounds; foreach (var r in rends) bounds.Encapsulate(r.bounds);
        var vp = c.WorldToViewportPoint(bounds.center);
        // Screen share of the robot: its bounds' corners, projected, clipped to the view.
        float x0 = 1, y0 = 1, x1 = 0, y1 = 0;
        for (int i = 0; i < 8; i++)
        {
            var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            var q = c.WorldToViewportPoint(corner);
            if (q.z <= 0f) continue;
            x0 = Mathf.Min(x0, q.x); x1 = Mathf.Max(x1, q.x); y0 = Mathf.Min(y0, q.y); y1 = Mathf.Max(y1, q.y);
        }
        float cover = Mathf.Max(0, Mathf.Min(x1, 1) - Mathf.Max(x0, 0)) * Mathf.Max(0, Mathf.Min(y1, 1) - Mathf.Max(y0, 0));
        Debug.Log($"PROBE arm tilt: in {rig.ArmIn:F2}, camera {cam.position.y - bp.y:F0} above the robot, pitch {cam.eulerAngles.x:F0}, robot at viewport ({vp.x:F2}, {vp.y:F2}, z {vp.z:F0}), covers {cover:P0}");
        Assert.Greater(vp.z, 0f, "the robot is in front of the camera");
        Assert.That(vp.x, Is.InRange(0.2f, 0.8f), "robot inside the view (x)");
        Assert.That(vp.y, Is.InRange(0.15f, 0.7f), "robot inside the view (y)");
        Assert.GreaterOrEqual(cover, 0.08f, "the robot fills a fair share of the view");
        Assert.Greater(rig.ArmIn, 0.3f, "the tilt follows the short arm");
        yield return Shot("F_camera_at_boards");

        // Drive away: the arm eases back out, not at once.
        pad.drive = 1f;
        yield return Wait(0.6f);
        pad.drive = 0f;
        yield return Wait(1.6f);
        Assert.IsFalse(rig.ArmBlocked, "out again in open ice");
        Assert.Less((cam.position - rig.RestPosition).magnitude, 5f, "back at the chase spot");
        Assert.Less(Quaternion.Angle(cam.rotation, rig.RestRotation), 2f, "and at the chase angle");
    }

    // I4: pinned at the boards the view used to look almost straight down. It still rises and tips
    // toward the robot, but keeps the far side of the rink (the horizon of play) in view.
    // With I_SHOT_DIR set: i_pinned_camera_before.png (sprint 3 tuning) and _after.png.
    [UnityTest]
    public IEnumerator PinnedCameraKeepsTheHorizon()
    {
        yield return Load(GameConfig.Format.OneVsOne);
        var red = mm.TeamRobots(Team.Red)[0];
        red.GetComponent<RobotMotor>().enabled = false; red.GetComponent<AIRobotInput>().enabled = false;
        Place(red, Rink.W(1300, 100, red.transform.position.y), red.transform.rotation);
        var prb = mm.Puck.GetComponent<Rigidbody>(); prb.position = Rink.W(1500, -60, prb.position.y); prb.linearVelocity = Vector3.zero;
        var blue = mm.TeamRobots(Team.Blue)[0]; var rig = Rig(blue); var cam = rig.transform; var c = rig.GetComponent<Camera>();
        var pad = new Pad(); blue.GetComponent<RobotMotor>().input = pad;
        Vector3 probe = new Vector3(Rink.Center.x, 60f, Rink.Center.z);
        Assert.IsTrue(Physics.Raycast(probe, Vector3.forward, out var wall, 5000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "boards found");
        Assert.IsTrue(Physics.Raycast(probe, Vector3.back, out var farWall, 5000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "far boards found");
        float wallZ = wall.point.z;
        Place(blue, new Vector3(Rink.Center.x, blue.transform.position.y, wallZ - 450f), Facing(blue.transform.rotation, 180f));
        yield return Wait(0.4f);
        pad.drive = -1f;
        yield return Wait(1.8f);
        Assert.IsTrue(rig.ArmBlocked, "pinned at the boards");
        Assert.Greater(rig.ArmIn, 0.9f, "fully pulled in");
        // The far boards at ice level, straight ahead of the robot: the horizon of play.
        Vector3 far = new Vector3(blue.transform.position.x, 0f, farWall.point.z);
        float Pitch() => Vector3.Angle(Vector3.ProjectOnPlane(cam.forward, Vector3.up), cam.forward);

        // Before: the sprint 3 tuning (high, steep, narrow), for the screenshot and the numbers.
        float raise0 = RobotCameraRig.ArmRaise, aim0 = RobotCameraRig.ArmAimUp, fov0 = RobotCameraRig.ArmFov;
        try
        {
            RobotCameraRig.ArmRaise = 2.2f; RobotCameraRig.ArmAimUp = 6f; RobotCameraRig.ArmFov = 40f;
            yield return Wait(0.4f);
            var (br, bc) = RobotInView(c, blue);
            Debug.Log($"PROBE pinned camera before: pitch {Pitch():F0}, fov {c.fieldOfView:F0}, far boards at viewport y {c.WorldToViewportPoint(far).y:F2}, robot ({br.x:F2}, {br.y:F2}) covers {bc:P0}, camera {cam.position.y - blue.transform.position.y:F0} above the robot");
            yield return Shot("i_pinned_camera_before", "I_SHOT_DIR");
        }
        finally { RobotCameraRig.ArmRaise = raise0; RobotCameraRig.ArmAimUp = aim0; RobotCameraRig.ArmFov = fov0; }
        yield return Wait(0.4f);

        float maxOver = cam.position.z - wallZ;
        var vf = c.WorldToViewportPoint(far);
        var (vr, cover) = RobotInView(c, blue);
        float pitch = Pitch();
        Debug.Log($"PROBE pinned camera after: pitch {pitch:F0}, fov {c.fieldOfView:F0}, far boards at viewport y {vf.y:F2}, robot ({vr.x:F2}, {vr.y:F2}) covers {cover:P0}, camera {cam.position.y - blue.transform.position.y:F0} above the robot, {maxOver:F0} past the glass");
        yield return Shot("i_pinned_camera_after", "I_SHOT_DIR");
        Assert.Less(pitch, 40f, "not top-down");
        Assert.Greater(vf.z, 0f);
        Assert.That(vf.y, Is.InRange(0.05f, 0.95f), "the far boards (the horizon of play) are in view");
        Assert.That(vr.y, Is.InRange(0.15f, 0.7f), "the robot is still in view");
        Assert.GreaterOrEqual(cover, 0.08f, "...and big enough");
        Assert.Less(maxOver, 0f, "the camera stays on the rink side of the glass");
        Assert.AreEqual(RobotCameraRig.ArmFov, c.fieldOfView, 0.5f, "pinned: the wide field of view");

        // Out in open ice again: back to the view's own field of view.
        pad.drive = 1f;
        yield return Wait(0.6f);
        pad.drive = 0f;
        yield return Wait(1.6f);
        Assert.IsFalse(rig.ArmBlocked);
        Assert.AreEqual(rig.ViewFov, c.fieldOfView, 0.5f, "open ice: the chase view's field of view");
        Assert.AreEqual(40f, rig.ViewFov, 1e-3f, "1 Player: the prefab's 40");
    }

    // The robot's bounds centre in viewport space, and the share of the view its bounds cover.
    static (Vector3 vp, float cover) RobotInView(Camera c, GameObject robot)
    {
        var rends = robot.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer) && !(r is TrailRenderer)).ToArray();
        var bounds = rends[0].bounds; foreach (var r in rends) bounds.Encapsulate(r.bounds);
        float x0 = 1, y0 = 1, x1 = 0, y1 = 0;
        for (int i = 0; i < 8; i++)
        {
            var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            var q = c.WorldToViewportPoint(corner);
            if (q.z <= 0f) continue;
            x0 = Mathf.Min(x0, q.x); x1 = Mathf.Max(x1, q.x); y0 = Mathf.Min(y0, q.y); y1 = Mathf.Max(y1, q.y);
        }
        float cover = Mathf.Max(0, Mathf.Min(x1, 1) - Mathf.Max(x0, 0)) * Mathf.Max(0, Mathf.Min(y1, 1) - Mathf.Max(y0, 0));
        return (c.WorldToViewportPoint(bounds.center), cover);
    }

    // F5: another robot right where the chase camera would be (in a scrum, a robot knocked up
    // behind): the camera stays in front of it, not inside it.
    [UnityTest]
    public IEnumerator CameraDoesNotSitInsideARobotBehind()
    {
        yield return Load(GameConfig.Format.OneVsOne);
        RobotMotor.Frozen = true;
        var blue = mm.TeamRobots(Team.Blue)[0]; var red = mm.TeamRobots(Team.Red)[0];
        var prb = mm.Puck.GetComponent<Rigidbody>(); prb.position = Rink.W(1500, -60, prb.position.y); prb.linearVelocity = Vector3.zero;
        Place(blue, Rink.W(400, 400, blue.transform.position.y), Facing(blue.transform.rotation, 90f));
        yield return Wait(0.3f);
        var rig = Rig(blue); var cam = rig.transform;
        Assert.IsFalse(rig.ArmBlocked);
        // Red held (kinematic) with its body around blue's chase spot.
        var rrb = red.GetComponent<Rigidbody>(); rrb.isKinematic = true;
        Place(red, rig.RestPosition, red.transform.rotation);
        yield return new WaitForFixedUpdate();
        yield return Wait(0.2f);
        var cols = red.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger && c.enabled).ToArray();
        bool inside = cols.Any(c => (c.ClosestPoint(cam.position) - cam.position).sqrMagnitude < 1f);
        Debug.Log($"PROBE arm vs robot: camera {(cam.position - blue.transform.position).magnitude:F0} from blue (rest {(rig.RestPosition - blue.transform.position).magnitude:F0}), blocked {rig.ArmBlocked}, inside red {inside}");
        Assert.IsTrue(rig.ArmBlocked, "the robot behind blocks the arm");
        Assert.IsFalse(inside, "the camera isn't inside the other robot");
    }

    // F6: a switch to a teammate a few hundred units away blends; one across the rink cuts.
    [UnityTest]
    public IEnumerator LongSwitchCutsShortSwitchBlends()
    {
        yield return Load(GameConfig.Format.ThreeVsThree);
        RobotMotor.Frozen = true;
        var blues = mm.TeamRobots(Team.Blue); var prb = mm.Puck.GetComponent<Rigidbody>();
        var rot = blues[0].transform.rotation;
        Place(blues[0], Rink.W(100, 400, blues[0].transform.position.y), rot);
        Place(blues[1], Rink.W(100, 700, blues[1].transform.position.y), rot);
        Place(blues[2], Rink.W(1200, 150, blues[2].transform.position.y), rot);
        prb.position = Rink.W(100, 820, prb.position.y); prb.linearVelocity = Vector3.zero;
        yield return Wait(0.5f);
        Assert.AreEqual(0, mm.HumanIndex(Team.Blue));

        var from = Rig(blues[0]).transform.position;
        mm.SwitchRobot(Team.Blue);
        Assert.AreEqual(1, mm.HumanIndex(Team.Blue));
        var rig1 = Rig(blues[1]);
        yield return null;
        float d1 = (rig1.RestPosition - from).magnitude;
        Debug.Log($"PROBE short switch: {d1:F0} units, blending {rig1.Blending}, first frame {(rig1.transform.position - from).magnitude:F0} from the old view");
        Assert.Less(d1, RobotCameraRig.SwitchCutDistance);
        Assert.IsTrue(rig1.Blending, "a short switch blends");
        Assert.Less((rig1.transform.position - from).magnitude, 0.35f * d1, "...starting near the old view");

        yield return Wait(0.6f);
        prb.position = Rink.W(1200, 30, prb.position.y); prb.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        from = rig1.transform.position;
        mm.SwitchRobot(Team.Blue);
        Assert.AreEqual(2, mm.HumanIndex(Team.Blue));
        var rig2 = Rig(blues[2]);
        yield return null;
        float d2 = (rig2.RestPosition - from).magnitude;
        Debug.Log($"PROBE long switch: {d2:F0} units, blending {rig2.Blending}, first frame {(rig2.transform.position - rig2.RestPosition).magnitude:F1} from the new chase spot");
        Assert.Greater(d2, RobotCameraRig.SwitchCutDistance);
        Assert.IsFalse(rig2.Blending, "a long switch cuts");
        Assert.Less((rig2.transform.position - rig2.RestPosition).magnitude, 5f, "first frame already at the new robot");
        mm.QuitToMenu(); GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    // Game cameras (with their rects) and the HUD into one PNG, as GoalMomentShotsTest does.
    static IEnumerator Shot(string name, string env = "CAMERA_SHOT_DIR")
    {
        var dir = System.Environment.GetEnvironmentVariable(env);
        if (dir == null) yield break;
        const int w = 1600, h = 900;
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled && c.targetTexture == null).OrderBy(c => c.depth))
        { c.targetTexture = rt; c.Render(); c.targetTexture = null; }
        var game = Read(rt, w, h);
        var canvas = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).FirstOrDefault(c => c.name == "UI Canvas");
        if (canvas)
        {
            var ui = new GameObject("Probe UI Cam").AddComponent<Camera>();
            ui.clearFlags = CameraClearFlags.SolidColor; ui.backgroundColor = new Color(0, 0, 0, 0);
            ui.cullingMask = 1 << canvas.gameObject.layer; ui.depth = 1000;
            ui.transform.position = new Vector3(0, -5000, 0); ui.nearClipPlane = 0.3f; ui.farClipPlane = 1000;
            var mode = canvas.renderMode;
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = ui; canvas.planeDistance = 10f;
            var urt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            ui.targetTexture = urt; Canvas.ForceUpdateCanvases(); ui.Render(); ui.targetTexture = null;
            canvas.renderMode = mode; canvas.worldCamera = null;
            Object.DestroyImmediate(ui.gameObject);
            var hud = Read(urt, w, h); urt.Release(); Object.Destroy(urt);
            for (int i = 0; i < game.Length; i++) { var a = hud[i].a; var g = game[i] * (1f - a) + hud[i]; g.a = 1; game[i] = g; }
        }
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.SetPixels(game); tex.Apply();
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
    }

    static Color[] Read(RenderTexture rt, int w, int h)
    {
        RenderTexture.active = rt;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
        RenderTexture.active = null;
        var px = t.GetPixels(); Object.Destroy(t);
        return px;
    }
}
