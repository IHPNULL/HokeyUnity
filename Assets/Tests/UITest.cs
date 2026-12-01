using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

// Menus and HUD (sprint 1, track A): keyboard navigation and focus, robot select tool lines,
// HUD tool chip and team order, the title, and the online leave / drop paths.
public class UITest
{
    static GameObject Find(string name) => Resources.FindObjectsOfTypeAll<GameObject>().First(g => g.name == name && g.scene.IsValid());

    MatchManager mm; GameUI ui;
    static NetSession Session => NetSession.Instance;
    static string Role => NetSession.role.ToString();
    static string Status => NetSession.Status;
    string State => mm.state.ToString();
    static string[] Picks(bool blue) => GameConfig.Robots(blue);
    string[] savedBlue;

    IEnumerator Load()
    {
        Time.timeScale = 1f;
        GameConfig.format = GameConfig.Format.OneVsOne; GameConfig.kind = GameConfig.Kind.QuickMatch; GameConfig.arena = 0;
        savedBlue = (string[])Picks(true).Clone();
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = MatchManager.Instance;
        ui = mm.GetComponent<GameUI>();
        Assert.IsNotNull(ui, "GameUI missing");
    }

    [TearDown]
    public void Restore()
    {
        if (savedBlue != null) { var b = Picks(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i]; }
        if (Session != null) Session.Shutdown();
        Time.timeScale = 1f;
    }

    IEnumerator WaitState(string s, float max)
    {
        float t = 0, real = 0;
        while (State != s && t < max && real < max * 6f) { t += Time.deltaTime; real += Time.unscaledDeltaTime; yield return null; }
        Assert.AreEqual(s, State, "waiting for " + s);
    }

    static void Click(string button) => Find(button + " Button").GetComponent<Button>().onClick.Invoke();
    static string[] Texts(string root) => Find(root).GetComponentsInChildren<Text>(false).Select(t => t.text).ToArray();
    static string Plain(string rich) => System.Text.RegularExpressions.Regex.Replace(rich, "<[^>]+>", "");

    // ---- A1: menus work with arrows + WASD, focus is visible --------------------------------

    [Test]
    public void MenuAxesExist()
    {
        Assert.DoesNotThrow(() => { Input.GetAxisRaw("UI Horizontal"); Input.GetAxisRaw("UI Vertical"); Input.GetButtonDown("Submit"); });
    }

    [UnityTest]
    public IEnumerator MenusUseTheirOwnAxesAndShowFocus()
    {
        yield return Load();
        var module = Object.FindAnyObjectByType<StandaloneInputModule>();
        Assert.IsNotNull(module);
        Assert.AreEqual("UI Vertical", module.verticalAxis);
        Assert.AreEqual("UI Horizontal", module.horizontalAxis);

        var first = Find("1 JOGADOR Button"); var second = Find("2 JOGADORES Button");
        EventSystem.current.SetSelectedGameObject(second);
        yield return null;
        Assert.IsTrue(second.GetComponent<Outline>().enabled, "focused button shows its ring");
        Assert.IsFalse(first.GetComponent<Outline>().enabled, "other buttons don't");
        Assert.IsFalse(Find("ONLINE Button").GetComponent<Outline>().enabled);

        EventSystem.current.SetSelectedGameObject(null);   // e.g. a mouse click on empty space
        yield return null;
        ui.RestoreSelection();                         // what a menu key press does
        Assert.AreEqual(first, EventSystem.current.currentSelectedGameObject, "a nav key brings the focus back");
        Assert.IsTrue(first.GetComponent<Outline>().enabled);
    }

    // ---- A5: title -------------------------------------------------------------------------

    [UnityTest]
    public IEnumerator TitleShowsPuckbots()
    {
        yield return Load();
        var texts = Texts("Title").Select(Plain).ToArray();
        Assert.IsTrue(texts.Any(t => t.Contains("PUCKBOTS")), "title shows PUCKBOTS");
        Assert.IsTrue(texts.Any(t => t.Contains("Hóquei de robôs")));
        Assert.IsFalse(texts.Any(t => t.Contains("OMEGA") || t.Contains("gelo")), "no old name or ice-only subtitle");
    }

