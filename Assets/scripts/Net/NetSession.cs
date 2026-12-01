using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

// Online play: one player hosts (blue), the other joins (red). Two ways to connect:
//   - join code (Unity Relay): works over the internet through any router, no port forwarding;
//   - direct IP (same network, or port 7777 forwarded).
// The host runs the whole game (physics, AI, rules); the joiner sends its keys and robot picks
// and shows the host's snapshots. Netcode for GameObjects is only the connection layer here:
// everything travels as named messages, so the scene needs no NetworkObjects.
public class NetSession : MonoBehaviour
{
    public enum Role { Offline, Host, Client }
    public static Role role { get; private set; } = Role.Offline;
    public static bool Online => role != Role.Offline;
    public static bool IsHost => role == Role.Host;
    public static bool IsClient => role == Role.Client;
    public static NetSession Instance { get; private set; }

    public const ushort Port = 7777;
    public static string Status = "";
    public static bool StatusIsError { get; private set; }     // the status is a problem: the online screen shows it in Centelha
    public static void SetStatus(string text, bool error = false) { Status = text; StatusIsError = error; }
    public static string LastDropReason = "";   // set when the other player left or the link dropped; the menu shows it on the online screen
    public static string JoinCode { get; private set; } = "";   // host via Relay: share this
    public static bool Busy { get; private set; }               // signing in / allocating
    public static bool Connecting => Busy || IsClient && !PeerConnected;   // the online screen shows CANCELAR
    public static bool PeerConnected { get; internal set; }   // host: a player joined / client: connected to the host
    public static int SnapshotsReceived { get; private set; }
    public static event Action Changed;                       // UI refresh

    // Host: the joiner's keys.
    public readonly RemoteInput Remote = new RemoteInput();
    // The joiner sends its keys every physics step (50/s). If they stop arriving (a network
    // hiccup before the disconnect is noticed), the robot lets go instead of driving on the last
    // keys it got.
    public class RemoteInput : IRobotInput
    {
        public const float StaleAfter = 0.5f;   // seconds without an input message
        float drive, turn; bool action; float at = float.NegativeInfinity;
        bool Fresh => Time.realtimeSinceStartup - at <= StaleAfter;
        public float Drive => Fresh ? drive : 0f;
        public float Turn => Fresh ? turn : 0f;
        public bool Action => Fresh && action;
        public void Set(float d, float t, bool a) { drive = d; turn = t; action = a; at = Time.realtimeSinceStartup; }
    }

    NetworkManager nm; UnityTransport transport;
    ulong peer;
    int fixedCount; byte switchSeq;
    bool clientInMatch;
    int attempt;          // a Relay call that comes back after CANCELAR (or a newer attempt) is dropped
    bool joinedByIp;      // a client that never connected: "nobody answered" (IP) or "check the code"

    const string MsgConfig = "hk.cfg", MsgPick = "hk.pick", MsgInput = "hk.in", MsgSnap = "hk.snap", MsgEvent = "hk.ev", MsgSwitch = "hk.sw";

    // Tests: host and joiner can't both run in one process, so a test sets a role by hand and
    // catches what would go out (message name + bytes) here instead of the network.
    public static Action<string, byte[]> TestOutbox;
    public static void SetTestRole(Role r, bool peerConnected) { role = r; PeerConnected = peerConnected; }

    void Send(string msg, ulong to, FastBufferWriter w, NetworkDelivery d)
    {
        if (TestOutbox != null) { TestOutbox(msg, w.ToArray()); return; }
        if (nm == null || !nm.IsListening) return;
        nm.CustomMessagingManager.SendNamedMessage(msg, to, w, d);
    }

    void Awake() { Instance = this; }
    void OnDestroy()
    {
        if (Instance != this) return;
        Shutdown(); Instance = null;
        if (nm) Destroy(nm.gameObject);
    }

    // ---- connect ------------------------------------------------------------------------------

