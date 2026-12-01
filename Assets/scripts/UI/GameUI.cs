using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// All menus and the in-match HUD, built in code with uGUI (anchored, scales to any screen).
// Title -> Setup (players, quick match / tournament, arena, difficulty, handling, rules, volume)
// -> match HUD (score, clock, periods, banners) -> pause / result screens.
public class GameUI : MonoBehaviour
{
    MatchManager mm;
    Font font;
    Sprite round, circle;
    RectTransform root;

    GameObject title, setup, robots, online, hud, pause, result, options;
    InputField ipField; Text onlineStatus; Button copyButton; Text copyLabel; float copiedUntil;
    readonly List<(bool blue, Button[] buttons)> slotButtons = new();
    readonly List<(Text text, Func<string> get, Func<bool> visible)> dyn = new();   // robot screen labels
    Button startButton; Text robotsHint;
    Text setupHeader, setupHint, ladderText;
    readonly List<(GameObject row, Text value, Func<string> get, Func<bool> visible)> rows = new();

    // HUD
    RectTransform board;
    Text redScore, blueScore, clockText, periodText, redTag, blueTag;
    // 2P: a team tag in a corner of each view (red's top-right, blue's bottom-right), so each
    // player knows which half is theirs. [0] red, [1] blue.
    readonly RectTransform[] viewTags = new RectTransform[2];
    // One banner and one countdown per view: the full screen, or each half of the 2P split.
    class BannerView { public Image plate, bar; public Text text; }
    readonly BannerView[] banners = new BannerView[2];
    readonly Text[] countTexts = new Text[2];
    Rect[] views = { new Rect(0, 0, 1, 1) };   // [0] full screen / red (top) view, [1] blue (bottom) view
    Image[] redDots = new Image[2], blueDots = new Image[2];
    float bannerUntil;
    Text hudHint;

    // HUD tool chip, one per local player: tool name, ready / cooldown bar, claw holding.
    // It flashes white once when the tool is ready again (PRONTO / PRONTA after a cooldown).
    class ToolChip { public GameObject go; public RectTransform rt, fill; public Text name, status; public Image flash; public float total = 1f, lastCd, flashAt = -10f; public int flashes; public RobotTools tools; }
    readonly ToolChip[] chips = new ToolChip[2];   // [0] red, [1] blue

    // Pause (offline) / menu overlay (online)
    Text pauseTitle, overlayNote, optionsNote; GameObject btnQuitMenu, btnLeaveMatch; RectTransform pausePanel;
    public const string OverlayNoteText = "A partida continua. Seu robô fica parado.";

    // OPÇÕES (from the title or the pause menu)
    GameObject optionsFrom; int optionsClosedFrame = -1;
    public bool OptionsOpen => options && options.activeSelf;
    string dropShown = "";   // the disconnect reason on the online screen, shown as a warning

    // Result
    Text resultTitle, resultSub, resultInfo;
    GameObject btnNext, btnAgain; Text btnAgainLabel;

    static readonly Color Bg = new Color(0.04f, 0.07f, 0.13f, 0.88f);
    static readonly Color Panel2 = new Color(1f, 1f, 1f, 0.06f);
    // Menus over a running match (pause / online MENU, OPÇÕES, result): almost opaque, so the
    // scene's shapes don't show through the panel.
    static readonly Color MenuBg = new Color(0.04f, 0.07f, 0.13f, 0.97f);
    static readonly Color Accent = new Color(0.13f, 0.83f, 0.93f);
    static readonly Color Dim = new Color(0.72f, 0.78f, 0.88f);
    static readonly Color Spark = new Color(1f, 0.882f, 0.302f);   // Amarelo Centelha #FFE14D: warnings, "disco preso"

    // Menu keys: the Horizontal / Vertical axes drive the robots (W/S = drive), so the menus read
    // their own axes (arrows + WASD, see ProjectSettings/InputManager.asset). Submit: Enter or Space.
    public const string NavX = "UI Horizontal", NavY = "UI Vertical";

    public bool InSetup => setup && setup.activeSelf;

    void Start()
    {
        mm = GetComponent<MatchManager>();
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        round = MakeRound(64, 18); circle = MakeRound(64, 32);
        Build();
        mm.StateChanged += Refresh;
        mm.Banner += ShowBanner;
        NetSession.Changed += OnNetChanged;
        MatchManager.PauseKeyTaken = PauseKeyTaken;
        Refresh();
    }

    // Esc on OPÇÕES is "back", not "unpause": the pause key is taken while it's open and on the frame it closes.
    bool PauseKeyTaken() => OptionsOpen || optionsClosedFrame == Time.frameCount;

    void OnDestroy()
    {
        NetSession.Changed -= OnNetChanged;
        if (MatchManager.PauseKeyTaken == (Func<bool>)PauseKeyTaken) MatchManager.PauseKeyTaken = null;
    }

    // ---- building ----------------------------------------------------------------------------

    void Build()
    {
        if (!FindAnyObjectByType<EventSystem>())
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform, false);
        var module = FindAnyObjectByType<StandaloneInputModule>();
        if (module) { module.horizontalAxis = NavX; module.verticalAxis = NavY; }

        var cgo = new GameObject("UI Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        cgo.transform.SetParent(transform, false);
        var canvas = cgo.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 10;
        var scaler = cgo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 0.5f;
        root = (RectTransform)cgo.transform;

        BuildTitle(); BuildSetup(); BuildRobots(); BuildOnline(); BuildHud(); BuildPause(); BuildResult(); BuildOptions();
    }

    void BuildTitle()
    {
        title = Stretch("Title", root);
        var shade = Img("Shade", title.transform, new Color(0.02f, 0.03f, 0.07f, 0.55f)); Fill(shade.rectTransform);
        shade.rectTransform.anchorMax = new Vector2(0.48f, 1f);

        var col = Column("Col", title.transform, new Vector2(0.06f, 0.5f), new Vector2(0f, 0.5f), new Vector2(720, 760), 26);
        // Name as text until the PUCKBOTS logo image lands (Brand/images/logo/puckbots/). One word, one color (brand guide).
        var t = Label(col, "PUCKBOTS", 120, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold); Size(t, 720, 150);
        var sub = Label(col, "Hóquei de robôs", 36, Dim, TextAnchor.MiddleLeft); Size(sub, 720, 60);
        var rule = Label(col, "Vença 2 de 3 períodos.", 26, Dim, TextAnchor.MiddleLeft); Size(rule, 720, 40);
        Spacer(col, 30);
        Btn(col, "1 JOGADOR", () => OpenSetup(GameConfig.Players.One), 460, 84, true);
        Btn(col, "2 JOGADORES", () => OpenSetup(GameConfig.Players.Two), 460, 84, false);
        Btn(col, "ONLINE", OpenOnline, 460, 84, false);
        Btn(col, "OPÇÕES", () => OpenOptions(title), 460, 72, false);
        Btn(col, "SAIR", Quit, 460, 72, false, ghost: true);
        ((VerticalLayoutGroup)col.GetComponent<LayoutGroup>()).childAlignment = TextAnchor.MiddleLeft;
    }

    void BuildSetup()
    {
        setup = Stretch("Setup", root);
        var panel = Img("Panel", setup.transform, Bg, round);
        var pr = panel.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f); pr.sizeDelta = new Vector2(980, 1010);
        var col = Column("Col", panel.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(880, 960), 10);

