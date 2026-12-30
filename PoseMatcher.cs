using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Compares the user's mirror avatar (UserMirrorAvatar, driven by UserAvatarIK) with the ShadowInstructor,
/// joint by joint, and shows the result as a glowing frame around the MirrorQuad: grey when the pose
/// does not match, green when it does.
///
/// Both avatars use the same humanoid rig, so the main joints are compared directly in each avatar's own body
/// frame: upper arms (shoulder to elbow), forearms (elbow to wrist) and head orientation. Legs and spine are not
/// compared, because the headset and hands cannot track them, so the user's avatar does not move them.
///
/// The comparison is mirror-style: the user follows the instructor as if it were their reflection, which is how
/// both figures appear side by side in the mirror. The user's pose is checked against the instructor's poses over
/// the last moment (Timing Window), so following a little behind the instructor still counts.
///
/// Head-only exercises (head turns and neck tilts: seated 1 and 2, standing 3 and 4): only the head orientation is compared,
/// so where the hands are doesn't matter.
///
/// Finger exercises (seated exercise 9, finger splay): the hands are compared by how open they are, from the
/// hand-tracking skeletons (OVRSkeleton) for the user and the finger bones for the instructor. Openness combines how
/// straight the fingers are (0 = loose fist) and how far they are spread apart (1 = spread wide); the frame is green
/// while each tracked hand's openness is within Finger Tolerance of the instructor's.
///
/// Eye-level exercises (squats): the legs can't be tracked, so the match is measured from the change in eye level
/// instead. The user's squat depth is how far the headset has dropped below their standing eye level, as a share of
/// their standing eye height; the instructor's depth is the same share for its head. They match when the two depths
/// are within Eye Level Tolerance (again allowing for following slightly behind). Each dip below Rep Down Depth and
/// back up above Rep Up Depth counts as one repetition (RepCount).
/// </summary>
[DefaultExecutionOrder(20000)] // after the avatars are posed (Animator, UserAvatarIK, LockAvatarLegs)
public class PoseMatcher : MonoBehaviour
{
    [Header("Avatars to Compare (auto-found if empty)")]
    [Tooltip("The user's mirror avatar: the Animator under UserMirrorAvatar.")]
    [SerializeField] private Animator userAvatar;
    [Tooltip("The instructor: the Animator on ShadowInstructor.")]
    [SerializeField] private Animator shadowAvatar;

    [Header("Matching")]
    [Tooltip("Largest allowed difference in direction for an arm segment, in degrees.")]
    [SerializeField] private float armToleranceDegrees = 30f;
    [Tooltip("Largest allowed difference in head orientation, in degrees.")]
    [SerializeField] private float headToleranceDegrees = 25f;
    [Tooltip("Share of the compared joints that must match for the pose to count as matched.")]
    [Range(0f, 1f)] [SerializeField] private float requiredMatchFraction = 0.8f;
    [Tooltip("The user's pose may match any instructor pose from this many seconds back, so following slightly behind counts.")]
    [SerializeField] private float timingWindowSeconds = 1.0f;

    [Header("Head-Only Exercises")]
    [Tooltip("Animator states where only the head is compared (neck exercises): the hands may rest anywhere.")]
    [SerializeField] private string[] headOnlyExercises = { "Seated_HeadTurns", "Seated_LateralNeckTilts", "Standing_HeadTurns", "Standing_LateralNeckTilts" };

    [Header("Finger Exercises (finger splay)")]
    [Tooltip("Animator states where only how open the hands are is compared (spread fingers vs. fist).")]
    [SerializeField] private string[] fingerExercises = { "Seated_FingerSplay", "Standing_FingerSplay" };
    [Tooltip("Largest allowed difference in hand openness (0 = loose fist, 1 = fingers straight and spread wide).")]
    [Range(0f, 1f)] [SerializeField] private float fingerTolerance = 0.3f;
    [Tooltip("Finger straightness (knuckle-to-last-joint distance / finger length) of a loose fist and of a straight finger.")]
    [SerializeField] private Vector2 fingerStraightnessFistToOpen = new Vector2(0.80f, 0.98f);
    [Tooltip("Angle between the index and little fingers, in degrees, for fingers held together and spread wide.")]
    [SerializeField] private Vector2 fingerSpreadTogetherToWide = new Vector2(15f, 40f);

