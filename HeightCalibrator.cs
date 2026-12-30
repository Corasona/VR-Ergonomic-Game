using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Measures the user's body so the mirror avatar and the feedback frame work for any height.
///
/// Started from the start screen's "Height Calibration" button, it guides the user through two steps:
///   1. Stand up straight, look ahead, arms relaxed: measures the standing eye height above the floor.
///   2. Stretch both arms straight out in front at shoulder height and hold: measures shoulder height and width
///      and the shoulder-to-wrist arm length.
/// Each step waits until the user holds still for a moment, and shows a countdown.
///
/// The measurements go to UserAvatarIK (which maps the user's hands onto the avatar's arms: without them it assumes a
/// 1.75 m adult, so a shorter user's avatar never straightens its arms and raised arms look too low) and to PoseMatcher
/// (standing eye height for the squat depth). They are saved and re-applied at the next launch.
///
/// If the user does step 1 sitting down, the eye height is far too low for their arm length; the standing eye height
/// is then estimated from the arm length instead.
/// </summary>
public class HeightCalibrator : MonoBehaviour
{
    [Header("Target Anchors to Adjust")]
    [SerializeField] private Transform mirrorAndInstructorParent;
    [SerializeField] private Transform uiCanvasParent;
    [SerializeField] private Transform mainCameraTransform;

    [Header("Default Offsets")]
    [SerializeField] private float targetDistanceInFront = 2.0f; // 2 meters forward
    [SerializeField] private Vector3 seatedOffset = new Vector3(0, -0.2f, 0);

    [Header("Calibration UI")]
    [Tooltip("Panel with the calibration instructions, shown while calibrating.")]
    [SerializeField] private GameObject calibrationPanel;
    [SerializeField] private TMP_Text calibrationText;
    [Tooltip("Label of the panel's button: 'Cancel' while calibrating, 'Close' when done.")]
    [SerializeField] private TMP_Text actionButtonLabel;
    [Tooltip("Hidden while calibrating (the Seated / Standing / Height Calibration buttons).")]
    [SerializeField] private GameObject[] hideWhileCalibrating;

    [Header("Uses the Measurements")]
    [SerializeField] private UserAvatarIK userAvatarIK;
    [SerializeField] private PoseMatcher poseMatcher;

    [Header("Tracking (auto-found if empty)")]
    [SerializeField] private Transform leftHandAnchor;
    [SerializeField] private Transform rightHandAnchor;

    [Header("Timing")]
    [SerializeField] private float getReadySeconds = 3f;
    [Tooltip("How long the user holds each position while it is measured.")]
    [SerializeField] private float holdSeconds = 2f;
    [Tooltip("Head/hands may move this much (metres) during the hold.")]
    [SerializeField] private float stillTolerance = 0.04f;

    [Header("Reference Body")]
    [Tooltip("Standing eye height of the body UserAvatarIK's default measurements were set for (about 1.75 m tall).")]
    [SerializeField] private float referenceEyeHeight = 1.64f;

    /// <summary>Called after a calibration completes and its measurements are applied.</summary>
    public UnityEvent onCalibrated = new UnityEvent();

    // Measurements
    public bool IsCalibrated { get; private set; }
    public bool IsCalibrating { get; private set; }
    public BodyMeasurements Measurements { get; private set; }

    [System.Serializable]
    public struct BodyMeasurements
    {
        public float eyeHeight;          // standing eye height above the floor (m)
        public float armLength;          // shoulder to wrist (m)
        public float shoulderHalfWidth;  // half the distance between the shoulders (m)
        public float shoulderDrop;       // shoulders below the eyes (m)
        public bool heightFromArms;      // eye height estimated from the arm length (user was not standing)

        /// <summary>Approximate body height: the eyes sit at about 93.5% of standing height.</summary>
        public float BodyHeight => eyeHeight / 0.935f;
    }

    // Typical proportions, relative to standing eye height (from the 1.75 m defaults of UserAvatarIK)
    public const float ArmToEyeHeight = 0.60f / 1.64f;
    private const float MinEyeHeight = 0.95f, MaxEyeHeight = 2.20f;
    // Eye height below this many arm lengths means the user was sitting (standing is ~2.7, seated ~2.0)
    private const float SeatedEyeToArmRatio = 2.25f;

    private const string PrefsKey = "HeightCalibration.";

    private OVRCameraRig rig;
    private Coroutine routine;

