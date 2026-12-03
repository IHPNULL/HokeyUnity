using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Team = MatchManager.Team;

// Sprint 5, track J: one team palette (J1), the Daltonismo option, live and saved (J2), the
// colour-blind pass (J3), full screen (J4) and the remembered match setup (J5).
// With J_SHOT_DIR set, TeamColourShots saves the arena, HUD, result and OPÇÕES frames in both
// palettes (J_*.png) plus J_samples.json (screen points of each robot's arm paint and deck mark),
// for the Machado 2009 simulation done outside Unity.
public class TeamColoursTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static GameObject FindIn(string parent, string name) => Find(parent).GetComponentsInChildren<Transform>(true).First(t => t.name == name).gameObject;
    static Transform Part(GameObject robot, string name) => robot.transform.Find("Loadout").GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
    static string ShotDir => System.Environment.GetEnvironmentVariable("J_SHOT_DIR");

    MatchManager mm; GameUI ui;
    string State => mm.state.ToString();
    string[] savedBlue, savedRed;
    Dictionary<string, object> prefs;
    GameConfig.Format sFormat; GameConfig.Kind sKind; GameConfig.Difficulty sDiff; int sArena, sMinutes, sGoals, sRotation; float sSpeed;

    [SetUp]
    public void Keep()
    {
        prefs = Settings.Snapshot();
        savedBlue = (string[])GameConfig.Robots(true).Clone(); savedRed = (string[])GameConfig.Robots(false).Clone();
        sFormat = GameConfig.format; sKind = GameConfig.kind; sDiff = GameConfig.difficulty; sArena = GameConfig.arena;
        sMinutes = GameConfig.minutesPerPeriod; sGoals = GameConfig.goalsPerPeriod; sRotation = GameConfig.rotation; sSpeed = GameConfig.speed;
    }

    [TearDown]
    public void Restore()
    {
        Settings.Restore(prefs);
        Settings.TeamColours = TeamPalette.Scheme.Standard; Settings.Fullscreen = true;
        TeamPalette.Set(TeamPalette.Scheme.Standard);
        var b = GameConfig.Robots(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i];
        var r = GameConfig.Robots(false); for (int i = 0; i < 3; i++) r[i] = savedRed[i];
        GameConfig.format = sFormat; GameConfig.kind = sKind; GameConfig.difficulty = sDiff; GameConfig.arena = sArena;
        GameConfig.minutesPerPeriod = sMinutes; GameConfig.goalsPerPeriod = sGoals; GameConfig.rotation = sRotation; GameConfig.speed = sSpeed;
        GameConfig.players = GameConfig.Players.One; GameConfig.stage = 0;
        Time.timeScale = 1f;
    }

    IEnumerator Load(GameConfig.Players players = GameConfig.Players.Two, GameConfig.Format format = GameConfig.Format.OneVsOne, int arena = 0)
    {
        Time.timeScale = 1f;
        GameConfig.format = format; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = arena; GameConfig.stage = 0;
        GameConfig.players = players; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        ui = mm.GetComponent<GameUI>();
        Assert.IsNotNull(ui, "GameUI missing");
    }

    IEnumerator WaitState(string s, float max)
    {
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    static void Near(Color want, Color got, string what, float tol = 0.02f)
    {
        Assert.AreEqual(want.r, got.r, tol, what + " r (want " + want + ", was " + got + ")");
        Assert.AreEqual(want.g, got.g, tol, what + " g (want " + want + ", was " + got + ")");
        Assert.AreEqual(want.b, got.b, tol, what + " b (want " + want + ", was " + got + ")");
    }

    // Every team-coloured thing in the scene, checked against the palette now in use.
    void CheckEverythingFollows(string scheme)
    {
        foreach (var red in new[] { true, false })
        {
            string team = scheme + (red ? " red" : " blue");
            var light = TeamPalette.Light(red);
            Near(light, red ? MatchManager.RedColor : MatchManager.BlueColor, team + ": MatchManager forwards");
            Near(light, RobotLoadout.TeamLight(red), team + ": robot light");
            // HUD: score box, view tag, tool chip strip.
            Near(light, FindIn("HUD", red ? "Red" : "Blue").GetComponent<Image>().color, team + ": HUD box");
            Near(light, FindIn("HUD", red ? "View Tag Red" : "View Tag Blue").GetComponent<Image>().color, team + ": view tag");
            Near(light, FindIn(red ? "Tool Chip Red" : "Tool Chip Blue", "Team").GetComponent<Image>().color, team + ": chip strip");
            Near(TeamPalette.OnFill(red), FindIn("HUD", red ? "Red" : "Blue").GetComponentsInChildren<Text>(true).First().color, team + ": text on the box");
            // Robot select heading.
            Near(light, Find(red ? "Red Team" : "Blue Team").GetComponentInChildren<Text>(true).color, team + ": robot select heading");
            // Arena neon, banners and the scoreboard.
            Near(TeamPalette.Glow(red) * 2.6f, ArenaDressing.TeamNeon(red).GetColor("_EmissionColor"), team + ": board neon", 0.05f);
            var board = Object.FindAnyObjectByType<ScoreboardDisplay>();
            if (board)
            {
                Near(TeamPalette.Glow(red) * 2.4f, board.LedMaterial(red).GetColor("_EmissionColor"), team + ": scoreboard LEDs", 0.05f);
                Near(TeamPalette.Led(red), board.LedMaterial(red).GetColor("_BaseColor"), team + ": scoreboard LED base");
            }
            // Robots: hull paint, lights, brake lights.
            foreach (var robot in mm.TeamRobots(red ? Team.Red : Team.Blue).Take(1))
            {
                var hull = robot.transform.Find("Body1 1").GetComponent<Renderer>().sharedMaterial;
                Near(TeamPalette.Paint(red), hull.GetColor("_BaseColor"), team + ": hull paint");
                var led = Part(robot, "Pocket Bumper").GetComponent<Renderer>().sharedMaterials.First(m => m.IsKeywordEnabled("_EMISSION"));
                Near(light * RobotLoadout.LightLevel, led.GetColor("_EmissionColor"), team + ": bumper light");
                var fx = robot.GetComponent<RobotFx>();
                Near(light * 0.95f, fx.brakeOn.GetColor("_EmissionColor"), team + ": brake light");
            }
            // The player marker over the driven robot.
            var marker = mm.PlayerMarker(red ? Team.Red : Team.Blue);
            Near(light, marker.GetComponent<Renderer>().sharedMaterial.GetColor("_BaseColor"), team + ": marker");
        }
        // The names stay the same in both palettes.
        Assert.AreEqual("VERMELHO", FindIn("HUD", "Red").GetComponentsInChildren<Text>(true).Last().text);
        Assert.AreEqual("AZUL", FindIn("HUD", "Blue").GetComponentsInChildren<Text>(true).Last().text);
    }

    // ---- J1 + J2 ---------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator PaletteDrivesEveryTeamColourAndDaltonismoSwitchesLive()
    {
        yield return Load();
        Assert.AreEqual(TeamPalette.Scheme.Standard, TeamPalette.Current);
        Near(new Color(0.95f, 0.30f, 0.30f), MatchManager.RedColor, "Padrão red is #F24D4D");
        Near(new Color(0.30f, 0.58f, 1f), MatchManager.BlueColor, "blue is #4D94FF");
        CheckEverythingFollows("Padrão");

        // OPÇÕES > Cores dos times: one press, Daltonismo, saved at once and applied live.
        ui.OpenOptions(Find("Title")); yield return null;
        var row = FindIn("Options", GameUI.TeamColoursRow);
        StringAssert.Contains("Padrão", string.Join("|", row.GetComponentsInChildren<Text>().Select(t => t.text)));
        row.GetComponentsInChildren<Button>()[1].onClick.Invoke();
        yield return null;
        Assert.AreEqual(TeamPalette.Scheme.ColourBlind, TeamPalette.Current, "Daltonismo on");
        Assert.AreEqual(1, PlayerPrefs.GetInt("opt.teamcolours", 0), "saved at once");
        StringAssert.Contains("Daltonismo", string.Join("|", row.GetComponentsInChildren<Text>().Select(t => t.text)));
        Assert.AreEqual("F28C1A", TeamPalette.Hex(true), "Daltonismo red team is brand Laranja Trator #F28C1A");
        Near(new Color(0.30f, 0.58f, 1f), MatchManager.BlueColor, "blue stays blue");
        CheckEverythingFollows("Daltonismo");
        // A goal now: the banner bar and the confetti are orange.
        ui.BackFromOptions(); yield return null;
        mm.StartMatch();
        yield return WaitState("Playing", 10);
        mm.ScoreGoal(Team.Red); yield return null;
        Near(TeamPalette.Red, ui.BannerBarColor, "goal banner bar");
        var parts = new ParticleSystem.Particle[FxPool.Confetti.particleCount]; FxPool.Confetti.GetParticles(parts);
        Assert.Greater(parts.Count(p => Mathf.Abs(p.startColor.r / 255f - TeamPalette.Red.r) < 0.02f && Mathf.Abs(p.startColor.g / 255f - TeamPalette.Red.g) < 0.02f), 20, "orange confetti");

        // A new launch reads it back; and back to Padrão.
        Settings.TeamColours = TeamPalette.Scheme.Standard; TeamPalette.Set(TeamPalette.Scheme.Standard);
        Settings.Load();
        Assert.AreEqual(TeamPalette.Scheme.ColourBlind, TeamPalette.Current, "loaded at launch");
        Settings.TeamColours = TeamPalette.Scheme.Standard; Settings.Save();
        Assert.AreEqual(0, PlayerPrefs.GetInt("opt.teamcolours", 1));
        CheckEverythingFollows("Padrão again");
    }

    // ---- Sprint 6 track C: crowd shirts and rink markings -------------------------------------------

    static readonly string[] RedLines = { "Center Line", "Goal Line A", "Goal Line B" };
    static readonly string[] BlueLines = { "Blue Line A", "Blue Line B", "Center Circle" };

    // The fans' team shirts, the Gelo ice lines drawn in a team hue and the goals' light strips follow
    // OPÇÕES > Cores dos times live; grey fans, the boards and the kick plate stay as they are; the
    // crowd's material assets are never edited.
    [UnityTest]
    public IEnumerator CrowdAndRinkMarkingsFollowDaltonismo()
    {
        yield return Load(GameConfig.Players.Two, GameConfig.Format.OneVsOne, arena: 1);
        ArenaTheme.Apply(1);
        Find("JOGANDO").SetActive(true);
        yield return null; yield return null;
        var crowd = Object.FindAnyObjectByType<CrowdSpawner>();
        Assert.IsNotNull(crowd, "crowd in the scene");
        Assert.Greater(crowd.FanCount, 500, "fans placed");
        Assert.IsTrue(Find("Gelo Markings").activeInHierarchy, "Gelo lines out");
        var assetRed = crowd.redMat.GetColor("_BaseColor"); var assetBlue = crowd.blueMat.GetColor("_BaseColor"); var grey = crowd.greyMat.GetColor("_BaseColor");
        Color Base(Renderer r) => r.sharedMaterial.GetColor("_BaseColor");
        Renderer R(string parent, string name) => FindIn(parent, name).GetComponent<Renderer>();
        var kick = Base(R("Rink Boards", "Kick Plate")); var dasher = Base(R("Rink Boards", "Dasher Boards"));

        void Check(string scheme)
        {
            foreach (var red in new[] { true, false })
            {
                string team = scheme + (red ? " red" : " blue");
                var shirt = crowd.ShirtMaterial(red ? 0 : 1);
                Assert.AreNotSame(red ? crowd.redMat : crowd.blueMat, shirt, team + ": fans draw with a runtime copy");
                Near(TeamPalette.Shirt(red), shirt.GetColor("_BaseColor"), team + ": fan shirts");
                foreach (var n in red ? RedLines : BlueLines) Near(TeamPalette.Line(red), Base(R("Gelo Markings", n)), team + ": ice " + n);
                var strip = R(red ? "gol Visual" : "gol (1) Visual", "Light Strip");
                Assert.AreSame(ArenaDressing.TeamNeon(red), strip.sharedMaterial, team + ": goal light strip is team neon");
                Near(TeamPalette.Glow(red) * 2.6f, strip.sharedMaterial.GetColor("_EmissionColor"), team + ": goal light strip glow", 0.05f);
                // Apart from the other team in every simulation (rendered numbers: docs/ux/2026-12-03-sprint-6.md).
                Assert.Greater(TeamPalette.Vision.MinDelta(TeamPalette.Shirt(red), TeamPalette.Shirt(!red)), 40f, team + ": shirts apart");
                Assert.Greater(TeamPalette.Vision.MinDelta(TeamPalette.Line(red), TeamPalette.Line(!red)), 40f, team + ": lines apart");
            }
            // Neutral things stay neutral.
            Assert.AreSame(crowd.greyMat, crowd.ShirtMaterial(2), scheme + ": grey fans keep their material");
            Near(grey, crowd.greyMat.GetColor("_BaseColor"), scheme + ": grey fans");
            Near(kick, Base(R("Rink Boards", "Kick Plate")), scheme + ": kick plate");
            Near(dasher, Base(R("Rink Boards", "Dasher Boards")), scheme + ": dasher boards");
            Near(assetRed, crowd.redMat.GetColor("_BaseColor"), scheme + ": FanRed asset untouched");
            Near(assetBlue, crowd.blueMat.GetColor("_BaseColor"), scheme + ": FanBlue asset untouched");
        }

        Check("Padrão");
        Near(assetRed, crowd.ShirtMaterial(0).GetColor("_BaseColor"), "Padrão red shirts look as before");
        Near(assetBlue, crowd.ShirtMaterial(1).GetColor("_BaseColor"), "Padrão blue shirts look as before");
        Near(new Color(0.85f, 0.10f, 0.12f), Base(R("Gelo Markings", "Center Line")), "Padrão centre line as before");

        // Through OPÇÕES, like a player.
        ui.OpenOptions(Find("Title")); yield return null;
        FindIn("Options", GameUI.TeamColoursRow).GetComponentsInChildren<Button>()[1].onClick.Invoke();
        yield return null;
        Assert.AreEqual(TeamPalette.Scheme.ColourBlind, TeamPalette.Current, "Daltonismo on");
        Check("Daltonismo");
        var orangeShirt = crowd.ShirtMaterial(0).GetColor("_BaseColor");
        Assert.Greater(orangeShirt.g, 0.3f, "red fans wear orange"); Assert.Less(orangeShirt.b, 0.1f);
        Assert.Greater(Base(R("Gelo Markings", "Center Line")).g, 0.25f, "centre line is orange");
        Near(assetBlue, crowd.ShirtMaterial(1).GetColor("_BaseColor"), "blue fans stay blue");

        // A crowd spawned while Daltonismo is on starts orange.
        Find("Crowd").SetActive(false);
        var second = Object.Instantiate(crowd.gameObject); second.SetActive(true); yield return null;
        Near(TeamPalette.Shirt(true), second.GetComponent<CrowdSpawner>().ShirtMaterial(0).GetColor("_BaseColor"), "new crowd in Daltonismo");
        Object.Destroy(second); Find("Crowd").SetActive(true);

        FindIn("Options", GameUI.TeamColoursRow).GetComponentsInChildren<Button>()[1].onClick.Invoke();
        yield return null;
        Assert.AreEqual(TeamPalette.Scheme.Standard, TeamPalette.Current, "back to Padrão");
        Check("Padrão again");
    }

    // ---- J3 --------------------------------------------------------------------------------------

    static readonly TeamPalette.Cvd[] AllVision = { TeamPalette.Cvd.Normal, TeamPalette.Cvd.Protan, TeamPalette.Cvd.Deutan, TeamPalette.Cvd.Tritan };

    // Both palettes: the team colours stay far apart (CIEDE2000) under each simulation; every robot's
    // trim stays away from the other team; the deck mark keeps its contrast on its ink plate.
    [Test]
    public void TeamsStayApartInColourBlindSimulation([Values] TeamPalette.Scheme scheme)
    {
        TeamPalette.Set(scheme);
        try
        {
            var log = new StringBuilder($"PROBE J3 {scheme}:");
            foreach (var (what, red, blue) in new[] {
                ("light", TeamPalette.Light(true), TeamPalette.Light(false)),
                ("paint", TeamPalette.Paint(true), TeamPalette.Paint(false)),
                ("glow", TeamPalette.Glow(true), TeamPalette.Glow(false)) })
                foreach (var k in AllVision)
                {
                    float d = TeamPalette.Vision.DeltaE(TeamPalette.Vision.Simulate(red, k), TeamPalette.Vision.Simulate(blue, k));
                    log.Append($" {what}/{k}={d:0.0}");
                    Assert.Greater(d, 40f, $"{scheme} {what} under {k}");
                }
            foreach (var spec in Resources.LoadAll<RobotSpec>("Robots"))
                foreach (var red in new[] { true, false })
                {
                    var trim = TeamPalette.Trim(spec.accent, red);
                    float d = TeamPalette.Vision.MinDelta(trim, TeamPalette.Light(!red));
                    log.Append($" {spec.name}{(red ? "R" : "B")}={d:0.0}");
                    Assert.GreaterOrEqual(d, TeamPalette.MinTrimDelta - 0.01f, $"{scheme}: {spec.name} trim on {(red ? "red" : "blue")} reads as the other team");
                }
            var mark = new Color(0.953f, 0.937f, 0.902f);
            foreach (var k in AllVision)
                Assert.Greater(TeamPalette.Vision.Contrast(TeamPalette.Vision.Simulate(mark, k), TeamPalette.Vision.Simulate(RobotLoadout.PlateInk, k)), 12f, "mark on its plate");
            // Text on the HUD team boxes reaches 3:1 (large bold text).
            foreach (var red in new[] { true, false })
                Assert.GreaterOrEqual(TeamPalette.Vision.Contrast(TeamPalette.OnFill(red), TeamPalette.Light(red)), 2.9f, "text on the " + (red ? "red" : "blue") + " box");
            Debug.Log(log);
        }
        finally { TeamPalette.Set(TeamPalette.Scheme.Standard); }
    }

    // In the arena: Trator's trim on the blue team is the corrected colour (not its raw orange), and
    // every robot carries the ink plate under its deck mark.
    [UnityTest]
    public IEnumerator TratorTrimAndDeckPlatesInTheArena([Values] TeamPalette.Scheme scheme)
    {
        GameConfig.blueRobots = new[] { "trator", "faisca", "ima" }; GameConfig.redRobots = new[] { "ima", "canhao", "trator" };
        yield return Load(GameConfig.Players.Two, GameConfig.Format.ThreeVsThree, arena: 1);
        TeamPalette.Set(scheme); yield return null;
        var trator = RobotCatalog.Get("trator");
        var blueTrator = mm.TeamRobots(Team.Blue).First();
        var accentMats = blueTrator.transform.Find("Loadout").GetComponentsInChildren<Renderer>(true)
            .SelectMany(r => r.sharedMaterials).Where(m => m && m.name.StartsWith("Robot team accent")).Distinct().ToArray();
        Assert.IsNotEmpty(accentMats, "Trator has trim");
        foreach (var m in accentMats)
        {
            var c = m.GetColor("_BaseColor");
            Near(TeamPalette.Trim(trator.accent, false), c, scheme + ": blue Trator trim");
            Assert.GreaterOrEqual(TeamPalette.Vision.MinDelta(c, TeamPalette.Red), TeamPalette.MinTrimDelta - 0.01f, scheme + ": blue Trator trim is not the red team");
        }
        foreach (var t in new[] { Team.Red, Team.Blue })
            foreach (var robot in mm.TeamRobots(t))
            {
                var plate = Part(robot, RobotLoadout.MarkPlateName);
                var mark = Part(robot, t == Team.Red ? RobotLoadout.RedMarkName : RobotLoadout.BlueMarkName);
                Assert.IsNotNull(plate, robot.name + ": plate"); Assert.IsNotNull(mark, robot.name + ": mark");
                // Chassis frame (both meshes sit in the same body frame): +Z is up.
                var pb = plate.GetComponent<MeshFilter>().sharedMesh.bounds; var mb = mark.GetComponent<MeshFilter>().sharedMesh.bounds;
                Assert.Less(pb.max.z, mb.min.z, robot.name + ": plate under the mark");
                Assert.IsTrue(pb.min.x < mb.min.x && pb.max.x > mb.max.x && pb.min.y < mb.min.y && pb.max.y > mb.max.y, robot.name + ": plate covers the mark");
                Near(RobotLoadout.PlateInk, plate.GetComponent<Renderer>().sharedMaterial.GetColor("_BaseColor"), robot.name + ": ink");
            }
    }

    // Review frames (J_SHOT_DIR only): both palettes, the red Ímã and blue Trator in all three
    // arenas (above, front, chase), a 1P HUD frame, the result screen and OPÇÕES.
    [UnityTest]
    public IEnumerator TeamColourShots([Values] TeamPalette.Scheme scheme)
    {
        var dir = ShotDir;
        if (dir == null) { Assert.Pass("no J_SHOT_DIR"); yield break; }
        string tag = scheme == TeamPalette.Scheme.ColourBlind ? "cb" : "std";
        var samples = new StringBuilder();
        for (int arena = 0; arena < 3; arena++)
        {
            GameConfig.blueRobots = new[] { "trator", "faisca", "omega" }; GameConfig.redRobots = new[] { "ima", "canhao", "omega" };
            yield return Load(GameConfig.Players.Two, GameConfig.Format.OneVsOne, arena);
            ArenaTheme.Apply(arena);
            TeamPalette.Set(scheme);
            mm.ApplyLoadouts(); yield return null;
            Find("UI Canvas").SetActive(false);
            var c = Rink.Center;
            foreach (var (name, x) in new[] { ("unidadeverm", -170f), ("Unidadeazul", 170f) })
            {
                var r = Find(name); var rb = r.GetComponent<Rigidbody>();
                var pos = new Vector3(c.x + x, rb.position.y, c.z);
                var rot = Quaternion.FromToRotation(-r.transform.up, Vector3.back) * r.transform.rotation;   // nose toward -z (camera side)
                rb.position = pos; rb.rotation = rot; r.transform.SetPositionAndRotation(pos, rot);
            }
            { var prb = Find("PUCK").GetComponent<Rigidbody>(); var pp = new Vector3(c.x, prb.position.y, c.z - 420f); prb.position = pp; prb.transform.position = pp; }
            foreach (var cam0 in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) cam0.gameObject.SetActive(false);
            var cam = new GameObject("Probe Cam").AddComponent<Camera>(); cam.depth = 100; cam.fieldOfView = 35; cam.farClipPlane = 20000;
            foreach (var (shot, p, look) in new[] {
                ("front", new Vector3(c.x, 230, c.z - 820), new Vector3(c.x, 40, c.z)),
                ("above", new Vector3(c.x, 620, c.z + 160), new Vector3(c.x, 0, c.z - 20)),
                ("chase", new Vector3(c.x, 260, c.z + 700), new Vector3(c.x, 40, c.z)) })
            {
                cam.transform.position = p; cam.transform.LookAt(look);
                yield return new WaitForSeconds(0.3f);
                string file = $"J_{tag}_arena{arena}_{shot}";
                GoalMomentShotsTest.Shot(file, dir);
                samples.Append(Samples(file, cam));
            }
            Object.Destroy(cam.gameObject);
        }
        // HUD in a 1P match, then the result screen (red wins, so its title is in the red team colour).
        yield return Load(GameConfig.Players.One, GameConfig.Format.OneVsOne, 0);
        TeamPalette.Set(scheme);
        GameConfig.goalsPerPeriod = 1;
        mm.StartMatch();
        yield return WaitState("Playing", 12);
        mm.ScoreGoal(Team.Blue); yield return new WaitForSeconds(0.4f);
        GoalMomentShotsTest.Shot($"J_{tag}_hud_goal", dir);
        foreach (var s in new[] { Team.Red, Team.Red }) { yield return WaitState("Playing", 14); mm.ScoreGoal(s); yield return null; }
        yield return WaitState("Result", 8);
        yield return new WaitForSecondsRealtime(GameUI.SubmitGuardTime);
        GoalMomentShotsTest.Shot($"J_{tag}_result", dir);
        // OPÇÕES with the two new rows.
        yield return Load(GameConfig.Players.One);
        TeamPalette.Set(scheme); Settings.TeamColours = scheme;
        ui.OpenOptions(Find("Title")); yield return null;
        GoalMomentShotsTest.Shot($"J_{tag}_opcoes", dir);
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"J_{tag}_samples.json"), "[\n" + samples.ToString().TrimEnd(',', '\n') + "\n]\n");
    }

    // Screen points (pixels in the 1600 x 900 shot, y down) of each robot's painted arm tops, and the
    // pixel rect of its deck mark.
    static string Samples(string file, Camera cam)
    {
        var sb = new StringBuilder();
        cam.aspect = 1600f / 900f;   // the shot's aspect (the batch-mode screen is not 16:9)
        foreach (var (name, team) in new[] { ("unidadeverm", "red"), ("Unidadeazul", "blue") })
        {
            var robot = Find(name);
            var body = robot.transform.Find("Loadout/Tilt/Body");
            Vector2 Px(Vector3 world) { var v = cam.WorldToViewportPoint(world); return new Vector2(v.x * 1600f, (1f - v.y) * 900f); }
            var pts = new List<Vector2>();
            foreach (var s in new[] { -1f, 1f })
                foreach (var y in new[] { -0.45f, -0.25f, 0f })
                    if (body) pts.Add(Px(body.TransformPoint(new Vector3(s * 0.715f, y, RobotParts.ArmTop(y) + 0.01f))));
            var mark = Part(robot, team == "red" ? RobotLoadout.RedMarkName : RobotLoadout.BlueMarkName);
            var mb = mark.GetComponent<Renderer>().bounds;
            float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f;
            for (int i = 0; i < 8; i++)
            {
                var p = Px(new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z));
                x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y);
            }
            sb.Append($"  {{\"file\": \"{file}.png\", \"team\": \"{team}\", \"robot\": \"{(team == "red" ? GameConfig.redRobots[0] : GameConfig.blueRobots[0])}\", ");
            sb.Append("\"paint\": [" + string.Join(", ", pts.Select(p => $"[{p.x:0},{p.y:0}]")) + "], ");
            sb.Append($"\"mark\": [{x0:0},{y0:0},{x1:0},{y1:0}]}},\n");
        }
        cam.ResetAspect();
        return sb.ToString();
    }

    // Sprint 6 review frames (S6_SHOT_DIR only), for tools/cvd_review.py:
    //  - C_<tag>_arena<N>_stands: each arena from the side with the crowd in view, plus screen points of
    //    every fan's chest per team, the ice lines and the board neon (C_<tag>_samples.json);
    //  - C_<tag>_robot_<id>: every robot on both teams (red left, blue right), front 3/4 and from above,
    //    so the trims can be signed off.
    [UnityTest]
    public IEnumerator Sprint6ReviewShots([Values] TeamPalette.Scheme scheme)
    {
        var dir = System.Environment.GetEnvironmentVariable("S6_SHOT_DIR");
        if (dir == null) { Assert.Pass("no S6_SHOT_DIR"); yield break; }
        string tag = scheme == TeamPalette.Scheme.ColourBlind ? "cb" : "std";
        var json = new StringBuilder("{\n");
        for (int arena = 0; arena < 3; arena++)
        {
            yield return Load(GameConfig.Players.Two, GameConfig.Format.OneVsOne, arena);
            ArenaTheme.Apply(arena);
            Find("JOGANDO").SetActive(true);
            TeamPalette.Set(scheme);
            yield return null; yield return null;
            Find("UI Canvas").SetActive(false);
            foreach (var cam0 in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) cam0.gameObject.SetActive(false);
            var crowd = Object.FindAnyObjectByType<CrowdSpawner>();
            var c = Rink.Center;
            var cam = new GameObject("Probe Cam").AddComponent<Camera>(); cam.depth = 100; cam.fieldOfView = 60; cam.farClipPlane = 20000;
            cam.transform.position = new Vector3(c.x, 520, c.z - 1250); cam.transform.LookAt(new Vector3(c.x, 120, c.z + 500));
            yield return new WaitForSeconds(0.3f);
            string file = $"C_{tag}_arena{arena}_stands";
            GoalMomentShotsTest.Shot(file, dir);
            cam.aspect = 1600f / 900f;
            string Pts(IEnumerable<Vector3> world) => "[" + string.Join(",", world.Select(w => cam.WorldToViewportPoint(w))
                .Where(v => v.z > 0 && v.x > 0.01f && v.x < 0.99f && v.y > 0.01f && v.y < 0.99f)
                .Select(v => $"[{v.x * 1600f:0},{(1f - v.y) * 900f:0}]")) + "]";
            IEnumerable<Vector3> Along(string name, bool alongZ)
            {
                var g = Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(o => o.name == name && o.scene.IsValid() && o.activeInHierarchy);
                if (!g) yield break;
                var b = g.GetComponent<Renderer>().bounds;
                for (int i = 1; i < 40; i++) yield return alongZ ? new Vector3(b.center.x, b.center.y, Mathf.Lerp(b.min.z, b.max.z, i / 40f)) : b.center;
            }
            json.Append($"  \"{file}.png\": {{\"red_fans\": {Pts(crowd.FanChests(0))}, \"blue_fans\": {Pts(crowd.FanChests(1))}, \"grey_fans\": {Pts(crowd.FanChests(2))}, ");
            json.Append($"\"red_line\": {Pts(Along("Center Line", true))}, \"blue_line\": {Pts(Along("Blue Line A", true).Concat(Along("Blue Line B", true)))}}},\n");
            cam.ResetAspect();
            Object.Destroy(cam.gameObject);
        }
        // Every robot on both teams.
        foreach (var spec in RobotCatalog.All)
        {
            string id = spec.id;
            GameConfig.blueRobots = new[] { id, "faisca", "omega" }; GameConfig.redRobots = new[] { id, "canhao", "omega" };
            yield return Load(GameConfig.Players.Two, GameConfig.Format.OneVsOne, 0);
            ArenaTheme.Apply(0);
            TeamPalette.Set(scheme);
            mm.ApplyLoadouts(); yield return null;
            Find("UI Canvas").SetActive(false);
            var c = Rink.Center;
            foreach (var (name, x) in new[] { ("unidadeverm", -190f), ("Unidadeazul", 190f) })
            {
                var r = Find(name); var rb = r.GetComponent<Rigidbody>();
                var pos = new Vector3(c.x + x, rb.position.y, c.z);
                var rot = Quaternion.AngleAxis(x < 0 ? 25f : -25f, Vector3.up) * Quaternion.FromToRotation(-r.transform.up, Vector3.back) * r.transform.rotation;
                rb.position = pos; rb.rotation = rot; r.transform.SetPositionAndRotation(pos, rot);
            }
            { var prb = Find("PUCK").GetComponent<Rigidbody>(); var pp = new Vector3(c.x, prb.position.y, c.z - 600f); prb.position = pp; prb.transform.position = pp; }
            foreach (var cam0 in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) cam0.gameObject.SetActive(false);
            var cam = new GameObject("Probe Cam").AddComponent<Camera>(); cam.depth = 100; cam.fieldOfView = 30; cam.farClipPlane = 20000;
            foreach (var (shot, p, look) in new[] {
                ("front", new Vector3(c.x, 260, c.z - 760), new Vector3(c.x, 30, c.z)),
                ("above", new Vector3(c.x, 760, c.z - 160), new Vector3(c.x, 0, c.z)) })
            {
                cam.transform.position = p; cam.transform.LookAt(look);
                yield return new WaitForSeconds(0.25f);
                GoalMomentShotsTest.Shot($"C_{tag}_robot_{id}_{shot}", dir);
            }
            Object.Destroy(cam.gameObject);
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"C_{tag}_samples.json"), json.ToString().TrimEnd(',', '\n') + "\n}\n");
    }

    // ---- J4 --------------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator FullscreenRowIsSavedAndAppliedAtLaunch()
    {
        yield return Load(GameConfig.Players.One);
        Assert.IsTrue(Settings.Fullscreen, "full screen by default");
        ui.OpenOptions(Find("Title")); yield return null;
        var row = FindIn("Options", GameUI.FullscreenRow);
        StringAssert.Contains("Ligada", string.Join("|", row.GetComponentsInChildren<Text>().Select(t => t.text)));
        int applied = Settings.ScreenApplied;
        row.GetComponentsInChildren<Button>()[0].onClick.Invoke();
        yield return null;
        Assert.IsFalse(Settings.Fullscreen);
        Assert.AreEqual(0, PlayerPrefs.GetInt("opt.fullscreen", 1), "saved at once");
        Assert.AreEqual(FullScreenMode.Windowed, Settings.ScreenMode);
        Assert.Greater(Settings.ScreenApplied, applied, "applied when changed");
        StringAssert.Contains("Desligada", string.Join("|", row.GetComponentsInChildren<Text>().Select(t => t.text)));

        // A new launch: read and applied before the first scene.
        Settings.Fullscreen = true; applied = Settings.ScreenApplied;
        Settings.Load();
        Assert.IsFalse(Settings.Fullscreen, "windowed survives the reload");
        Assert.Greater(Settings.ScreenApplied, applied, "applied at launch");
        row.GetComponentsInChildren<Button>()[1].onClick.Invoke();
        Assert.IsTrue(Settings.Fullscreen);
        Assert.AreEqual(FullScreenMode.FullScreenWindow, Settings.ScreenMode);
        Assert.AreEqual(1, PlayerPrefs.GetInt("opt.fullscreen", 0));
    }

    // ---- J5 --------------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator MatchSetupIsRememberedBetweenLaunches()
    {
        Settings.ClearSetup();
        yield return Load(GameConfig.Players.One);
        // Choose through the setup rows: 2 x 2, Fábrica, Difícil, 4 minutes, 2 goals, robots.
        ui.OpenSetup(GameConfig.Players.One); yield return null;
        void Press(string screen, string row, int button, int times = 1) { for (int i = 0; i < times; i++) FindIn(screen, row).GetComponentsInChildren<Button>()[button].onClick.Invoke(); }
        Press("Setup", "Formato", 1);                                   // 1 x 1 -> 2 x 2
        Press("Setup", "Arena", 0);                                     // Clássica -> Fábrica
        Press("Setup", "Dificuldade", 1, 2);                            // -> Difícil
        int minutes = GameConfig.minutesPerPeriod;
        Press("Setup", "Minutos por período", 0);                       // 5 -> 4
        Press("Setup", "Gols por período", 0, 3);                       // 5 -> 2
        Press("Setup", "Velocidade", 1);
        Assert.AreEqual(GameConfig.Format.TwoVsTwo, GameConfig.format);
        Assert.AreEqual(2, GameConfig.arena);
        Assert.AreEqual(GameConfig.Difficulty.Hard, GameConfig.difficulty);
        FindIn("Setup", "JOGAR Button").GetComponent<Button>().onClick.Invoke(); yield return null;   // robot select
        GameConfig.blueRobots[0] = "faisca"; GameConfig.blueRobots[1] = "canhao"; GameConfig.redRobots[0] = "faisca"; GameConfig.redRobots[1] = "omega";   // within the 2 x 2 weight budget
        Assert.IsFalse(Settings.HasSavedSetup, "nothing saved before the match starts");
        FindIn("Robots", "COMEÇAR Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.AreEqual("Countdown", State);
        Assert.IsTrue(Settings.HasSavedSetup, "saved when the match starts");
        var want = (GameConfig.format, GameConfig.arena, GameConfig.difficulty, GameConfig.minutesPerPeriod, GameConfig.goalsPerPeriod, GameConfig.speed, GameConfig.rotation, GameConfig.kind);
        Assert.AreEqual(minutes - 1, want.minutesPerPeriod); Assert.AreEqual(2, want.goalsPerPeriod);

        // A new launch: built-in setup, then the saved one loads.
        Settings.ResetSetup();
        Assert.AreEqual(GameConfig.Format.OneVsOne, GameConfig.format, "reset to the built-in setup");
        Assert.AreEqual("omega", GameConfig.blueRobots[0]);
        Settings.Load();
        Assert.AreEqual(want, (GameConfig.format, GameConfig.arena, GameConfig.difficulty, GameConfig.minutesPerPeriod, GameConfig.goalsPerPeriod, GameConfig.speed, GameConfig.rotation, GameConfig.kind));
        CollectionAssert.AreEqual(new[] { "faisca", "canhao" }, GameConfig.blueRobots.Take(2));
        CollectionAssert.AreEqual(new[] { "faisca", "omega" }, GameConfig.redRobots.Take(2));
        // And the menu opens on it: the scene builds the saved arena and format.
        SceneManager.LoadScene("MENU"); yield return null; yield return null;
        mm = MatchManager.Instance; ui = mm.GetComponent<GameUI>();
        Assert.AreEqual(2, ArenaDressing.Theme, "Fábrica built at launch");
        Assert.IsTrue(mm.TeamRobots(Team.Blue).Skip(1).First().activeSelf, "2 x 2 robots out");
        Assert.AreEqual("faisca", RobotCatalog.Get(GameConfig.blueRobots[0]).name);

        // Junk in the prefs keeps the built-in values.
        PlayerPrefs.SetString("setup.blue", "nope,omega,faisca"); PlayerPrefs.SetString("setup.arena", "x"); PlayerPrefs.SetString("setup.goals", "99");
        Settings.ResetSetup(); Settings.Load();
        Assert.AreEqual("omega", GameConfig.blueRobots[0], "unknown robot ignored");
        Assert.AreEqual(0, GameConfig.arena, "unreadable arena ignored");
        Assert.AreEqual(10, GameConfig.goalsPerPeriod, "clamped to the row's range");
        Settings.ClearSetup();
    }
}
