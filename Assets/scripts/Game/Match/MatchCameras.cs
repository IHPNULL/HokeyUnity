using UnityEngine;
using Team = MatchManager.Team;

// Which cameras are on. Each robot carries its own chase camera; the ones of the robots the players
// drive are on (full screen in 1 Player and online, split in 2 Players). In the menu the menu camera
// swings slowly over the rink.
// 2 Players splits the screen into two wide, short halves: there the chase cameras open their
// vertical field of view to SplitFov, so the ice ahead (the puck a few metres in front) stays in
// view; one full-screen view keeps the prefab's field of view.
public class MatchCameras
{
    readonly Camera menuCam;
    readonly Rect redRect, blueRect;   // the scene's split-screen halves
    float menuAngle;
    public const float SplitFov = 55f;   // vertical, degrees (the prefab's full-screen view is 40)
    readonly System.Collections.Generic.Dictionary<Camera, float> fullFov = new System.Collections.Generic.Dictionary<Camera, float>();

    public MatchCameras(Camera menuCam, GameObject red, GameObject blue)
    {
        this.menuCam = menuCam;
        redRect = red.GetComponentInChildren<Camera>(true).rect;
        blueRect = blue.GetComponentInChildren<Camera>(true).rect;
    }

    public void Set(bool menu, TeamRoster roster)
    {
        if (menuCam) menuCam.gameObject.SetActive(menu);
        bool online = NetSession.Online;
        bool one = GameConfig.players == GameConfig.Players.One || online;   // one full-screen view
        int myTeam = NetSession.IsClient ? 0 : 1;
        for (int t = 0; t < 2; t++)
            for (int i = 0; i < 3; i++)
            {
                var cam = roster.Robot(t, i).GetComponentInChildren<Camera>(true); if (!cam) continue;
                bool teamShown = online ? t == myTeam : (t == 1 || !one);
                bool on = !menu && i == roster.Human(t) && teamShown;
                cam.gameObject.SetActive(on);
                int mine = PlayerMarkers.Layer((Team)t);
                if (mine != 0) cam.cullingMask &= ~(1 << mine);   // never the own team's marker
                cam.rect = one ? new Rect(0, 0, 1, 1) : t == 1 ? blueRect : redRect;
                var rig = cam.GetComponent<RobotCameraRig>();
                if (!fullFov.TryGetValue(cam, out float fov)) fullFov[cam] = fov = rig ? rig.PrefabFov : cam.fieldOfView;
                float want = one ? fov : Mathf.Max(fov, SplitFov);
                if (rig) rig.ViewFov = want; else cam.fieldOfView = want;
            }
    }

    // Slow pendulum over the far side and both ends (the scoreboard hangs over the near side).
    public void OrbitMenu(float dt)
    {
        if (!menuCam) return;
        menuAngle += dt;
        float a = 180f + 105f * Mathf.Sin(menuAngle * 0.07f);
        var c = Rink.Center + Vector3.up * 10f;
        var off = Quaternion.Euler(0, a, 0) * new Vector3(0, 0, -900f * Mathf.Max(Rink.Scale.x, Rink.Scale.y));
        menuCam.transform.position = c + off + Vector3.up * 820f;
        menuCam.transform.LookAt(c + Vector3.up * 40f);
    }
}
