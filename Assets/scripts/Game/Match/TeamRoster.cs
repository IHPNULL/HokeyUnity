using UnityEngine;
using Team = MatchManager.Team;

// Both teams' robots: [0] is the scene's robot, [1] and [2] are copies used in 2x2 / 3x3.
// human[t] = the index team t's player drives (-1 = all AI, e.g. red in 1 Player).
// Also: who drives what (keyboard, the online joiner, AI), the 3x3 AI roles and the kickoff spots.
public class TeamRoster
{
    readonly GameObject[][] teams = new GameObject[2][];
    readonly int[] human = new int[2], attacker = { -1, -1 };
    readonly Vector3 redStart, blueStart; readonly Quaternion redRot, blueRot;
    readonly Transform puck;

    public static int PerTeam => GameConfig.RobotsPerTeam;
    public GameObject[] Robots(Team t) => teams[(int)t];
    public GameObject Robot(int t, int i) => teams[t][i];
    public int Human(int t) => human[t];

    public TeamRoster(GameObject red, GameObject blue, Transform puck)
    {
        this.puck = puck;
        redStart = red.transform.position; redRot = red.transform.rotation;
        blueStart = blue.transform.position; blueRot = blue.transform.rotation;
        // Before cloning, so the copies carry it too.
        var ai = Ai(red); ai.puck = puck; ai.enabled = false;
        teams[0] = new[] { red, Clone(red, 2), Clone(red, 3) };
        teams[1] = new[] { blue, Clone(blue, 2), Clone(blue, 3) };
    }

    static GameObject Clone(GameObject src, int n)
    {
        var c = Object.Instantiate(src, src.transform.parent);
        c.name = src.name + " " + n;
        c.SetActive(false);
        return c;
    }

    static AIRobotInput Ai(GameObject r) => r.TryGetComponent(out AIRobotInput a) ? a : r.AddComponent<AIRobotInput>();

    // Copies on only for the current format.
    public void ApplyFormat()
    {
        for (int t = 0; t < 2; t++)
            for (int i = 1; i < 3; i++) teams[t][i].SetActive(i < PerTeam);
    }

    // Robot picks (GameConfig.blueRobots / redRobots) -> stats, size and tool on each robot.
    public void ApplyLoadouts()
    {
        for (int t = 0; t < 2; t++)
        {
            var ids = GameConfig.Robots(t == 1);
            for (int i = 0; i < 3; i++) RobotLoadout.Apply(teams[t][i], RobotCatalog.Get(ids[i]), i);
        }
    }

    public void DisableAi()
    {
        foreach (var tm in teams) foreach (var r in tm) if (r.TryGetComponent(out AIRobotInput a)) a.enabled = false;
    }

    // A new match: who the players drive, and every robot's AI set up (used whenever a player isn't driving it).
    public void Setup(bool onePlayer)
    {
        human[0] = onePlayer ? -1 : 0; human[1] = 0;
        attacker[0] = attacker[1] = -1;
        // Difficulty is for the opponent: a player's own AI teammates are at least Médio.
        var diff = GameConfig.difficulty;
        var mates = diff < GameConfig.Difficulty.Medium ? GameConfig.Difficulty.Medium : diff;
        for (int t = 0; t < 2; t++)
            for (int i = 0; i < 3; i++)
            {
                var a = Ai(teams[t][i]); a.puck = puck; a.blueTeam = t == 1; a.role = AIRobotInput.Role.Attack;
                a.SetDifficulty(human[t] >= 0 ? mates : diff);
            }
        for (int t = 0; t < 2; t++) Control(t, human[t]);
    }

    IRobotInput Keys(int t)
    {
        if (NetSession.IsHost && t == 0 && NetSession.Instance) return NetSession.Instance.Remote;   // the joiner
        if (GameConfig.players == GameConfig.Players.One || NetSession.Online)
            return new KeyboardRobotInput(new[] { "Horizontal", "Horizontal2" }, new[] { "Vertical", "Vertical2" }, new[] { KeyCode.Space, KeyCode.Return, KeyCode.KeypadEnter });
        var m = teams[t][0].GetComponent<RobotMotor>();
        // Tool key: blue Space, red Enter (Mac keyboards have no right Ctrl).
        var keys = t == 1 ? new[] { KeyCode.Space } : new[] { KeyCode.Return, KeyCode.KeypadEnter, KeyCode.RightControl };
        return new KeyboardRobotInput(new[] { m.horizontal }, new[] { m.vertical }, keys);
    }

