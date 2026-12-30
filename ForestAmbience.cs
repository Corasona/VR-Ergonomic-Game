using System.Collections;
using UnityEngine;

/// <summary>
/// Calm, neutral forest ambience for the whole game: a soft wind / leaf-rustle bed
/// plus occasional light bird chirps placed in 3D around the player.
///
/// Spawns itself automatically when the game starts (no scene setup needed) and
/// persists across scene loads. If you place one in a scene manually, that one is
/// used instead. Real recordings can be assigned in the Inspector; any slot left
/// empty is synthesized procedurally at startup.
/// </summary>
public class ForestAmbience : MonoBehaviour
{
    [Header("Master")]
    [Range(0f, 1f)] public float masterVolume = 0.6f;
    [Tooltip("Seconds to fade the ambience in on start.")]
    public float fadeInSeconds = 4f;

    [Header("Ambient bed (wind + leaves)")]
    [Tooltip("Optional looping recording. Leave empty to synthesize one.")]
    public AudioClip ambienceClip;
    [Range(0f, 1f)] public float bedVolume = 0.35f;

    [Header("Birds")]
    [Tooltip("Optional bird chirp recordings. Leave empty to synthesize chirps.")]
    public AudioClip[] birdClips;
    [Range(0f, 1f)] public float birdVolume = 0.22f;
    public Vector2 birdIntervalSeconds = new Vector2(3f, 9f);
    public Vector2 birdDistance = new Vector2(8f, 22f);
    public Vector2 birdHeight = new Vector2(2f, 7f);

    const int SampleRate = 44100;
    const int BirdVoices = 4;

    static ForestAmbience instance;