        setupHeader = Label(col, "1 JOGADOR", 64, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(setupHeader, 880, 90);
        Spacer(col, 6);

        bool OneP() => GameConfig.players == GameConfig.Players.One;
        bool Tour() => OneP() && GameConfig.kind == GameConfig.Kind.Tournament;

        Row(col, "Modo", () => GameConfig.kind == GameConfig.Kind.QuickMatch ? "Partida rápida" : "Torneio",
            d => GameConfig.kind = GameConfig.kind == GameConfig.Kind.QuickMatch ? GameConfig.Kind.Tournament : GameConfig.Kind.QuickMatch, OneP);
        Row(col, "Formato", () => GameConfig.FormatName,
            d => { GameConfig.format = (GameConfig.Format)(((int)GameConfig.format + d + 3) % 3); if (MatchManager.Instance) MatchManager.Instance.ApplyFormat(); }, () => true);
        Row(col, "Arena", () => ArenaTheme.Names[GameConfig.arena],
            d => { GameConfig.arena = (GameConfig.arena + d + ArenaTheme.Names.Length) % ArenaTheme.Names.Length; ArenaTheme.Apply(GameConfig.arena); }, () => !Tour());
        Row(col, "Dificuldade", () => GameConfig.Name(GameConfig.difficulty),
            d => GameConfig.difficulty = (GameConfig.Difficulty)Mathf.Clamp((int)GameConfig.difficulty + d, 0, 2), () => OneP() && !Tour());

        ladderText = Label(col, "", 26, Dim, TextAnchor.MiddleCenter); Size(ladderText, 880, 70);

        Row(col, "Velocidade", () => GameConfig.speed.ToString("0"), d => GameConfig.speed = Mathf.Clamp(GameConfig.speed + d * 100, 600, 2600), () => true);
        Row(col, "Rotação", () => GameConfig.rotation.ToString(), d => GameConfig.rotation = Mathf.Clamp(GameConfig.rotation + d, 2, 12), () => true);
        Row(col, "Minutos por período", () => GameConfig.minutesPerPeriod.ToString(), d => GameConfig.minutesPerPeriod = Mathf.Clamp(GameConfig.minutesPerPeriod + d, 1, 10), () => true);
        Row(col, "Gols por período", () => GameConfig.goalsPerPeriod.ToString(), d => GameConfig.goalsPerPeriod = Mathf.Clamp(GameConfig.goalsPerPeriod + d, 1, 10), () => true);
        Row(col, "Volume", () => Settings.Percent(GameConfig.volume),
            d => { GameConfig.volume = Settings.Step(GameConfig.volume, d); Settings.Save(); }, () => true);   // the same master volume as OPÇÕES

        setupHint = Label(col, "", 26, Dim, TextAnchor.MiddleCenter); Size(setupHint, 880, 60);

        var buttons = RowGroup("Buttons", col, 880, 96, 24);
        Btn(buttons, "VOLTAR", BackFromSetup, 300, 84, false, ghost: true);
        Btn(buttons, "JOGAR", OpenRobots, 420, 84, true);
    }

    // Robot picker: one slot per robot (1x1: 1 per team, 3x3: 3), stats under each, 3x3 weight budget.
    void BuildRobots()
    {
        robots = Stretch("Robots", root);
        var panel = Img("Panel", robots.transform, Bg, round);
        var pr = panel.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f); pr.sizeDelta = new Vector2(1760, 900);
        var col = Column("Col", panel.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(1680, 840), 14);
        var h = Label(col, "ESCOLHA OS ROBÔS", 56, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(h, 1680, 76);

        var teamsRow = RowGroup("Teams", col, 1680, 570, 40);
        for (int t = 1; t >= 0; t--)
        {
            bool blue = t == 1;
            var c = new GameObject(blue ? "Blue Team" : "Red Team", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement)).transform;
            c.SetParent(teamsRow, false);
            var le = c.GetComponent<LayoutElement>(); le.preferredWidth = 800; le.preferredHeight = 570;
            var v = c.GetComponent<VerticalLayoutGroup>(); v.spacing = 6; v.childAlignment = TextAnchor.UpperCenter;
            v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = v.childForceExpandHeight = false;

            var head = Label(c, "", 32, blue ? MatchManager.BlueColor : MatchManager.RedColor, TextAnchor.MiddleLeft, FontStyle.Bold); Size(head, 800, 48);
            dyn.Add((head, () => NetSession.Online
                ? (blue ? "AZUL" + (NetSession.IsHost ? " · você (anfitrião)" : " · anfitrião") : "VERMELHO" + (NetSession.IsClient ? " · você" : " · convidado"))
                : blue ? "AZUL" + (GameConfig.players == GameConfig.Players.One ? " · você" : "") : "VERMELHO" + (GameConfig.players == GameConfig.Players.One ? " · computador" : ""), () => true));
            for (int i = 0; i < 3; i++)
            {
                int slot = i;
                Func<bool> vis = () => slot < GameConfig.RobotsPerTeam;
                Row(c, (blue ? "Azul " : "Vermelho ") + (i + 1), () => RobotCatalog.Get(GameConfig.Robots(blue)[slot])?.displayName ?? "-",
                    d =>
                    {
                        var ids = GameConfig.Robots(blue); ids[slot] = RobotCatalog.Next(ids[slot], d);
                        if (mm) mm.ApplyLoadouts();
                        if (NetSession.IsClient && NetSession.Instance) NetSession.Instance.SendPicks();
                    }, vis, 800);
                slotButtons.Add((blue, rows[rows.Count - 1].row.GetComponentsInChildren<Button>(true)));
                // What the tool does (and whether a key uses it), then the stats in words.
                var tl = Label(c, "", 24, Color.white, TextAnchor.MiddleLeft); Size(tl, 800, 30); tl.gameObject.name = "Tool Hint";
                dyn.Add((tl, () => { var r = RobotCatalog.Get(GameConfig.Robots(blue)[slot]); return r ? "   " + Tools.Hint(r.tool, !blue && GameConfig.players == GameConfig.Players.Two && !NetSession.Online ? "Enter" : "Espaço") : ""; }, vis));
                var st = Label(c, "", 22, Dim, TextAnchor.MiddleLeft); Size(st, 800, 28);
                dyn.Add((st, () => "   " + RobotCatalog.Stats(RobotCatalog.Get(GameConfig.Robots(blue)[slot])), vis));
            }
            var budget = Label(c, "", 24, Dim, TextAnchor.MiddleLeft, FontStyle.Bold); Size(budget, 800, 40);
            dyn.Add((budget, () =>
            {
                int n = GameConfig.RobotsPerTeam; float w = RobotCatalog.TeamWeight(GameConfig.Robots(blue), n), cap = RobotCatalog.BudgetFor(n);
                return GameConfig.WithinBudget(blue) ? $"Peso do time: {w:0} / {cap:0} kg" : $"<color=#ff6b6b>Peso do time: {w:0} / {cap:0} kg: acima do limite</color>";
            }, () => GameConfig.RobotsPerTeam >= 2));
        }

