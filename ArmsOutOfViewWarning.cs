using TMPro;
using UnityEngine;

/// <summary>
/// Shows "Arms out of view, please adjust position" in the mirror, above the user's avatar, while an exercise is
/// running and one of the user's hands is outside the headset's tracking view (so the avatar's arm has dropped).
///
/// The text lives in the reflected scene on the MirrorOnly layer: the mirror camera (PlanarReflection) sees it,
/// the player's own camera does not. It faces the mirror camera so it reads correctly in the mirror, and is kept
/// inside the mirror's view if the avatar's head is near the top edge.
///
/// Spawns itself at startup when the scene has a UserAvatarIK; a copy placed in the scene is used instead.
/// Head-only exercises (head turns, neck tilts) and Toe &amp; Heel Raises are skipped by default, since the hands
/// usually rest out of view during them.
/// </summary>
public class ArmsOutOfViewWarning : MonoBehaviour
{
    [TextArea] public string message = "Arms out of view,\nplease adjust position";

    [Header("References (auto-found if empty)")]
    public UserAvatarIK userAvatar;
    public ExerciseSessionManager session;
    public PoseMatcher poseMatcher;

    [Header("When to show")]
    [Tooltip("Seconds a hand must stay out of view before the message appears (avoids flicker on brief drops).")]
    public float showDelay = 0.5f;
    [Tooltip("Seconds both hands must be back in view before the message hides.")]
    public float hideDelay = 0.3f;
    public bool skipHeadOnlyExercises = true;
    public bool skipToeHeelRaises = true;

    [Header("Look")]
    [Tooltip("Height of the text above the avatar's head, in metres.")]
    public float heightAboveHead = 0.35f;
    public float fontSize = 1.1f;
    public Color textColor = new Color(1f, 0.82f, 0.35f);
    public float fadeSeconds = 0.25f;
    [Tooltip("Keep the text below this share of the mirror's height (0 = bottom, 1 = top edge).")]
    [Range(0.5f, 1f)] public float maxViewportY = 0.9f;
    public string reflectionLayer = "MirrorOnly";

    static ArmsOutOfViewWarning instance;

    TextMeshPro text;
    Camera mirrorCamera;
    float outOfViewTime, inViewTime;
    bool visible;
    float alpha;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null || FindFirstObjectByType<ArmsOutOfViewWarning>() != null) return;
        if (FindFirstObjectByType<UserAvatarIK>() == null) return;
        new GameObject("ArmsOutOfViewWarning").AddComponent<ArmsOutOfViewWarning>();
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
        if (userAvatar == null) userAvatar = FindFirstObjectByType<UserAvatarIK>();
        if (session == null) session = FindFirstObjectByType<ExerciseSessionManager>();
        if (poseMatcher == null) poseMatcher = FindFirstObjectByType<PoseMatcher>();

        var go = new GameObject("ArmsOutOfViewText");
        go.transform.SetParent(transform, false);
        int layer = LayerMask.NameToLayer(reflectionLayer);
        if (layer >= 0) go.layer = layer;
        else Debug.LogWarning($"ArmsOutOfViewWarning: no '{reflectionLayer}' layer; the message will also be visible outside the mirror.", this);

        text = go.AddComponent<TextMeshPro>();
        text.text = message;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.fontStyle = FontStyles.Bold;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color32(0, 0, 0, 200);
        text.rectTransform.sizeDelta = new Vector2(3f, 0.6f);
        var r = text.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        ApplyAlpha();
        go.SetActive(false);
    }

    void LateUpdate()
    {
        if (text == null) return;
        float dt = Time.deltaTime;

        bool wanted = ShouldWarn();
        if (wanted) { outOfViewTime += dt; inViewTime = 0f; }
        else { inViewTime += dt; outOfViewTime = 0f; }

        if (!visible && wanted && outOfViewTime >= showDelay) visible = true;
        else if (visible && !wanted && inViewTime >= hideDelay) visible = false;

        alpha = fadeSeconds > 0f ? Mathf.MoveTowards(alpha, visible ? 1f : 0f, dt / fadeSeconds) : (visible ? 1f : 0f);
        bool show = alpha > 0.001f;
        if (text.gameObject.activeSelf != show) text.gameObject.SetActive(show);
        if (!show) return;

        if (text.text != message) text.text = message;
        ApplyAlpha();
        Place();
    }

    bool ShouldWarn()
    {
        if (userAvatar == null || session == null || !session.IsSessionActive) return false;
        if (poseMatcher != null)
        {
            if (skipHeadOnlyExercises && poseMatcher.IsHeadOnlyExercise) return false;
            if (skipToeHeelRaises && poseMatcher.IsToeHeelExercise) return false;
        }
        return userAvatar.AnyHandOutOfView;
    }

    void Place()
    {
        Transform head = userAvatar != null ? userAvatar.AvatarHead : null;
        if (head == null) return;

        Vector3 pos = head.position + Vector3.up * heightAboveHead;

        if (mirrorCamera == null)
        {
            var camGo = GameObject.Find("Mirror Reflection Camera"); // created by PlanarReflection
            if (camGo != null) mirrorCamera = camGo.GetComponent<Camera>();
        }

        if (mirrorCamera != null)
        {
            // Keep the text inside the mirror's view.
            Vector3 vp = mirrorCamera.WorldToViewportPoint(pos);
            if (vp.z > 0f && vp.y > maxViewportY)
            {
                vp.y = maxViewportY;
                pos = mirrorCamera.ViewportToWorldPoint(vp);
            }
            // Face the mirror camera so the text reads correctly in the reflection.
            text.transform.SetPositionAndRotation(pos, mirrorCamera.transform.rotation);
        }
        else
        {
            // The mirror camera looks back into the room along -Z (see PlanarReflection).
            text.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.back, Vector3.up));
        }
    }

    void ApplyAlpha()
    {
        Color c = textColor;
        c.a *= alpha;
        text.color = c;
    }
}
