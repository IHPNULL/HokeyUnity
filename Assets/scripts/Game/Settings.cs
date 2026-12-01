using System;
using System.Collections.Generic;
using UnityEngine;

// Player options saved between launches (PlayerPrefs): master volume (the setup screen's Volume
// row, GameConfig.volume), music volume, effects volume, the goal camera shake, the team colours
// (Padrão / Daltonismo, TeamPalette) and full screen. Loaded before the first scene; every change
// is saved at once and applied through Changed.
// The match setup (mode, format, arena, difficulty, speed, rotation, period length, robots) is
// saved too, when a match starts from the menu (SaveSetup), and loaded with the options.
public static class Settings
{
    const string KVolume = "opt.volume", KMusic = "opt.music", KEffects = "opt.effects", KShake = "opt.shake",
                 KTeamColours = "opt.teamcolours", KFullscreen = "opt.fullscreen";
    public const float DefaultVolume = 0.8f, DefaultMusic = 1f, DefaultEffects = 1f;

    public static float Music = DefaultMusic;       // scales the music Audio Source (MatchManager)
    public static float Effects = DefaultEffects;   // scales GameSfx, impacts and the crowd
    public static bool Shake { get => RobotCameraRig.ShakeOn; set => RobotCameraRig.ShakeOn = value; }
    public static TeamPalette.Scheme TeamColours = TeamPalette.Scheme.Standard;
    public static bool Fullscreen = true;

    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void Load()
    {
        try
        {
            GameConfig.volume = Mathf.Clamp01(PlayerPrefs.GetFloat(KVolume, DefaultVolume));
            Music = Mathf.Clamp01(PlayerPrefs.GetFloat(KMusic, DefaultMusic));
            Effects = Mathf.Clamp01(PlayerPrefs.GetFloat(KEffects, DefaultEffects));
            Shake = PlayerPrefs.GetInt(KShake, 1) != 0;
            TeamColours = PlayerPrefs.GetInt(KTeamColours, 0) == 1 ? TeamPalette.Scheme.ColourBlind : TeamPalette.Scheme.Standard;
            Fullscreen = PlayerPrefs.GetInt(KFullscreen, 1) != 0;
        }
        catch (Exception) { }   // no prefs storage: keep the defaults
        LoadSetup();
        Apply();
        ApplyScreen();
    }