        robotsHint = Label(col, "", 24, Dim, TextAnchor.MiddleCenter); Size(robotsHint, 1680, 40);
        var buttons = RowGroup("Buttons", col, 1680, 96, 24);
        Btn(buttons, "VOLTAR", BackFromRobots, 300, 84, false, ghost: true);
        startButton = Btn(buttons, "COMEÇAR", Play, 420, 84, true);
        robots.SetActive(false);
    }

    // Online: host a game or join one by IP.
    void BuildOnline()
    {
        online = Stretch("Online", root);
        var panel = Img("Panel", online.transform, Bg, round);
        var pr = panel.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f); pr.sizeDelta = new Vector2(1100, 860);
        var col = Column("Col", panel.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(1000, 800), 18);
        var h = Label(col, "JOGAR ONLINE", 60, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(h, 1000, 84);
        var info = Label(col, "Um jogador hospeda (AZUL) e o outro entra (VERMELHO).\nPelo CÓDIGO funciona pela internet, sem configurar o roteador. Na mesma rede também dá pelo IP.", 24, Dim, TextAnchor.MiddleCenter); Size(info, 1000, 80);
        var hostRow = RowGroup("Host", col, 1000, 84, 20);
        Btn(hostRow, "HOSPEDAR (CÓDIGO)", () => { if (NetSession.Instance) NetSession.Instance.HostWithCode(); RefreshOnline(); }, 520, 84, true);
        Btn(hostRow, "HOSPEDAR NA REDE (IP)", () => { if (NetSession.Instance) NetSession.Instance.Host(); RefreshOnline(); }, 440, 84, false);
        Spacer(col, 8);
        var joinRow = RowGroup("Join", col, 1000, 84, 20);
        var bg = Img("IP Field", joinRow, new Color(1, 1, 1, 0.10f), round);
        var le = bg.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = 560; le.preferredHeight = 76;
        var txt = Label(bg.transform, "", 34, Color.white, TextAnchor.MiddleLeft); Fill(txt.rectTransform); txt.rectTransform.offsetMin = new Vector2(24, 0); txt.supportRichText = false;
        var ph = Label(bg.transform, "Código (ex.: K7Q2XA) ou IP do anfitrião", 26, new Color(1, 1, 1, 0.35f), TextAnchor.MiddleLeft, FontStyle.Italic); Fill(ph.rectTransform); ph.rectTransform.offsetMin = new Vector2(24, 0);
        ipField = bg.gameObject.AddComponent<InputField>(); ipField.textComponent = txt; ipField.placeholder = ph;
        ipField.characterLimit = 39; ipField.contentType = InputField.ContentType.Standard;
        try { ipField.text = PlayerPrefs.GetString("lastHostIP", ""); } catch { }
        Btn(joinRow, "ENTRAR", Join, 300, 76, false);
        onlineStatus = Label(col, "", 28, Accent, TextAnchor.MiddleCenter, FontStyle.Bold); Size(onlineStatus, 1000, 110);
        copyButton = Btn(col, "COPIAR CÓDIGO", CopyShareText, 420, 72, true);
        copyLabel = copyButton.GetComponentInChildren<Text>();
        Btn(col, "VOLTAR", BackFromOnline, 300, 72, false, ghost: true);
        online.SetActive(false);
    }

    void Join()
    {
        try { PlayerPrefs.SetString("lastHostIP", ipField.text.Trim()); } catch { }
        if (NetSession.Instance) NetSession.Instance.JoinAuto(ipField.text);
        RefreshOnline();
    }

    void OpenOnline()
    {
        title.SetActive(false); online.SetActive(true);
        NetSession.Status = "Seu IP: " + NetSession.LocalIP();
        RefreshOnline(); Select(online);
    }

    void LeaveOnline()
    {
        if (NetSession.Instance) NetSession.Instance.Shutdown();
        NetSession.Status = "Você saiu. Crie uma partida ou digite um código.";
        setup.SetActive(false); robots.SetActive(false); title.SetActive(false);
        online.SetActive(true); RefreshOnline(); Select(online);
    }

    // Pause menu, online: close the session (the other player gets "o outro jogador saiu") and
    // land on the online screen.
    void LeaveMatchOnline()
    {
        if (NetSession.Instance) NetSession.Instance.Shutdown();
        NetSession.Status = "Você saiu da partida.";
        online.SetActive(true);   // before QuitToMenu, so the menu stays on the online screen
        mm.QuitToMenu();
        title.SetActive(false); RefreshOnline(); Select(online);
    }

    // Back actions: the VOLTAR buttons and Esc call the same thing.
    internal void BackFromSetup()
    {
        if (NetSession.Online) { LeaveOnline(); return; }
        setup.SetActive(false); title.SetActive(true); Select(title);
    }

    void BackFromRobots()
    {
        if (NetSession.IsClient) { LeaveOnline(); return; }
        robots.SetActive(false); setup.SetActive(true); RefreshSetup(); Select(setup);
    }

    void BackFromOnline()
    {
        if (NetSession.Instance) NetSession.Instance.Shutdown();
        online.SetActive(false); title.SetActive(true); Select(title);
    }

    void RefreshOnline()
    {
        if (!onlineStatus) return;
        onlineStatus.text = NetSession.Status;
        onlineStatus.color = dropShown != "" && NetSession.Status == dropShown ? Spark : Accent;   // a drop reason reads as a warning
        if (copyButton)
        {
            bool show = ShareText() != "" && !NetSession.PeerConnected;
            copyButton.gameObject.SetActive(show);
            if (show && Time.unscaledTime >= copiedUntil) copyLabel.text = NetSession.JoinCode != "" ? "COPIAR CÓDIGO" : "COPIAR IP";
        }
    }

    // The other player left (or the link dropped): stay on the online screen with the reason.
    void ShowDropReason()
    {
        dropShown = NetSession.LastDropReason; NetSession.LastDropReason = "";
        title.SetActive(false); setup.SetActive(false); robots.SetActive(false);
        online.SetActive(true); RefreshOnline(); Select(online);
    }

    // What the host shares: the Relay join code, or the LAN IP when hosting on the network.
    static string ShareText() => !NetSession.IsHost ? "" : NetSession.JoinCode != "" ? NetSession.JoinCode : NetSession.LocalIP();

    void CopyShareText()
    {
        var t = ShareText(); if (t == "") return;
        GUIUtility.systemCopyBuffer = t;
        copyLabel.text = "COPIADO!"; copiedUntil = Time.unscaledTime + 1.5f;
        CancelInvoke(nameof(RefreshOnline)); Invoke(nameof(RefreshOnline), 1.6f);
    }

    // Connection events: a player joined (host -> setup), connected (joiner -> robots), or the link dropped.
    void OnNetChanged()
    {
        RefreshOnline();
        if (mm == null || mm.state != MatchManager.State.Menu) return;
        if (NetSession.Online && NetSession.PeerConnected)
        {
            GameConfig.players = GameConfig.Players.Two; GameConfig.kind = GameConfig.Kind.QuickMatch;
            if (online.activeSelf || title.activeSelf)
            {
                online.SetActive(false); title.SetActive(false);
                if (NetSession.IsHost) { setup.SetActive(true); RefreshSetup(); Select(setup); }
                else { robots.SetActive(true); RefreshSetup(); Select(robots); }
            }
            else RefreshSetup();
        }
        else if (setup.activeSelf || robots.activeSelf)
        {
            if (NetSession.IsHost) { setup.SetActive(false); robots.SetActive(false); online.SetActive(true); dropShown = NetSession.LastDropReason; NetSession.LastDropReason = ""; }   // waiting for a new player
            else if (!NetSession.Online && GameConfig.players == GameConfig.Players.Two && wasOnlineScreen) { setup.SetActive(false); robots.SetActive(false); online.SetActive(true); }
            RefreshOnline();
        }
        wasOnlineScreen = NetSession.Online || online.activeSelf;
    }
    bool wasOnlineScreen;

    void OpenRobots()
    {
        setup.SetActive(false); robots.SetActive(true);
        if (mm) mm.ApplyLoadouts();
        RefreshSetup(); Select(robots);
    }

    void BuildHud()
    {
        hud = Stretch("HUD", root);
        var b = Img("Scoreboard", hud.transform, Bg, round);
        board = b.rectTransform; board.sizeDelta = new Vector2(760, 118);

        // Blue on the left, red on the right: the same order as the arena scoreboard (ScoreboardDisplay).
        var redBox = Img("Red", b.transform, new Color(MatchManager.RedColor.r, MatchManager.RedColor.g, MatchManager.RedColor.b, 0.9f), round).rectTransform;
        redBox.anchorMin = new Vector2(0.68f, 0); redBox.anchorMax = new Vector2(1, 1); redBox.offsetMin = new Vector2(4, 8); redBox.offsetMax = new Vector2(-8, -8);
        var blueBox = Img("Blue", b.transform, new Color(MatchManager.BlueColor.r, MatchManager.BlueColor.g, MatchManager.BlueColor.b, 0.9f), round).rectTransform;
        blueBox.anchorMin = new Vector2(0, 0); blueBox.anchorMax = new Vector2(0.32f, 1); blueBox.offsetMin = new Vector2(8, 8); blueBox.offsetMax = new Vector2(-4, -8);

        redScore = Label(redBox, "0", 70, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Fill(redScore.rectTransform); redScore.rectTransform.offsetMin = new Vector2(0, 18);
        blueScore = Label(blueBox, "0", 70, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Fill(blueScore.rectTransform); blueScore.rectTransform.offsetMin = new Vector2(0, 18);
        var rn = redTag = Label(redBox, "VERMELHO", 18, new Color(1, 1, 1, 0.85f), TextAnchor.LowerCenter, FontStyle.Bold); Fill(rn.rectTransform); rn.rectTransform.offsetMin = new Vector2(0, 6);
        var bn = blueTag = Label(blueBox, "AZUL", 18, new Color(1, 1, 1, 0.85f), TextAnchor.LowerCenter, FontStyle.Bold); Fill(bn.rectTransform); bn.rectTransform.offsetMin = new Vector2(0, 6);

        clockText = Label(b.transform, "2:00", 58, Color.white, TextAnchor.UpperCenter, FontStyle.Bold);
        Fill(clockText.rectTransform); clockText.rectTransform.offsetMax = new Vector2(0, -8);
        periodText = Label(b.transform, "PERÍODO 1", 20, Dim, TextAnchor.LowerCenter, FontStyle.Bold);
        Fill(periodText.rectTransform); periodText.rectTransform.offsetMin = new Vector2(0, 30);

        for (int i = 0; i < 2; i++)
        {
            blueDots[i] = Dot(b.transform, new Vector2(0.405f + i * 0.04f, 0.16f));
            redDots[i] = Dot(b.transform, new Vector2(0.595f - i * 0.04f, 0.16f));
        }

        // Banners sit on a flat ink plate (Graxa) with white text and a bar in the banner's colour, so
        // they read over confetti and the crowd (art v3: flat ink, no glow).
        for (int i = 0; i < 2; i++)
        {
            var bv = banners[i] = new BannerView();
            string n = i == 0 ? "" : " 2";
            bv.plate = Img("Banner Plate" + n, hud.transform, BannerInk, round); bv.plate.raycastTarget = false;
            bv.bar = Img("Team Bar", bv.plate.transform, Color.white, round); bv.bar.raycastTarget = false;
            var bar = bv.bar.rectTransform; bar.anchorMin = Vector2.zero; bar.anchorMax = new Vector2(1, 0); bar.pivot = new Vector2(0.5f, 0);
            bar.offsetMin = new Vector2(24, 12); bar.offsetMax = new Vector2(-24, 24);
            bv.plate.gameObject.SetActive(false);
            bv.text = Label(hud.transform, "", 110, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); bv.text.gameObject.name = "Banner" + n;
            Fill(bv.text.rectTransform);
            SetBannerBand(bv, views[0], false);
        }
        for (int i = 0; i < 2; i++)
        {
            var ct = countTexts[i] = Label(hud.transform, "", 220, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            ct.gameObject.name = "Countdown" + (i == 0 ? "" : " 2");
            Fill(ct.rectTransform); ct.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
        }

        hudHint = Label(hud.transform, "Esc: pausar", 22, new Color(1, 1, 1, 0.55f), TextAnchor.LowerRight);
        Fill(hudHint.rectTransform); hudHint.rectTransform.offsetMax = new Vector2(-24, 0); hudHint.rectTransform.offsetMin = new Vector2(0, 16);

        for (int t = 0; t < 2; t++) chips[t] = BuildChip(t == 1);
        for (int t = 0; t < 2; t++)
        {
            bool blue = t == 1;
            var tag = Img(blue ? "View Tag Blue" : "View Tag Red", hud.transform, blue ? MatchManager.BlueColor : MatchManager.RedColor, round);
            tag.raycastTarget = false;
            var tr = viewTags[t] = tag.rectTransform; tr.sizeDelta = new Vector2(blue ? 120 : 190, 44);
            var tl = Label(tag.transform, blue ? "AZUL" : "VERMELHO", 26, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Fill(tl.rectTransform);
            tl.gameObject.name = "Tag";
            tag.gameObject.SetActive(false);
        }
        LayoutViews();
    }

    ToolChip BuildChip(bool blue)
    {
        var c = new ToolChip();
        var bg = Img(blue ? "Tool Chip Blue" : "Tool Chip Red", hud.transform, Bg, round);
        c.go = bg.gameObject; c.rt = bg.rectTransform;
        c.rt.pivot = Vector2.zero; c.rt.sizeDelta = new Vector2(380, 92);
        var edge = Img("Team", bg.transform, blue ? MatchManager.BlueColor : MatchManager.RedColor, round).rectTransform;   // team strip on the left
        edge.anchorMin = Vector2.zero; edge.anchorMax = new Vector2(0, 1); edge.offsetMin = new Vector2(8, 10); edge.offsetMax = new Vector2(16, -10);
        c.name = Label(bg.transform, "", 30, Color.white, TextAnchor.UpperLeft, FontStyle.Bold); Fill(c.name.rectTransform);
        c.name.rectTransform.offsetMin = new Vector2(30, 0); c.name.rectTransform.offsetMax = new Vector2(-16, -10);
        c.status = Label(bg.transform, "", 24, Dim, TextAnchor.UpperRight, FontStyle.Bold); Fill(c.status.rectTransform);
        c.status.rectTransform.offsetMin = new Vector2(30, 0); c.status.rectTransform.offsetMax = new Vector2(-18, -14);
        var bar = Img("Bar", bg.transform, Panel2, round).rectTransform;
        bar.anchorMin = Vector2.zero; bar.anchorMax = new Vector2(1, 0); bar.pivot = new Vector2(0.5f, 0); bar.offsetMin = new Vector2(30, 14); bar.offsetMax = new Vector2(-18, 30);
        c.fill = Img("Fill", bar, Accent, round).rectTransform; Fill(c.fill);
        c.flash = Img("Ready Flash", bg.transform, new Color(1, 1, 1, 0), round); Fill(c.flash.rectTransform);   // on top, flat white
        c.flash.raycastTarget = false;
        return c;
    }

    public const float ChipFlashTime = 0.2f;
    public int ChipFlashes(MatchManager.Team t) => chips[(int)t].flashes;                         // tests
    public float ChipFlashAlpha(MatchManager.Team t) => chips[(int)t].flash ? chips[(int)t].flash.color.a : 0f;
    public string ChipStatus(MatchManager.Team t) => chips[(int)t].go.activeSelf ? chips[(int)t].status.text : "";
    public float ChipFill(MatchManager.Team t) => chips[(int)t].fill.anchorMax.x;

    // Which robot the local player drives on team t (null: that team has no local player).
    RobotTools LocalTools(MatchManager.Team t)
    {
        bool local = NetSession.Online ? (t == MatchManager.Team.Blue) == NetSession.IsHost
                   : t == MatchManager.Team.Blue || GameConfig.players == GameConfig.Players.Two;
        if (!local) return null;
        var team = mm.TeamRobots(t); if (team == null) return null;
        var r = team[Mathf.Clamp(mm.HumanIndex(t), 0, team.Length - 1)];
        return r ? r.GetComponent<RobotTools>() : null;
    }

    public const float SwitchNoteTime = 1f;
    public string ChipTitle(MatchManager.Team t) => chips[(int)t].go.activeSelf ? chips[(int)t].name.text : "";   // tests

    void UpdateChip(ToolChip c, MatchManager.Team team)
    {
        var tools = LocalTools(team);
        bool show = tools && tools.spec && tools.Tool != RobotTool.None;
        c.go.SetActive(show); if (!show) return;
        // Bottom-left of that player's view. In the 2P split the top view's bottom edge is the split
        // line, so its chip goes to the view's top-left corner instead (never on the split line).
        var cam = tools.GetComponentInChildren<Camera>(true);
        var vr = cam ? cam.rect : new Rect(0, 0, 1, 1);
        bool upper = Split && vr.y > 0.01f;
        c.rt.anchorMin = c.rt.anchorMax = new Vector2(vr.x, upper ? vr.yMax : vr.y);
        c.rt.pivot = new Vector2(0, upper ? 1 : 0);
        c.rt.anchoredPosition = new Vector2(24, upper ? -20 : 20);

        var tool = tools.Tool;
        // Just after a robot switch the title line names the new robot for 1 s.
        bool switched = Time.unscaledTime - mm.SwitchedAt(team) < SwitchNoteTime;
        c.name.text = switched ? "ROBÔ " + (mm.HumanIndex(team) + 1) : Tools.Name(tool).ToUpperInvariant();
        float cd = tools.Cooldown;
        bool sameTool = c.tools == tools;   // a robot switch or new loadout is not "ready again"
        c.tools = tools;
        if (cd > c.lastCd + 0.05f) c.total = cd;   // a fresh cooldown: its length is the bar's full width
        bool readyAgain = sameTool && c.lastCd > 0f && cd <= 0f;
        c.lastCd = cd;
        float ready = c.total > 0 ? 1f - Mathf.Clamp01(cd / c.total) : 1f;
        string s; Color col = Dim;
        if (Tools.IsPassive(tool)) s = tool == RobotTool.Magnets ? "PASSIVOS" : "PASSIVA";
        else if (tool == RobotTool.Claw && tools.Holding) { s = "DISCO PRESO"; col = Spark; ready = 1f; }
        else if (cd > 0f) s = "RECARGA";
        else { s = tool == RobotTool.Claw ? "PRONTA" : "PRONTO"; col = Accent; ready = 1f; }   // the empty claw is ready to grab, not "empty"
        c.status.text = s; c.status.color = col;
        c.fill.parent.gameObject.SetActive(!Tools.IsPassive(tool));
        c.fill.anchorMax = new Vector2(ready, 1);
        c.fill.GetComponent<Image>().color = col == Spark ? Spark : cd > 0f ? Dim : Accent;

        // One flat white flash when the tool comes off cooldown.
        if (readyAgain && !Tools.IsPassive(tool) && !(tool == RobotTool.Claw && tools.Holding)) { c.flashAt = Time.unscaledTime; c.flashes++; }
        float since = Time.unscaledTime - c.flashAt;
        c.flash.color = new Color(1, 1, 1, since < ChipFlashTime ? 0.85f * (1f - since / ChipFlashTime) : 0f);
    }

    void BuildPause()
    {
        pause = Stretch("Pause", root);
        var shade = Img("Shade", pause.transform, new Color(0, 0, 0, 0.55f)); Fill(shade.rectTransform);
        var panel = pausePanel = Img("Panel", pause.transform, MenuBg, round).rectTransform; panel.sizeDelta = new Vector2(620, 520);
        var col = Column("Col", panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(560, 540), 22);
        pauseTitle = Label(col, "PAUSADO", 70, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(pauseTitle, 560, 110);
        // Online the menu is an overlay: the match goes on and this player's robot stops driving.
        overlayNote = Label(col, OverlayNoteText, 24, Dim, TextAnchor.MiddleCenter); Size(overlayNote, 560, 30);
        overlayNote.gameObject.name = "Overlay Note"; overlayNote.gameObject.SetActive(false);
        Btn(col, "CONTINUAR", () => mm.TogglePause(), 420, 84, true);
        Btn(col, "OPÇÕES", () => OpenOptions(pause), 420, 76, false);
        btnQuitMenu = Btn(col, "SAIR PARA O MENU", ToMenu, 420, 76, false, ghost: true).gameObject;
        btnLeaveMatch = Btn(col, "SAIR DA PARTIDA", LeaveMatchOnline, 420, 76, false, ghost: true).gameObject;   // online: the game doesn't stop
    }

    void BuildResult()
    {
        result = Stretch("Result", root);
        var shade = Img("Shade", result.transform, new Color(0, 0, 0, 0.45f)); Fill(shade.rectTransform);
        var panel = Img("Panel", result.transform, MenuBg, round).rectTransform; panel.sizeDelta = new Vector2(900, 700);
        var col = Column("Col", panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(820, 640), 18);
        resultTitle = Label(col, "VITÓRIA!", 92, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(resultTitle, 820, 150);
        resultSub = Label(col, "", 40, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(resultSub, 820, 60);
        resultInfo = Label(col, "", 28, Dim, TextAnchor.MiddleCenter); Size(resultInfo, 820, 80);
        btnNext = Btn(col, "PRÓXIMA PARTIDA", () => mm.NextTournamentMatch(), 480, 84, true).gameObject;
        var again = Btn(col, "JOGAR DE NOVO", () => mm.Rematch(), 480, 84, false); btnAgain = again.gameObject; btnAgainLabel = again.GetComponentInChildren<Text>();
        Btn(col, "MENU", ToMenu, 480, 72, false, ghost: true);
    }

    // OPÇÕES: volumes, screen shake. Every change is saved at once (Settings, PlayerPrefs).
    void BuildOptions()
    {
        options = Stretch("Options", root);
        var shade = Img("Shade", options.transform, new Color(0, 0, 0, 0.45f)); Fill(shade.rectTransform);
        var panel = Img("Panel", options.transform, MenuBg, round);
        var pr = panel.rectTransform; pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f); pr.sizeDelta = new Vector2(980, 680);
        var col = Column("Col", panel.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(880, 640), 10);
        var h = Label(col, "OPÇÕES", 64, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold); Size(h, 880, 90);
        // Opened from the online MENU overlay, the match is still going: say so here too.
        optionsNote = Label(col, OverlayNoteText, 24, Dim, TextAnchor.MiddleCenter); Size(optionsNote, 880, 30);
        optionsNote.gameObject.name = "Options Overlay Note"; optionsNote.gameObject.SetActive(false);
        Spacer(col, 6);
        Row(col, "Volume geral", () => Settings.Percent(GameConfig.volume), d => { GameConfig.volume = Settings.Step(GameConfig.volume, d); Settings.Save(); }, () => true);
        Row(col, "Música", () => Settings.Percent(Settings.Music), d => { Settings.Music = Settings.Step(Settings.Music, d); Settings.Save(); }, () => true);
        Row(col, "Efeitos", () => Settings.Percent(Settings.Effects), d => { Settings.Effects = Settings.Step(Settings.Effects, d); Settings.Save(); }, () => true);
        Row(col, "Tremor da tela", () => Settings.Shake ? "Ligado" : "Desligado", d => { Settings.Shake = !Settings.Shake; Settings.Save(); }, () => true);
        var hint = Label(col, "Tudo fica salvo para a próxima vez.", 24, Dim, TextAnchor.MiddleCenter); Size(hint, 880, 50);
        var buttons = RowGroup("Buttons", col, 880, 96, 24);
        Btn(buttons, "VOLTAR", BackFromOptions, 300, 84, false, ghost: true);
    }

    internal void OpenOptions(GameObject from)
    {
        optionsFrom = from;
        optionsNote.gameObject.SetActive(from == pause && mm && mm.OverlayOpen);
        from.SetActive(false); options.SetActive(true);
        RefreshSetup(); Select(options);
    }

    // VOLTAR and Esc: back to the title, or to the pause menu if the match is still paused / the overlay open.
    internal void BackFromOptions()
    {
        if (!OptionsOpen) return;
        options.SetActive(false); optionsClosedFrame = Time.frameCount;
        bool toPause = optionsFrom == pause;
        optionsFrom = null;
        if (toPause && (mm.state == MatchManager.State.Paused || mm.OverlayOpen)) { pause.SetActive(true); Select(pause); }
        else if (toPause) Refresh();
        else if (mm.state == MatchManager.State.Menu) { title.SetActive(true); Select(title); }
    }

    // ---- behaviour ---------------------------------------------------------------------------

    internal void OpenSetup(GameConfig.Players p)
    {
        GameConfig.players = p;
        if (p == GameConfig.Players.Two) GameConfig.kind = GameConfig.Kind.QuickMatch;
        title.SetActive(false); setup.SetActive(true);
        RefreshSetup(); Select(setup);
    }

    void Play()
    {
        if (GameConfig.kind == GameConfig.Kind.Tournament) GameConfig.stage = 0;
        if (!GameConfig.WithinBudget(true) || !GameConfig.WithinBudget(false)) return;
        setup.SetActive(false); robots.SetActive(false);
        mm.StartMatch();
    }

    void ToMenu()
    {
        if (NetSession.IsClient) { NetSession.Instance.Shutdown(); mm.QuitToMenu(); online.SetActive(true); RefreshOnline(); return; }
        mm.QuitToMenu();
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    internal void RefreshSetup()
    {
        bool one = GameConfig.players == GameConfig.Players.One;
        setupHeader.text = NetSession.IsHost ? "ONLINE · ANFITRIÃO" : one ? "1 JOGADOR" : "2 JOGADORES";
        foreach (var r in rows) { r.row.SetActive(r.visible()); r.value.text = r.get(); }
        foreach (var d in dyn) { d.text.gameObject.SetActive(d.visible()); d.text.text = d.get(); }
        bool ok = GameConfig.WithinBudget(true) && GameConfig.WithinBudget(false);
        if (startButton) { startButton.interactable = ok && (!NetSession.IsHost || NetSession.PeerConnected); startButton.gameObject.SetActive(!NetSession.IsClient); }
        foreach (var sb in slotButtons)
            foreach (var b in sb.buttons) b.interactable = !NetSession.Online || (NetSession.IsHost ? sb.blue : !sb.blue);
        if (NetSession.IsHost && NetSession.Instance) NetSession.Instance.SendConfig();
        if (robotsHint) robotsHint.text = NetSession.IsClient ? "Arena: " + ArenaTheme.Names[GameConfig.arena] + " · " + GameConfig.FormatName + " · aguardando o anfitrião começar…"
            : !ok ? "Um time passou do limite de peso: troque um robô mais pesado."
            : GameConfig.players == GameConfig.Players.One ? "Espaço: usar a ferramenta (Trator e Ímã são passivos)"
            : "Ferramenta: AZUL Espaço · VERMELHO Enter (Trator e Ímã são passivos)";
        bool tour = one && GameConfig.kind == GameConfig.Kind.Tournament;
        ladderText.gameObject.SetActive(tour);
        if (tour)
        {
            var parts = new List<string>();
            foreach (var s in GameConfig.Ladder) parts.Add(ArenaTheme.Names[s.arena] + " (" + GameConfig.Name(s.diff) + ")");
            ladderText.text = "3 partidas: " + string.Join("  →  ", parts);
        }
        bool three = GameConfig.RobotsPerTeam > 1;   // a team with teammates: switch keys
        setupHint.text = one ? "Você é o AZUL · dirija com W A S D ou as setas" + (three ? " · Tab troca de robô" : "")
                             : three ? "AZUL: W A S D, troca com Tab  ·  VERMELHO: setas, troca com Shift direito"
                                     : "AZUL (embaixo): W A S D    ·    VERMELHO (em cima): setas";
    }

    void Refresh()
    {
        var s = mm.state;
        bool menu = s == MatchManager.State.Menu;
        if ((menu || s == MatchManager.State.Result) && mm.OverlayOpen) mm.CloseOverlay();
        if (menu)
        {
            if (NetSession.LastDropReason != "") ShowDropReason();
            else if (NetSession.Online && NetSession.PeerConnected)
            {
                if (!setup.activeSelf && !robots.activeSelf)
                {
                    var screen = NetSession.IsHost ? setup : robots;
                    screen.SetActive(true); RefreshSetup(); Select(screen);
                }
            }
            else if (!setup.activeSelf && !robots.activeSelf && !online.activeSelf && !OptionsOpen) { title.SetActive(true); Select(title); }
        }
        else { title.SetActive(false); setup.SetActive(false); robots.SetActive(false); online.SetActive(false); }
        hud.SetActive(!menu);
        bool overlay = mm.OverlayOpen;   // online "pause": a menu over the running game
        bool pauseWasOpen = pause.activeSelf, resultWasOpen = result.activeSelf;
        bool pauseUp = s == MatchManager.State.Paused || overlay;
        if (OptionsOpen && optionsFrom == pause && !pauseUp) { options.SetActive(false); optionsFrom = null; }   // the match ended under OPÇÕES
        bool underOptions = OptionsOpen && optionsFrom == pause;
        pause.SetActive(pauseUp && !underOptions);
        pauseTitle.text = overlay ? "MENU" : "PAUSADO";
        overlayNote.gameObject.SetActive(overlay);
        pausePanel.sizeDelta = new Vector2(620, overlay ? 570 : 520);
        btnQuitMenu.SetActive(!NetSession.Online); btnLeaveMatch.SetActive(NetSession.Online);
        hudHint.text = NetSession.Online ? "Esc: menu" : "Esc: pausar";
        result.SetActive(s == MatchManager.State.Result);
        if (!underOptions && (s == MatchManager.State.Paused || overlay && !pauseWasOpen)) Select(pause);
        if (s == MatchManager.State.Result) { FillResult(); Select(result); }
        // Space and Enter are Submit and also the tool keys: a player still tapping their tool
        // must not restart or leave by accident, so these buttons wait a moment.
        if (s == MatchManager.State.Result && !resultWasOpen) GuardSubmit(result);
        if (overlay && !pauseWasOpen) GuardSubmit(pause);
        if (s == MatchManager.State.Countdown && bannerUntil - Time.unscaledTime < 1f || s == MatchManager.State.Result || menu) { bannerUntil = 0; foreach (var b in banners) b.text.text = ""; }   // a banner under 1 s old (MORTE SÚBITA!) stays
        LayoutViews();
    }

    // 2P on one screen: red's view on top, blue's below (online and 1P: one full-screen view).
    static bool Split => GameConfig.players == GameConfig.Players.Two && !NetSession.Online;

    Rect CamRect(MatchManager.Team t, Rect fallback)
    {
        var team = mm ? mm.TeamRobots(t) : null; if (team == null) return fallback;
        var r = team[Mathf.Clamp(mm.HumanIndex(t), 0, team.Length - 1)];
        var cam = r ? r.GetComponentInChildren<Camera>(true) : null;
        return cam && cam.rect.height < 0.99f ? cam.rect : fallback;
    }

    // Banners and countdowns go inside each view. The scoreboard sits at the top, or in 2P on the
    // split line, smaller, so the top of both views is free for the banners.
    void LayoutViews()
    {
        views = Split ? new[] { CamRect(MatchManager.Team.Red, new Rect(0, 0.5f, 1, 0.5f)), CamRect(MatchManager.Team.Blue, new Rect(0, 0, 1, 0.5f)) }
                      : new[] { new Rect(0, 0, 1, 1) };
        for (int i = 0; i < countTexts.Length; i++)
        {
            var ct = countTexts[i]; bool on = i < views.Length;
            if (ct.gameObject.activeSelf != on) ct.gameObject.SetActive(on);
            if (!on) { ct.text = ""; continue; }
            Band(ct.rectTransform, views[i], 0.3f, 0.6f);
            ct.fontSize = views.Length > 1 ? 140 : 220;
        }
        for (int i = views.Length; i < banners.Length; i++) { banners[i].text.text = ""; banners[i].plate.gameObject.SetActive(false); }
        if (views.Length > 1)
        {
            board.anchorMin = board.anchorMax = new Vector2(0.5f, views[1].yMax);
            board.pivot = new Vector2(0.5f, 0.5f);
            board.anchoredPosition = Vector2.zero;
            board.localScale = Vector3.one * BoardScale2P;   // 80 high
        }
        else
        {
            board.anchorMin = board.anchorMax = new Vector2(0.5f, 1f);
            board.pivot = new Vector2(0.5f, 1f);
            board.anchoredPosition = new Vector2(0, -18);
            board.localScale = Vector3.one;
        }
        // At 0.68 scale the board's small text would draw at ~12 px: in 2P its fonts grow so the
        // tags and the period line stay at 18 px on screen (brand minimum for HUD tags).
        bool small = views.Length > 1;
        int tagSize = small ? Mathf.CeilToInt(18f / BoardScale2P) : 18;
        redTag.fontSize = blueTag.fontSize = tagSize;
        periodText.fontSize = small ? Mathf.CeilToInt(19f / BoardScale2P) : 20;
        clockText.fontSize = small ? 52 : 58;
        redScore.fontSize = blueScore.fontSize = small ? 62 : 70;
        redScore.rectTransform.offsetMin = blueScore.rectTransform.offsetMin = new Vector2(0, small ? 26 : 18);
        periodText.rectTransform.offsetMin = new Vector2(0, small ? 24 : 30);
        // Team tags in the 2P views, in the outer corner opposite the chip (off the split line).
        for (int t = 0; t < 2; t++)
        {
            var tag = viewTags[t]; if (tag == null) continue;
            bool on = small && !NetSession.Online;
            if (tag.gameObject.activeSelf != on) tag.gameObject.SetActive(on);
            if (!on) continue;
            var v = views[t];   // [0] red on top, [1] blue below
            bool top = t == 0;
            tag.anchorMin = tag.anchorMax = new Vector2(v.xMax, top ? v.yMax : v.y);
            tag.pivot = new Vector2(1, top ? 1 : 0);
            tag.anchoredPosition = new Vector2(-24, top ? -20 : 64);   // blue: above the Esc hint
        }
    }

    public const float BoardScale2P = 0.68f;
    public RectTransform ViewTag(MatchManager.Team t) => viewTags[(int)t];   // tests

    // A band of view v, from lo to hi of its height.
    static void Band(RectTransform rt, Rect v, float lo, float hi)
    {
        rt.anchorMin = new Vector2(v.xMin, v.y + v.height * lo); rt.anchorMax = new Vector2(v.xMax, v.y + v.height * hi);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    void FillResult()
    {
        bool one = GameConfig.players == GameConfig.Players.One;
        bool blueWon = mm.matchWinner == MatchManager.Team.Blue;
        if (NetSession.Online)
        {
            bool won = blueWon == NetSession.IsHost;
            resultTitle.text = won ? "VITÓRIA!" : "DERROTA";
            resultTitle.color = blueWon ? MatchManager.BlueColor : MatchManager.RedColor;
        }
        else if (one)
        {
            resultTitle.text = mm.TournamentWon ? "CAMPEÃO!" : blueWon ? "VITÓRIA!" : "DERROTA";
            resultTitle.color = blueWon ? MatchManager.BlueColor : MatchManager.RedColor;
        }
        else
        {
            resultTitle.text = blueWon ? "AZUL VENCE!" : "VERMELHO VENCE!";
            resultTitle.color = blueWon ? MatchManager.BlueColor : MatchManager.RedColor;
        }
        // Blue first, like the HUD and the jumbotron.
        resultSub.text = one && !NetSession.Online ? "Períodos: Você " + mm.periodsBlue + " x " + mm.periodsRed + " Computador"
                                                   : "Períodos: AZUL " + mm.periodsBlue + " x " + mm.periodsRed + " VERMELHO";
        bool tour = one && GameConfig.kind == GameConfig.Kind.Tournament;
        if (tour)
        {
            var st = GameConfig.Ladder[GameConfig.stage];
            resultInfo.text = mm.TournamentWon ? "Você venceu as 3 partidas do torneio!"
                : "Torneio · partida " + (GameConfig.stage + 1) + " de " + GameConfig.Ladder.Length + " · " + ArenaTheme.Names[st.arena] + " (" + GameConfig.Name(st.diff) + ")";
        }
        else resultInfo.text = one ? ArenaTheme.Names[GameConfig.arena] + " · " + GameConfig.Name(GameConfig.difficulty) : ArenaTheme.Names[GameConfig.arena];
        btnNext.SetActive(mm.TournamentNextAvailable && !NetSession.Online);
        btnAgain.SetActive(!mm.TournamentWon && !NetSession.IsClient);
        btnAgainLabel.text = tour && !blueWon ? "TENTAR DE NOVO" : "JOGAR DE NOVO";
    }

    public string BannerText => banners[0] != null ? banners[0].text.text : "";   // tests

    public const float SubmitGuardTime = 0.8f;
    float guardUntil;
    void GuardSubmit(GameObject screen)
    {
        if (!screen.TryGetComponent(out CanvasGroup g)) g = screen.AddComponent<CanvasGroup>();
        g.interactable = false;
        guardUntil = Time.unscaledTime + SubmitGuardTime;
    }
    void ReleaseGuard()
    {
        if (guardUntil <= 0f || Time.unscaledTime < guardUntil) return;
        guardUntil = 0f;
        foreach (var screen in new[] { result, pause }) if (screen.TryGetComponent(out CanvasGroup g)) g.interactable = true;
    }

    // Graxa #050F1F at 88 %: white text on it is about 18:1.
    static readonly Color BannerInk = new Color(0.02f, 0.059f, 0.122f, 0.88f);
    Color bannerColor = Color.white;
    public bool BannerOnPlate => banners[0] != null && banners[0].plate.gameObject.activeSelf;    // tests
    public Color BannerTextColor => banners[0] != null ? banners[0].text.color : Color.clear;
    public Color BannerBarColor => banners[0] != null ? banners[0].bar.color : Color.clear;
    public RectTransform BannerRect => banners[0] != null ? banners[0].plate.rectTransform : null;
    // Per view (2P split: [0] red on top, [1] blue below).
    public int ViewCount => views.Length;
    public Rect ViewRect(int i) => views[i];
    public RectTransform BannerPlate(int i) => banners[i].plate.rectTransform;
    public string BannerTextIn(int i) => banners[i].plate.gameObject.activeSelf ? banners[i].text.text : "";
    // A menu is over the match HUD: pause, the online overlay, or OPÇÕES opened from them.
    bool MenuCovers => pause.activeSelf || OptionsOpen && optionsFrom == pause;
    // Tests: a banner plate or text, or a countdown number, is drawn right now.
    public bool BannersOrCountdownVisible
    {
        get
        {
            for (int i = 0; i < banners.Length; i++)
                if (banners[i].plate.gameObject.activeInHierarchy || banners[i].text.enabled && banners[i].text.text != "" && banners[i].text.gameObject.activeInHierarchy) return true;
            foreach (var ct in countTexts) if (ct.enabled && ct.text != "" && ct.gameObject.activeInHierarchy) return true;
            return false;
        }
    }
    public RectTransform CountdownRect(int i) => countTexts[i].rectTransform;
    public RectTransform ScoreboardRect => board;
    public RectTransform ChipRect(MatchManager.Team t) => chips[(int)t].rt;

    // Full screen: shouts (GOL!, VALENDO!, MORTE SÚBITA!) in the middle band; the DISCO FORA note is
    // smaller and higher, in the top third, so the puck on the face-off spot stays in sight.
    // 2P split: each view gets its own banner in its upper band, above the net and the puck (the
    // goal view frames the net in the middle of the view), smaller to fit the half-height view.
    void SetBannerBand(BannerView b, Rect v, bool note)
    {
        bool full = v.height > 0.99f;
        float lo = full ? (note ? 0.70f : 0.55f) : 0.62f, hi = full ? (note ? 0.85f : 0.75f) : 0.82f;   // 2P: clear of the board on the split line
        Band(b.text.rectTransform, v, lo, hi);
        b.text.fontSize = full ? (note ? 72 : 110) : (note ? 48 : 64);
    }

    void ShowBanner(string text, Color c)
    {
        bool note = text == MatchManager.PuckOutText;
        LayoutViews();
        bannerColor = c; bannerUntil = Time.unscaledTime + 2f;
        for (int i = 0; i < views.Length; i++)
        {
            var b = banners[i]; var v = views[i];
            SetBannerBand(b, v, note);
            b.text.text = text; b.text.color = Color.white;
            // The plate hugs the text: 48 px each side, a little room below for the bar.
            var tr = b.text.rectTransform; var p = b.plate.rectTransform;
            p.anchorMin = p.anchorMax = new Vector2(v.center.x, (tr.anchorMin.y + tr.anchorMax.y) / 2f);
            p.pivot = new Vector2(0.5f, 0.5f);
            p.sizeDelta = new Vector2(b.text.preferredWidth + 96f, b.text.fontSize * 1.2f + 36f);
            p.anchoredPosition = new Vector2(0, -6f);
            b.plate.gameObject.SetActive(true);
        }
    }

    void Update()
    {
        if (mm == null || hud == null) return;
        ReleaseGuard();
        if (hud.activeSelf)
        {
            redScore.text = mm.GoalsRed.ToString();
            blueScore.text = mm.GoalsBlue.ToString();
            int secs = Mathf.CeilToInt(mm.clock);
            clockText.text = mm.suddenDeath ? "∞" : (secs / 60) + ":" + (secs % 60).ToString("00");
            clockText.color = !mm.suddenDeath && mm.clock < 10f && mm.state == MatchManager.State.Playing ? new Color(1f, 0.75f, 0.2f) : Color.white;
            periodText.text = mm.suddenDeath ? "MORTE SÚBITA" : "PERÍODO " + Mathf.Max(1, mm.period) + " DE 3";
            for (int i = 0; i < 2; i++)
            {
                redDots[i].color = i < mm.periodsRed ? MatchManager.RedColor : new Color(1, 1, 1, 0.18f);
                blueDots[i].color = i < mm.periodsBlue ? MatchManager.BlueColor : new Color(1, 1, 1, 0.18f);
            }

            string count = ""; float countScale = 1f;
            if (mm.state == MatchManager.State.Countdown)
            {
                float len = mm.CountdownLength;   // 3 s, or 2 s for a face-off after DISCO FORA
                int n = Mathf.CeilToInt(len - mm.stateTime);
                count = n > 0 ? n.ToString() : "";
                countScale = 1f + 0.35f * ((len - mm.stateTime) % 1f);
            }
            // The pause menu, the online MENU overlay and OPÇÕES over them hide the banners and the
            // countdown (a VALENDO! plate showed through the overlay panel); they keep running
            // underneath and come back when the menu closes.
            bool covered = MenuCovers;
            for (int i = 0; i < views.Length; i++)
            {
                countTexts[i].text = count; countTexts[i].transform.localScale = Vector3.one * countScale;
                if (countTexts[i].enabled == covered) countTexts[i].enabled = !covered;
            }

            float left = bannerUntil - Time.unscaledTime;
            float a = Mathf.Clamp01(left / 0.4f);
            for (int i = 0; i < banners.Length; i++)
            {
                var b = banners[i];
                if (left <= 0 || i >= views.Length) b.text.text = "";
                else
                {
                    b.text.color = new Color(1, 1, 1, a);
                    b.plate.color = new Color(BannerInk.r, BannerInk.g, BannerInk.b, BannerInk.a * a);
                    b.bar.color = new Color(bannerColor.r, bannerColor.g, bannerColor.b, a);
                }
                bool on = b.text.text != "" && !covered;
                if (b.plate.gameObject.activeSelf != on) b.plate.gameObject.SetActive(on);
                if (b.text.enabled == covered) b.text.enabled = !covered;
            }

            UpdateChip(chips[0], MatchManager.Team.Red); UpdateChip(chips[1], MatchManager.Team.Blue);
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (OptionsOpen) BackFromOptions();
            else if (setup.activeSelf) BackFromSetup();
            else if (robots.activeSelf) BackFromRobots();
            else if (online.activeSelf && !ipField.isFocused) BackFromOnline();
        }
        if (Input.GetButtonDown(NavX) || Input.GetButtonDown(NavY) || Input.GetButtonDown("Submit")) RestoreSelection();
    }

    // A mouse click on empty space clears the selection; the next menu key brings it back.
    internal void RestoreSelection()
    {
        var es = EventSystem.current; if (!es) return;
        var cur = es.currentSelectedGameObject;
        if (cur && cur.activeInHierarchy) return;
        foreach (var screen in new[] { options, pause, result, robots, setup, online, title })
            if (screen.activeSelf) { Select(screen); return; }
    }

    // ---- small UI kit ------------------------------------------------------------------------

    void Row(Transform parent, string label, Func<string> get, Action<int> change, Func<bool> visible, float width = 880)
    {
        var bg = Img(label, parent, Panel2, round);
        var le = bg.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = width; le.preferredHeight = 64;
        var l = Label(bg.transform, label, 32, Color.white, TextAnchor.MiddleLeft); Fill(l.rectTransform); l.rectTransform.offsetMin = new Vector2(28, 0);
        Text value = null;
        var minus = Btn(bg.transform, "‹", () => { change(-1); RefreshSetup(); }, 64, 56, false);
        var plus = Btn(bg.transform, "›", () => { change(+1); RefreshSetup(); }, 64, 56, false);
        Anchor(minus.GetComponent<RectTransform>(), new Vector2(1, 0.5f), new Vector2(-330, 0));
        Anchor(plus.GetComponent<RectTransform>(), new Vector2(1, 0.5f), new Vector2(-46, 0));
        value = Label(bg.transform, get(), 32, Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
        Anchor(value.rectTransform, new Vector2(1, 0.5f), new Vector2(-188, 0)); value.rectTransform.sizeDelta = new Vector2(220, 60);
        rows.Add((bg.gameObject, value, get, visible));
    }

    Button Btn(Transform parent, string text, Action onClick, float w, float h, bool primary, bool ghost = false)
    {
        var img = Img(text + " Button", parent, primary ? Accent : ghost ? new Color(1, 1, 1, 0.10f) : new Color(0.20f, 0.28f, 0.42f, 1f), round);
        img.rectTransform.sizeDelta = new Vector2(w, h);
        var le = img.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = w; le.preferredHeight = h;
        var b = img.gameObject.AddComponent<Button>();
        var cb = b.colors; cb.normalColor = new Color(0.80f, 0.80f, 0.80f); cb.highlightedColor = Color.white; cb.selectedColor = Color.white;
        cb.pressedColor = new Color(0.7f, 0.7f, 0.7f); cb.colorMultiplier = 1f; cb.fadeDuration = 0.08f; b.colors = cb;
        b.onClick.AddListener(() => onClick());
        // Keyboard focus: a 4 px ring (white on the cyan primary button, Ciano Painel on the others).
        var ring = img.gameObject.AddComponent<Outline>(); ring.effectColor = primary ? Color.white : Accent; ring.effectDistance = new Vector2(4, -4); ring.useGraphicAlpha = false;
        img.gameObject.AddComponent<SelectionRing>().ring = ring; ring.enabled = false;
        var t = Label(img.transform, text, h > 70 ? 34 : 30, primary ? new Color(0.02f, 0.06f, 0.12f) : Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
        Fill(t.rectTransform);
        return b;
    }

    Image Dot(Transform parent, Vector2 anchor)
    {
        var d = Img("Dot", parent, Color.white, circle);
        d.type = Image.Type.Simple;
        Anchor(d.rectTransform, anchor, Vector2.zero); d.rectTransform.sizeDelta = new Vector2(16, 16);
        return d;
    }

    Text Label(Transform parent, string text, int size, Color color, TextAnchor align, FontStyle style = FontStyle.Normal)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = font; t.fontSize = size; t.color = color; t.alignment = align; t.fontStyle = style; t.text = text;
        t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false;
        return t;
    }

    Image Img(string name, Transform parent, Color color, Sprite sprite = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var i = go.GetComponent<Image>(); i.color = color;
        if (sprite) { i.sprite = sprite; i.type = Image.Type.Sliced; }
        return i;
    }

    Transform Column(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 size, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform; rt.anchorMin = rt.anchorMax = anchor; rt.pivot = pivot; rt.sizeDelta = size; rt.anchoredPosition = Vector2.zero;
        var v = go.GetComponent<VerticalLayoutGroup>(); v.spacing = spacing; v.childAlignment = TextAnchor.MiddleCenter;
        v.childControlWidth = v.childControlHeight = true; v.childForceExpandWidth = v.childForceExpandHeight = false;
        return go.transform;
    }

    Transform RowGroup(string name, Transform parent, float w, float h, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        var le = go.GetComponent<LayoutElement>(); le.preferredWidth = w; le.preferredHeight = h;
        var g = go.GetComponent<HorizontalLayoutGroup>(); g.spacing = spacing; g.childAlignment = TextAnchor.MiddleCenter;
        g.childControlWidth = g.childControlHeight = true; g.childForceExpandWidth = g.childForceExpandHeight = false;
        return go.transform;
    }

    static void Spacer(Transform parent, float h)
    {
        var go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
        go.transform.SetParent(parent, false); go.GetComponent<LayoutElement>().preferredHeight = h;
    }

    static void Size(Text t, float w, float h) { var le = t.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = w; le.preferredHeight = h; }

    GameObject Stretch(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        Fill((RectTransform)go.transform); go.SetActive(false);
        return go;
    }

    static void Fill(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }
    static void Anchor(RectTransform rt, Vector2 anchor, Vector2 pos) { rt.anchorMin = rt.anchorMax = anchor; rt.anchoredPosition = pos; }

    static void Select(GameObject screen)
    {
        var es = EventSystem.current; if (!es) return;
        var b = screen.GetComponentInChildren<Button>();
        es.SetSelectedGameObject(null);   // re-selecting the same button sends no select event, and its ring was hidden
        es.SetSelectedGameObject(b ? b.gameObject : null);
    }

    static Sprite MakeRound(int size, int r)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, r, size - r), cy = Mathf.Clamp(y + 0.5f, r, size - r);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d + 0.5f) * 255));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
    }
}
