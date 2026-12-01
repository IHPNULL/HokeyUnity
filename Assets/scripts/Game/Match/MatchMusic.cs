using UnityEngine;
using State = MatchManager.State;

// The music source: the menu track in the menus, the match track while playing (free Asset Store
// music), quieter under play. OPÇÕES Música scales both.
public class MatchMusic
{
    readonly AudioSource music;
    readonly float baseVolume = 0.7f;

    public MatchMusic(AudioSource music)
    {
        this.music = music;
        if (!music) return;
        music.loop = true; baseVolume = music.volume;
        if (!music.isPlaying) music.Play();
    }

    static bool Calm(State s) => s == State.Menu || s == State.Result;

    public void OnState(State s)
    {
        if (!music) return;
        ApplyVolume(s);
        var bank = SoundBank.Get();
        var want = bank ? (Calm(s) ? bank.menuMusic : bank.matchMusic) : null;
        if (want && music.clip != want && s != State.Paused) { music.clip = want; music.Play(); }
    }

    public void ApplyVolume(State s)
    {
        if (!music) return;
        music.volume = (Calm(s) ? baseVolume : baseVolume * 0.45f) * Settings.Music;
    }
}