    NetworkManager Manager()
    {
        if (nm) return nm;
        if (NetworkManager.Singleton) Destroy(NetworkManager.Singleton.gameObject);   // a stale one from an earlier scene load
        // NetworkManager must be a root object, and its config must exist before it wakes up
        // (built inactive, configured, then activated).
        var go = new GameObject("Network");
        go.SetActive(false);
        transport = go.AddComponent<UnityTransport>();
        nm = go.AddComponent<NetworkManager>();
        nm.NetworkConfig = new NetworkConfig { NetworkTransport = transport, ConnectionApproval = true, EnableSceneManagement = false };
        go.SetActive(true);
        nm.ConnectionApprovalCallback = (req, resp) => { resp.Approved = !PeerConnected; resp.CreatePlayerObject = false; resp.Reason = PeerConnected ? FullText : ""; };
        nm.OnClientConnectedCallback += OnConnected;
        nm.OnClientDisconnectCallback += OnDisconnected;
        return nm;
    }

    public bool Host()
    {
        Shutdown();
        var m = Manager();
        transport.SetConnectionData("0.0.0.0", Port, "0.0.0.0");   // (also clears a previous Relay setup)
        if (!m.StartHost()) { SetStatus(PortBusyText, true); Changed?.Invoke(); return false; }
        role = Role.Host; Register();
        SetStatus("Aguardando um jogador na rede (porta " + Port + "). Passe este IP para o outro jogador.");
        Changed?.Invoke();
        return true;
    }

    // ---- Relay (join codes) --------------------------------------------------------------------

    static async System.Threading.Tasks.Task SignIn()
    {
        if (Unity.Services.Core.UnityServices.State != Unity.Services.Core.ServicesInitializationState.Initialized)
            await Unity.Services.Core.UnityServices.InitializeAsync();
        var auth = Unity.Services.Authentication.AuthenticationService.Instance;
        if (!auth.IsSignedIn) await auth.SignInAnonymouslyAsync();
    }

    public async void HostWithCode()
    {
        if (Busy) return;
        Shutdown(); Busy = true; JoinCode = "";
        int my = ++attempt;
        SetStatus("Criando a partida…"); Changed?.Invoke();
        try
        {
            await SignIn();
            if (my != attempt) return;
            var alloc = await Unity.Services.Relay.RelayService.Instance.CreateAllocationAsync(1);
            if (my != attempt) return;
            var code = await Unity.Services.Relay.RelayService.Instance.GetJoinCodeAsync(alloc.AllocationId);
            if (my != attempt) return;
            var m = Manager();
            transport.SetRelayServerData(Unity.Services.Relay.Models.AllocationUtils.ToRelayServerData(alloc, "dtls"));
            if (!m.StartHost()) throw new Exception("não foi possível iniciar");
            role = Role.Host; Register(); JoinCode = code;
            SetStatus("Aguardando um jogador. Passe este código para o outro jogador.");
        }
        catch (Exception e)
        {
            if (my != attempt) return;
            SetStatus(ErrorText(e, hosting: true), true); Debug.LogWarning("Relay host: " + e);
        }
        Busy = false; Changed?.Invoke();
    }

    public async void JoinWithCode(string code)
    {
        if (Busy) return;
        code = (code ?? "").Trim().ToUpperInvariant();
        Shutdown(); Busy = true; joinedByIp = false;
        int my = ++attempt;
        SetStatus("Entrando com o código " + code + "…"); Changed?.Invoke();
        try
        {
            await SignIn();
            if (my != attempt) return;
            var join = await Unity.Services.Relay.RelayService.Instance.JoinAllocationAsync(code);
            if (my != attempt) return;
            var m = Manager();
            transport.SetRelayServerData(Unity.Services.Relay.Models.AllocationUtils.ToRelayServerData(join, "dtls"));
            if (!m.StartClient()) throw new Exception("StartClient");
            role = Role.Client; Register();
            SetStatus("Conectando…");
        }
        catch (Exception e)
        {
            if (my != attempt) return;
            SetStatus(ErrorText(e, hosting: false), true); Debug.LogWarning("Relay join: " + e);
        }
        Busy = false; Changed?.Invoke();
    }

    // ---- what the player reads when something fails (PT-BR, and what to do next) ---------------

