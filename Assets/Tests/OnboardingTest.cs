using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Team = MatchManager.Team;

// Sprint 4, track H: the countdown controls card and COMO JOGAR (H1), online errors, busy state
// and what COPIAR copies (H2), the result screen's period goals and TROCAR ROBÔS (H3), the quit
// question (H4), labels and copy (H5). With H_SHOT_DIR set, frames are saved as PNGs (H_*.png).
public class OnboardingTest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());
    static GameObject FindIn(string parent, string name) => Find(parent).GetComponentsInChildren<Transform>(true).First(t => t.name == name).gameObject;
    static void Click(string parent, string button) => FindIn(parent, button + " Button").GetComponent<Button>().onClick.Invoke();
    static string ShotDir => System.Environment.GetEnvironmentVariable("H_SHOT_DIR");
    static void Shot(string name) { if (ShotDir != null) GoalMomentShotsTest.Shot(name, ShotDir); }
    static string Selected => EventSystem.current.currentSelectedGameObject ? EventSystem.current.currentSelectedGameObject.name : "";
    static readonly Color Spark = new Color(1f, 0.882f, 0.302f);

    MatchManager mm; GameUI ui;
    NetSession Session => NetSession.Instance;
    string State => mm.state.ToString();
    string[] savedBlue, savedRed;

    IEnumerator Load(GameConfig.Players players, int goals = 5)
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0; GameConfig.stage = 0;
        GameConfig.players = players; GameConfig.goalsPerPeriod = goals; GameConfig.minutesPerPeriod = 5;
        savedBlue = (string[])GameConfig.Robots(true).Clone(); savedRed = (string[])GameConfig.Robots(false).Clone();
        GameUI.ResetTeaching();
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        ui = mm.GetComponent<GameUI>();
        Assert.IsNotNull(ui, "GameUI missing");
    }

    [TearDown]
    public void Restore()
    {
        if (savedBlue != null) { var b = GameConfig.Robots(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i]; }
        if (savedRed != null) { var r = GameConfig.Robots(false); for (int i = 0; i < 3; i++) r[i] = savedRed[i]; }
        NetSession.TestLocalIPs = null;
        if (Session != null) Session.Shutdown();
        NetSession.SetTestRole(NetSession.Role.Offline, false);
        GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.stage = 0;
        GameUI.ResetTeaching();
        Time.timeScale = 1f;
    }

    IEnumerator WaitState(string s, float max)
    {
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    static Rect OnScreen(RectTransform rt)
    {
        Canvas.ForceUpdateCanvases();
        var root = (RectTransform)rt.GetComponentInParent<Canvas>().rootCanvas.transform;
        var c = new Vector3[4]; rt.GetWorldCorners(c);
        Vector2 a = root.InverseTransformPoint(c[0]), b = root.InverseTransformPoint(c[2]);
        var r = root.rect;
        return Rect.MinMaxRect((a.x - r.xMin) / r.width, (a.y - r.yMin) / r.height, (b.x - r.xMin) / r.width, (b.y - r.yMin) / r.height);
    }

    // ---- H1: countdown controls card, COMO JOGAR --------------------------------------------

    [UnityTest]
    public IEnumerator CountdownCardShowsKeysAndTool1P()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.Robots(true)[0] = "faisca";
        mm.StartMatch();
        yield return null; yield return null;
        Assert.AreEqual("Countdown", State);
        Assert.IsTrue(ui.ControlsCardShown(0), "card during the countdown");
        StringAssert.Contains("Espaço: turbo", ui.ControlsCardText(0));
        StringAssert.Contains("Esc: pausar", ui.ControlsCardText(0));
        StringAssert.DoesNotContain("Tab", ui.ControlsCardText(0), "1 x 1: nothing to switch to");
        var card = OnScreen(ui.ControlsCardRect(0)); var count = OnScreen(ui.CountdownRect(0));
        Assert.Less(card.yMax, count.yMin, "the card sits under the countdown number");
        Assert.IsTrue(card.xMin >= 0f && card.xMax <= 1f, "on screen: " + card);
        Assert.IsFalse(ui.HudHintShown, "1P: \"Esc: pausar\" once, on the card, not also on the hint");
        while (mm.stateTime < 1.2f && State == "Countdown") yield return null;
        Shot("H_card_1p");

        yield return WaitState("Playing", 6);
        yield return null;
        Assert.IsFalse(ui.ControlsCardShown(0), "gone once play starts");
        Assert.IsTrue(ui.HudHintShown, "the hint is back once the card is gone");

        // A goal's countdown (whatever its length: Track G makes it 2 s) in the first match: card again.
        mm.ScoreGoal(Team.Red);
        yield return WaitState("Countdown", 8);
        yield return null;
        Assert.IsTrue(ui.ControlsCardShown(0), "every countdown of the first match, length " + mm.CountdownLength);

        // Pause has COMO JOGAR; it opens over the pause menu, and back returns to it.
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Paused", State);
        Assert.IsFalse(ui.ControlsCardShown(0), "hidden under the pause menu");
        Assert.IsTrue(FindIn("Pause", "COMO JOGAR Button").activeInHierarchy, "pause shows COMO JOGAR");
        Click("Pause", "COMO JOGAR"); yield return null;
        Assert.IsTrue(ui.HowToOpen, "COMO JOGAR panel");
        Assert.IsFalse(Find("Pause").activeInHierarchy);
        var body = FindIn("HowTo", "HowTo Body").GetComponent<Text>().text;
        StringAssert.Contains("W A S D", body); StringAssert.Contains("Shift direito", body);
        foreach (var r in RobotCatalog.All) StringAssert.Contains(r.displayName, body);
        Shot("H_howto");
        ui.BackFromSub(); yield return null;   // what Esc calls
        Assert.IsFalse(ui.HowToOpen);
        Assert.IsTrue(Find("Pause").activeInHierarchy, "back on the pause menu");
        Assert.AreEqual("Paused", State, "still paused");
        mm.TogglePause();
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator CountdownCardPerViewIn2P()
    {
        yield return Load(GameConfig.Players.Two);
        GameConfig.format = GameConfig.Format.TwoVsTwo;
        GameConfig.Robots(true)[0] = "faisca"; GameConfig.Robots(true)[1] = "omega";
        GameConfig.Robots(false)[0] = "canhao"; GameConfig.Robots(false)[1] = "omega";
        mm.ApplyFormat();
        mm.StartMatch();
        yield return null; yield return null;
        Assert.AreEqual(2, ui.ViewCount);
        Assert.IsTrue(ui.ControlsCardShown(0) && ui.ControlsCardShown(1), "one card per view");
        string red = ui.ControlsCardText(0), blue = ui.ControlsCardText(1);
        StringAssert.Contains("VERMELHO", red); StringAssert.Contains("setas", red); StringAssert.Contains("Enter: chutar", red); StringAssert.Contains("Shift direito: trocar", red);
        StringAssert.Contains("AZUL", blue); StringAssert.Contains("W A S D", blue); StringAssert.Contains("Espaço: turbo", blue); StringAssert.Contains("Tab: trocar", blue);
        for (int i = 0; i < 2; i++)
        {
            var c = OnScreen(ui.ControlsCardRect(i)); var v = ui.ViewRect(i);
            Assert.IsTrue(c.yMin >= v.yMin && c.yMax <= v.yMax && c.xMin >= v.xMin && c.xMax <= v.xMax, $"card {i} {c} inside its view {v}");
            var board = OnScreen(ui.ScoreboardRect);
            Assert.IsFalse(c.Overlaps(board), $"card {i} clear of the scoreboard");
            // The red (top) card sits above the split-line board: at least 60 canvas px between them.
            float gap = (i == 0 ? c.yMin - board.yMax : board.yMin - c.yMax) * ui.CanvasHeight;
            Debug.Log($"PROBE 2P card {i} to scoreboard: {gap:F0} px");
            Assert.GreaterOrEqual(gap, 60f, $"card {i}: 60 px clear of the scoreboard");
            // Under the countdown's band (0.3 - 0.6 of the view; the number pops up to 1.35x from its centre).
            Assert.Less(c.yMax, v.yMin + v.height * 0.3f, $"card {i} still under its countdown number");
        }
        while (mm.stateTime < 1.2f && State == "Countdown") yield return null;
        Shot("H_card_2p");
        mm.QuitToMenu();
        GameConfig.format = GameConfig.Format.OneVsOne; mm.ApplyFormat();
    }

    [UnityTest]
    public IEnumerator CardStopsOnceTheToolWasUsedAfterTheFirstMatch()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.Robots(true)[0] = "faisca";
        mm.StartMatch(); yield return null; yield return null;
        Assert.IsTrue(ui.ControlsCardShown(0), "first match");
        mm.QuitToMenu(); yield return null;

        mm.StartMatch(); yield return null; yield return null;
        Assert.IsTrue(ui.ControlsCardShown(0), "second match, the tool never used: still teaching");
        yield return WaitState("Playing", 6);
        Find("Unidadeazul").GetComponent<RobotTools>().Trigger();
        yield return null; yield return null;
        mm.ScoreGoal(Team.Red);
        yield return WaitState("Countdown", 8);
        yield return null;
        Assert.IsFalse(ui.ControlsCardShown(0), "turbo used once: the card is done");
        mm.QuitToMenu();
    }

    [UnityTest]
    public IEnumerator TitleHasCaptionsAndHowTo()
    {
        yield return Load(GameConfig.Players.One);
        var captions = Find("Title").GetComponentsInChildren<Text>().Where(t => t.gameObject.name == "Caption").Select(t => t.text.Trim()).ToArray();
        CollectionAssert.AreEqual(new[] { "contra o computador", "mesmo teclado, tela dividida", "com um código" }, captions, "U17");
        Click("Title", "COMO JOGAR"); yield return null;
        Assert.IsTrue(ui.HowToOpen); Assert.IsFalse(Find("Title").activeInHierarchy);
        ui.BackFromSub(); yield return null;
        Assert.IsTrue(Find("Title").activeInHierarchy, "back to the title");
        Assert.AreEqual("Menu", State);

        // U18: setup's button names what it opens; robot select's button starts.
        ui.OpenSetup(GameConfig.Players.One); yield return null;
        var setupLabels = Find("Setup").GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>().text).ToArray();
        CollectionAssert.DoesNotContain(setupLabels, "JOGAR");
        CollectionAssert.Contains(setupLabels, "ESCOLHER ROBÔS");
        Click("Setup", "JOGAR"); yield return null;   // object name kept for older tests
        Assert.IsTrue(Find("Robots").activeInHierarchy);
        Assert.AreEqual("COMEÇAR PARTIDA", FindIn("Robots", "COMEÇAR Button").GetComponentInChildren<Text>().text);
    }

    // ---- H2: online errors, busy state, IPs ---------------------------------------------------

    [UnityTest]
    public IEnumerator EmptyCodeSaysWhatToTypeWithoutCallingRelay()
    {
        yield return Load(GameConfig.Players.One);
        Click("Title", "ONLINE"); yield return null;
        Assert.AreEqual(GameUI.OnlineIdleText, NetSession.Status, "no IP before hosting (U20)");
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(FindIn("Online", "Online Status").GetComponent<Text>().text, @"\d+\.\d+\.\d+\.\d+"), "no IP shown");
        Assert.AreEqual("", ui.ShareLabel);

        Session.JoinAuto("   ");
        yield return null;
        StringAssert.Contains("Digite o código", NetSession.Status);
        Assert.IsTrue(NetSession.StatusIsError);
        Assert.IsFalse(NetSession.Busy, "Relay was not called");
        Assert.AreEqual(NetSession.Role.Offline, NetSession.role);
        Assert.AreEqual(Spark, ui.OnlineStatusColor, "errors in Centelha");
        Shot("H_online_error");

        Assert.IsFalse(Session.Join("999.1.1.1"));
        Assert.AreEqual(NetSession.BadIpText, NetSession.Status);
        Assert.IsTrue(NetSession.StatusIsError);
    }

    [Test]
    public void RelayErrorsBecomePortugueseWithANextStep()
    {
        var notFound = new Unity.Services.Relay.RelayServiceException(Unity.Services.Relay.RelayExceptionReason.JoinCodeNotFound, "Not Found: join code not found");
        Assert.AreEqual(NetSession.CodeNotFoundText, NetSession.ErrorText(notFound, hosting: false));
        var offline = new Unity.Services.Core.RequestFailedException(Unity.Services.Core.CommonErrorCodes.TransportError, "Request failed: transport");
        Assert.AreEqual(NetSession.NoInternetText, NetSession.ErrorText(offline, hosting: false));
        Assert.AreEqual(NetSession.NoInternetText, NetSession.ErrorText(new System.Exception("wrap", offline), hosting: true));
        var net = new Unity.Services.Relay.RelayServiceException(Unity.Services.Relay.RelayExceptionReason.NetworkError, "Network Error");
        Assert.AreEqual(NetSession.NoInternetText, NetSession.ErrorText(net, hosting: true));
        Assert.AreEqual(NetSession.HostFailedText, NetSession.ErrorText(new System.InvalidOperationException("Exception: boom"), hosting: true));
        Assert.AreEqual(NetSession.JoinFailedText, NetSession.ErrorText(new System.InvalidOperationException("Exception: boom"), hosting: false));

        var all = new[] { NetSession.EmptyCodeText, NetSession.CodeNotFoundText, NetSession.NoInternetText, NetSession.HostFailedText, NetSession.JoinFailedText,
            NetSession.BadIpText, NetSession.PortBusyText, NetSession.IpTimeoutText, NetSession.FullText, NetSession.HostLeftText, NetSession.CancelledText };
        foreach (var s in all)
        {
            foreach (var w in new[] { "Exception", "Not Found", "Request", "Error", "Failed" }) StringAssert.DoesNotContain(w, s);
            Assert.IsFalse(s.Contains("!"), "no exclamation marks in errors: " + s);
            Assert.IsTrue(s.EndsWith("."), "a full sentence: " + s);
        }
    }

    [UnityTest]
    public IEnumerator CopyGivesOneIpTheJoinFieldAccepts()
    {
        yield return Load(GameConfig.Players.One);
        NetSession.TestLocalIPs = () => new[] { "10.211.55.2", "192.168.0.5" };
        NetSession.SetTestRole(NetSession.Role.Host, false);
        string share = GameUI.ShareText();
        Assert.AreEqual("192.168.0.5", share, "one address, 192.168.* first");
        Assert.IsTrue(System.Net.IPAddress.TryParse(share, out _));
        Assert.AreEqual(share, NetSession.JoinFieldText(share));
        Assert.AreEqual("192.168.0.5", NetSession.JoinFieldText(" 192.168.0.5 / 10.211.55.2 "), "an old two-address paste keeps its first");
        Assert.AreEqual("K7Q2XA", NetSession.JoinFieldText("K7Q2XA"));
        NetSession.TestLocalIPs = () => new[] { "172.20.1.4", "10.0.0.7" };
        Assert.AreEqual("10.0.0.7", GameUI.ShareText(), "then 10.*");
        NetSession.SetTestRole(NetSession.Role.Offline, false);
        Assert.AreEqual("", GameUI.ShareText(), "nothing to share when not hosting");
    }

    [UnityTest]
    public IEnumerator ConnectingIsBusyAndCancelStopsIt()
    {
        yield return Load(GameConfig.Players.One);
        Click("Title", "ONLINE"); yield return null;
        Assert.IsTrue(ui.HostButtonsInteractable && ui.JoinInteractable, "idle");
        Assert.IsFalse(ui.CancelShown);

        Assert.IsTrue(Session.Join("127.0.0.1"), "client started (nobody hosts here)");
        yield return null;
        Assert.IsTrue(NetSession.Connecting);
        Assert.IsFalse(ui.JoinInteractable, "ENTRAR rests while connecting");
        Assert.IsFalse(ui.HostButtonsInteractable);
        Assert.IsTrue(ui.CancelShown, "CANCELAR while connecting");
        Assert.AreEqual("CANCELAR Button", Selected, "focus moves to a working button");
        StringAssert.StartsWith("Conectando a 127.0.0.1", FindIn("Online", "Online Status").GetComponent<Text>().text);
        Shot("H_online_connecting");

        Click("Online", "CANCELAR"); yield return null;
        Assert.AreEqual(NetSession.Role.Offline, NetSession.role, "really stopped");
        Assert.AreEqual(NetSession.CancelledText, NetSession.Status);
        Assert.IsFalse(NetSession.StatusIsError);
        Assert.IsTrue(ui.HostButtonsInteractable && ui.JoinInteractable, "free again");
        Assert.IsFalse(ui.CancelShown);

        // A client that never got through by IP: "nobody answered", not "the host left".
        Assert.IsTrue(Session.Join("127.0.0.1"));
        Session.OnDisconnected(0UL); yield return null;
        Assert.AreEqual(NetSession.IpTimeoutText, NetSession.Status);
        Assert.IsTrue(NetSession.StatusIsError);

        // Hosting on the network: the IP shows (one address), and CANCELAR stops hosting too.
        NetSession.TestLocalIPs = () => new[] { "10.211.55.2", "192.168.0.5" };
        Click("Online", "HOSPEDAR NA REDE (IP)"); yield return null;
        Assert.AreEqual(NetSession.Role.Host, NetSession.role);
        Assert.AreEqual("192.168.0.5", ui.ShareLabel);
        Assert.IsTrue(ui.CancelShown, "the host can stop waiting");
        Click("Online", "CANCELAR"); yield return null;
        Assert.AreEqual(NetSession.Role.Offline, NetSession.role);
    }

    // ---- H3: result per period and TROCAR ROBÔS ---------------------------------------------

    public enum ResultCase { Quick1P, Quick2P, TournamentWin, TournamentLoss, OnlineHost }

    [UnityTest]
    public IEnumerator ResultShowsPeriodsAndSwapsRobots([Values] ResultCase c)
    {
        var players = c == ResultCase.Quick2P || c == ResultCase.OnlineHost ? GameConfig.Players.Two : GameConfig.Players.One;
        yield return Load(players, goals: 1);
        bool tour = c == ResultCase.TournamentWin || c == ResultCase.TournamentLoss;
        if (tour) GameConfig.kind = GameConfig.Kind.Tournament;
        if (c == ResultCase.OnlineHost) Assert.IsTrue(Session.Host(), "host");
        GameConfig.Robots(true)[0] = "omega";
        mm.StartMatch();
        // Quick matches: 2 x 1 for blue. Tournament: 2 x 0 (win) or 0 x 2 (loss).
        var scorers = c == ResultCase.TournamentWin ? new[] { Team.Blue, Team.Blue }
                    : c == ResultCase.TournamentLoss ? new[] { Team.Red, Team.Red }
                    : new[] { Team.Blue, Team.Red, Team.Blue };
        foreach (var s in scorers) { yield return WaitState("Playing", 14); mm.ScoreGoal(s); yield return null; }
        yield return WaitState("Result", 8);
        yield return null;

        string expected = string.Join("  ·  ", scorers.Select((s, i) => (i + 1) + "º " + (s == Team.Blue ? "1 x 0" : "0 x 1")));
        Assert.AreEqual("Gols por período: " + expected, ui.ResultPeriodsText, "goals per period, blue first");
        StringAssert.Contains(" x ", ui.ResultSubText);
        if (players == GameConfig.Players.One) StringAssert.Contains("Você", ui.ResultSubText);
        var swap = FindIn("Result", "TROCAR ROBÔS Button");
        if (c == ResultCase.OnlineHost)
        {
            Assert.IsFalse(swap.activeInHierarchy, "online: robot changes go through the menu");
            Session.Shutdown(); mm.QuitToMenu();
            yield break;
        }
        Assert.IsTrue(swap.activeInHierarchy, "TROCAR ROBÔS");
        if (c == ResultCase.Quick1P) { yield return new WaitForSecondsRealtime(GameUI.SubmitGuardTime); Shot("H_result"); }

        int stageBefore = GameConfig.stage;
        ui.SwapRobots(); yield return null;
        Assert.AreEqual("Menu", State);
        Assert.IsTrue(Find("Robots").activeInHierarchy, "robot select");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        GameConfig.Robots(true)[0] = "trator"; ui.RefreshSetup();
        Click("Robots", "COMEÇAR"); yield return null;
        Assert.AreEqual("Countdown", State, "the rematch starts from robot select");
        Assert.AreEqual("trator", Find("Unidadeazul").GetComponent<RobotTools>().spec.id, "with the new pick");
        Assert.AreEqual(0, mm.periodsBlue + mm.periodsRed, "a fresh match");
        if (c == ResultCase.TournamentWin) Assert.AreEqual(stageBefore + 1, GameConfig.stage, "a win goes on to the next tournament match");
        if (c == ResultCase.TournamentLoss) Assert.AreEqual(stageBefore, GameConfig.stage, "a loss retries the same match");
        mm.QuitToMenu();
    }

    // ---- H4: the quit question ----------------------------------------------------------------

    [UnityTest]
    public IEnumerator PauseQuitAsksOnceAndStartsOnNo()
    {
        yield return Load(GameConfig.Players.One);
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Assert.AreEqual("Paused", State);
        Click("Pause", "SAIR PARA O MENU"); yield return null;
        Assert.AreEqual("Paused", State, "one press doesn't quit");
        Assert.IsTrue(ui.ConfirmOpen);
        Assert.AreEqual(GameUI.ConfirmTitleText, FindIn("Confirm", "Confirm Title").GetComponent<Text>().text);
        Assert.AreEqual("NÃO Button", Selected, "focus starts on NÃO");
        Assert.IsFalse(Find("Pause").activeInHierarchy);
        Shot("H_quit_confirm");

        ui.BackFromSub(); yield return null;   // Esc = NÃO
        Assert.IsFalse(ui.ConfirmOpen);
        Assert.IsTrue(Find("Pause").activeInHierarchy, "back on the pause menu");
        Assert.AreEqual("SAIR PARA O MENU Button", Selected, "focus back on the button that asked");
        Assert.AreEqual("Paused", State);

        Click("Pause", "SAIR PARA O MENU"); yield return null;
        Click("Confirm", "SIM"); yield return null;
        Assert.AreEqual("Menu", State, "SIM quits");
        Assert.IsTrue(Find("Title").activeInHierarchy);
        Assert.IsFalse(ui.ConfirmOpen);
        Assert.AreEqual(1f, Time.timeScale);
    }

    [UnityTest]
    public IEnumerator TournamentQuitSaysTheRunResets()
    {
        yield return Load(GameConfig.Players.One);
        GameConfig.kind = GameConfig.Kind.Tournament;
        mm.StartMatch();
        yield return WaitState("Playing", 6);
        mm.TogglePause(); yield return null;
        Click("Pause", "SAIR PARA O MENU"); yield return null;
        StringAssert.Contains("torneio", FindIn("Confirm", "Confirm Note").GetComponent<Text>().text);
        ui.BackFromSub(); yield return null;
        mm.TogglePause();
        mm.QuitToMenu();
    }

    // ---- H5: copy ------------------------------------------------------------------------------

    [Test]
    public void CopyFollowsTheBrandRules()
    {
        foreach (var file in new[] { "scripts/UI/GameUI.cs", "scripts/Net/NetSession.cs" })
        {
            var src = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, file));
            StringAssert.DoesNotContain("#ff6b6b", src.ToLowerInvariant(), file + ": no red team colour as 'danger'");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(src, "\"([^\"\\\\]|\\\\.)*\""))
            {
                var s = m.Value;
                Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(s, @"\d\s*–\s*\d"), file + ": scores use x, not a dash: " + s);
                Assert.LessOrEqual(s.Count(ch => ch == '!'), 1, file + ": one ! at most: " + s);
            }
        }
    }
}