    // UserAvatarIK defaults (for a 1.75 m adult), scaled to the user
    private bool ikDefaultsStored;
    private float ikShoulderBack, ikTorsoLength;
    private Vector2 ikEyeAboveNeck;

    void Start()
    {
        FindReferences();
        if (calibrationPanel != null) calibrationPanel.SetActive(false);
        if (LoadSaved(out var saved)) Apply(saved);
    }

    void FindReferences()
    {
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig != null)
        {
            if (mainCameraTransform == null) mainCameraTransform = rig.centerEyeAnchor;
            if (leftHandAnchor == null) leftHandAnchor = rig.leftHandAnchor;
            if (rightHandAnchor == null) rightHandAnchor = rig.rightHandAnchor;
        }
        if (mainCameraTransform == null && Camera.main != null) mainCameraTransform = Camera.main.transform;
        if (userAvatarIK == null) userAvatarIK = FindFirstObjectByType<UserAvatarIK>();
        if (poseMatcher == null) poseMatcher = FindFirstObjectByType<PoseMatcher>();
        if (userAvatarIK != null && !ikDefaultsStored)
        {
            ikShoulderBack = userAvatarIK.userShoulderBack;
            ikTorsoLength = userAvatarIK.userTorsoLength;
            ikEyeAboveNeck = userAvatarIK.eyeAboveAndInFrontOfNeck;
            ikDefaultsStored = true;
        }
    }

    /// <summary>Called when a workout set is chosen: places the workout HUD next to the mirror.</summary>
    public void CalibrateUserPosture(bool isSeatedMode)
    {
        CancelCalibration();

        // Keep mirror and instructor parent at their correct design-time positions in front of the mirror,
        // rather than jumping or shifting to the side/far right.

        // Place UI Canvas right next to the mirror at eye level
        if (uiCanvasParent != null)
        {
            uiCanvasParent.position = new Vector3(-1.40f, 1.99f, 4.96f);
            uiCanvasParent.localScale = new Vector3(0.001f, 0.001f, 0.001f);
        }
    }

    // ---------------- Guided calibration ----------------

    /// <summary>Starts the guided calibration (the start screen's "Height Calibration" button).</summary>
    public void StartCalibration()
    {
        FindReferences();
        if (routine != null) StopCoroutine(routine);
        IsCalibrating = true;
        SetMenuButtonsVisible(false);
        if (calibrationPanel != null) calibrationPanel.SetActive(true);
        SetButtonLabel("Cancel");
        routine = StartCoroutine(CalibrationRoutine());
    }

    /// <summary>Stops a calibration in progress and closes the panel (keeps the previous measurements).</summary>
    public void CancelCalibration()
    {
        if (routine != null) StopCoroutine(routine);
        routine = null;
        IsCalibrating = false;
        if (calibrationPanel != null) calibrationPanel.SetActive(false);
        SetMenuButtonsVisible(true);
    }

    /// <summary>The panel's button: cancels while calibrating, closes the panel when done.</summary>
    public void CloseOrCancel() => CancelCalibration();

    IEnumerator CalibrationRoutine()
    {
        if (mainCameraTransform == null)
        {
            Show("Height calibration is not available: no headset camera found.");
            SetButtonLabel("Close");
            IsCalibrating = false;
            yield break;
        }

        // Step 1: standing eye height
        float eyeHeight = 0f;
        yield return GetReady("Step 1 of 2\n\nStand up straight and look straight ahead at the mirror, arms relaxed at your sides.");
        yield return HoldStill("Step 1 of 2\n\nStand up straight and look straight ahead.", false, (eye, l, r) => eyeHeight = eye.y - FloorY());

        // Step 2: arms straight out in front at shoulder height
        Vector3 eyePos = Vector3.zero, leftHand = Vector3.zero, rightHand = Vector3.zero;
        const string armsText = "Step 2 of 2\n\nStretch both arms straight out in front of you at shoulder height, palms down, and hold.";
        yield return GetReady(armsText);
        yield return HoldStill(armsText, true, (eye, l, r) => { eyePos = eye; leftHand = l; rightHand = r; });

        var m = Compute(eyePos, leftHand, rightHand, eyeHeight);
        Apply(m);
        Save(m);
        IsCalibrated = true;

        string note = m.heightFromArms ? "\n(Seated, so height was estimated from arm length.)" : "";
        Show($"Calibration complete!\nHeight: about {m.BodyHeight * 100f:F0} cm, arm length: {m.armLength * 100f:F0} cm{note}\n\nChoose the Seated or Standing set to begin.");
        SetButtonLabel("Close");
        IsCalibrating = false;
        routine = null;
        onCalibrated.Invoke();
    }

    IEnumerator GetReady(string instructions)
    {
        for (float t = getReadySeconds; t > 0f; t -= Time.deltaTime)
        {
            Show($"{instructions}\n\nGet ready... {Mathf.CeilToInt(t)}");
            yield return null;
        }
    }

    /// <summary>
    /// Waits until the user holds the position still for holdSeconds (with the hands tracked and held out in front
    /// when needHands), then reports the averaged eye and hand positions.
    /// </summary>
    IEnumerator HoldStill(string instructions, bool needHands, System.Action<Vector3, Vector3, Vector3> done)
    {
        Vector3 sumEye = Vector3.zero, sumL = Vector3.zero, sumR = Vector3.zero, firstEye = Vector3.zero, firstL = Vector3.zero, firstR = Vector3.zero;
        int n = 0;
        float held = 0f;
        while (true)
        {
            Vector3 eye = mainCameraTransform.position;
            Vector3 l = leftHandAnchor != null ? leftHandAnchor.position : Vector3.zero;
            Vector3 r = rightHandAnchor != null ? rightHandAnchor.position : Vector3.zero;

            string problem = null;
            if (needHands)
            {
                if (!HandTracked(leftHandAnchor, true) || !HandTracked(rightHandAnchor, false))
                    problem = "Keep both hands in view of the headset.";
                else if (!ArmsOutInFront(eye, l, r))
                    problem = "Raise both arms straight out in front of you, at shoulder height.";
            }

            bool moved = n > 0 && (Vector3.Distance(eye, firstEye) > stillTolerance ||
                                   (needHands && (Vector3.Distance(l, firstL) > stillTolerance || Vector3.Distance(r, firstR) > stillTolerance)));
            if (problem != null || moved)
            {
                // Start the hold again
                n = 0; held = 0f;
                sumEye = sumL = sumR = Vector3.zero;
                Show($"{instructions}\n\n{problem ?? "Hold still..."}");
                yield return null;
                continue;
            }

            if (n == 0) { firstEye = eye; firstL = l; firstR = r; }
            sumEye += eye; sumL += l; sumR += r; n++;
            held += Time.deltaTime;
            Show($"{instructions}\n\nHold still... {Mathf.CeilToInt(Mathf.Max(0f, holdSeconds - held))}");
            if (held >= holdSeconds) break;
            yield return null;
        }
        done(sumEye / n, sumL / n, sumR / n);
    }

    // Hands roughly level, at least 25 cm in front of the eyes and between 5 and 60 cm below them
    static bool ArmsOutInFront(Vector3 eye, Vector3 l, Vector3 r)
    {
        Vector3 mid = 0.5f * (l + r);
        Vector3 fwd = Vector3.ProjectOnPlane(mid - eye, Vector3.up);
        float drop = eye.y - mid.y;
        return fwd.magnitude > 0.25f && drop > 0.05f && drop < 0.60f && Mathf.Abs(l.y - r.y) < 0.15f;
    }

    bool HandTracked(Transform anchor, bool left)
    {
        if (anchor == null || !anchor.gameObject.activeInHierarchy) return false;
        var hand = anchor.GetComponentInChildren<OVRHand>();
        if (hand != null && hand.IsTracked) return true;
        return OVRInput.GetControllerPositionTracked(left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch);
    }

    float FloorY()
    {
        // Floor-level tracking: the tracking space sits on the floor
        if (rig != null && rig.trackingSpace != null) return rig.trackingSpace.position.y;
        return 0f;
    }

    /// <summary>
    /// Body measurements from the averaged positions of the arms-out pose (eye, both hand anchors) and the standing
    /// eye height measured in step 1. Hands held straight out at shoulder height sit level with the shoulders,
    /// a shoulder width apart, an arm's length in front of the shoulders.
    /// </summary>
    public static BodyMeasurements Compute(Vector3 eye, Vector3 leftHand, Vector3 rightHand, float standingEyeHeight)
    {
        Vector3 mid = 0.5f * (leftHand + rightHand);
        Vector3 fwd = Vector3.ProjectOnPlane(mid - eye, Vector3.up);
        fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);

        var m = new BodyMeasurements();
        m.shoulderDrop = Mathf.Clamp(eye.y - mid.y, 0.12f, 0.40f);
        m.shoulderHalfWidth = Mathf.Clamp(0.5f * Mathf.Abs(Vector3.Dot(rightHand - leftHand, right)), 0.11f, 0.26f);

        // Shoulders sit behind the eyes; that distance scales with body size (8 cm for the 0.25 m shoulder drop)
        float back = 0.08f * m.shoulderDrop / 0.25f;
        Vector3 lShoulder = eye - Vector3.up * m.shoulderDrop - fwd * back - right * m.shoulderHalfWidth;
        Vector3 rShoulder = eye - Vector3.up * m.shoulderDrop - fwd * back + right * m.shoulderHalfWidth;
        m.armLength = Mathf.Clamp(0.5f * (Vector3.Distance(leftHand, lShoulder) + Vector3.Distance(rightHand, rShoulder)), 0.35f, 0.85f);

        // Sitting during step 1 (or no floor reference): estimate the standing eye height from the arm length
        if (standingEyeHeight < MinEyeHeight || standingEyeHeight > MaxEyeHeight || standingEyeHeight < SeatedEyeToArmRatio * m.armLength)
        {
            m.eyeHeight = Mathf.Clamp(m.armLength / ArmToEyeHeight, MinEyeHeight, MaxEyeHeight);
            m.heightFromArms = true;
        }
        else
        {
            m.eyeHeight = standingEyeHeight;
        }
        return m;
    }

    /// <summary>Gives the measurements to the mirror avatar and the pose matcher.</summary>
    public void Apply(BodyMeasurements m)
    {
        FindReferences();
        Measurements = m;
        IsCalibrated = true;
        float scale = m.eyeHeight / referenceEyeHeight;
        if (userAvatarIK != null)
        {
            userAvatarIK.userArmLength = m.armLength;
            userAvatarIK.userShoulderHalfWidth = m.shoulderHalfWidth;
            userAvatarIK.userShoulderDrop = m.shoulderDrop;
            userAvatarIK.userShoulderBack = ikShoulderBack * m.shoulderDrop / 0.25f;
            userAvatarIK.userTorsoLength = ikTorsoLength * scale;
            userAvatarIK.eyeAboveAndInFrontOfNeck = ikEyeAboveNeck * scale;
            userAvatarIK.RecalibrateUpright();
        }
        if (poseMatcher != null) poseMatcher.SetCalibratedStandingEyeHeight(m.eyeHeight);
    }

    // ---------------- Saved measurements ----------------

    void Save(BodyMeasurements m)
    {
        PlayerPrefs.SetFloat(PrefsKey + "EyeHeight", m.eyeHeight);
        PlayerPrefs.SetFloat(PrefsKey + "ArmLength", m.armLength);
        PlayerPrefs.SetFloat(PrefsKey + "ShoulderHalfWidth", m.shoulderHalfWidth);
        PlayerPrefs.SetFloat(PrefsKey + "ShoulderDrop", m.shoulderDrop);
        PlayerPrefs.SetInt(PrefsKey + "HeightFromArms", m.heightFromArms ? 1 : 0);
        PlayerPrefs.Save();
    }

    static bool LoadSaved(out BodyMeasurements m)
    {
        m = new BodyMeasurements();
        if (!PlayerPrefs.HasKey(PrefsKey + "ArmLength")) return false;
        m.eyeHeight = PlayerPrefs.GetFloat(PrefsKey + "EyeHeight");
        m.armLength = PlayerPrefs.GetFloat(PrefsKey + "ArmLength");
        m.shoulderHalfWidth = PlayerPrefs.GetFloat(PrefsKey + "ShoulderHalfWidth");
        m.shoulderDrop = PlayerPrefs.GetFloat(PrefsKey + "ShoulderDrop");
        m.heightFromArms = PlayerPrefs.GetInt(PrefsKey + "HeightFromArms") == 1;
        return m.eyeHeight > 0.5f && m.armLength > 0.2f;
    }

    // ---------------- UI helpers ----------------

    void Show(string text)
    {
        if (calibrationText != null) calibrationText.text = text;
    }

    void SetButtonLabel(string label)
    {
        if (actionButtonLabel != null) actionButtonLabel.text = label;
    }

    void SetMenuButtonsVisible(bool visible)
    {
        if (hideWhileCalibrating == null) return;
        foreach (var go in hideWhileCalibrating)
            if (go != null) go.SetActive(visible);
    }
}