    [Header("Eye-Level Exercises (squats)")]
    [Tooltip("Animator states measured by the change in eye level instead of the arm and head joints.")]
    [SerializeField] private string[] eyeLevelExercises = { "Standing_Squats" };
    [Tooltip("The user's headset (auto-found: the OVRCameraRig's centre eye, or the main camera).")]
    [SerializeField] private Transform centerEyeAnchor;
    [Tooltip("Largest allowed difference in squat depth, as a share of standing eye height (0.06 is about 10cm).")]
    [SerializeField] private float eyeLevelTolerance = 0.06f;
    [Tooltip("A repetition starts when the eyes drop this share of standing eye height below standing (0.10 is about 16cm).")]
    [SerializeField] private float repDownDepth = 0.10f;
    [Tooltip("...and ends when the eyes are back within this share of standing eye height.")]
    [SerializeField] private float repUpDepth = 0.04f;
    [Tooltip("Standing eye height above the floor used when the headset's floor level is not known, in metres.")]
    [SerializeField] private float fallbackStandingEyeHeight = 1.60f;

    [Header("Toe & Heel Raises (standing exercise 5)")]
    [Tooltip("Animator states where the user's rise onto the toes / back onto the heels is read from the change in eye level.")]
    [SerializeField] private string[] toeHeelExercises = { ToeHeelRaiseTiming.StateName };
    [Tooltip("Change in eye level for a full rise onto the toes, as a share of standing eye height (0.04 is about 6.5cm).")]
    [SerializeField] private float toeRaiseEyeChange = 0.04f;
    [Tooltip("Change in eye level for a full rock back onto the heels, as a share of standing eye height (0.012 is about 2cm).")]
    [SerializeField] private float heelRaiseEyeChange = 0.012f;
    [Tooltip("Eye-level changes smaller than this (metres) are ignored, so normal swaying doesn't move the avatar's feet.")]
    [SerializeField] private float toeHeelDeadZone = 0.005f;
    [Tooltip("Largest allowed difference between the user's and the instructor's raise (0 = feet flat, 1 = full raise).")]
    [Range(0f, 1f)] [SerializeField] private float toeHeelTolerance = 0.35f;
    [Tooltip("How quickly the flat-feet eye level follows the user while the instructor's feet are flat (per second).")]
    [SerializeField] private float flatEyeLevelFollowRate = 1.5f;

    [Header("Mirror Frame Feedback")]
    [Tooltip("The mirror the frame is drawn around (auto-found: MirrorQuad).")]
    [SerializeField] private Transform mirrorQuad;
    [Tooltip("Material for the frame line. If empty, an unlit material is created at runtime.")]
    [SerializeField] private Material frameMaterial;
    [SerializeField] private float frameLineWidth = 0.06f;
    [Tooltip("Gap between the mirror's edge and the frame line, in metres.")]
    [SerializeField] private float frameGap = 0.02f;
    [ColorUsage(false, true)] [SerializeField] private Color matchedColor = new Color(0.0f, 1.6f, 0.45f, 1f);
    [ColorUsage(false, true)] [SerializeField] private Color unmatchedColor = new Color(0.45f, 0.45f, 0.45f, 1f);
    [Tooltip("How quickly the frame fades between grey and green.")]
    [SerializeField] private float colorBlendSpeed = 8f;

    /// <summary>True while the user's avatar matches the instructor's pose. Read by ExerciseSessionManager.</summary>
    public bool IsPoseMatched { get; private set; }

    /// <summary>Share of compared joints that currently match (0 to 1), for the best instructor pose in the timing window.</summary>
    public float MatchScore { get; private set; }

    /// <summary>True while the current exercise compares how open the hands are (finger splay).</summary>
    public bool IsFingerExercise => isActive && fingerMode;

    /// <summary>Instructor's hand openness (0 = loose fist, 1 = fingers spread wide).</summary>
    public float InstructorHandOpenness { get; private set; }

    /// <summary>User's hand openness per hand (0 = loose fist, 1 = spread wide), or -1 while that hand isn't tracked.</summary>
    public float UserLeftHandOpenness { get; private set; } = -1f;
    public float UserRightHandOpenness { get; private set; } = -1f;

    /// <summary>True while the current exercise is measured by the change in eye level (e.g. squats).</summary>
    public bool IsEyeLevelExercise => isActive && eyeLevelMode;

    /// <summary>Repetitions completed in the current eye-level exercise (e.g. squats).</summary>
    public int RepCount { get; private set; }

    /// <summary>User's current squat depth: eye drop below standing as a share of standing eye height (0 = standing).</summary>
    public float UserEyeDropFraction { get; private set; }