    AudioSource bedSource;
    AudioSource[] birdSources;
    int nextBirdVoice;
    float fade;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null || FindFirstObjectByType<ForestAmbience>() != null) return;
        new GameObject("ForestAmbience").AddComponent<ForestAmbience>();
    }

    void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void Start()
    {
        EnsureAudioListener();

        if (ambienceClip == null) ambienceClip = SynthesizeBed(30f, 1234);
        if (birdClips == null || birdClips.Length == 0)
        {
            birdClips = new AudioClip[10];
            for (int i = 0; i < birdClips.Length; i++) birdClips[i] = SynthesizeChirp(1000 + i * 77);
        }

        bedSource = gameObject.AddComponent<AudioSource>();
        bedSource.clip = ambienceClip;
        bedSource.loop = true;
        bedSource.spatialBlend = 0f; // 2D: surrounds the listener evenly
        bedSource.playOnAwake = false;
        bedSource.priority = 0;
        bedSource.volume = 0f;
        bedSource.Play();

        birdSources = new AudioSource[BirdVoices];
        for (int i = 0; i < BirdVoices; i++)
        {
            var go = new GameObject("BirdVoice" + i);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = 6f;
            src.maxDistance = 60f;
            src.dopplerLevel = 0f;
            src.spread = 30f;
            birdSources[i] = src;
        }

        StartCoroutine(BirdLoop());
    }

    void Update()
    {
        if (bedSource == null) return;
        fade = fadeInSeconds > 0f ? Mathf.MoveTowards(fade, 1f, Time.unscaledDeltaTime / fadeInSeconds) : 1f;
        bedSource.volume = bedVolume * masterVolume * fade;
    }

    IEnumerator BirdLoop()
    {
        yield return new WaitForSecondsRealtime(Random.Range(1.5f, 3f));
        while (true)
        {
            // Occasionally a bird repeats its call a couple of times from the same spot.
            Vector3 pos = RandomBirdPosition();
            AudioClip clip = birdClips[Random.Range(0, birdClips.Length)];
            int repeats = Random.value < 0.35f ? Random.Range(2, 4) : 1;
            float pitch = Random.Range(0.92f, 1.08f);
            float vol = birdVolume * masterVolume * fade * Random.Range(0.6f, 1f);

            for (int r = 0; r < repeats; r++)
            {
                PlayBird(clip, pos, pitch, vol);
                yield return new WaitForSecondsRealtime(clip.length / pitch + Random.Range(0.25f, 0.7f));
            }

            yield return new WaitForSecondsRealtime(Random.Range(birdIntervalSeconds.x, birdIntervalSeconds.y));
        }
    }

    void PlayBird(AudioClip clip, Vector3 pos, float pitch, float volume)
    {
        var src = birdSources[nextBirdVoice];
        nextBirdVoice = (nextBirdVoice + 1) % birdSources.Length;
        src.transform.position = pos;
        src.pitch = pitch;
        src.volume = volume;
        src.clip = clip;
        src.Play();
    }

    Vector3 RandomBirdPosition()
    {
        Vector3 center = Vector3.zero;
        var listener = FindFirstObjectByType<AudioListener>();
        if (listener != null) center = listener.transform.position;
        Vector2 dir = Random.insideUnitCircle.normalized;
        float dist = Random.Range(birdDistance.x, birdDistance.y);
        return center + new Vector3(dir.x * dist, Random.Range(birdHeight.x, birdHeight.y), dir.y * dist);
    }

    static void EnsureAudioListener()
    {
        if (FindFirstObjectByType<AudioListener>() != null) return;
        var cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        if (cam != null) cam.gameObject.AddComponent<AudioListener>();
    }

    // ------------------------------------------------------------------
    // Procedural synthesis
    // ------------------------------------------------------------------

    /// <summary>Stereo loop: low wind + filtered leaf rustle, slowly swelling in gusts.</summary>
    static AudioClip SynthesizeBed(float seconds, int seed)
    {
        int n = Mathf.RoundToInt(seconds * SampleRate);
        int xfade = SampleRate * 2; // seamless loop crossfade
        int total = n + xfade;
        var rng = new System.Random(seed);
        var left = new float[total];
        var right = new float[total];

        // Gust envelopes: sums of slow sines with random phases (different per channel for width).
        float[] gf = { 0.031f, 0.067f, 0.113f, 0.19f };
        float[] gpL = new float[gf.Length], gpR = new float[gf.Length];
        for (int i = 0; i < gf.Length; i++) { gpL[i] = (float)rng.NextDouble() * 6.283f; gpR[i] = (float)rng.NextDouble() * 6.283f; }

        float bL = 0, bR = 0;                 // brown noise state (wind)
        float wlpL = 0, wlpR = 0;             // wind lowpass
        float lhpL = 0, lhpR = 0, lpPrevL = 0, lpPrevR = 0; // leaf highpass
        float llpL = 0, llpR = 0;             // leaf lowpass
        float windLp = 1f - Mathf.Exp(-2f * Mathf.PI * 350f / SampleRate);
        float leafLp = 1f - Mathf.Exp(-2f * Mathf.PI * 4500f / SampleRate);
        float leafHpA = Mathf.Exp(-2f * Mathf.PI * 1200f / SampleRate);

        for (int i = 0; i < total; i++)
        {
            float t = (float)i / SampleRate;
            float gL = 0, gR = 0;
            for (int k = 0; k < gf.Length; k++)
            {
                gL += Mathf.Sin(2f * Mathf.PI * gf[k] * t + gpL[k]);
                gR += Mathf.Sin(2f * Mathf.PI * gf[k] * t + gpR[k]);
            }
            gL = 0.55f + 0.45f * Mathf.Clamp(gL / gf.Length * 1.6f, -1f, 1f);
            gR = 0.55f + 0.45f * Mathf.Clamp(gR / gf.Length * 1.6f, -1f, 1f);

            float wL = (float)rng.NextDouble() * 2f - 1f;
            float wR = (float)rng.NextDouble() * 2f - 1f;

            // Wind: leaky-integrated (brown) noise, then lowpassed.
            bL = (bL + 0.02f * wL) * 0.995f;
            bR = (bR + 0.02f * wR) * 0.995f;
            wlpL += windLp * (bL - wlpL);
            wlpR += windLp * (bR - wlpR);

            // Leaves: white noise band-limited to ~1.2–4.5 kHz, follows gusts more strongly.
            llpL += leafLp * (wL - llpL);
            llpR += leafLp * (wR - llpR);
            lhpL = leafHpA * (lhpL + llpL - lpPrevL); lpPrevL = llpL;
            lhpR = leafHpA * (lhpR + llpR - lpPrevR); lpPrevR = llpR;

            left[i] = wlpL * 4.0f * gL + lhpL * 0.35f * gL * gL;
            right[i] = wlpR * 4.0f * gR + lhpR * 0.35f * gR * gR;
        }

        // Crossfade tail into head so the loop has no seam.
        for (int i = 0; i < xfade; i++)
        {
            float a = (float)i / xfade;
            left[i] = left[i] * a + left[n + i] * (1f - a);
            right[i] = right[i] * a + right[n + i] * (1f - a);
        }

        float peak = 0f;
        for (int i = 0; i < n; i++) peak = Mathf.Max(peak, Mathf.Abs(left[i]), Mathf.Abs(right[i]));
        float norm = peak > 0f ? 0.8f / peak : 1f;

        var data = new float[n * 2];
        for (int i = 0; i < n; i++) { data[i * 2] = left[i] * norm; data[i * 2 + 1] = right[i] * norm; }

        var clip = AudioClip.Create("ForestBed", n, 2, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    /// <summary>A short, soft bird call: a few tonal notes with pitch sweeps and gentle vibrato.</summary>
    static AudioClip SynthesizeChirp(int seed)
    {
        var rng = new System.Random(seed);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        int notes = rng.Next(2, 6);
        float baseFreq = R(2600f, 4200f);
        int style = rng.Next(0, 3); // 0 = down-sweeps, 1 = up-sweeps, 2 = warble

        var buf = new System.Collections.Generic.List<float>();
        for (int nIdx = 0; nIdx < notes; nIdx++)
        {
            float dur = R(0.05f, 0.16f);
            int len = Mathf.RoundToInt(dur * SampleRate);
            float f0 = baseFreq * R(0.9f, 1.15f);
            float f1 = style == 0 ? f0 * R(0.6f, 0.8f) : style == 1 ? f0 * R(1.15f, 1.4f) : f0 * R(0.95f, 1.05f);
            float vibRate = R(25f, 45f), vibDepth = style == 2 ? R(0.04f, 0.08f) : R(0.0f, 0.015f);
            float phase = 0f;

            for (int i = 0; i < len; i++)
            {
                float x = (float)i / len;
                float f = Mathf.Lerp(f0, f1, x * x * (3f - 2f * x));
                f *= 1f + vibDepth * Mathf.Sin(2f * Mathf.PI * vibRate * i / SampleRate);
                phase += 2f * Mathf.PI * f / SampleRate;
                // Smooth bell envelope avoids clicks.
                float env = Mathf.Sin(Mathf.PI * x);
                env *= env;
                float s = Mathf.Sin(phase) + 0.12f * Mathf.Sin(2f * phase);
                buf.Add(s * env * 0.5f);
            }

            int gap = Mathf.RoundToInt(R(0.03f, 0.12f) * SampleRate);
            for (int i = 0; i < gap; i++) buf.Add(0f);
            baseFreq *= R(0.94f, 1.06f);
        }

        var clip = AudioClip.Create("BirdChirp" + seed, buf.Count, 1, SampleRate, false);
        clip.SetData(buf.ToArray(), 0);
        return clip;
    }
}
