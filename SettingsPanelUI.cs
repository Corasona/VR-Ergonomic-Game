using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The start screen's Settings panel: three on/off buttons for General sound (all game sound), Frame sound (the ping
/// when the mirror frame turns green) and Voice-over (exercise descriptions read aloud). Each press flips the setting
/// in GameAudioSettings (saved between sessions) and updates the button. While general sound is off, the other two
/// are shown dimmed, as they can't be heard; their own setting is kept.
/// </summary>
public class SettingsPanelUI : MonoBehaviour
{
    [SerializeField] private Button generalSoundButton;
    [SerializeField] private Button frameSoundButton;
    [SerializeField] private Button voiceOverButton;

    [Header("Look")]
    [SerializeField] private Color onColor = new Color(0.80f, 0.95f, 0.78f);
    [SerializeField] private Color offColor = new Color(0.86f, 0.86f, 0.86f);
    [SerializeField] private string onTextColor = "#1B5E20";
    [SerializeField] private string offTextColor = "#7A1F1F";

    void Awake()
    {
        if (generalSoundButton) generalSoundButton.onClick.AddListener(() => GameAudioSettings.GeneralSound = !GameAudioSettings.GeneralSound);
        if (frameSoundButton) frameSoundButton.onClick.AddListener(() => GameAudioSettings.FrameSound = !GameAudioSettings.FrameSound);
        if (voiceOverButton) voiceOverButton.onClick.AddListener(() => GameAudioSettings.VoiceOver = !GameAudioSettings.VoiceOver);
    }

    void OnEnable()
    {
        GameAudioSettings.Changed += Refresh;
        Refresh();
    }

    void OnDisable()
    {
        GameAudioSettings.Changed -= Refresh;
    }

    void Refresh()
    {
        bool general = GameAudioSettings.GeneralSound;
        Show(generalSoundButton, "General sound", general, true);
        Show(frameSoundButton, "Frame sound", GameAudioSettings.FrameSound, general);
        Show(voiceOverButton, "Voice-over", GameAudioSettings.VoiceOver, general);
    }

    void Show(Button button, string label, bool on, bool available)
    {
        if (button == null) return;
        var text = button.GetComponentInChildren<TMP_Text>();
        if (text != null)
        {
            string state = on ? $"<color={onTextColor}><b>ON</b></color>" : $"<color={offTextColor}><b>OFF</b></color>";
            text.text = $"{label}: {state}";
            text.alpha = available ? 1f : 0.45f;
        }
        var image = button.targetGraphic as Image;
        if (image != null)
        {
            Color c = on ? onColor : offColor;
            if (!available) c.a = 0.6f;
            image.color = c;
        }
    }
}