    /// <summary>Instructor's current squat depth: head drop below standing as a share of its standing head height.</summary>
    public float InstructorEyeDropFraction { get; private set; }

    /// <summary>True while the current exercise is Toe &amp; Heel Raises (standing exercise 5).</summary>
    public bool IsToeHeelExercise => isActive && toeHeelMode;

    /// <summary>True while the current exercise moves only the head (head turns, neck tilts).</summary>
    public bool IsHeadOnlyExercise => isActive && headOnlyMode;

    /// <summary>
    /// Toe &amp; Heel Raises: which raise the user's avatar shows. The eye level can't tell a toe raise from a heel raise,
    /// so it is the one the instructor is doing (or about to do): true = onto the toes, false = back onto the heels.
    /// </summary>
    public bool UserRaiseIsToe { get; private set; } = true;

    /// <summary>Toe &amp; Heel Raises: how far the user has raised (0 = feet flat, 1 = full raise), from the eye level.</summary>
    public float UserRaiseAmount { get; private set; }

    /// <summary>Toe &amp; Heel Raises: how far the instructor is onto its toes / back onto its heels (0 to 1).</summary>
    public float InstructorToeRaise { get; private set; }
    public float InstructorHeelRaise { get; private set; }

    private struct Segment
    {
        public HumanBodyBones from, to;
        public Segment(HumanBodyBones from, HumanBodyBones to) { this.from = from; this.to = to; }
    }

