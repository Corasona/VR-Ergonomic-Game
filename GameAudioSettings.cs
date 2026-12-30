using System;
using UnityEngine;

/// <summary>
/// The player's sound settings, saved in PlayerPrefs so they are kept between sessions:
///  - General sound: every sound in the game (forest ambience, frame ping, voice-over). Off mutes everything.
///  - Frame sound: the soft ping when the mirror frame turns green.
///  - Voice-over: the exercise descriptions read aloud.
/// Changed from the start screen's Settings panel (SettingsPanelUI).
/// </summary>
public static class GameAudioSettings
{
    const string GeneralKey = "Settings.GeneralSound";
    const string FrameKey = "Settings.FrameSound";
    const string VoiceKey = "Settings.VoiceOver";

    /// <summary>Raised whenever one of the settings changes.</summary>
    public static event Action Changed;

    public static bool GeneralSound
    {
        get => PlayerPrefs.GetInt(GeneralKey, 1) == 1;
        set { Set(GeneralKey, value); Apply(); }
    }

    public static bool FrameSound
    {
        get => PlayerPrefs.GetInt(FrameKey, 1) == 1;
        set => Set(FrameKey, value);
    }

    public static bool VoiceOver
    {
        get => PlayerPrefs.GetInt(VoiceKey, 1) == 1;
        set => Set(VoiceKey, value);
    }

    /// <summary>True when the frame ping should play (general sound and frame sound both on).</summary>
    public static bool FrameSoundAudible => GeneralSound && FrameSound;

    /// <summary>True when the voice-over should play (general sound and voice-over both on).</summary>
    public static bool VoiceOverAudible => GeneralSound && VoiceOver;

    static void Set(string key, bool value)
    {
        PlayerPrefs.SetInt(key, value ? 1 : 0);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Apply()
    {
        AudioListener.volume = GeneralSound ? 1f : 0f;
    }
}
