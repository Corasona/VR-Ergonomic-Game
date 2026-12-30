using System.Collections;
using UnityEngine;

/// <summary>
/// Reads the exercises aloud: when an exercise starts, its title and description; at the halfway cue, the cue
/// (e.g. "Switch arms!"); and "Session complete" at the end. Stops as soon as the user leaves the session or turns
/// the voice-over (or general sound) off.
///
/// The recordings are audio clips in Resources/VoiceOver, one per exercise, named after its Animator state
/// (e.g. Seated_HeadTurns.wav, Seated_HeadTurns_Halfway.wav). They are made from the routine's text with the menu
/// Ergonomics > Generate Voice-Over Clips; run it again after changing an exercise's description.
/// Spawns itself when the scene has an ExerciseSessionManager.
/// </summary>
public class VoiceOverPlayer : MonoBehaviour
{
    public const string ResourceFolder = "VoiceOver";
    public const string SessionCompleteKey = "SessionComplete";

    [Range(0f, 1f)] public float volume = 1f;
    [Tooltip("Pause before an exercise's description is read (seconds), so it doesn't start mid-transition.")]
    public float startDelay = 0.4f;

    static VoiceOverPlayer instance;

    ExerciseSessionManager session;
    AudioSource source;
    Coroutine pending;

    /// <summary>The clip name for an exercise: its Animator state, or its title without spaces and punctuation.</summary>
    public static string ClipKey(ExerciseStep step)
    {
        string key = !string.IsNullOrEmpty(step.animationStateName) ? step.animationStateName : step.exerciseTitle;
        var sb = new System.Text.StringBuilder();
        foreach (char c in key ?? "") if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
        return sb.Length > 0 ? sb.ToString() : "Exercise";
    }

    public static string HalfwayKey(ExerciseStep step) => ClipKey(step) + "_Halfway";

    /// <summary>What is read for an exercise: "Seated Head Turns. " followed by its description.</summary>
    public static string SpokenDescription(ExerciseStep step)
    {
        string title = ExerciseSessionManager.CleanExerciseName(step.exerciseTitle);
        string text = step.writtenInstructions ?? "";
        return string.IsNullOrEmpty(title) ? text : $"{title}. {text}";
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null || FindFirstObjectByType<VoiceOverPlayer>() != null) return;
        if (FindFirstObjectByType<ExerciseSessionManager>() == null) return;
        new GameObject("VoiceOverPlayer").AddComponent<VoiceOverPlayer>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.priority = 0;
    }

    void Start()
    {
        session = FindFirstObjectByType<ExerciseSessionManager>();
        if (session == null) return;
        session.onStepChanged.AddListener(OnStepChanged);
        session.onSessionCompleted.AddListener(OnSessionCompleted);
        session.HalfwayCueShown += OnHalfwayCue;
        GameAudioSettings.Changed += OnSettingsChanged;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        GameAudioSettings.Changed -= OnSettingsChanged;
        if (session == null) return;
        session.onStepChanged.RemoveListener(OnStepChanged);
        session.onSessionCompleted.RemoveListener(OnSessionCompleted);
        session.HalfwayCueShown -= OnHalfwayCue;
    }

    void Update()
    {
        // Back to the main menu: stop talking.
        if (session != null && !session.IsSessionOnScreen && (source.isPlaying || pending != null)) Stop();
    }

    void OnSettingsChanged()
    {
        if (!GameAudioSettings.VoiceOverAudible) Stop();
    }

    void OnStepChanged(int stepIndex, int total)
    {
        var routine = session.ActiveRoutine;
        if (routine == null || stepIndex < 0 || stepIndex >= routine.Count) return;
        Play(ClipKey(routine[stepIndex]), interrupt: true, delay: startDelay);
    }

    void OnHalfwayCue(ExerciseStep step) => Play(HalfwayKey(step), interrupt: false, delay: 0f);

    void OnSessionCompleted() => Play(SessionCompleteKey, interrupt: true, delay: startDelay);

    void Play(string key, bool interrupt, float delay)
    {
        if (!GameAudioSettings.VoiceOverAudible) return;
        var clip = Resources.Load<AudioClip>($"{ResourceFolder}/{key}");
        if (clip == null)
        {
            Debug.LogWarning($"VoiceOverPlayer: no clip Resources/{ResourceFolder}/{key}. Run Ergonomics > Generate Voice-Over Clips.");
            return;
        }
        if (interrupt) Stop();
        pending = StartCoroutine(PlayWhenFree(clip, delay));
    }

    IEnumerator PlayWhenFree(AudioClip clip, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        while (source.isPlaying) yield return null; // the halfway cue waits for the description to finish
        if (GameAudioSettings.VoiceOverAudible)
        {
            source.clip = clip;
            source.volume = volume;
            source.Play();
        }
        pending = null;
    }

    void Stop()
    {
        if (pending != null) StopCoroutine(pending);
        pending = null;
        source.Stop();
    }
}
