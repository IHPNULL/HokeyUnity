using System.Collections;
using System.Linq;
using UnityEngine;

// The game's cameras (with their rects) and the HUD rendered into one PNG through a RenderTexture
// (in batch mode WaitForEndOfFrame never resumes, so ScreenCapture can't be used). Saved only when
// the environment variable names a folder (e.g. I_SHOT_DIR).
public static class TestShots
{
    public static IEnumerator Shot(string envVar, string name)
    {
        var dir = System.Environment.GetEnvironmentVariable(envVar);
        if (string.IsNullOrEmpty(dir)) yield break;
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
        yield return null;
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