    public const string EmptyCodeText = "Digite o código que o anfitrião mostrou (6 letras e números).";
    public const string CodeNotFoundText = "Código não encontrado. Confira as 6 letras com o anfitrião e tente de novo.";
    public const string NoInternetText = "Sem conexão com a internet. Confira o Wi-Fi e tente de novo.";
    public const string HostFailedText = "Não deu para criar a partida agora. Tente de novo em alguns segundos.";
    public const string JoinFailedText = "Não deu para conectar. Confira o código e tente de novo.";
    public const string BadIpText = "IP inválido. Use o formato 192.168.0.10, ou entre com o código.";
    public const string PortBusyText = "A porta 7777 está em uso. Feche outra cópia do jogo ou use HOSPEDAR (CÓDIGO).";
    public const string IpTimeoutText = "Ninguém respondeu nesse IP. Confira se o anfitrião clicou em HOSPEDAR NA REDE.";
    public const string FullText = "Essa partida já tem dois jogadores.";
    public const string HostLeftText = "O anfitrião saiu da partida. Peça um código novo (ou o IP) e entre de novo.";
    public const string CancelledText = "Cancelado.";

    // A Relay / Services exception as a PT-BR message. The exception text itself only goes to the log.
    public static string ErrorText(Exception e, bool hosting)
    {
        for (var x = e; x != null; x = x.InnerException)
        {
            if (x is Unity.Services.Relay.RelayServiceException rx)
            {
                var r = rx.Reason;
                if (!hosting && (r == Unity.Services.Relay.RelayExceptionReason.JoinCodeNotFound || r == Unity.Services.Relay.RelayExceptionReason.AllocationNotFound
                    || r == Unity.Services.Relay.RelayExceptionReason.EntityNotFound || r == Unity.Services.Relay.RelayExceptionReason.InvalidArgument
                    || r == Unity.Services.Relay.RelayExceptionReason.InvalidRequest)) return CodeNotFoundText;
                if (r == Unity.Services.Relay.RelayExceptionReason.NetworkError || r == Unity.Services.Relay.RelayExceptionReason.RequestTimeOut
                    || r == Unity.Services.Relay.RelayExceptionReason.GatewayTimeout) return NoInternetText;
            }
            else if (x is Unity.Services.Core.RequestFailedException rf
                && (rf.ErrorCode == Unity.Services.Core.CommonErrorCodes.TransportError || rf.ErrorCode == Unity.Services.Core.CommonErrorCodes.Timeout)) return NoInternetText;
            else if (x is System.Net.Sockets.SocketException || x is System.Net.WebException) return NoInternetText;
        }
        return hosting ? HostFailedText : JoinFailedText;
    }

    // Join field: an IP address joins directly, anything else is a join code. A pasted "a / b" or
    // "ip porta" keeps its first part; an empty field says what to type instead of calling Relay.
    public void JoinAuto(string text)
    {
        text = JoinFieldText(text);
        if (text == "") { Shutdown(); SetStatus(EmptyCodeText, true); Changed?.Invoke(); return; }
        if (System.Net.IPAddress.TryParse(text, out _)) Join(text); else JoinWithCode(text);
    }

    public static string JoinFieldText(string text)
    {
        text = (text ?? "").Trim();
        int cut = text.IndexOfAny(new[] { ' ', '/', '\t' });
        return cut >= 0 ? text.Substring(0, cut) : text;
    }

    public bool Join(string ip)
    {
        Shutdown();
        ip = (ip ?? "").Trim();
        if (!System.Net.IPAddress.TryParse(ip, out _)) { SetStatus(BadIpText, true); Changed?.Invoke(); return false; }
        var m = Manager();
        transport.SetConnectionData(ip, Port);
        if (!m.StartClient()) { SetStatus(IpTimeoutText, true); Changed?.Invoke(); return false; }
        role = Role.Client; Register(); joinedByIp = true;
        SetStatus("Conectando a " + ip + "…");
        Changed?.Invoke();
        return true;
    }

    // CANCELAR on the online screen: stop whatever is going on (a Relay call in flight, a client
    // waiting for the host, a host waiting for a player).
    public void Cancel()
    {
        attempt++; Busy = false;
        Shutdown();
        SetStatus(CancelledText);
        Changed?.Invoke();
    }

