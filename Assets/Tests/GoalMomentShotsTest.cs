using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Team = MatchManager.Team;

// Review frames of the goal moment through the GAME cameras (camera rig goal view + confetti +
// HUD), 1P and 2P split. Only runs with PROBE_DIR set: it renders, it doesn't assert the look.
// Batch mode never resumes WaitForEndOfFrame, so frames are rendered into a RenderTexture: every
// active game camera with its own viewport rect, then the HUD canvas on a full-screen overlay camera.
public class GoalMomentShotsTest
{
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);
    static string Dir => System.Environment.GetEnvironmentVariable("PROBE_DIR");
    MatchManager mm;

    internal static void Shot(string name, string dir = null)
    {
        const int w = 1600, h = 900;
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
        var cams = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled && c.targetTexture == null).OrderBy(c => c.depth).ToArray();
        foreach (var c in cams) { c.targetTexture = rt; c.Render(); c.targetTexture = null; }
        var game = Read(rt, w, h);
        // The HUD on its own transparent render (a URP base camera always clears), blended on top.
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
            // Rendered over transparent black, so the HUD colour is already multiplied by its alpha.
            for (int i = 0; i < game.Length; i++) { var a = hud[i].a; var g = game[i] * (1f - a) + hud[i]; g.a = 1; game[i] = g; }
        }
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.SetPixels(game); tex.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir ?? Dir, name + ".png"), tex.EncodeToPNG());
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

    class Pad : IRobotInput { public float drive, turn; public float Drive => drive; public float Turn => turn; public bool Action => false; }

    // A held turn at speed through the 1P chase camera (the yaw lag check, S2).
    [UnityTest]
    public IEnumerator MidTurnThroughGameCamera()
    {
        if (Dir == null) { Assert.Pass("PROBE_DIR not set: no frames"); yield break; }
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        GameConfig.players = GameConfig.Players.One; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        mm.StartMatch();
        float t = 0; while (mm.state != MatchManager.State.Playing && t < 6f) { t += Time.deltaTime; yield return null; }
        var red = mm.TeamRobots(Team.Red)[0].GetComponent<Rigidbody>();
        red.position = W(900, 860, red.position.y);
        var blue = mm.TeamRobots(Team.Blue)[0];
        var pad = new Pad { drive = 1f }; blue.GetComponent<RobotMotor>().input = pad;
        t = 0; while (t < 0.3f) { t += Time.deltaTime; yield return null; }
        pad.turn = 1f;
        t = 0; while (t < 0.35f) { t += Time.deltaTime; yield return null; }
        var cam = blue.GetComponentInChildren<RobotCameraRig>();
        float lag = Mathf.Abs(Mathf.DeltaAngle(cam.transform.eulerAngles.y, cam.RestRotation.eulerAngles.y));
        Debug.Log($"PROBE merged mid turn: view yaw {lag:F1} deg behind the nose");
        Shot("merged_mid_turn_1p");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator GoalThroughGameCameras([Values(GameConfig.Players.One, GameConfig.Players.Two)] GameConfig.Players players)
    {
        if (Dir == null) { Assert.Pass("PROBE_DIR not set: no frames"); yield break; }
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        GameConfig.players = players; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        mm.StartMatch();
        float t = 0; while (mm.state != MatchManager.State.Playing && t < 6f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(MatchManager.State.Playing, mm.state);
        yield return new WaitForSeconds(0.4f);

        // Red parked by the side boards; blue stays on its spot facing the red net. A blue shot from the slot.
        var red = mm.TeamRobots(Team.Red)[0].GetComponent<Rigidbody>();
        red.position = W(900, 860, red.position.y); red.linearVelocity = Vector3.zero;
        RobotMotor.Frozen = true;
        var prb = mm.Puck.GetComponent<Rigidbody>();
        prb.position = W(1250, 400, prb.position.y); prb.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        prb.linearVelocity = new Vector3(1600, 0, 0);
        t = 0; while (mm.GoalsBlue == 0 && t < 4f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(1, mm.GoalsBlue, "blue scored");
        yield return null;

        var at = players == GameConfig.Players.One ? new[] { 0.2f, 0.7f, 1.5f } : new[] { 0.7f };
        string tag = players == GameConfig.Players.One ? "1p" : "2p_split";
        foreach (var s in at)
        {
            while (mm.state == MatchManager.State.GoalPause && mm.stateTime < s) yield return null;
            Shot($"merged_goal_{tag}_{s:0.0}s");
        }
        mm.QuitToMenu();
    }
}