    // ---- A2: robot select explains each tool ------------------------------------------------

    [Test]
    public void EveryRobotHasAToolHint()
    {
        var all = RobotCatalog.All;
        Assert.Greater(all.Length, 0);
        foreach (var r in all) Assert.IsNotEmpty(Tools.Hint(r.tool), r.ToString());
    }

    [UnityTest]
    public IEnumerator RobotSelectShowsToolLineAndPassiveLabel()
    {
        yield return Load();
        Click("1 JOGADOR"); yield return null;
        Click("JOGAR"); yield return null;
        Assert.IsTrue(Find("Robots").activeInHierarchy, "robot screen");

        Picks(true)[0] = "trator"; ui.RefreshSetup(); yield return null;
        var texts = Texts("Blue Team");
        Assert.IsTrue(texts.Any(t => t.Contains("passiva")), "Trator's tool is labelled passive: " + string.Join(" | ", texts));
        Assert.IsTrue(texts.Any(t => t.Contains("Velocidade")), "stats in words");

        Picks(true)[0] = "faisca"; ui.RefreshSetup(); yield return null;
        texts = Texts("Blue Team");
        Assert.IsTrue(texts.Any(t => t.Contains("Turbo:") && t.Contains("Espaço")), "active tool names its key");
        Assert.IsFalse(texts.Any(t => t.Contains("passiv")), "Faísca's turbo isn't passive");
        StringAssert.Contains("passivos", Find("Robots").GetComponentsInChildren<Text>().Last(t => t.text.Contains("Espaço")).text);
    }

    // ---- A6: HUD team order matches the arena scoreboard -----------------------------------

    [UnityTest]
    public IEnumerator HudShowsBlueOnTheLeft()
    {
        yield return Load();
        var board = Find("Scoreboard").transform;
        var blue = (RectTransform)board.Find("Blue"); var red = (RectTransform)board.Find("Red");
        Assert.Less(blue.anchorMin.x, red.anchorMin.x, "blue box left of red, like the jumbotron");
    }

    // ---- A4: HUD tool chip ------------------------------------------------------------------

    [UnityTest]
    public IEnumerator ToolChipShowsCooldownAndPassive()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.One; Picks(true)[0] = "faisca";
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        yield return null;
        var chip = Find("Tool Chip Blue");
        Assert.IsTrue(chip.activeInHierarchy, "chip for the player's robot");
        Assert.IsFalse(Find("Tool Chip Red").activeInHierarchy, "no chip for the AI team in 1P");
        string[] ChipTexts() => chip.GetComponentsInChildren<Text>().Select(t => t.text).ToArray();
        CollectionAssert.Contains(ChipTexts(), "TURBO");
        CollectionAssert.Contains(ChipTexts(), "PRONTO");

        Find("Unidadeazul").GetComponent<RobotTools>().Trigger();
        yield return null; yield return null;
        CollectionAssert.Contains(ChipTexts(), "RECARGA", "turbo cooling down");
        float t = 0; while (t < 3.3f) { t += Time.deltaTime; yield return null; }
        CollectionAssert.Contains(ChipTexts(), "PRONTO", "ready again after 3 s");