    public void Shutdown()
    {
        if (nm && (nm.IsListening || nm.ShutdownInProgress)) nm.Shutdown();
        bool wasClient = IsClient;
        role = Role.Offline; PeerConnected = false; clientInMatch = false; SnapshotsReceived = 0; JoinCode = ""; LastDropReason = "";
        if (wasClient && MatchManager.Instance) MatchManager.Instance.SetRemoteView(false);
        Changed?.Invoke();
    }

    void Register()
    {
        var cm = nm.CustomMessagingManager;
        cm.RegisterNamedMessageHandler(MsgConfig, OnConfig);
        cm.RegisterNamedMessageHandler(MsgPick, OnPick);
        cm.RegisterNamedMessageHandler(MsgInput, OnInput);
        cm.RegisterNamedMessageHandler(MsgSnap, OnSnapshot);
        cm.RegisterNamedMessageHandler(MsgEvent, OnEvent);
        cm.RegisterNamedMessageHandler(MsgSwitch, OnSwitch);
    }

    void OnConnected(ulong id)
    {
        if (IsHost && id != NetworkManager.ServerClientId)
        {
            peer = id; PeerConnected = true; LastDropReason = ""; SetStatus("Jogador conectado. Ajuste a partida e clique em ESCOLHER ROBÔS.");
            SendConfig();
        }
        else if (IsClient && id == nm.LocalClientId) { PeerConnected = true; SetStatus("Conectado. Você é o VERMELHO: escolha seus robôs."); SendPicks(); }
        Changed?.Invoke();
    }

    internal void OnDisconnected(ulong id)
    {
        if (IsHost && id == peer)
        {
            // Still hosting: the same code (or IP) takes a new player.
            PeerConnected = false;
            SetStatus(LastDropReason = "O outro jogador saiu. " + (JoinCode != "" ? "Seu código continua valendo: " + JoinCode : "Seu IP continua valendo: " + LocalIP()), true);
            var mm = MatchManager.Instance;
            if (mm && mm.state != MatchManager.State.Menu) mm.QuitToMenu();   // the menu shows the reason on the online screen
            Changed?.Invoke();
        }
        else if (IsClient)
        {
            // Only our own reason (the host's "full" answer) is shown: Netcode's own reasons are English.
            string reason = nm ? nm.DisconnectReason : ""; bool wasConnected = PeerConnected, byIp = joinedByIp;
            Shutdown();
            SetStatus(LastDropReason = reason == FullText ? FullText
                : wasConnected ? HostLeftText
                : byIp ? IpTimeoutText : JoinFailedText, true);
            var mm = MatchManager.Instance; if (mm) mm.QuitToMenu();
            Changed?.Invoke();
        }
    }

    // ---- per step -----------------------------------------------------------------------------

    void FixedUpdate()
    {
        if (!Online || !PeerConnected || nm == null) return;
        fixedCount++;
        var mm = MatchManager.Instance; if (!mm) return;
        if (IsHost && fixedCount % 2 == 0) SendSnapshot(mm);      // 25 per second
        if (IsClient && clientInMatch) SendInput();
    }

