using UnityEngine;

/// <summary>
/// Plays a soft, sparkly chime when the mirror frame turns green (PoseMatcher.IsPoseMatched becomes true).
///
/// The chime is synthesized at startup: two quick bell notes rising a fifth with a faint shimmer, a gentle attack and
/// a smooth fade, at a low volume, so it rewards without startling. To keep it from chattering when the match
/// flickers, it only plays after the frame has been grey for a moment and not more often than Min Interval.
/// Respects the "General sound" and "Frame sound" settings. Spawns itself when the scene has a PoseMatcher.
/// </summary>
public class MatchPingSound : MonoBehaviour
{
    [Tooltip("Optional recording to use instead of the synthesized chime.")]
    public AudioClip pingClip;
    [Range(0f, 1f)] public float volume = 0.28f;
    [Tooltip("Shortest time between two pings (seconds).")]
    public float minInterval = 2f;
    [Tooltip("How long the frame must be grey before the next match can ping (seconds), so flicker doesn't ping.")]
    public float minUnmatchedTime = 0.6f;

    const int SampleRate = 44100;
    static MatchPingSound instance;

    PoseMatcher poseMatcher;
    AudioSource source;
    bool wasMatched;
    float unmatchedSince;
    float lastPing = -100f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null || FindFirstObjectByType<MatchPingSound>() != null) return;
        if (FindFirstObjectByType<PoseMatcher>() == null) return;
        new GameObject("MatchPingSound").AddComponent<MatchPingSound>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Start()
    {
        poseMatcher = FindFirstObjectByType<PoseMatcher>();
        if (pingClip == null) pingClip = SynthesizeChime();
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.priority = 64;
        unmatchedSince = Time.time;
    }

    void Update()
    {
        if (poseMatcher == null) { poseMatcher = FindFirstObjectByType<PoseMatcher>(); if (poseMatcher == null) return; }

        bool matched = poseMatcher.IsPoseMatched;
        if (matched && !wasMatched)
        {
            bool settled = Time.time - unmatchedSince >= minUnmatchedTime;
            bool rested = Time.time - lastPing >= minInterval;
            if (settled && rested && GameAudioSettings.FrameSoundAudible)
            {
                source.pitch = Random.Range(0.98f, 1.02f);
                source.PlayOneShot(pingClip, volume);
                lastPing = Time.time;
            }
        }
        if (!matched && wasMatched) unmatchedSince = Time.time;
        wasMatched = matched;
    }

    /// <summary>Two soft bell notes (E6 then B6) with a light high shimmer; about 1.3 s, fading smoothly.</summary>
    static AudioClip SynthesizeChime()
    {
        float length = 1.3f;
        int n = Mathf.RoundToInt(length * SampleRate);
        var data = new float[n];

        void Bell(float freq, float start, float amp, float decay)
        {
            int s0 = Mathf.RoundToInt(start * SampleRate);
            // Partials of a small glass bell: fundamental plus a few soft, slightly inharmonic overtones
            float[] ratio = { 1f, 2.0f, 2.76f, 4.07f };
            float[] gain = { 1f, 0.28f, 0.12f, 0.05f };
            float[] decayMul = { 1f, 0.7f, 0.5f, 0.35f };
            for (int i = s0; i < n; i++)
            {
                float t = (float)(i - s0) / SampleRate;
                float attack = Mathf.Clamp01(t / 0.006f);
                attack = attack * attack * (3f - 2f * attack);
                float v = 0f;
                for (int p = 0; p < ratio.Length; p++)
                    v += gain[p] * Mathf.Exp(-t / (decay * decayMul[p])) * Mathf.Sin(2f * Mathf.PI * freq * ratio[p] * t);
                data[i] += amp * attack * v;
            }
        }

        Bell(1318.5f, 0.000f, 0.55f, 0.32f); // E6
        Bell(1975.5f, 0.075f, 0.45f, 0.38f); // B6

        // Shimmer: a few tiny, quiet high grains in the first moment
        var rng = new System.Random(7);
        for (int g = 0; g < 6; g++)
        {
            float start = 0.02f + (float)rng.NextDouble() * 0.22f;
            float freq = 3200f + (float)rng.NextDouble() * 1800f;
            int s0 = Mathf.RoundToInt(start * SampleRate);
            int len = Mathf.RoundToInt(0.09f * SampleRate);
            for (int i = 0; i < len && s0 + i < n; i++)
            {
                float t = (float)i / SampleRate;
                float env = Mathf.Sin(Mathf.PI * i / len);
                data[s0 + i] += 0.05f * env * env * Mathf.Sin(2f * Mathf.PI * freq * t);
            }
        }

        // Fade the tail to silence and normalize gently
        int fade = Mathf.RoundToInt(0.25f * SampleRate);
        for (int i = 0; i < fade; i++) data[n - 1 - i] *= (float)i / fade;
        float peak = 0f;
        foreach (float v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
        if (peak > 0f) for (int i = 0; i < n; i++) data[i] *= 0.7f / peak;

        var clip = AudioClip.Create("MatchPing", n, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
