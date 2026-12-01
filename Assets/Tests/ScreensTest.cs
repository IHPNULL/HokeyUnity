using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Team = MatchManager.Team;

// Sprint 3, track E: 2P banners and chips inside their own view (E1, E2), the OPÇÕES screen and
// saved settings (E3), the online menu overlay note and no robot switch under it (E4).
// With E_SHOT_DIR set, the 2P goal, OPÇÕES and overlay frames are saved as PNGs (E_*.png).
public class ScreensTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static GameObject FindIn(string parent, string name) => Find(parent).GetComponentsInChildren<Transform>(true).First(t => t.name == name).gameObject;
    static string ShotDir => System.Environment.GetEnvironmentVariable("E_SHOT_DIR");
    static void Shot(string name) { if (ShotDir != null) GoalMomentShotsTest.Shot(name, ShotDir); }
    static Vector3 W(float x, float z, float y = 0f) => Rink.W(x, z, y);

    MatchManager mm; GameUI ui;
    string State => mm.state.ToString();
    string[] savedBlue, savedRed;

    // The player's real saved options are put back after each test.
    float? pVolume, pMusic, pEffects; int? pShake;
    float sVolume, sMusic, sEffects; bool sShake;

    [SetUp]
    public void Keep()
    {
        pVolume = PlayerPrefs.HasKey("opt.volume") ? PlayerPrefs.GetFloat("opt.volume") : (float?)null;
        pMusic = PlayerPrefs.HasKey("opt.music") ? PlayerPrefs.GetFloat("opt.music") : (float?)null;
        pEffects = PlayerPrefs.HasKey("opt.effects") ? PlayerPrefs.GetFloat("opt.effects") : (float?)null;
        pShake = PlayerPrefs.HasKey("opt.shake") ? PlayerPrefs.GetInt("opt.shake") : (int?)null;
        sVolume = GameConfig.volume; sMusic = Settings.Music; sEffects = Settings.Effects; sShake = Settings.Shake;
    }

    [TearDown]
    public void Restore()
    {
        if (savedBlue != null) { var b = GameConfig.Robots(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i]; }
        if (savedRed != null) { var r = GameConfig.Robots(false); for (int i = 0; i < 3; i++) r[i] = savedRed[i]; }
        if (NetSession.Instance != null) NetSession.Instance.Shutdown();
        Settings.Clear();
        if (pVolume is float v) PlayerPrefs.SetFloat("opt.volume", v);
        if (pMusic is float m) PlayerPrefs.SetFloat("opt.music", m);
        if (pEffects is float e) PlayerPrefs.SetFloat("opt.effects", e);
        if (pShake is int s) PlayerPrefs.SetInt("opt.shake", s);
        PlayerPrefs.Save();
        GameConfig.volume = sVolume; Settings.Music = sMusic; Settings.Effects = sEffects; Settings.Shake = sShake;
        Settings.Apply();
        Time.timeScale = 1f;
    }

    IEnumerator Load(GameConfig.Players players)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        GameConfig.players = players; GameConfig.goalsPerPeriod = 5; GameConfig.minutesPerPeriod = 5;
        savedBlue = (string[])GameConfig.Robots(true).Clone(); savedRed = (string[])GameConfig.Robots(false).Clone();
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

    // A UI rect as a fraction of the screen (the same space as Camera.rect).
    static Rect OnScreen(RectTransform rt)
    {
        Canvas.ForceUpdateCanvases();
        var root = (RectTransform)rt.GetComponentInParent<Canvas>().rootCanvas.transform;
        var c = new Vector3[4]; rt.GetWorldCorners(c);
        Vector2 a = root.InverseTransformPoint(c[0]), b = root.InverseTransformPoint(c[2]);
        var r = root.rect;
        return Rect.MinMaxRect((a.x - r.xMin) / r.width, (a.y - r.yMin) / r.height, (b.x - r.xMin) / r.width, (b.y - r.yMin) / r.height);
    }

    static Rect CamRect(MatchManager mm, Team t) => mm.TeamRobots(t)[Mathf.Max(0, mm.HumanIndex(t))].GetComponentInChildren<Camera>(true).rect;

    const float Eps = 0.002f;
    static void AssertInside(Rect inner, Rect outer, string what)
    {
        Assert.IsTrue(inner.xMin >= outer.xMin - Eps && inner.xMax <= outer.xMax + Eps && inner.yMin >= outer.yMin - Eps && inner.yMax <= outer.yMax + Eps,
            $"{what} {inner} inside its view {outer}");
    }
    // Clear of the split line by at least 2 % of the screen height.
    static void AssertOffLine(Rect r, float split, string what)
    {
        Assert.IsTrue(r.yMin > split + 0.02f || r.yMax < split - 0.02f, $"{what} {r} off the split line y={split}");
    }

    // ---- E1 --------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator TwoPlayerGoalBannerInEachView()
    {
        yield return Load(GameConfig.Players.Two);
        mm.StartMatch();
        Assert.AreEqual(2, ui.ViewCount, "two views in 2P");
        Rect red = CamRect(mm, Team.Red), blue = CamRect(mm, Team.Blue);
        Assert.AreEqual(red, ui.ViewRect(0), "view 0 is red's camera");
        Assert.AreEqual(blue, ui.ViewRect(1), "view 1 is blue's camera");
        float split = blue.yMax;
        Assert.AreEqual(split, red.yMin, 1e-4f, "views meet at the split line");

        // The countdown: one per view, inside it.
        yield return null;
        for (int i = 0; i < 2; i++)
        {
            var cr = OnScreen(ui.CountdownRect(i));
            var v = ui.ViewRect(i);   // the countdown's text box spans the view's width and pulses in scale: check its height
            Assert.IsTrue(cr.yMin >= v.yMin - Eps && cr.yMax <= v.yMax + Eps, $"countdown {i} {cr} inside its view {v}");
            AssertOffLine(cr, split, "countdown " + i);
        }

        yield return WaitState("Playing", 6);
        yield return new WaitForSeconds(0.3f);
        // Red parked by the side boards; a blue shot from the slot into the red net.
        var rrb = mm.TeamRobots(Team.Red)[0].GetComponent<Rigidbody>();
        rrb.position = W(900, 860, rrb.position.y); rrb.linearVelocity = Vector3.zero;
        RobotMotor.Frozen = true;
        var prb = mm.Puck.GetComponent<Rigidbody>();
        prb.position = W(1250, 400, prb.position.y); prb.linearVelocity = Vector3.zero;
        yield return new WaitForFixedUpdate();
        prb.linearVelocity = new Vector3(1600, 0, 0);
        float t = 0; while (mm.GoalsBlue == 0 && t < 4f) { t += Time.deltaTime; yield return null; }
        Assert.AreEqual(1, mm.GoalsBlue, "blue scored");
        while (mm.state == MatchManager.State.GoalPause && mm.stateTime < 0.7f) yield return null;

        var board = OnScreen(ui.ScoreboardRect);
        for (int i = 0; i < 2; i++)
        {
            Assert.AreEqual("GOL DO AZUL!", ui.BannerTextIn(i), "goal banner in view " + i);
            var v = ui.ViewRect(i);
            var p = OnScreen(ui.BannerPlate(i));
            AssertInside(p, v, "banner " + i);
            AssertOffLine(p, split, "banner " + i);
            Assert.GreaterOrEqual((p.center.y - v.y) / v.height, 0.6f, "banner " + i + " in the upper part of its view, above the net in the middle");
            Assert.IsFalse(p.Overlaps(board), "banner " + i + " clear of the scoreboard");
        }
        // The blue (lower) view's banner leaves room under the board on the split line.
        float gapPx = (board.yMin - OnScreen(ui.BannerPlate(1)).yMax) * 1080f;
        Debug.Log($"PROBE 2P banner gap under the board: {gapPx:F0} px at 1080p");
        Assert.GreaterOrEqual(gapPx, 30f, "blue banner a little clear of the scoreboard");
        Shot("E_2p_goal_0.7s");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator OnePlayerKeepsOneFullScreenBanner()
    {
        yield return Load(GameConfig.Players.One);
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        Assert.AreEqual(1, ui.ViewCount);
        mm.RaiseBanner("GOL DO AZUL!", MatchManager.BlueColor);
        yield return null;
        Assert.AreEqual("GOL DO AZUL!", ui.BannerTextIn(0));
        Assert.IsFalse(Find("Banner Plate 2").activeInHierarchy, "no second banner in 1P");
        mm.QuitToMenu();
    }

    // ---- E2 --------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator TwoPlayerChipsStayOffTheSplitLine()
    {
        yield return Load(GameConfig.Players.Two);
        GameConfig.Robots(true)[0] = "faisca"; GameConfig.Robots(false)[0] = "canhao";
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        yield return null; yield return null;
        float split = CamRect(mm, Team.Blue).yMax;
        foreach (var t in new[] { Team.Red, Team.Blue })
        {
            Assert.IsTrue(Find(t == Team.Red ? "Tool Chip Red" : "Tool Chip Blue").activeInHierarchy, t + " chip shown in 2P");
            var r = OnScreen(ui.ChipRect(t));
            AssertInside(r, CamRect(mm, t), t + " chip");
            AssertOffLine(r, split, t + " chip");
        }
        Assert.IsFalse(OnScreen(ui.ChipRect(Team.Red)).Overlaps(OnScreen(ui.ScoreboardRect)), "red chip clear of the scoreboard");
        mm.QuitToMenu();
    }

    // ---- E3 --------------------------------------------------------------------------------

    [Test]
    public void SettingsSurviveAReload()
    {
        Settings.Clear();
        Settings.Load();
        Assert.AreEqual(Settings.DefaultVolume, GameConfig.volume, 1e-4f, "defaults with nothing saved");
        Assert.IsTrue(RobotCameraRig.ShakeOn);

        GameConfig.volume = 0.3f; Settings.Music = 0.4f; Settings.Effects = 0.6f; Settings.Shake = false;
        Settings.Save();
        GameConfig.volume = 1f; Settings.Music = 1f; Settings.Effects = 1f; RobotCameraRig.ShakeOn = true;   // as at a new launch
        Settings.Load();
        Assert.AreEqual(0.3f, GameConfig.volume, 1e-4f);
        Assert.AreEqual(0.4f, Settings.Music, 1e-4f);
        Assert.AreEqual(0.6f, Settings.Effects, 1e-4f);
        Assert.IsFalse(RobotCameraRig.ShakeOn, "shake off survives the reload");
        Assert.AreEqual(0.3f, AudioListener.volume, 1e-4f, "master volume applied");
    }

    [UnityTest]
    public IEnumerator OptionsScreenSavesAtOnceAndAppliesMusic()
    {
        yield return Load(GameConfig.Players.One);
        Settings.Music = 1f; Settings.Save();
        var music = SceneRefs.Current.music;
        float full = music ? music.volume : 0f;

        FindIn("Title", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke();
        yield return null;
        Assert.IsTrue(ui.OptionsOpen, "OPÇÕES from the title");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        StringAssert.Contains("Ligado", string.Join("|", Find("Options").GetComponentsInChildren<Text>().Select(x => x.text)));

        // Tremor da tela: one press turns it off, saved now.
        FindIn("Options", "Tremor da tela").GetComponentsInChildren<Button>()[0].onClick.Invoke();
        yield return null;
        Assert.IsFalse(RobotCameraRig.ShakeOn, "shake off");
        Assert.AreEqual(0, PlayerPrefs.GetInt("opt.shake", 1), "saved at once");
        StringAssert.Contains("Desligado", string.Join("|", Find("Options").GetComponentsInChildren<Text>().Select(x => x.text)));

        // Música: five steps down, 100 % -> 50 %, and the music source follows.
        var down = FindIn("Options", "Música").GetComponentsInChildren<Button>()[0];
        for (int i = 0; i < 5; i++) down.onClick.Invoke();
        yield return null;
        Assert.AreEqual(0.5f, Settings.Music, 1e-4f);
        Assert.AreEqual(0.5f, PlayerPrefs.GetFloat("opt.music", 1f), 1e-4f);
        if (music) Assert.AreEqual(full * 0.5f, music.volume, 1e-3f, "music volume scaled");
        // Efeitos: one step down.
        FindIn("Options", "Efeitos").GetComponentsInChildren<Button>()[0].onClick.Invoke();
        Assert.AreEqual(0.9f, Settings.Effects, 1e-4f);

        // The setup screen's Volume row is the same saved master volume.
        GameConfig.volume = 0.5f; Settings.Save();
        ui.BackFromOptions();
        ui.OpenSetup(GameConfig.Players.One); yield return null;
        FindIn("Setup", "Volume").GetComponentsInChildren<Button>()[1].onClick.Invoke();
        Assert.AreEqual(0.6f, GameConfig.volume, 1e-4f);
        Assert.AreEqual(0.6f, PlayerPrefs.GetFloat("opt.volume", 0f), 1e-4f, "setup Volume saved too");

        // A new launch reads them back.
        SceneManager.LoadScene("MENU"); yield return null; yield return null;
        RobotCameraRig.ShakeOn = true; Settings.Music = 1f;
        Settings.Load();
        Assert.IsFalse(RobotCameraRig.ShakeOn);
        Assert.AreEqual(0.5f, Settings.Music, 1e-4f);
    }

    [UnityTest]
    public IEnumerator OptionsBackFromTitleAndFromPause()
    {
        yield return Load(GameConfig.Players.One);
        // Title -> OPÇÕES -> back (Esc calls BackFromOptions, like VOLTAR).
        ui.OpenOptions(Find("Title")); yield return null;
        Assert.IsTrue(ui.OptionsOpen);
        Shot("E_opcoes");
        ui.BackFromOptions(); yield return null;
        Assert.IsFalse(ui.OptionsOpen);
        Assert.IsTrue(Find("Title").activeInHierarchy, "back on the title");

        // Pause -> OPÇÕES: the match stays paused, Esc is "back", not "unpause".
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Paused", State);
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke();
        yield return null;
        Assert.IsTrue(ui.OptionsOpen, "OPÇÕES from pause");
        Assert.IsFalse(Find("Pause").activeInHierarchy, "pause panel hidden under it");
        Assert.IsTrue(MatchManager.PauseKeyTaken(), "Esc goes to OPÇÕES, not to the pause toggle");
        ui.BackFromOptions();
        Assert.IsTrue(MatchManager.PauseKeyTaken(), "and on the frame it closes too");
        Assert.AreEqual("Paused", State, "still paused");
        Assert.IsTrue(Find("Pause").activeInHierarchy, "back on the pause menu");
        yield return null;
        Assert.IsFalse(MatchManager.PauseKeyTaken(), "Esc pauses / unpauses again after");

        // VOLTAR does the same.
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        FindIn("Options", "VOLTAR Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.IsFalse(ui.OptionsOpen);
        Assert.IsTrue(Find("Pause").activeInHierarchy);
        Assert.AreEqual("Paused", State);
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Playing", State);
        mm.QuitToMenu();
    }

    // ---- E4 --------------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator OnlineOverlaySaysTheMatchGoesOnAndBlocksSwitching()
    {
        yield return Load(GameConfig.Players.One);
        Assert.IsTrue(NetSession.Instance.Host(), "host");
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        Assert.IsTrue(mm.SwitchKeysLive, "Tab / Shift switch in play");
        Assert.IsFalse(Find("Overlay Note").activeInHierarchy);

        mm.TogglePause(); yield return null;   // Esc online: the overlay
        Assert.IsTrue(mm.OverlayOpen);
        var note = Find("Overlay Note");
        Assert.IsTrue(note.activeInHierarchy, "overlay note shown");
        Assert.AreEqual("A partida continua. Seu robô fica parado.", note.GetComponent<Text>().text);
        Assert.AreEqual(GameUI.OverlayNoteText, note.GetComponent<Text>().text);
        Assert.IsFalse(mm.SwitchKeysLive, "no robot switch under the overlay");
        Assert.IsTrue(KeyboardRobotInput.MenuHasKeys, "and no driving");
        Shot("E_online_overlay");

        // OPÇÕES from the overlay and back: still the overlay, the match still going.
        float g = 0; while (g < GameUI.SubmitGuardTime + 0.1f) { g += Time.unscaledDeltaTime; yield return null; }
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.IsTrue(ui.OptionsOpen);
        Assert.AreEqual("Playing", State);
        ui.BackFromOptions(); yield return null;
        Assert.IsTrue(Find("Pause").activeInHierarchy);
        Assert.IsTrue(mm.OverlayOpen);

        mm.TogglePause(); yield return null;
        Assert.IsFalse(mm.OverlayOpen);
        Assert.IsTrue(mm.SwitchKeysLive, "switching back once the overlay closes");

        // Offline pause has no overlay note.
        NetSession.Instance.Shutdown(); mm.QuitToMenu();
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Paused", State);
        Assert.IsFalse(Find("Overlay Note").activeInHierarchy, "offline pause: no note");
        Assert.IsFalse(mm.SwitchKeysLive);
        mm.TogglePause(); yield return null;
        mm.QuitToMenu();
    }

    // Fix A: the online MENU overlay (and the offline pause) hide the banners and the countdown,
    // which showed through the panel (a VALENDO! plate behind MENU); they come back on close.
    [UnityTest]
    public IEnumerator MenusHideBannersAndCountdownBehindThem()
    {
        yield return Load(GameConfig.Players.One);
        Assert.IsTrue(NetSession.Instance.Host(), "host");
        mm.StartMatch();
        yield return WaitState("Countdown", 2);
        yield return null; yield return null;
        Assert.IsTrue(ui.BannersOrCountdownVisible, "countdown number shown");
        mm.TogglePause(); yield return null; yield return null;
        Assert.IsTrue(mm.OverlayOpen, "overlay in the countdown");
        Assert.IsFalse(ui.BannersOrCountdownVisible, "no countdown behind the overlay");
        mm.TogglePause(); yield return null; yield return null;
        Assert.IsFalse(mm.OverlayOpen);
        if (State == "Countdown") Assert.IsTrue(ui.BannersOrCountdownVisible, "countdown back");

        yield return WaitState("Playing", 6);
        yield return null;
        Assert.AreEqual("VALENDO!", ui.BannerText);
        Assert.IsTrue(ui.BannersOrCountdownVisible, "VALENDO! shown");
        mm.TogglePause(); yield return null; yield return null;
        Assert.IsTrue(mm.OverlayOpen);
        Assert.IsFalse(ui.BannersOrCountdownVisible, "no VALENDO! plate behind MENU");
        Shot("A_online_overlay");
        // OPÇÕES over the overlay: still hidden.
        float g = 0; while (g < GameUI.SubmitGuardTime + 0.1f) { g += Time.unscaledDeltaTime; yield return null; }
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke(); yield return null; yield return null;
        Assert.IsTrue(ui.OptionsOpen);
        Assert.IsFalse(ui.BannersOrCountdownVisible, "nothing behind OPÇÕES either");
        ui.BackFromOptions(); yield return null;
        mm.TogglePause(); yield return null; yield return null;
        Assert.IsFalse(mm.OverlayOpen);
        NetSession.Instance.Shutdown(); mm.QuitToMenu();

        // Offline pause right after VALENDO!: hidden, and back on unpause while it still has time.
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        yield return null;
        Assert.IsTrue(ui.BannersOrCountdownVisible);
        mm.TogglePause(); yield return null; yield return null;
        Assert.AreEqual("Paused", State);
        Assert.IsFalse(ui.BannersOrCountdownVisible, "no banner behind PAUSADO");
        mm.TogglePause(); yield return null; yield return null;
        Assert.AreEqual("Playing", State);
        Assert.IsTrue(ui.BannersOrCountdownVisible, "VALENDO! back after unpause");
        Assert.AreEqual("VALENDO!", ui.BannerText);
        mm.QuitToMenu();
    }

    // UX round: in 2P the shrunk scoreboard's text stays readable (>= 14 px at 1080p, target 18)
    // and the board still takes 5 % or less of each view.
    [UnityTest]
    public IEnumerator TwoPlayerScoreboardTextIsReadable()
    {
        yield return Load(GameConfig.Players.Two);
        mm.StartMatch();
        yield return null; yield return null;
        Assert.AreEqual(2, ui.ViewCount);
        var canvas = ui.ScoreboardRect.GetComponentInParent<Canvas>().rootCanvas.transform;
        foreach (var t in ui.ScoreboardRect.GetComponentsInChildren<Text>(true))
        {
            float px = t.fontSize * t.transform.lossyScale.y / canvas.lossyScale.y;   // reference space = 1080p pixels
            Debug.Log($"PROBE 2P board text '{t.text}': {px:F1} px");
            Assert.GreaterOrEqual(px, 14f, $"'{t.text}' readable at 1080p");
        }
        foreach (var n in new[] { "VERMELHO", "AZUL" })
        {
            var tag = ui.ScoreboardRect.GetComponentsInChildren<Text>(true).First(x => x.text == n);
            Assert.GreaterOrEqual(tag.fontSize * tag.transform.lossyScale.y / canvas.lossyScale.y, 18f, n + " tag at the brand minimum");
        }
        var board = OnScreen(ui.ScoreboardRect);
        for (int i = 0; i < 2; i++)
        {
            var v = ui.ViewRect(i);
            float w = Mathf.Max(0, Mathf.Min(board.xMax, v.xMax) - Mathf.Max(board.xMin, v.xMin)), h = Mathf.Max(0, Mathf.Min(board.yMax, v.yMax) - Mathf.Max(board.yMin, v.yMin));
            float share = w * h / (v.width * v.height);
            Debug.Log($"PROBE 2P board covers {share:P1} of view {i}");
            Assert.LessOrEqual(share, 0.05f, "board small in view " + i);
        }
        mm.QuitToMenu();
    }

    // UX round: each 2P view carries its team tag, inside its own view, off the split line; none in 1P.
    [UnityTest]
    public IEnumerator TwoPlayerViewsCarryTheirTeamTag()
    {
        yield return Load(GameConfig.Players.Two);
        mm.StartMatch();
        yield return null; yield return null;
        float split = CamRect(mm, Team.Blue).yMax;
        foreach (var t in new[] { Team.Red, Team.Blue })
        {
            var tag = ui.ViewTag(t);
            Assert.IsTrue(tag.gameObject.activeInHierarchy, t + " tag shown");
            Assert.AreEqual(t == Team.Red ? "VERMELHO" : "AZUL", tag.GetComponentInChildren<Text>().text);
            var r = OnScreen(tag);
            AssertInside(r, CamRect(mm, t), t + " tag");
            AssertOffLine(r, split, t + " tag");
            Assert.IsFalse(r.Overlaps(OnScreen(ui.ScoreboardRect)), t + " tag clear of the scoreboard");
        }
        mm.QuitToMenu();
        GameConfig.players = GameConfig.Players.One;
        mm.StartMatch();
        yield return null; yield return null;
        Assert.IsFalse(ui.ViewTag(Team.Red).gameObject.activeInHierarchy || ui.ViewTag(Team.Blue).gameObject.activeInHierarchy, "no view tags in 1P");
        mm.QuitToMenu();
    }

    // UX round: OPÇÕES opened from the online overlay keeps the "match goes on" note; offline it's absent.
    [UnityTest]
    public IEnumerator OptionsFromTheOnlineOverlayKeepTheNote()
    {
        yield return Load(GameConfig.Players.One);
        Assert.IsTrue(NetSession.Instance.Host(), "host");
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Assert.IsTrue(mm.OverlayOpen);
        float g = 0; while (g < GameUI.SubmitGuardTime + 0.1f) { g += Time.unscaledDeltaTime; yield return null; }
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.IsTrue(ui.OptionsOpen);
        bool NoteShown() => Find("Options").GetComponentsInChildren<Text>(false).Any(x => x.text == GameUI.OverlayNoteText && x.isActiveAndEnabled);
        Assert.IsTrue(NoteShown(), "overlay note on OPÇÕES online");
        Shot("A_online_opcoes");
        ui.BackFromOptions(); yield return null;
        mm.TogglePause(); yield return null;
        NetSession.Instance.Shutdown(); mm.QuitToMenu();

        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Paused", State);
        FindIn("Pause", "OPÇÕES Button").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.IsTrue(ui.OptionsOpen);
        Assert.IsFalse(NoteShown(), "offline: no overlay note on OPÇÕES");
        ui.BackFromOptions(); yield return null;
        mm.TogglePause(); yield return null;
        mm.QuitToMenu();
    }
}