    void Update()
    {
        // The joiner's robot switch: a request the host checks and applies (no local prediction;
        // human[] comes back in the snapshots). Not while the online menu overlay is open.
        var mm = MatchManager.Instance;
        if (IsClient && clientInMatch && !(mm && mm.OverlayOpen) && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift))) RequestSwitch();
    }

    // ---- messages: host -> client -------------------------------------------------------------

    // Match settings and both teams' robots, plus whether a match is on (from the host's state,
    // so a late message can't pull the joiner out of a running match).
    public void SendConfig(bool _ = false)
    {
        if (!IsHost || !PeerConnected) return;
        var mmi = MatchManager.Instance;
        bool inMatch = mmi && mmi.state != MatchManager.State.Menu;
        using var w = new FastBufferWriter(512, Allocator.Temp);
        w.WriteValueSafe(inMatch);
        w.WriteValueSafe((byte)GameConfig.format); w.WriteValueSafe((byte)GameConfig.arena);
        w.WriteValueSafe((byte)GameConfig.minutesPerPeriod); w.WriteValueSafe((byte)GameConfig.goalsPerPeriod);
        w.WriteValueSafe(GameConfig.speed); w.WriteValueSafe(GameConfig.rotation);
        for (int i = 0; i < 3; i++) w.WriteValueSafe(GameConfig.blueRobots[i]);
        for (int i = 0; i < 3; i++) w.WriteValueSafe(GameConfig.redRobots[i]);
        Send(MsgConfig, peer, w, NetworkDelivery.ReliableSequenced);
    }

    void OnConfig(ulong sender, FastBufferReader r)
    {
        if (!IsClient) return;
        r.ReadValueSafe(out bool inMatch);
        r.ReadValueSafe(out byte format); r.ReadValueSafe(out byte arena); r.ReadValueSafe(out byte minutes); r.ReadValueSafe(out byte goals);
        r.ReadValueSafe(out float speed); r.ReadValueSafe(out int rotation);
        for (int i = 0; i < 3; i++) { r.ReadValueSafe(out string id); GameConfig.blueRobots[i] = id; }
        for (int i = 0; i < 3; i++) { r.ReadValueSafe(out string id); if (inMatch) GameConfig.redRobots[i] = id; }   // in the menu the joiner owns its picks
        GameConfig.format = (GameConfig.Format)format; GameConfig.arena = arena;
        GameConfig.minutesPerPeriod = minutes; GameConfig.goalsPerPeriod = goals;
        GameConfig.speed = speed; GameConfig.rotation = rotation;
        var mm = MatchManager.Instance;
        if (mm)
        {
            ArenaTheme.Apply(GameConfig.arena);
            mm.ApplyFormat();
            if (inMatch && !clientInMatch) mm.SetRemoteView(true);
            if (!inMatch && clientInMatch) { mm.SetRemoteView(false); mm.QuitToMenu(); }
        }
        clientInMatch = inMatch;
        Changed?.Invoke();
    }

    // cooldown: seconds left on the tool; holding: the claw has the puck; impactYaw: the impact
    // spin in the robot's heading (RobotMotor.ImpactYaw), which the joiner's camera leaves out.
    public struct RobotState { public bool active; public Vector3 pos; public Quaternion rot; public bool boost; public float cooldown; public bool holding; public float impactYaw; }

    // Snapshot layout version 3: the version 1 fields, unchanged and in the same order, then a
    // trailer of 4 bytes per robot (tool cooldown, flags, impact yaw; v2), then the period's shots on
    // goal, red and blue, one byte each (v3: the joiner's sudden death line). v1 was 226 bytes, v2
    // 250, v3 252. A v2 snapshot (no shots) still reads: the shots stay as they are.
    public const int SnapshotVersion = 3;
    public const float CooldownStep = 0.02f;   // the cooldown travels as a byte: 0 - 5.1 s in 20 ms steps

    void SendSnapshot(MatchManager mm)
    {
        using var w = new FastBufferWriter(1024, Allocator.Temp);
        WriteSnapshot(w, mm);
        Send(MsgSnap, peer, w, NetworkDelivery.UnreliableSequenced);
    }

    // Tests: a snapshot as bytes, and bytes applied as the joiner applies them.
    public static byte[] SnapshotBytes(MatchManager mm)
    {
        using var w = new FastBufferWriter(1024, Allocator.Temp);
        WriteSnapshot(w, mm);
        return w.ToArray();
    }

    public static void ApplySnapshot(byte[] bytes, MatchManager mm)
    {
        using var r = new FastBufferReader(bytes, Allocator.Temp);
        ReadSnapshot(r, mm);
    }

    // Public for tests: snapshot round trip without a network.
    public static void WriteSnapshot(FastBufferWriter w, MatchManager mm)
    {
        w.WriteValueSafe((byte)mm.state); w.WriteValueSafe(mm.stateTime); w.WriteValueSafe(mm.clock);
        w.WriteValueSafe((byte)mm.period); w.WriteValueSafe((byte)mm.periodsRed); w.WriteValueSafe((byte)mm.periodsBlue);
        w.WriteValueSafe((byte)mm.GoalsRed); w.WriteValueSafe((byte)mm.GoalsBlue); w.WriteValueSafe(mm.suddenDeath);
        w.WriteValueSafe((sbyte)(mm.matchWinner.HasValue ? (int)mm.matchWinner.Value : -1));
        w.WriteValueSafe((sbyte)mm.HumanIndex(MatchManager.Team.Red)); w.WriteValueSafe((sbyte)mm.HumanIndex(MatchManager.Team.Blue));
        for (int t = 0; t < 2; t++)
            foreach (var r in mm.TeamRobots((MatchManager.Team)t))
            {
                var rb = r.GetComponent<Rigidbody>(); var m = r.GetComponent<RobotMotor>();
                w.WriteValueSafe(r.activeSelf); w.WriteValueSafe(rb.position); w.WriteValueSafe(rb.rotation); w.WriteValueSafe(m && m.Boosting);
            }
        var p = mm.Puck.GetComponent<Rigidbody>();
        w.WriteValueSafe(p.position); w.WriteValueSafe(p.rotation);
        // v2 trailer, per robot: tool cooldown (byte, CooldownStep units), flags (bit 0: the claw
        // holds the puck), impact yaw (short, centidegrees).
        for (int t = 0; t < 2; t++)
            foreach (var r in mm.TeamRobots((MatchManager.Team)t))
            {
                var tl = r.GetComponent<RobotTools>(); var m = r.GetComponent<RobotMotor>();
                w.WriteValueSafe((byte)Mathf.Clamp(Mathf.CeilToInt((tl ? tl.Cooldown : 0f) / CooldownStep), 0, 255));
                w.WriteValueSafe((byte)(tl && tl.Holding ? 1 : 0));
                w.WriteValueSafe((short)Mathf.Clamp(Mathf.RoundToInt((m ? m.ImpactYaw : 0f) * 100f), short.MinValue, short.MaxValue));
            }
        // v3 trailer: shots on goal this period.
        w.WriteValueSafe((byte)Mathf.Clamp(mm.ShotsRed, 0, 255)); w.WriteValueSafe((byte)Mathf.Clamp(mm.ShotsBlue, 0, 255));
    }

    public static void ReadSnapshot(FastBufferReader r, MatchManager mm)
    {
        r.ReadValueSafe(out byte state); r.ReadValueSafe(out float stateTime); r.ReadValueSafe(out float clock);
        r.ReadValueSafe(out byte period); r.ReadValueSafe(out byte pr); r.ReadValueSafe(out byte pb);
        r.ReadValueSafe(out byte gr); r.ReadValueSafe(out byte gb); r.ReadValueSafe(out bool sudden);
        r.ReadValueSafe(out sbyte winner); r.ReadValueSafe(out sbyte hr); r.ReadValueSafe(out sbyte hb);
        var robots = new RobotState[6];
        for (int i = 0; i < 6; i++)
        {
            r.ReadValueSafe(out robots[i].active); r.ReadValueSafe(out robots[i].pos); r.ReadValueSafe(out robots[i].rot); r.ReadValueSafe(out robots[i].boost);
        }
        r.ReadValueSafe(out Vector3 puckPos); r.ReadValueSafe(out Quaternion puckRot);
        for (int i = 0; i < 6; i++)
        {
            r.ReadValueSafe(out byte cd); r.ReadValueSafe(out byte flags); r.ReadValueSafe(out short iy);
            robots[i].cooldown = cd * CooldownStep; robots[i].holding = (flags & 1) != 0; robots[i].impactYaw = iy / 100f;
        }
        bool v3 = r.Position + 2 <= r.Length;
        byte sr = 0, sb = 0;
        if (v3) { r.ReadValueSafe(out sr); r.ReadValueSafe(out sb); }
        mm.NetApply((MatchManager.State)state, stateTime, clock, period, pr, pb, gr, gb, sudden,
            winner < 0 ? (MatchManager.Team?)null : (MatchManager.Team)winner, hr, hb, robots, puckPos, puckRot);
        if (v3) mm.SetShots(sr, sb);
    }

    void OnSnapshot(ulong sender, FastBufferReader r)
    {
        if (!IsClient || !clientInMatch) return;
        var mm = MatchManager.Instance; if (!mm) return;
        ReadSnapshot(r, mm);
        SnapshotsReceived++;
    }

    // Banners and sounds the joiner should hear.
    // Goal: a = scoring team (confetti and frame blink). Faceoff: v = countdown seconds.
    // Whiff: a kick that missed, sent only when the joiner drives that robot (the host doesn't play
    // it). Grab: the claw caught the puck (both play it). New values only ever go at the end.
    public enum Ev : byte { Banner, Horn, Buzzer, Beep, Go, Kick, Impact, Goal, Faceoff, Whiff, Grab }

    public static void SendEvent(Ev e, string text = "", Color color = default, byte a = 0, float v = 0, Vector3 pos = default)
    {
        var s = Instance; if (!IsHost || s == null || !PeerConnected) return;
        using var w = new FastBufferWriter(256, Allocator.Temp);
        w.WriteValueSafe((byte)e); w.WriteValueSafe(text ?? ""); w.WriteValueSafe(color); w.WriteValueSafe(a); w.WriteValueSafe(v); w.WriteValueSafe(pos);
        bool loose = e == Ev.Impact || e == Ev.Kick || e == Ev.Whiff || e == Ev.Grab;   // sounds: a lost one is fine, a late one is useless
        s.Send(MsgEvent, s.peer, w, loose ? NetworkDelivery.Unreliable : NetworkDelivery.Reliable);
    }

    void OnEvent(ulong sender, FastBufferReader r)
    {
        if (!IsClient) return;
        DispatchEvent(r);
    }

    // Tests: an event's bytes played as the joiner plays them.
    public static Ev EventType(byte[] bytes) => (Ev)bytes[0];
    public static void DispatchEvent(byte[] bytes)
    {
        using var r = new FastBufferReader(bytes, Allocator.Temp);
        DispatchEvent(r);
    }

    static void DispatchEvent(FastBufferReader r)
    {
        r.ReadValueSafe(out byte e); r.ReadValueSafe(out string text); r.ReadValueSafe(out Color color); r.ReadValueSafe(out byte a); r.ReadValueSafe(out float v); r.ReadValueSafe(out Vector3 pos);
        switch ((Ev)e)
        {
            case Ev.Banner: if (MatchManager.Instance) MatchManager.Instance.RaiseBanner(text, color); break;
            case Ev.Horn: GameSfx.Horn(); break;
            case Ev.Buzzer: GameSfx.Buzzer(); break;
            case Ev.Beep: GameSfx.Beep(); break;
            case Ev.Go: GameSfx.Go(); break;
            case Ev.Kick: GameSfx.Kick(pos); break;
            case Ev.Whiff: GameSfx.PlayWhiff(); break;
            case Ev.Grab: GameSfx.PlayGrab(); break;
            case Ev.Goal: if (MatchManager.Instance) MatchManager.Instance.PlayGoalFx((MatchManager.Team)a); break;
            case Ev.Faceoff: if (MatchManager.Instance) MatchManager.Instance.NetCountdown(v); break;
            case Ev.Impact:
                ImpactSound.PlayRemote(a, v);
                if (text.StartsWith("s") && float.TryParse(text.Substring(1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var st)) FxPool.Sparks(pos, Vector3.up, st);
                break;
        }
    }

    // ---- messages: client -> host -------------------------------------------------------------

    public void SendPicks()
    {
        if (!IsClient || !PeerConnected) return;
        using var w = new FastBufferWriter(256, Allocator.Temp);
        for (int i = 0; i < 3; i++) w.WriteValueSafe(GameConfig.redRobots[i]);
        Send(MsgPick, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
    }

    void OnPick(ulong sender, FastBufferReader r)
    {
        if (!IsHost) return;
        for (int i = 0; i < 3; i++) { r.ReadValueSafe(out string id); GameConfig.redRobots[i] = RobotCatalog.Get(id) ? RobotCatalog.Get(id).id : GameConfig.redRobots[i]; }
        if (MatchManager.Instance && MatchManager.Instance.state == MatchManager.State.Menu) MatchManager.Instance.ApplyLoadouts();   // else: next match
        SendConfig();
        Changed?.Invoke();
    }

    void SendInput()
    {
        float drive = Mathf.Clamp(Input.GetAxis("Horizontal") + Input.GetAxis("Horizontal2"), -1, 1);
        float turn = Mathf.Clamp(Input.GetAxis("Vertical") + Input.GetAxis("Vertical2"), -1, 1);
        bool action = Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter);
        if (KeyboardRobotInput.MenuHasKeys) { drive = turn = 0f; action = false; }   // the menu is open
        if (TestInput != null) { var ti = TestInput(); drive = ti.x; turn = ti.y; }
        using var w = new FastBufferWriter(32, Allocator.Temp);
        w.WriteValueSafe(drive); w.WriteValueSafe(turn); w.WriteValueSafe(action);
        Send(MsgInput, NetworkManager.ServerClientId, w, NetworkDelivery.UnreliableSequenced);
    }

    // Joiner: ask the host for the teammate nearest the puck. Reliable, so a press is never lost;
    // the joiner doesn't predict it, human[] comes back in the snapshots.
    public void RequestSwitch()
    {
        if (!IsClient || !PeerConnected) return;
        using var w = new FastBufferWriter(8, Allocator.Temp);
        w.WriteValueSafe(++switchSeq);
        Send(MsgSwitch, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
    }

    void OnSwitch(ulong sender, FastBufferReader r)
    {
        if (!IsHost || sender != peer) return;
        r.ReadValueSafe(out byte _);
        HostSwitch(MatchManager.Instance);
    }

    // Tests: a switch request's bytes as the host receives them.
    public static bool HandleSwitchRequest(byte[] bytes)
    {
        if (!IsHost) return false;
        using var r = new FastBufferReader(bytes, Allocator.Temp);
        r.ReadValueSafe(out byte _);
        return HostSwitch(MatchManager.Instance);
    }

    // Host: apply the joiner's request if it is valid now. The joiner's team is red; only in play
    // (Countdown / Playing, like the local keys), and SwitchRobot itself needs 2x2 or 3x3 and a
    // robot the joiner drives. Returns whether the joiner's robot changed.
    public static bool HostSwitch(MatchManager mm)
    {
        if (!IsHost || mm == null) return false;
        if (mm.state != MatchManager.State.Playing && mm.state != MatchManager.State.Countdown) return false;
        int before = mm.HumanIndex(MatchManager.Team.Red);
        mm.SwitchRobot(MatchManager.Team.Red);
        return mm.HumanIndex(MatchManager.Team.Red) != before;
    }

    public static Func<Vector2> TestInput;   // automated network test drives the joiner's robot

    void OnInput(ulong sender, FastBufferReader r)
    {
        if (!IsHost) return;
        r.ReadValueSafe(out float drive); r.ReadValueSafe(out float turn); r.ReadValueSafe(out bool action);
        Remote.Set(drive, turn, action);
    }

    // ---- helpers ------------------------------------------------------------------------------

    // Tests: stand-in for the machine's IPv4 addresses.
    public static Func<IEnumerable<string>> TestLocalIPs;

    // The one address to share: the first private IPv4, 192.168.* first, then 10.*, then 172.16-31.*.
    // One address only, so what COPIAR copies is exactly what the join field accepts.
    public static string LocalIP()
    {
        var all = new List<string>(TestLocalIPs != null ? TestLocalIPs() : LocalIPs());
        foreach (var prefix in new[] { "192.168.", "10.", "172." })
            foreach (var a in all)
                if (a.StartsWith(prefix) && (prefix != "172." || IsPrivate172(a))) return a;
        return all.Count > 0 ? all[0] : "127.0.0.1";
    }

    static bool IsPrivate172(string a) { var p = a.Split('.'); return p.Length == 4 && int.TryParse(p[1], out int b) && b >= 16 && b <= 31; }

    public static List<string> LocalIPs()
    {
        var found = new List<string>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a.Address))
                        found.Add(a.Address.ToString());
            }
        }
        catch { }
        return found;
    }
}
