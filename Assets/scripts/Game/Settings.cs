using System;
using UnityEngine;

// Player options saved between launches (PlayerPrefs): master volume (the setup screen's Volume
// row, GameConfig.volume), music volume, effects volume and the goal camera shake.
// Loaded before the first scene; every change is saved at once and applied through Changed.
public static class Settings
{
    const string KVolume = "opt.volume", KMusic = "opt.music", KEffects = "opt.effects", KShake = "opt.shake";
    public const float DefaultVolume = 0.8f, DefaultMusic = 1f, DefaultEffects = 1f;

    public static float Music = DefaultMusic;       // scales the music Audio Source (MatchManager)
    public static float Effects = DefaultEffects;   // scales GameSfx, impacts and the crowd
    public static bool Shake { get => RobotCameraRig.ShakeOn; set => RobotCameraRig.ShakeOn = value; }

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
        }
        catch (Exception) { }   // no prefs storage: keep the defaults
        Apply();
    }

    public static void Save()
    {
        try
        {
            PlayerPrefs.SetFloat(KVolume, GameConfig.volume);
            PlayerPrefs.SetFloat(KMusic, Music);
            PlayerPrefs.SetFloat(KEffects, Effects);
            PlayerPrefs.SetInt(KShake, Shake ? 1 : 0);
            PlayerPrefs.Save();
        }
        catch (Exception) { }
        Apply();
    }

    public static void Apply()
    {
        AudioListener.volume = GameConfig.volume;
        Changed?.Invoke();
    }

    // Steps of 10 %, as on the setup screen.
    public static float Step(float v, int d) => Mathf.Clamp01(Mathf.Round(v * 10f + d) / 10f);
    public static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";

    // Tests: forget the saved options (the defaults load next time).
    public static void Clear()
    {
        try { foreach (var k in new[] { KVolume, KMusic, KEffects, KShake }) PlayerPrefs.DeleteKey(k); PlayerPrefs.Save(); } catch (Exception) { }
    }
}