    // Team t's player takes robot h (-1 = none); every other active robot of the team is AI.
    void Control(int t, int h)
    {
        human[t] = h;
        for (int i = 0; i < PerTeam; i++)
        {
            var r = teams[t][i]; var m = r.GetComponent<RobotMotor>(); var a = Ai(r);
            bool me = i == h;
            a.enabled = !me;
            m.input = me ? Keys(t) : a;
        }
    }

    // Hands team t's player the teammate nearest the puck. Returns false when nothing changed.
    public bool SwitchToNearest(int t)
    {
        if (PerTeam < 2 || human[t] < 0) return false;
        int prev = human[t], best = prev; float bd = float.MaxValue;
        for (int i = 0; i < PerTeam; i++)
        {
            if (i == human[t]) continue;
            float d = Vector3.Distance(teams[t][i].transform.position, puck.position);
            if (d < bd) { bd = d; best = i; }
        }
        Control(t, best);
        if (attacker[t] == best) attacker[t] = -1;
        return best != prev;
    }

    // Online joiner: who drives what comes from the host's snapshot. Returns true if it changed.
    public bool SetHumans(int red, int blue)
    {
        bool changed = red != human[0] || blue != human[1];
        human[0] = red; human[1] = blue;
        return changed;
    }

    // 3x3 roles: the AI nearest the puck attacks (unless the player is nearer), the AI nearest
    // our net defends, the last one supports. A little hysteresis stops the roles flickering.
    public void AssignRoles(int t)
    {
        int n = PerTeam; if (n < 2) return;
        Vector3 p = puck.position; p.y = 0;
        Vector3 own = t == 1 ? Rink.BlueGoal : Rink.RedGoal;
        float D(int i) { var q = teams[t][i].transform.position; q.y = 0; return Vector3.Distance(q, p); }
        int near = 0; for (int i = 1; i < n; i++) if (D(i) < D(near)) near = i;
        int cur = attacker[t];
        if (cur < 0 || cur == human[t] || D(near) < D(cur) - 120f) cur = near;
        if (cur == human[t]) cur = -1;
        attacker[t] = cur;
        int defender = -1; float dd = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (i == cur || i == human[t]) continue;
            float d = Vector3.Distance(teams[t][i].transform.position, own);
            if (d < dd) { dd = d; defender = i; }
        }
        for (int i = 0; i < n; i++)
        {
            if (i == human[t]) continue;
            Ai(teams[t][i]).role = i == cur ? AIRobotInput.Role.Attack : i == defender ? AIRobotInput.Role.Defend : AIRobotInput.Role.Support;
        }
    }

    // Kickoff spots in 1x1 coordinates (mapped onto the rink with Rink.W): [0] center forward, wings behind.
    static readonly Vector2[] RedSpots3 = { new Vector2(1343f, 400f), new Vector2(1470f, 160f), new Vector2(1470f, 640f) };
    static readonly Vector2[] RedSpots2 = { new Vector2(1343f, 270f), new Vector2(1343f, 530f) };

    public void ResetPositions()
    {
        var spots = PerTeam == 3 ? RedSpots3 : PerTeam == 2 ? RedSpots2 : null;
        for (int i = 0; i < PerTeam; i++)
        {
            Vector3 rp = Rink.W(redStart.x, redStart.z, redStart.y), bp = Rink.W(blueStart.x, blueStart.z, blueStart.y);
            if (spots != null)
            {
                var s = spots[i];
                rp = Rink.W(s.x, s.y, redStart.y);
                bp = Rink.W(2f * Rink.Center.x - s.x, 2f * Rink.Center.z - s.y, blueStart.y);
            }
            Place(teams[0][i], rp, redRot); Place(teams[1][i], bp, blueRot);
        }
    }

    public static void Place(GameObject g, Vector3 pos, Quaternion rot)
    {
        var rb = g.GetComponent<Rigidbody>();
        if (rb && !rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
        if (rb) { rb.position = pos; rb.rotation = rot; }
        g.transform.SetPositionAndRotation(pos, rot);
    }
}