        Picks(true)[0] = "trator"; mm.ApplyLoadouts(); yield return null;
        CollectionAssert.Contains(ChipTexts(), "PÁ");
        CollectionAssert.Contains(ChipTexts(), "PASSIVA");
        mm.QuitToMenu();
    }

    // ---- A3: leaving an online match --------------------------------------------------------

    [UnityTest]
    public IEnumerator OnlineEscOpensMenuWithoutStoppingAndLeaves()
    {
        yield return Load();
        Assert.IsTrue(Session.Host(), "host");
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        StringAssert.Contains("Esc: menu", string.Join("|", Texts("HUD")));

        mm.TogglePause();   // Esc
        yield return null;
        Assert.AreEqual("Playing", State, "online the match goes on");
        Assert.AreEqual(1f, Time.timeScale);
        Assert.IsTrue(Find("Pause").activeInHierarchy, "menu overlay");
        Assert.IsTrue(Find("SAIR DA PARTIDA Button").activeInHierarchy);
        Assert.IsFalse(Find("SAIR PARA O MENU Button").activeInHierarchy);
        Assert.IsTrue(KeyboardRobotInput.MenuHasKeys, "the menu takes the keys, the robot stops driving");
        Assert.IsFalse(Find("Pause").GetComponent<CanvasGroup>().interactable, "a fresh overlay ignores Submit (tool keys)");
        float g = 0; while (g < GameUI.SubmitGuardTime + 0.1f) { g += Time.unscaledDeltaTime; yield return null; }
        Assert.IsTrue(Find("Pause").GetComponent<CanvasGroup>().interactable, "then its buttons work");
        mm.TogglePause(); yield return null;
        Assert.IsFalse(Find("Pause").activeInHierarchy, "Esc again closes it");

        mm.TogglePause(); yield return null;
        Click("SAIR DA PARTIDA"); yield return null;
        Assert.IsTrue(Find("Confirm").activeInHierarchy, "leaving asks first (H4)");
        Assert.AreEqual("Host", Role, "not yet");
        Click("SIM"); yield return null;
        Assert.AreEqual("Offline", Role, "session closed");
        Assert.AreEqual("Menu", State);
        Assert.IsTrue(Find("Online").activeInHierarchy, "on the online screen");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        Assert.IsFalse(Find("Pause").activeInHierarchy);
        Assert.AreEqual(1f, Time.timeScale);
    }

    [UnityTest]
    public IEnumerator EscOnHostSetupClosesTheSession()
    {
        yield return Load();
        Click("ONLINE"); yield return null;
        Click("HOSPEDAR NA REDE (IP)"); yield return null;
        Assert.AreEqual("Host", Role);
        ui.OpenSetup(GameConfig.Players.Two); yield return null;
        Assert.IsTrue(Find("Setup").activeInHierarchy);
        ui.BackFromSetup();   // what Esc on the setup screen calls (same as VOLTAR)
        yield return null;
        Assert.AreEqual("Offline", Role, "Esc closes the session");
        Assert.IsTrue(Find("Online").activeInHierarchy, "back on the online screen");
        Assert.IsFalse(Find("Title").activeInHierarchy);
    }

    [UnityTest]
    public IEnumerator HostSeesWhyTheMatchEnded()
    {
        yield return Load();
        Assert.IsTrue(Session.Host(), "host");
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Session.OnDisconnected(0UL);   // the joiner (peer id 0 here) drops mid-match
        yield return null;
        Assert.AreEqual("Menu", State);
        Assert.AreEqual("Host", Role, "still hosting for a new player");
        Assert.IsTrue(Find("Online").activeInHierarchy, "online screen, not the title");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        StringAssert.Contains("saiu", Status);
        StringAssert.Contains("saiu", Find("Online").GetComponentsInChildren<Text>().Select(t => t.text).First(t => t.Contains("saiu")));
    }

    [UnityTest]
    public IEnumerator ClientSeesThatTheHostLeft()
    {
        yield return Load();
        GameConfig.players = GameConfig.Players.Two;
        mm.StartMatch();
        yield return WaitState("Playing", 5);
        Assert.IsTrue(Session.Join("127.0.0.1"), "client started");
        NetSession.PeerConnected = true;   // as if connected to a host
        Session.OnDisconnected(0UL);       // the host shuts down
        yield return null;
        Assert.AreEqual("Offline", Role);
        Assert.AreEqual("Menu", State);
        Assert.IsTrue(Find("Online").activeInHierarchy, "online screen, not the title");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        StringAssert.Contains("anfitrião", Status);
    }
}