    public static void Save()
    {
        try
        {
            PlayerPrefs.SetFloat(KVolume, GameConfig.volume);
            PlayerPrefs.SetFloat(KMusic, Music);
            PlayerPrefs.SetFloat(KEffects, Effects);
            PlayerPrefs.SetInt(KShake, Shake ? 1 : 0);
            PlayerPrefs.SetInt(KTeamColours, TeamColours == TeamPalette.Scheme.ColourBlind ? 1 : 0);
            PlayerPrefs.SetInt(KFullscreen, Fullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }
        catch (Exception) { }
        Apply();
        ApplyScreen();
    }

    public static void Apply()
    {
        AudioListener.volume = GameConfig.volume;
        TeamPalette.Set(TeamColours);
        Changed?.Invoke();
    }

    // ---- full screen -----------------------------------------------------------------------------

    public static FullScreenMode ScreenMode => Fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
    public static int ScreenApplied { get; private set; }   // tests: times a screen mode was requested

    // Applied at launch and when the row changes. A window is 3/4 of the display, 16:9. The editor's
    // Game view has no screen mode, so there it is only recorded.
    static void ApplyScreen()
    {
        if (Application.isEditor || Application.isBatchMode) { ScreenApplied++; return; }
        if (Screen.fullScreenMode == ScreenMode && (Fullscreen || !Screen.fullScreen)) return;
        int dw = Display.main.systemWidth, dh = Display.main.systemHeight;
        if (Fullscreen) Screen.SetResolution(dw, dh, FullScreenMode.FullScreenWindow);
        else { int w = Mathf.Min(dw * 3 / 4, dh * 3 / 4 * 16 / 9); Screen.SetResolution(w, w * 9 / 16, FullScreenMode.Windowed); }
        ScreenApplied++;
    }

    // ---- match setup (J5) ------------------------------------------------------------------------

    const string KSetup = "setup.";
    static readonly string[] SetupKeys = { "kind", "format", "arena", "difficulty", "speed", "rotation", "minutes", "goals", "blue", "red" };

    // GameConfig's values before anything was loaded: the defaults (tests reset to them).
    static readonly Dictionary<string, string> SetupDefaults = ReadSetup();

    static Dictionary<string, string> ReadSetup() => new()
    {
        ["kind"] = ((int)GameConfig.kind).ToString(),
        ["format"] = ((int)GameConfig.format).ToString(),
        ["arena"] = GameConfig.arena.ToString(),
        ["difficulty"] = ((int)GameConfig.difficulty).ToString(),
        ["speed"] = Mathf.RoundToInt(GameConfig.speed).ToString(),
        ["rotation"] = GameConfig.rotation.ToString(),
        ["minutes"] = GameConfig.minutesPerPeriod.ToString(),
        ["goals"] = GameConfig.goalsPerPeriod.ToString(),
        ["blue"] = string.Join(",", GameConfig.blueRobots),
        ["red"] = string.Join(",", GameConfig.redRobots),
    };

    // Each value is checked; anything unreadable keeps what GameConfig has.
    static void WriteSetup(Dictionary<string, string> v)
    {
        int I(string k, int min, int max, int keep) => v.TryGetValue(k, out var s) && int.TryParse(s, out var n) ? Mathf.Clamp(n, min, max) : keep;
        GameConfig.kind = (GameConfig.Kind)I("kind", 0, 1, (int)GameConfig.kind);
        GameConfig.format = (GameConfig.Format)I("format", 0, 2, (int)GameConfig.format);
        GameConfig.arena = I("arena", 0, ArenaTheme.Names.Length - 1, GameConfig.arena);
        GameConfig.difficulty = (GameConfig.Difficulty)I("difficulty", 0, 2, (int)GameConfig.difficulty);
        GameConfig.speed = I("speed", 600, 2600, Mathf.RoundToInt(GameConfig.speed));
        GameConfig.rotation = I("rotation", 2, 12, GameConfig.rotation);
        GameConfig.minutesPerPeriod = I("minutes", 1, 10, GameConfig.minutesPerPeriod);
        GameConfig.goalsPerPeriod = I("goals", 1, 10, GameConfig.goalsPerPeriod);
        foreach (var (k, ids) in new[] { ("blue", GameConfig.blueRobots), ("red", GameConfig.redRobots) })
        {
            if (!v.TryGetValue(k, out var s) || string.IsNullOrEmpty(s)) continue;
            var parts = s.Split(',');
            for (int i = 0; i < ids.Length && i < parts.Length; i++)
                if (RobotCatalog.Get(parts[i]) is RobotSpec r && r.id == parts[i]) ids[i] = parts[i];   // Get falls back to the first robot
        }
    }

    public static bool HasSavedSetup { get { try { return PlayerPrefs.HasKey(KSetup + "format"); } catch (Exception) { return false; } } }

    // The menu's match setup, saved when a match starts (not online: the joiner plays the host's setup).
    // A tournament sets arena and difficulty per match (GameConfig.Ladder), so those keep the
    // player's own quick-match choice.
    public static void SaveSetup()
    {
        try
        {
            bool tour = GameConfig.kind == GameConfig.Kind.Tournament;
            foreach (var kv in ReadSetup())
                if (!tour || kv.Key != "arena" && kv.Key != "difficulty") PlayerPrefs.SetString(KSetup + kv.Key, kv.Value);
            PlayerPrefs.Save();
        }
        catch (Exception) { }
    }

    public static void LoadSetup()
    {
        try
        {
            if (!HasSavedSetup) return;
            var v = new Dictionary<string, string>();
            foreach (var k in SetupKeys) if (PlayerPrefs.HasKey(KSetup + k)) v[k] = PlayerPrefs.GetString(KSetup + k);
            WriteSetup(v);
        }
        catch (Exception) { }
    }

    // Tests: GameConfig back to the built-in setup.
    public static void ResetSetup() => WriteSetup(SetupDefaults);

    // ---- helpers ---------------------------------------------------------------------------------

    // Steps of 10 %, as on the setup screen.
    public static float Step(float v, int d) => Mathf.Clamp01(Mathf.Round(v * 10f + d) / 10f);
    public static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";

    static IEnumerable<string> AllKeys()
    {
        foreach (var k in new[] { KVolume, KMusic, KEffects, KShake, KTeamColours, KFullscreen }) yield return k;
        foreach (var k in SetupKeys) yield return KSetup + k;
    }

    // Tests: forget the saved options (the defaults load next time). The saved setup is kept.
    public static void Clear()
    {
        try { foreach (var k in new[] { KVolume, KMusic, KEffects, KShake, KTeamColours, KFullscreen }) PlayerPrefs.DeleteKey(k); PlayerPrefs.Save(); } catch (Exception) { }
    }

    public static void ClearSetup()
    {
        try { foreach (var k in SetupKeys) PlayerPrefs.DeleteKey(KSetup + k); PlayerPrefs.Save(); } catch (Exception) { }
    }

    // Tests: every saved option and the saved setup, as stored (to put the player's own back after a run).
    public static Dictionary<string, object> Snapshot()
    {
        var d = new Dictionary<string, object>();
        try
        {
            foreach (var k in AllKeys())
            {
                if (!PlayerPrefs.HasKey(k)) continue;
                d[k] = k.StartsWith(KSetup) ? PlayerPrefs.GetString(k) : k == KShake || k == KTeamColours || k == KFullscreen ? PlayerPrefs.GetInt(k) : (object)PlayerPrefs.GetFloat(k);
            }
        }
        catch (Exception) { }
        return d;
    }

    public static void Restore(Dictionary<string, object> d)
    {
        try
        {
            foreach (var k in AllKeys()) PlayerPrefs.DeleteKey(k);
            foreach (var kv in d)
                switch (kv.Value) { case string s: PlayerPrefs.SetString(kv.Key, s); break; case int i: PlayerPrefs.SetInt(kv.Key, i); break; case float f: PlayerPrefs.SetFloat(kv.Key, f); break; }
            PlayerPrefs.Save();
        }
        catch (Exception) { }
    }
}