    private static readonly Segment[] ArmSegments =
    {
        new Segment(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
        new Segment(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
        new Segment(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
        new Segment(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
    };

    private struct PoseSample
    {
        public float time;
        public Vector3[] armDirections; // per ArmSegments entry, in the avatar's body frame
        public Quaternion head;          // head rotation in the avatar's body frame
        public bool valid;
    }

    private readonly List<PoseSample> shadowHistory = new List<PoseSample>();
    private bool isActive;

    private bool headOnlyMode;

    // Finger state
    private bool fingerMode;
    private readonly List<(float time, float openness)> shadowOpennessHistory = new List<(float time, float openness)>();
    private OVRHand leftHand, rightHand;
    private OVRSkeleton leftSkeleton, rightSkeleton;

    // Eye-level state
    private bool eyeLevelMode;
    private readonly List<(float time, float depth)> shadowDepthHistory = new List<(float time, float depth)>();
    private float calibratedStandingEyeHeight = -1f;      // from HeightCalibrator; < 0 = not calibrated
    private float userStandingEyeY = float.MinValue;      // highest eye level seen this exercise (world y)
    private float shadowStandingHeadHeight = float.MinValue; // highest head-above-feet height seen this exercise
    private bool repInProgress;
    private OVRCameraRig rig;

    // Toe & heel raise state
    private bool toeHeelMode;
    private readonly List<(float time, float toe, float heel)> shadowRaiseHistory = new List<(float time, float toe, float heel)>();
    private float userFlatEyeY = float.NaN; // the user's eye level with the feet flat (world y)
    private float shadowFlatSince = -1f;   // when the instructor's feet last became flat

    private LineRenderer frameLine;
    private Material frameMaterialInstance;
    private float feedback; // 0 = grey, 1 = green
    private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorID = Shader.PropertyToID("_Color");

    void Start()
    {
        FindReferences();
        BuildFrame();
        ApplyFrameColor();
    }

    void FindReferences()
    {
        if (userAvatar == null)
        {
            var go = GameObject.Find("UserMirrorAvatar");
            if (go != null) userAvatar = go.GetComponentInChildren<Animator>();
        }
        if (shadowAvatar == null)
        {
            var go = GameObject.Find("ShadowInstructor");
            if (go != null) shadowAvatar = go.GetComponentInChildren<Animator>();
        }
        if (mirrorQuad == null)
        {
            var go = GameObject.Find("MirrorQuad");
            if (go != null) mirrorQuad = go.transform;
        }
        if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
        if (rig != null)
        {
            if (leftHand == null && rig.leftHandAnchor != null) leftHand = rig.leftHandAnchor.GetComponentInChildren<OVRHand>(true);
            if (rightHand == null && rig.rightHandAnchor != null) rightHand = rig.rightHandAnchor.GetComponentInChildren<OVRHand>(true);
            if (leftSkeleton == null && rig.leftHandAnchor != null) leftSkeleton = rig.leftHandAnchor.GetComponentInChildren<OVRSkeleton>(true);
            if (rightSkeleton == null && rig.rightHandAnchor != null) rightSkeleton = rig.rightHandAnchor.GetComponentInChildren<OVRSkeleton>(true);
        }
        if (centerEyeAnchor == null)
        {
            if (rig != null) centerEyeAnchor = rig.centerEyeAnchor;
            else if (Camera.main != null) centerEyeAnchor = Camera.main.transform;
        }
    }

    /// <summary>Called by ExerciseSessionManager when a new exercise step starts.</summary>
    public void SetCurrentStep(ExerciseSessionManager.SessionMode mode, int stepIndex, string animState)
    {
        isActive = true;
        shadowHistory.Clear(); // don't compare against the previous exercise
        IsPoseMatched = false;
        MatchScore = 0f;
        eyeLevelMode = System.Array.IndexOf(eyeLevelExercises, animState) >= 0;
        headOnlyMode = System.Array.IndexOf(headOnlyExercises, animState) >= 0;
        fingerMode = System.Array.IndexOf(fingerExercises, animState) >= 0;
        toeHeelMode = System.Array.IndexOf(toeHeelExercises, animState) >= 0;
        shadowOpennessHistory.Clear();
        ResetEyeLevel();
    }

    void ResetEyeLevel()
    {
        shadowDepthHistory.Clear();
        userStandingEyeY = float.MinValue;
        shadowStandingHeadHeight = float.MinValue;
        repInProgress = false;
        RepCount = 0;
        UserEyeDropFraction = 0f;
        InstructorEyeDropFraction = 0f;
        shadowRaiseHistory.Clear();
        userFlatEyeY = float.NaN;
        shadowFlatSince = -1f;
        UserRaiseAmount = 0f;
        UserRaiseIsToe = true;
        InstructorToeRaise = 0f;
        InstructorHeelRaise = 0f;
    }

    /// <summary>Called by ExerciseSessionManager when the session ends or the user returns to the menu.</summary>
    public void ResetMatching()
    {
        isActive = false;
        shadowHistory.Clear();
        IsPoseMatched = false;
        MatchScore = 0f;
        eyeLevelMode = false;
        headOnlyMode = false;
        fingerMode = false;
        toeHeelMode = false;
        shadowOpennessHistory.Clear();
        ResetEyeLevel();
    }

    void LateUpdate()
    {
        if (userAvatar == null || shadowAvatar == null) FindReferences();

        if (isActive && eyeLevelMode)
            EvaluateEyeLevel();
        else if (isActive && toeHeelMode)
            EvaluateToeHeelRaises();
        else if (isActive && fingerMode)
            EvaluateFingers();
        else if (isActive)
            EvaluatePose();
        else
        {
            IsPoseMatched = false;
            MatchScore = 0f;
        }

        UpdateFrame();
    }

    // ---------------- Pose comparison ----------------

    void EvaluatePose()
    {
        PoseSample user = SamplePose(userAvatar);
        PoseSample shadow = SamplePose(shadowAvatar);
        if (!user.valid || !shadow.valid)
        {
            IsPoseMatched = false;
            MatchScore = 0f;
            return;
        }

        shadowHistory.Add(shadow);
        float oldest = Time.time - Mathf.Max(0f, timingWindowSeconds);
        while (shadowHistory.Count > 1 && shadowHistory[0].time < oldest) shadowHistory.RemoveAt(0);

        float best = 0f;
        foreach (var candidate in shadowHistory)
            best = Mathf.Max(best, CompareSamples(user, candidate));

        MatchScore = best;
        IsPoseMatched = best >= requiredMatchFraction;
    }

    /// <summary>Share of joints (4 arm segments + head) within tolerance. Head-only exercises compare just the head.</summary>
    float CompareSamples(PoseSample user, PoseSample shadow)
    {
        bool headMatched = Quaternion.Angle(user.head, shadow.head) <= headToleranceDegrees;
        if (headOnlyMode) return headMatched ? 1f : 0f;

        int matched = 0;
        for (int i = 0; i < ArmSegments.Length; i++)
            if (Vector3.Angle(user.armDirections[i], shadow.armDirections[i]) <= armToleranceDegrees) matched++;

        if (headMatched) matched++;

        return matched / (float)(ArmSegments.Length + 1);
    }

    PoseSample SamplePose(Animator avatar)
    {
        var sample = new PoseSample { time = Time.time, armDirections = new Vector3[ArmSegments.Length] };
        if (avatar == null || !avatar.isHuman) return sample;

        // Body frame: the avatar's own facing, so the two avatars compare even though they face different ways.
        Quaternion toBody = Quaternion.Inverse(avatar.transform.rotation);

        for (int i = 0; i < ArmSegments.Length; i++)
        {
            Transform a = avatar.GetBoneTransform(ArmSegments[i].from);
            Transform b = avatar.GetBoneTransform(ArmSegments[i].to);
            if (a == null || b == null) return sample;
            sample.armDirections[i] = toBody * (b.position - a.position).normalized;
        }

        Transform head = avatar.GetBoneTransform(HumanBodyBones.Head);
        if (head == null) return sample;
        sample.head = toBody * head.rotation;

        sample.valid = true;
        return sample;
    }

    // ---------------- Finger comparison (finger splay) ----------------

    private static readonly HumanBodyBones[][] InstructorFingers =
    {
        new[] { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
        new[] { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
        new[] { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
        new[] { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal },
        new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
        new[] { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
        new[] { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
        new[] { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
    };

    // Hand-tracking bones in the same order per hand: index, middle, ring, little (proximal, intermediate, distal)
    private static readonly OVRSkeleton.BoneId[][] TrackedFingers =
    {
        new[] { OVRSkeleton.BoneId.Hand_Index1, OVRSkeleton.BoneId.Hand_Index2, OVRSkeleton.BoneId.Hand_Index3 },
        new[] { OVRSkeleton.BoneId.Hand_Middle1, OVRSkeleton.BoneId.Hand_Middle2, OVRSkeleton.BoneId.Hand_Middle3 },
        new[] { OVRSkeleton.BoneId.Hand_Ring1, OVRSkeleton.BoneId.Hand_Ring2, OVRSkeleton.BoneId.Hand_Ring3 },
        new[] { OVRSkeleton.BoneId.Hand_Pinky1, OVRSkeleton.BoneId.Hand_Pinky2, OVRSkeleton.BoneId.Hand_Pinky3 },
    };

    void EvaluateFingers()
    {
        if (shadowAvatar == null || (leftSkeleton == null && rightSkeleton == null)) FindReferences();

        // Instructor: average of both hands
        float shadowLeft = InstructorOpenness(0), shadowRight = InstructorOpenness(4);
        if (shadowLeft < 0f || shadowRight < 0f)
        {
            IsPoseMatched = false;
            MatchScore = 0f;
            return;
        }
        InstructorHandOpenness = 0.5f * (shadowLeft + shadowRight);
        shadowOpennessHistory.Add((Time.time, InstructorHandOpenness));
        float oldest = Time.time - Mathf.Max(0f, timingWindowSeconds);
        while (shadowOpennessHistory.Count > 1 && shadowOpennessHistory[0].time < oldest) shadowOpennessHistory.RemoveAt(0);

        UserLeftHandOpenness = UserOpenness(leftHand, leftSkeleton);
        UserRightHandOpenness = UserOpenness(rightHand, rightSkeleton);

        // Each tracked hand must match the instructor (at any moment in the timing window); no tracked hand = no match
        float worst = -1f;
        foreach (float user in new[] { UserLeftHandOpenness, UserRightHandOpenness })
        {
            if (user < 0f) continue;
            float closest = float.MaxValue;
            foreach (var sample in shadowOpennessHistory) closest = Mathf.Min(closest, Mathf.Abs(user - sample.openness));
            worst = Mathf.Max(worst, closest);
        }
        if (worst < 0f)
        {
            IsPoseMatched = false;
            MatchScore = 0f;
            return;
        }
        MatchScore = Mathf.Clamp01(1f - worst / Mathf.Max(0.001f, 2f * fingerTolerance));
        IsPoseMatched = worst <= fingerTolerance;
    }

    /// <summary>Openness of one of the instructor's hands (first = 0 for the left, 4 for the right), or -1 if unavailable.</summary>
    float InstructorOpenness(int first)
    {
        if (shadowAvatar == null || !shadowAvatar.isHuman) return -1f;
        var chains = new Vector3[4][];
        for (int f = 0; f < 4; f++)
        {
            chains[f] = new Vector3[3];
            for (int j = 0; j < 3; j++)
            {
                Transform bone = shadowAvatar.GetBoneTransform(InstructorFingers[first + f][j]);
                if (bone == null) return -1f;
                chains[f][j] = bone.position;
            }
        }
        return HandOpenness(chains);
    }

    /// <summary>Openness of one of the user's hands from hand tracking, or -1 while it isn't tracked reliably.</summary>
    float UserOpenness(OVRHand hand, OVRSkeleton skeleton)
    {
        if (hand == null || skeleton == null || !hand.IsTracked || !hand.IsDataHighConfidence ||
            !skeleton.IsInitialized || !skeleton.IsDataValid) return -1f;
        var chains = new Vector3[4][];
        for (int f = 0; f < 4; f++)
        {
            chains[f] = new Vector3[3];
            for (int j = 0; j < 3; j++)
            {
                Transform bone = FindTrackedBone(skeleton, TrackedFingers[f][j]);
                if (bone == null) return -1f;
                chains[f][j] = bone.position;
            }
        }
        return HandOpenness(chains);
    }

    static Transform FindTrackedBone(OVRSkeleton skeleton, OVRSkeleton.BoneId id)
    {
        foreach (var bone in skeleton.Bones)
            if (bone.Id == id) return bone.Transform;
        return null;
    }

    /// <summary>
    /// Hand openness from four fingers (index, middle, ring, little), each given as its proximal, intermediate and
    /// distal joint positions: half from how straight the fingers are, half from how far index and little are spread.
    /// Works the same for the instructor's rig and the hand-tracking skeleton, as it only uses joint geometry.
    /// </summary>
    public float HandOpenness(Vector3[][] fingers)
    {
        float straightness = 0f;
        foreach (var f in fingers)
        {
            float length = Vector3.Distance(f[0], f[1]) + Vector3.Distance(f[1], f[2]);
            straightness += length > 1e-5f ? Vector3.Distance(f[0], f[2]) / length : 1f;
        }
        straightness /= fingers.Length;
        float spread = Vector3.Angle(fingers[0][1] - fingers[0][0], fingers[3][1] - fingers[3][0]);

        float straight = Mathf.InverseLerp(fingerStraightnessFistToOpen.x, fingerStraightnessFistToOpen.y, straightness);
        float wide = Mathf.InverseLerp(fingerSpreadTogetherToWide.x, fingerSpreadTogetherToWide.y, spread);
        return 0.5f * (straight + wide);
    }

    // ---------------- Eye-level comparison (squats) ----------------

    void EvaluateEyeLevel()
    {
        if (centerEyeAnchor == null || shadowAvatar == null || !shadowAvatar.isHuman) FindReferences();
        Transform shadowHead = shadowAvatar != null ? shadowAvatar.GetBoneTransform(HumanBodyBones.Head) : null;
        Transform leftFoot = shadowAvatar != null ? shadowAvatar.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
        Transform rightFoot = shadowAvatar != null ? shadowAvatar.GetBoneTransform(HumanBodyBones.RightFoot) : null;
        if (centerEyeAnchor == null || shadowHead == null || leftFoot == null || rightFoot == null)
        {
            IsPoseMatched = false;
            MatchScore = 0f;
            return;
        }

        // Instructor: head height above its feet; standing = the highest seen during this exercise
        float headHeight = shadowHead.position.y - Mathf.Min(leftFoot.position.y, rightFoot.position.y);
        shadowStandingHeadHeight = Mathf.Max(shadowStandingHeadHeight, headHeight);
        InstructorEyeDropFraction = Mathf.Max(0f, (shadowStandingHeadHeight - headHeight) / Mathf.Max(0.1f, shadowStandingHeadHeight));

        // User: eye level from the headset; standing = the highest seen during this exercise
        float eyeY = centerEyeAnchor.position.y;
        userStandingEyeY = Mathf.Max(userStandingEyeY, eyeY);
        float standingEyeHeight = UserStandingEyeHeight();
        UserEyeDropFraction = Mathf.Max(0f, (userStandingEyeY - eyeY) / standingEyeHeight);

        // Compare with the instructor's depth over the timing window, so following slightly behind still counts
        shadowDepthHistory.Add((Time.time, InstructorEyeDropFraction));
        float oldest = Time.time - Mathf.Max(0f, timingWindowSeconds);
        while (shadowDepthHistory.Count > 1 && shadowDepthHistory[0].time < oldest) shadowDepthHistory.RemoveAt(0);

        float closest = float.MaxValue;
        foreach (var sample in shadowDepthHistory)
            closest = Mathf.Min(closest, Mathf.Abs(UserEyeDropFraction - sample.depth));

        // Score: 1 when the depths agree, falling to 0 at twice the tolerance
        MatchScore = Mathf.Clamp01(1f - closest / Mathf.Max(0.001f, 2f * eyeLevelTolerance));
        IsPoseMatched = closest <= eyeLevelTolerance;

        // Repetitions: down past repDownDepth, then back up within repUpDepth
        if (!repInProgress && UserEyeDropFraction >= repDownDepth) repInProgress = true;
        else if (repInProgress && UserEyeDropFraction <= repUpDepth)
        {
            repInProgress = false;
            RepCount++;
        }
    }

    // ---------------- Toe & heel raises (standing exercise 5) ----------------

    // Where the instructor is in its Toe & Heel Raises loop (seconds), or -1 while it is playing something else.
    float InstructorLoopTime()
    {
        if (shadowAvatar == null || !shadowAvatar.isActiveAndEnabled || shadowAvatar.runtimeAnimatorController == null) return -1f;
        var state = shadowAvatar.GetCurrentAnimatorStateInfo(0);
        if (!state.IsName(ToeHeelRaiseTiming.StateName)) return -1f;
        return state.normalizedTime * ToeHeelRaiseTiming.LoopSeconds;
    }

    /// <summary>
    /// How far the user has raised (0 = feet flat, 1 = full raise) from how far their eye level has moved (metres, either
    /// way), the change of a full raise and the dead zone that ignores swaying.
    /// </summary>
    public static float RaiseFromEyeChange(float change, float fullRaiseChange, float deadZone) =>
        Mathf.Clamp01((Mathf.Abs(change) - deadZone) / Mathf.Max(0.002f, fullRaiseChange - deadZone));

    void EvaluateToeHeelRaises()
    {
        if (centerEyeAnchor == null || shadowAvatar == null) FindReferences();
        if (centerEyeAnchor == null)
        {
            IsPoseMatched = false;
            MatchScore = 0f;
            return;
        }

        // Instructor: exactly where it is in the loop
        float t = InstructorLoopTime();
        InstructorToeRaise = t < 0f ? 0f : ToeHeelRaiseTiming.ToeAmount(t);
        InstructorHeelRaise = t < 0f ? 0f : ToeHeelRaiseTiming.HeelAmount(t);
        if (t >= 0f) UserRaiseIsToe = ToeHeelRaiseTiming.IsNearerToeRaise(t);

        // User: change in eye level from where it is with the feet flat
        float eyeY = centerEyeAnchor.position.y;
        bool shadowFlat = InstructorToeRaise < 0.01f && InstructorHeelRaise < 0.01f;
        if (!shadowFlat) shadowFlatSince = -1f;
        else if (shadowFlatSince < 0f) shadowFlatSince = Time.time;
        if (float.IsNaN(userFlatEyeY))
        {
            userFlatEyeY = eyeY;
        }
        else if (shadowFlatSince >= 0f && Time.time - shadowFlatSince >= Mathf.Min(0.4f, timingWindowSeconds))
        {
            // The instructor has had its feet flat for a moment (the user has had time to follow): this is the flat level
            userFlatEyeY = Mathf.Lerp(userFlatEyeY, eyeY, 1f - Mathf.Exp(-flatEyeLevelFollowRate * Time.deltaTime));
        }
        float change = Mathf.Abs(eyeY - userFlatEyeY);
        userStandingEyeY = userFlatEyeY; // for UserStandingEyeHeight when the height isn't calibrated
        float standing = UserStandingEyeHeight();
        UserRaiseAmount = RaiseFromEyeChange(change, (UserRaiseIsToe ? toeRaiseEyeChange : heelRaiseEyeChange) * standing, toeHeelDeadZone);

        // Compare with the instructor's raise of the same kind over the timing window
        shadowRaiseHistory.Add((Time.time, InstructorToeRaise, InstructorHeelRaise));
        float oldest = Time.time - Mathf.Max(0f, timingWindowSeconds);
        while (shadowRaiseHistory.Count > 1 && shadowRaiseHistory[0].time < oldest) shadowRaiseHistory.RemoveAt(0);
        float closest = float.MaxValue;
        foreach (var sample in shadowRaiseHistory)
            closest = Mathf.Min(closest, Mathf.Abs(UserRaiseAmount - (UserRaiseIsToe ? sample.toe : sample.heel)));

        MatchScore = Mathf.Clamp01(1f - closest / Mathf.Max(0.001f, 2f * toeHeelTolerance));
        IsPoseMatched = closest <= toeHeelTolerance;
    }

    /// <summary>The user's standing eye height (metres above the floor) measured by the Height Calibration.</summary>
    public void SetCalibratedStandingEyeHeight(float eyeHeight) => calibratedStandingEyeHeight = eyeHeight;

    /// <summary>
    /// The user's standing eye height above the floor. With a floor-level tracking origin the floor is the rig's
    /// tracking space; otherwise (eye-level origin, or no rig) a typical standing eye height is assumed.
    /// </summary>
    float UserStandingEyeHeight()
    {
        // Measured by the Height Calibration (HeightCalibrator)
        if (calibratedStandingEyeHeight > 0.5f) return calibratedStandingEyeHeight;
        if (rig != null && rig.trackingSpace != null && OVRManager.instance != null &&
            OVRManager.instance.trackingOriginType != OVRManager.TrackingOrigin.EyeLevel)
        {
            float h = userStandingEyeY - rig.trackingSpace.position.y;
            if (h > 0.9f && h < 2.3f) return h;
        }
        return Mathf.Max(0.5f, fallbackStandingEyeHeight);
    }

    // ---------------- Mirror frame ----------------

    void BuildFrame()
    {
        if (mirrorQuad == null)
        {
            Debug.LogWarning("PoseMatcher: no MirrorQuad assigned or found; the match frame is not shown.", this);
            return;
        }

        // Remove any stale copy (e.g. one that was saved into the scene): it would stay grey and cover this frame
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i);
            if (child.name == "MirrorMatchFrame") Destroy(child.gameObject);
        }

        var go = new GameObject("MirrorMatchFrame");
        go.hideFlags = HideFlags.DontSave; // runtime-only: never written into the scene
        go.transform.SetParent(transform, false);
        frameLine = go.AddComponent<LineRenderer>();
        frameLine.loop = true;
        frameLine.positionCount = 4;
        frameLine.useWorldSpace = true;
        frameLine.alignment = LineAlignment.TransformZ; // ribbon lies flat in the mirror's plane
        frameLine.widthMultiplier = frameLineWidth;
        frameLine.numCornerVertices = 0;               // square corners
        frameLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        frameLine.receiveShadows = false;

        if (frameMaterial != null)
            frameMaterialInstance = new Material(frameMaterial);
        else
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            frameMaterialInstance = new Material(shader);
        }
        frameLine.sharedMaterial = frameMaterialInstance;

        PlaceFrame();
    }

    void PlaceFrame()
    {
        if (frameLine == null || mirrorQuad == null) return;

        var t = frameLine.transform;
        t.rotation = mirrorQuad.rotation;

        // A Unity quad faces -Z, toward the room: draw just in front of it, around its edge.
        Vector3 scale = mirrorQuad.lossyScale;
        float halfWidth = 0.5f * Mathf.Abs(scale.x) + frameGap + frameLineWidth * 0.5f;
        float halfHeight = 0.5f * Mathf.Abs(scale.y) + frameGap + frameLineWidth * 0.5f;
        Vector3 center = mirrorQuad.position - mirrorQuad.forward * 0.02f;
        Vector3 right = mirrorQuad.right * halfWidth;
        Vector3 up = mirrorQuad.up * halfHeight;

        frameLine.SetPosition(0, center - right - up);
        frameLine.SetPosition(1, center - right + up);
        frameLine.SetPosition(2, center + right + up);
        frameLine.SetPosition(3, center + right - up);
        frameLine.widthMultiplier = frameLineWidth;
    }

    void UpdateFrame()
    {
        if (frameLine == null) return;
        PlaceFrame(); // follows the mirror if it is moved

        float target = IsPoseMatched ? 1f : 0f;
        feedback = Mathf.MoveTowards(feedback, target, Time.deltaTime * colorBlendSpeed);
        ApplyFrameColor();
    }

    void ApplyFrameColor()
    {
        if (frameLine == null) return;
        Color c = Color.Lerp(unmatchedColor, matchedColor, feedback);
        frameLine.startColor = c;
        frameLine.endColor = c;
        if (frameMaterialInstance != null)
        {
            if (frameMaterialInstance.HasProperty(BaseColorID)) frameMaterialInstance.SetColor(BaseColorID, c);
            if (frameMaterialInstance.HasProperty(ColorID)) frameMaterialInstance.SetColor(ColorID, c);
        }
    }

    void OnDestroy()
    {
        if (frameMaterialInstance != null) Destroy(frameMaterialInstance);
    }
}
