using UnityEngine;
using Team = MatchManager.Team;

// 2x2 / 3x3: a team-coloured arrow hovering over the robot each player drives (also on the online
// joiner, which gets who drives what from the snapshots). It pulses a little for 0.5 s after a
// switch. Each team's marker has its own layer, and that team's cameras cull it: the player never
// sees their own marker, only the other split-screen view does.
public class PlayerMarkers
{
    readonly Transform[] markers = new Transform[2];
    readonly float[] switchedAt = { -10f, -10f };

    public Transform Marker(Team t) => markers[(int)t];
    public float SwitchedAt(Team t) => switchedAt[(int)t];   // the HUD chip shows "ROBÔ n" for a moment
    public void Switched(int t) => switchedAt[t] = Time.unscaledTime;
    public static int Layer(Team t) { int l = LayerMask.NameToLayer(t == Team.Blue ? "Marker Blue" : "Marker Red"); return l >= 0 ? l : 0; }

    public PlayerMarkers(Transform parent)
    {
        for (int t = 0; t < 2; t++) markers[t] = Make(t, parent);
    }

    static Transform Make(int t, Transform parent)
    {
        var mesh = RobotParts.M("player marker", f =>
        {
            var tip = Vector3.zero; var c = new Vector3(0, 0.6f, 0);
            var q = new[] { new Vector3(-0.5f, 1f, -0.5f), new Vector3(0.5f, 1f, -0.5f), new Vector3(0.5f, 1f, 0.5f), new Vector3(-0.5f, 1f, 0.5f) };
            for (int i = 0; i < 4; i++) f.Poly(c, tip, q[i], q[(i + 1) % 4]);
            f.Poly(c, q);
        });
        bool red = t == 0;
        var go = new GameObject("Player Marker", typeof(MeshFilter), typeof(MeshRenderer));
        go.layer = Layer((Team)t);
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        // Its own material in the team colour (TeamPalette), repainted when the palette changes.
        var col = TeamPalette.Light(red);
        var mat = new Material(RobotLoadout.Mat(col, 0f, 0.5f, col * 2.5f)) { name = "Player Marker " + (red ? "Red" : "Blue") };
        mr.sharedMaterial = TeamPalette.Tint(mat, red, TeamPalette.Light, r => TeamPalette.Light(r) * 2.5f);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.SetActive(false);
        return go.transform;
    }

    // Per frame (LateUpdate): over the driven robot, bobbing and turning.
    public void Follow(bool show, TeamRoster roster)
    {
        for (int t = 0; t < 2; t++)
        {
            var mk = markers[t]; if (!mk) continue;
            int h = roster.Human(t);
            var r = show && h >= 0 && h < TeamRoster.PerTeam ? roster.Robot(t, h) : null;
            bool on = r && r.activeInHierarchy;
            if (mk.gameObject.activeSelf != on) mk.gameObject.SetActive(on);
            if (!on) continue;
            float size = Mathf.Abs(r.transform.lossyScale.x);   // 100 per chassis unit
            float pulse = 1f + 0.25f * Mathf.Clamp01(1f - (Time.unscaledTime - switchedAt[t]) / 0.5f);
            mk.SetPositionAndRotation(r.transform.position + Vector3.up * (size * (0.9f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f))),
                                      Quaternion.Euler(0, Time.unscaledTime * 90f, 0));
            mk.localScale = new Vector3(0.5f, 0.6f, 0.5f) * size * pulse;
        }
    }
}
