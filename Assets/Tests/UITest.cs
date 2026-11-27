using System.Collections;
using System.Linq;
using System.Reflection;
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
    static System.Type T(string n) => System.Type.GetType(n + ", Assembly-CSharp");
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    object mm; Component ui;
    object Session => T("NetSession").GetProperty("Instance").GetValue(null);
    static string Role => T("NetSession").GetProperty("role").GetValue(null).ToString();
    static string Status => (string)T("NetSession").GetField("Status").GetValue(null);
    string State => mm.GetType().GetProperty("state").GetValue(mm).ToString();
    void Call(string m, params object[] a) => mm.GetType().GetMethod(m, All).Invoke(mm, a);
    void UiCall(string m, params object[] a) => ui.GetType().GetMethod(m, All).Invoke(ui, a);
    void SessionCall(string m, params object[] a) => Session.GetType().GetMethod(m, All).Invoke(Session, a);

    static void Cfg(string field, object value)
    {
        var f = T("GameConfig").GetField(field, All);
        f.SetValue(null, value is string s && f.FieldType.IsEnum ? System.Enum.Parse(f.FieldType, s) : value);
    }
    static string[] Picks(bool blue) => (string[])T("GameConfig").GetField(blue ? "blueRobots" : "redRobots").GetValue(null);
    string[] savedBlue;

    IEnumerator Load()
    {
        Time.timeScale = 1f;
        Cfg("format", "OneVsOne"); Cfg("kind", "QuickMatch"); Cfg("arena", 0);
        savedBlue = (string[])Picks(true).Clone();
        SceneManager.LoadScene("MENU");
        yield return null; yield return null;
        mm = T("MatchManager").GetProperty("Instance").GetValue(null);
        ui = ((Component)mm).GetComponent(T("GameUI"));
        Assert.IsNotNull(ui, "GameUI missing");
    }

    [TearDown]
    public void Restore()
    {
        if (savedBlue != null) { var b = Picks(true); for (int i = 0; i < 3; i++) b[i] = savedBlue[i]; }
        if (Session != null) SessionCall("Shutdown");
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
        UiCall("RestoreSelection");                         // what a menu key press does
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
        var all = (System.Array)T("RobotCatalog").GetProperty("All").GetValue(null);
        Assert.Greater(all.Length, 0);
        var hint = T("Tools").GetMethod("Hint");
        foreach (var r in all)
        {
            var tool = r.GetType().GetField("tool").GetValue(r);
            Assert.IsNotEmpty((string)hint.Invoke(null, new[] { tool }), r.ToString());
        }
    }

    [UnityTest]
    public IEnumerator RobotSelectShowsToolLineAndPassiveLabel()
    {
        yield return Load();
        Click("1 JOGADOR"); yield return null;
        Click("JOGAR"); yield return null;
        Assert.IsTrue(Find("Robots").activeInHierarchy, "robot screen");

        Picks(true)[0] = "trator"; UiCall("RefreshSetup"); yield return null;
        var texts = Texts("Blue Team");
        Assert.IsTrue(texts.Any(t => t.Contains("passiva")), "Trator's tool is labelled passive: " + string.Join(" | ", texts));
        Assert.IsTrue(texts.Any(t => t.Contains("Velocidade")), "stats in words");

        Picks(true)[0] = "faisca"; UiCall("RefreshSetup"); yield return null;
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
        Cfg("players", "One"); Picks(true)[0] = "faisca";
        Call("StartMatch");
        yield return WaitState("Playing", 5);
        yield return null;
        var chip = Find("Tool Chip Blue");
        Assert.IsTrue(chip.activeInHierarchy, "chip for the player's robot");
        Assert.IsFalse(Find("Tool Chip Red").activeInHierarchy, "no chip for the AI team in 1P");
        string[] ChipTexts() => chip.GetComponentsInChildren<Text>().Select(t => t.text).ToArray();
        CollectionAssert.Contains(ChipTexts(), "TURBO");
        CollectionAssert.Contains(ChipTexts(), "PRONTO");

        var tools = Find("Unidadeazul").GetComponent(T("RobotTools"));
        tools.GetType().GetMethod("Trigger").Invoke(tools, null);
        yield return null; yield return null;
        CollectionAssert.Contains(ChipTexts(), "RECARGA", "turbo cooling down");
        float t = 0; while (t < 3.3f) { t += Time.deltaTime; yield return null; }
        CollectionAssert.Contains(ChipTexts(), "PRONTO", "ready again after 3 s");

        Picks(true)[0] = "trator"; Call("ApplyLoadouts"); yield return null;
        CollectionAssert.Contains(ChipTexts(), "PÁ");
        CollectionAssert.Contains(ChipTexts(), "passiva");
        Call("QuitToMenu");
    }

    // ---- A3: leaving an online match --------------------------------------------------------

    [UnityTest]
    public IEnumerator OnlineEscOpensMenuWithoutStoppingAndLeaves()
    {
        yield return Load();
        Assert.IsTrue((bool)Session.GetType().GetMethod("Host").Invoke(Session, null), "host");
        Call("StartMatch");
        yield return WaitState("Playing", 5);
        StringAssert.Contains("Esc: menu", string.Join("|", Texts("HUD")));

        Call("TogglePause");   // Esc
        yield return null;
        Assert.AreEqual("Playing", State, "online the match goes on");
        Assert.AreEqual(1f, Time.timeScale);
        Assert.IsTrue(Find("Pause").activeInHierarchy, "menu overlay");
        Assert.IsTrue(Find("SAIR DA PARTIDA Button").activeInHierarchy);
        Assert.IsFalse(Find("SAIR PARA O MENU Button").activeInHierarchy);
        Assert.IsTrue((bool)T("KeyboardRobotInput").GetProperty("MenuHasKeys").GetValue(null), "the menu takes the keys, the robot stops driving");
        Call("TogglePause"); yield return null;
        Assert.IsFalse(Find("Pause").activeInHierarchy, "Esc again closes it");

        Call("TogglePause"); yield return null;
        Click("SAIR DA PARTIDA"); yield return null;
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
        UiCall("OpenSetup", System.Enum.Parse(T("GameConfig+Players"), "Two")); yield return null;
        Assert.IsTrue(Find("Setup").activeInHierarchy);
        UiCall("BackFromSetup");   // what Esc on the setup screen calls (same as VOLTAR)
        yield return null;
        Assert.AreEqual("Offline", Role, "Esc closes the session");
        Assert.IsTrue(Find("Online").activeInHierarchy, "back on the online screen");
        Assert.IsFalse(Find("Title").activeInHierarchy);
    }

    [UnityTest]
    public IEnumerator HostSeesWhyTheMatchEnded()
    {
        yield return Load();
        Assert.IsTrue((bool)Session.GetType().GetMethod("Host").Invoke(Session, null), "host");
        Call("StartMatch");
        yield return WaitState("Playing", 5);
        SessionCall("OnDisconnected", 0UL);   // the joiner (peer id 0 here) drops mid-match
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
        Cfg("players", "Two");
        Call("StartMatch");
        yield return WaitState("Playing", 5);
        Assert.IsTrue((bool)Session.GetType().GetMethod("Join").Invoke(Session, new object[] { "127.0.0.1" }), "client started");
        T("NetSession").GetProperty("PeerConnected").SetValue(null, true);   // as if connected to a host
        SessionCall("OnDisconnected", 0UL);                                  // the host shuts down
        yield return null;
        Assert.AreEqual("Offline", Role);
        Assert.AreEqual("Menu", State);
        Assert.IsTrue(Find("Online").activeInHierarchy, "online screen, not the title");
        Assert.IsFalse(Find("Title").activeInHierarchy);
        StringAssert.Contains("anfitrião", Status);
    }
}
