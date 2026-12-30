using UnityEngine;

/// <summary>
/// Drives the UserMirrorAvatar's arms and head from the VR user's head and hands, like a mirror reflection.
///
/// Each of the user's hands is measured from an estimated shoulder (derived from the headset position),
/// scaled from the user's arm length to the avatar's arm length, reflected through the mirror plane and
/// placed relative to the avatar's real shoulder bone. The avatar's shoulders, arm length and head are read
/// from its live skeleton, never from hard-coded heights: with no clip in its Idle state the humanoid settles
/// well below its edit-mode bind pose, and targets based on the bind pose put the hands a metre too high.
///
/// Hands come from the OVRCameraRig hand anchors (controllers or tracked hands). When a hand loses tracking,
/// its last pose is held briefly, then the avatar's arm eases down to hang at its side.
///
/// The avatar's head copies the headset's full rotation (turn, nod and ear-to-shoulder tilt), mirrored, so
/// PoseMatcher can compare head movement with the instructor's. Hands and head are measured in the user's body
/// frame (facing the mirror, User Body Yaw), so turning the head does not swing the avatar's arms.
///
/// Seated set: while a seated session is on screen the avatar sits (Animator state "Seated": hips on the seat, knees
/// bent, feet on the floor); otherwise it keeps its standing pose (state "Idle"), so the standing set is unchanged.
///
/// Torso lean: when the user leans forward (e.g. the hip hinge in seated exercise 7), the avatar's whole upper body
/// hinges forward at the hips by the same angle, back kept straight, feet held in place. The lean is measured from
/// the headset: the base of the neck (estimated from the eye position and head rotation, so nodding alone is not a
/// lean) rotating about an estimated hip pivot below where the neck was when the user sat upright.
///
/// Fingers: with hand tracking, the avatar's fingers copy the user's (mirrored, like the arms): each finger joint's
/// bend is read from the hand-tracking skeleton (OVRSkeleton) and set on the avatar through its humanoid finger muscles,
/// calibrated once on this avatar so a straight finger looks straight and a fist looks like a fist. How far the fingers
/// are spread is copied too. With controllers, or when a hand loses tracking, the fingers ease back to the animation.
///
/// Toe &amp; Heel Raises (standing exercise 5): the feet can't be tracked, so the change in the user's eye level drives
/// the avatar's feet. PoseMatcher reads how far the user has risen or sunk and which raise the instructor is doing;
/// the avatar does that raise (onto the toes, or back onto the heels with the toes lifted) by the same amount, its
/// body rising or settling so the feet stay on the floor. The foot poses are the instructor's (same muscle values).
/// </summary>
[RequireComponent(typeof(Animator))]
public class UserAvatarIK : MonoBehaviour
{
    [Header("Tracking References (auto-found if empty)")]
    public Transform centerEyeAnchor;
    public Transform leftHandAnchor;
    public Transform rightHandAnchor;
    public OVRHand leftOVRHand;
    public OVRHand rightOVRHand;

    [Header("Mirror Placement")]
    public Transform rootToLock;               // UserMirrorAvatar (auto-set when this script is on child 'Neck Stretching')
    public float floorY = 0.84f;
    public float alignX = 0.28f;
    public float alignZ = 4.3f;
    [Tooltip("Yaw the avatar faces. The mirror is a camera behind MirrorQuad looking back at the room (toward -Z), so 0 (facing +Z) shows the avatar's front in the mirror.")]
    public float facingYaw = 0f;
    [Tooltip("Move like a reflection: your right hand drives the avatar's left hand, mirrored left/right.")]
    public bool mirrorFacing = true;

    [Header("User Body Estimate (from the headset)")]
    [Tooltip("World yaw the user's body faces, in degrees: toward the mirror. SpawnAligner turns the rig so the user starts facing +Z, the mirror, so 0.")]
    public float userBodyYaw = 0f;
    [Tooltip("Shoulder to wrist length of the user, in metres.")]
    public float userArmLength = 0.60f;
    [Tooltip("Half the distance between the user's shoulders, in metres.")]
    public float userShoulderHalfWidth = 0.18f;
    [Tooltip("How far the user's shoulders sit below their eyes, in metres.")]
    public float userShoulderDrop = 0.25f;
    [Tooltip("How far the user's shoulders sit behind their eyes, in metres.")]
    public float userShoulderBack = 0.08f;

    [Header("Torso Lean (from the headset)")]
    [Tooltip("Hinge the avatar's upper body forward at the hips when the user leans forward.")]
    public bool followTorsoLean = true;
    [Tooltip("Seated: distance from the base of the neck down to the hip joints, in metres.")]
    public float userTorsoLength = 0.55f;
    [Tooltip("Where the eyes sit relative to the base of the neck (up, forward), in metres. Removes the eye movement caused by nodding.")]
    public Vector2 eyeAboveAndInFrontOfNeck = new Vector2(0.10f, 0.08f);
    [Tooltip("Leans smaller than this are ignored (posture sway), in degrees.")]
    public float leanDeadZone = 3f;
    [Tooltip("Largest forward lean shown, in degrees.")]
    public float maxForwardLean = 60f;
    [Tooltip("How quickly the avatar's lean follows the user's.")]
    public float leanSmoothing = 10f;
    [Tooltip("While the user is nearly upright, the upright reference slowly follows them (seconds), so shifting in the chair doesn't read as a lean.")]
    public float uprightDriftSeconds = 20f;

    [Header("Seated Set")]
    [Tooltip("Animator state with the seated legs pose, played while a seated session is on screen.")]
    public string seatedState = "Seated";
    [Tooltip("Animator state for the standing pose (start screen and standing set).")]
    public string standingState = "Idle";
    [Tooltip("Seconds to blend between sitting and standing.")]
    public float sitTransitionSeconds = 0.4f;
    [Tooltip("How far the avatar is lowered while standing, so its feet rest on the stone slab instead of floating above it (metres). The seated pose is placed by its own clip.")]
    public float standingFloorDrop = 0.104f;

    [Header("IK Settings")]
    [Range(0f, 1f)] public float handIKWeight = 1.0f;
    [Tooltip("How much the avatar's head follows the headset rotation.")]
    [Range(0f, 1f)] public float headIKWeight = 1.0f;
    public float blendSpeed = 18.0f;
    [Tooltip("Seconds to hold a hand's last pose after it loses tracking, before relaxing the arm.")]
    public float trackingLossHold = 0.4f;

    [Header("Squats (standing exercise 1)")]
    [Tooltip("Animator state playing the instructor's squat clip, its time driven by the Squat Time parameter (normalized).")]
    public string squatState = "UserSquat";
    [Tooltip("Float parameter that sets how far into the squat clip the avatar is (normalized time).")]
    public string squatTimeParameter = "SquatTime";
    [Tooltip("How quickly the avatar's squat depth follows the user's eye level.")]
    public float squatSmoothing = 12f;

    [Header("Toe & Heel Raises (standing exercise 5)")]
    [Tooltip("Reads the user's raise from the eye level (auto-found).")]
    public PoseMatcher poseMatcher;
    [Tooltip("Seconds to blend the avatar's feet in and out of the toe & heel raise poses.")]
    public float footRaiseBlendSeconds = 0.3f;

    [Header("Fingers (hand tracking)")]
    [Tooltip("Copy the user's finger movement onto the avatar while hands are tracked.")]
    public bool followFingers = true;
    [Tooltip("How quickly the avatar's fingers follow the user's.")]
    public float fingerSmoothing = 20f;
    [Tooltip("Seconds to blend the avatar's fingers between the user's and the animation when hand tracking starts or stops.")]
    public float fingerBlendSeconds = 0.25f;
    [Tooltip("Angle between the index and little fingers (degrees) with the fingers together and spread wide.")]
    public Vector2 fingerSpreadTogetherToWide = new Vector2(15f, 40f);
    [Tooltip("Finger Spread muscle used for fingers together and spread wide.")]
    public Vector2 fingerSpreadMuscle = new Vector2(-0.4f, 1f);
    [Tooltip("Angle between the thumb and the index finger (degrees) with the thumb tucked in and spread out.")]
    public Vector2 thumbSpreadTuckedToWide = new Vector2(20f, 55f);
    [Tooltip("Thumb Spread muscle used for the thumb tucked in and spread out.")]
    public Vector2 thumbSpreadMuscle = new Vector2(-0.6f, 1f);

    private Animator animator;
    private Transform avatarLeftShoulder, avatarRightShoulder, avatarHead;

    // Avatar measurements, refreshed every frame from the final pose (local to rootToLock).
    private Vector3 leftShoulderLocal, rightShoulderLocal;
    private Quaternion headRestLocal = Quaternion.identity; // avatar head looking straight ahead, relative to rootToLock
    private float avatarArmLength = 0.5f;
    private bool measured;

    private Vector3 leftTarget, rightTarget;
    private float leftWeight, rightWeight;
    private float leftLostTime, rightLostTime;

    // Torso lean state
    private ExerciseSessionManager session;
    private Vector3 uprightNeck;          // base of the user's neck when sitting upright (world)
    private bool hasUprightNeck;
    private float userLean;               // user's current forward lean, degrees (raw, before dead zone)
    private float avatarLean;             // smoothed lean applied to the avatar, degrees
    private Transform avatarLeftFoot, avatarRightFoot;
    private Vector3 leftFootLocal, rightFootLocal; // feet while upright (local to rootToLock): held in place while leaning
    private bool hasFeet;

    private bool isSeated;
    private string currentBodyState;  // Animator state played for the body: standing, seated or squat
    private float avatarSquatDepth;   // smoothed eye-drop fraction shown by the avatar
    // The squat clip is grounded for the instructor's placement: lift (or lower) the avatar so its feet stay at the
    // height they have in the standing pose. Heights are of the lower foot above rootToLock, from the animator output.
    private float standingFootHeight = float.NaN;
    private float squatFootLift;

    // Standing_Squats.anim (3s loop): the head's drop below standing, as a share of standing head height, while the
    // clip lowers from 0.2s to 1.4s (measured on this rig every 0.1s). Used to find the clip time for the user's depth.
    private const float SquatClipSeconds = 3f, SquatDownStart = 0.2f, SquatSampleStep = 0.1f;
    private static readonly float[] SquatDepthCurve =
        { 0f, 0.0002f, 0.0038f, 0.0136f, 0.0249f, 0.0400f, 0.0607f, 0.0823f, 0.1081f, 0.1318f, 0.1577f, 0.1790f, 0.1878f };

    // Toe & heel raises: foot and toe bone rotations (local) and the body's height change for feet flat, on the toes
    // and on the heels, measured once on this avatar; and how much of the raise pose is shown.
    private static readonly HumanBodyBones[] RaiseBones =
        { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes };
    private Transform[] raiseBones;
    private Quaternion[][] raiseRotations; // [flat, toes, heels][bone]
    private float[] raiseLift;             // [flat, toes, heels]: body height change from the animated pose (metres)
    private bool raisePosesMeasured, raisePosesValid;
    private float footRaiseWeight;
    private float floorDrop = -1f; // current vertical drop of the root, blended between standing and seated

    // Fingers. Finger order everywhere: thumb, index, middle, ring, little; joints 1..3 (Unity's finger muscles 1, 2, 3).
    private static readonly string[] FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" };
    private OVRSkeleton leftOVRSkeleton, rightOVRSkeleton;
    private HumanPoseHandler fingerPoseHandler;
    private HumanPose fingerPose;
    private Transform[] fingerSaveTransforms;   // everything SetHumanPose may move, restored after reading the fingers
    private Vector3[] fingerSavedPos;
    private Quaternion[] fingerSavedRot;
    private Transform[][] avatarFingerBones;    // [avatar side 0 = left, 1 = right][finger * 3 + joint]
    private int[][] stretchMuscle;              // [side][finger * 3 + joint]
    private int[][] spreadMuscle;               // [side][finger]
    private float[] fingerCalMuscle;            // muscle values sampled when calibrating, from straight (+1) to curled (-1)
    private float[][][] fingerCalAngle;         // [side][finger * 3 + joint][sample]: joint bend at that muscle value (degrees)
    private int[][] fingerCalStart;             // [side][finger * 3 + joint]: sample where that joint is straightest
    private bool fingersCalibrated, fingersValid;
    private readonly float[][] fingerStretch = { new float[15], new float[15] }; // smoothed muscle targets per avatar side
    private readonly float[][] fingerSpread = { new float[5], new float[5] };
    private readonly float[] fingerWeight = new float[2];
    private readonly bool[] fingerHasTarget = new bool[2];
    private OVRSkeleton[] cachedSkeleton = new OVRSkeleton[2];
    private Transform[][] cachedChains = new Transform[2][]; // per user hand: [finger * 5 + point] base, j1, j2, j3, tip

    /// <summary>The user's current forward lean, in degrees (0 = upright).</summary>
    public float UserLeanDegrees => userLean;

    /// <summary>True while a hand has been out of the headset's view long enough that the avatar's arm drops to its side.</summary>
    public bool AnyHandOutOfView => measured && (leftLostTime >= trackingLossHold || rightLostTime >= trackingLossHold);

    /// <summary>The avatar's head bone (for placing feedback above it in the mirror).</summary>
    public Transform AvatarHead => avatarHead;

    private Quaternion AvatarRotation => Quaternion.Euler(0f, facingYaw, 0f);
    private Quaternion UserBody => Quaternion.Euler(0f, userBodyYaw, 0f);
    private Transform Root => rootToLock != null ? rootToLock : transform;

    void Awake()
    {
        animator = GetComponent<Animator>();
        if (rootToLock == null)
            rootToLock = transform.parent != null && transform.parent.name == "UserMirrorAvatar" ? transform.parent : transform;

        avatarLeftShoulder = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        avatarRightShoulder = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        avatarHead = animator.GetBoneTransform(HumanBodyBones.Head);
        avatarLeftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
        avatarRightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
    }

    void Start()
    {
        var rig = FindFirstObjectByType<OVRCameraRig>();
        if (centerEyeAnchor == null)
        {
            if (rig != null) centerEyeAnchor = rig.centerEyeAnchor;
            else if (Camera.main != null) centerEyeAnchor = Camera.main.transform;
        }
        if (rig != null)
        {
            if (leftHandAnchor == null) leftHandAnchor = rig.leftHandAnchor;
            if (rightHandAnchor == null) rightHandAnchor = rig.rightHandAnchor;
        }
        foreach (var hand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (hand.transform.IsChildOf(Root)) continue;
            if (leftOVRHand == null && leftHandAnchor != null && hand.transform.IsChildOf(leftHandAnchor)) leftOVRHand = hand;
            else if (rightOVRHand == null && rightHandAnchor != null && hand.transform.IsChildOf(rightHandAnchor)) rightOVRHand = hand;
        }

        leftOVRSkeleton = FindUserSkeleton(leftOVRHand, leftHandAnchor);
        rightOVRSkeleton = FindUserSkeleton(rightOVRHand, rightHandAnchor);

        session = FindFirstObjectByType<ExerciseSessionManager>();
        if (session != null) session.onSessionStarted.AddListener(RecalibrateUpright);

        LockRoot();
    }

    void OnDestroy()
    {
        if (session != null) session.onSessionStarted.RemoveListener(RecalibrateUpright);
        fingerPoseHandler?.Dispose();
        fingerPoseHandler = null;
    }

    OVRSkeleton FindUserSkeleton(OVRHand hand, Transform anchor)
    {
        OVRSkeleton s = hand != null ? hand.GetComponent<OVRSkeleton>() : null;
        if (s == null && anchor != null)
            foreach (var c in anchor.GetComponentsInChildren<OVRSkeleton>(true))
                if (!c.transform.IsChildOf(Root)) { s = c; break; }
        return s;
    }

    /// <summary>Takes the user's current posture as upright (called when a session starts).</summary>
    public void RecalibrateUpright()
    {
        if (centerEyeAnchor == null) return;
        uprightNeck = NeckBase();
        hasUprightNeck = true;
        userLean = 0f;
    }

    // Base of the user's neck, estimated from the headset: the eyes sit above and in front of it,
    // so this point doesn't move when the user only nods or turns their head.
    Vector3 NeckBase() =>
        centerEyeAnchor.position - centerEyeAnchor.rotation * new Vector3(0f, eyeAboveAndInFrontOfNeck.x, eyeAboveAndInFrontOfNeck.y);

    // Standing sessions: stepping forward would look like a lean, so the torso lean is only used seated.
    bool LeanAllowed =>
        followTorsoLean && !(session != null && session.IsSessionActive && session.CurrentMode == ExerciseSessionManager.SessionMode.Standing);

    void UpdateUserLean(float dt)
    {
        if (centerEyeAnchor == null || !LeanAllowed)
        {
            userLean = 0f;
        }
        else
        {
            Vector3 neck = NeckBase();
            if (!hasUprightNeck) { uprightNeck = neck; hasUprightNeck = true; }

            // Hip pivot: straight below where the neck was when upright. Lean = forward tilt of hip -> neck.
            Vector3 hip = uprightNeck - Vector3.up * userTorsoLength;
            Vector3 d = Quaternion.Inverse(UserBody) * (neck - hip); // x right, y up, z forward
            float lean = Mathf.Atan2(d.z, Mathf.Max(0.05f, d.y)) * Mathf.Rad2Deg;

            if (lean < 0f)
            {
                // Sitting more upright (or further back) than the reference: that is the new upright.
                uprightNeck = neck;
                lean = 0f;
            }
            else if (lean < leanDeadZone * 2f && uprightDriftSeconds > 0f)
            {
                // Nearly upright: let the reference follow slowly, so shifting in the chair isn't read as a lean.
                uprightNeck = Vector3.Lerp(uprightNeck, neck, dt / uprightDriftSeconds);
            }
            userLean = lean;
        }

        float shown = Mathf.Clamp(userLean - leanDeadZone, 0f, maxForwardLean);
        avatarLean = Mathf.Lerp(avatarLean, shown, 1f - Mathf.Exp(-leanSmoothing * dt));
    }

    void LockRoot()
    {
        if (rootToLock == null) return;
        // Standing: lowered onto the slab. Seated: the seated clip puts the feet on the slab. Blend with the sit/stand change.
        float target = isSeated ? 0f : standingFloorDrop;
        if (floorDrop < 0f) floorDrop = target;
        floorDrop = Mathf.MoveTowards(floorDrop, target, standingFloorDrop * Time.deltaTime / Mathf.Max(0.01f, sitTransitionSeconds));
        rootToLock.position = new Vector3(alignX, floorY - floorDrop + squatFootLift, alignZ);
        rootToLock.rotation = AvatarRotation;
    }

    // Sit while a seated session is on screen (from choosing the seated set until returning to the main menu).
    // Squats: while the squat exercise runs the avatar plays the instructor's squat clip at the user's depth.
    void UpdateSeatedPose()
    {
        bool wantSeated = session != null && session.IsSessionOnScreen &&
                          session.CurrentMode == ExerciseSessionManager.SessionMode.Seated;
        isSeated = wantSeated;

        if (poseMatcher == null) poseMatcher = FindFirstObjectByType<PoseMatcher>();
        bool wantSquat = !wantSeated && poseMatcher != null && poseMatcher.IsEyeLevelExercise &&
                         animator.HasState(0, Animator.StringToHash(squatState));
        if (wantSquat) UpdateSquatTime(poseMatcher.UserEyeDropFraction, Time.deltaTime);
        else avatarSquatDepth = 0f;

        string state = wantSeated ? seatedState : wantSquat ? squatState : standingState;
        if (state == currentBodyState) return;
        if (currentBodyState == null && state == standingState) { currentBodyState = state; return; } // already the default
        currentBodyState = state;
        if (!animator.HasState(0, Animator.StringToHash(state)))
        {
            Debug.LogWarning($"UserAvatarIK: Animator has no '{state}' state.", this);
            return;
        }
        animator.CrossFadeInFixedTime(state, sitTransitionSeconds);
    }

    // Sets the squat clip time that shows the user's eye drop (share of standing eye height) on the avatar.
    void UpdateSquatTime(float userDepth, float dt)
    {
        avatarSquatDepth = Mathf.Lerp(avatarSquatDepth, userDepth, 1f - Mathf.Exp(-squatSmoothing * dt));
        if (!string.IsNullOrEmpty(squatTimeParameter))
            animator.SetFloat(squatTimeParameter, SquatClipTime(avatarSquatDepth) / SquatClipSeconds);
    }

    // Feet as the animator posed them (before the toe & heel raise moves the body), relative to the root.
    void UpdateSquatFootLift(Transform root)
    {
        if (avatarLeftFoot == null || avatarRightFoot == null) return;
        float foot = Mathf.Min(avatarLeftFoot.position.y, avatarRightFoot.position.y) - root.position.y; // local: unaffected by the lift itself
        bool squatInvolved = currentBodyState == squatState ||
                             (animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName(squatState));
        if (!squatInvolved)
        {
            if (!isSeated && currentBodyState != seatedState && !animator.IsInTransition(0)) standingFootHeight = foot;
            squatFootLift = 0f;
        }
        else if (!float.IsNaN(standingFootHeight))
        {
            squatFootLift = standingFootHeight - foot;
        }
    }

    /// <summary>Time in Standing_Squats.anim (seconds) at which the head has dropped by this share of its standing height.</summary>
    public static float SquatClipTime(float depth)
    {
        var c = SquatDepthCurve;
        if (depth <= 0f) return SquatDownStart;
        for (int i = 1; i < c.Length; i++)
            if (depth <= c[i])
                return SquatDownStart + SquatSampleStep * (i - 1 + Mathf.InverseLerp(c[i - 1], c[i], depth));
        return SquatDownStart + SquatSampleStep * (c.Length - 1); // deeper than the instructor: its lowest pose
    }

    void Update()
    {
        LockRoot();
        UpdateSeatedPose();
        if (!measured) return; // wait for one evaluated pose so the shoulders are where the animator puts them

        float dt = Time.deltaTime;
        UpdateUserLean(dt);

        // In a mirror, the user's right hand shows on the reflection's left side.
        bool swap = mirrorFacing;
        UpdateHandTarget(swap ? rightHandAnchor : leftHandAnchor, swap ? rightOVRHand : leftOVRHand,
                         swap ? OVRInput.Controller.RTouch : OVRInput.Controller.LTouch,
                         swap ? 1f : -1f, Root.TransformPoint(leftShoulderLocal), -1f,
                         dt, ref leftTarget, ref leftWeight, ref leftLostTime);
        UpdateHandTarget(swap ? leftHandAnchor : rightHandAnchor, swap ? leftOVRHand : rightOVRHand,
                         swap ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch,
                         swap ? -1f : 1f, Root.TransformPoint(rightShoulderLocal), 1f,
                         dt, ref rightTarget, ref rightWeight, ref rightLostTime);
    }

    void LateUpdate()
    {
        // Measure the avatar from its final pose. IK moves only the arms below the shoulders,
        // so the shoulder bones stay where the animator puts them.
        if (avatarLeftShoulder == null || avatarRightShoulder == null) return;
        var root = Root;
        UpdateSquatFootLift(root);
        leftShoulderLocal = root.InverseTransformPoint(avatarLeftShoulder.position);
        rightShoulderLocal = root.InverseTransformPoint(avatarRightShoulder.position);
        if (avatarLean < 0.05f && avatarLeftFoot != null && avatarRightFoot != null)
        {
            // Feet in the upright pose: these are held in place while the upper body leans.
            leftFootLocal = root.InverseTransformPoint(avatarLeftFoot.position);
            rightFootLocal = root.InverseTransformPoint(avatarRightFoot.position);
            hasFeet = true;
        }
        if (!measured)
        {
            // First posed frame, before any head rotation is applied: the head looking straight ahead.
            if (avatarHead != null) headRestLocal = Quaternion.Inverse(root.rotation) * avatarHead.rotation;

            var lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (lower != null && hand != null)
                avatarArmLength = Vector3.Distance(avatarLeftShoulder.position, lower.position) + Vector3.Distance(lower.position, hand.position);

            leftTarget = RestPose(Root.TransformPoint(leftShoulderLocal), -1f);
            rightTarget = RestPose(Root.TransformPoint(rightShoulderLocal), 1f);
            leftWeight = rightWeight = handIKWeight;
            measured = true;
            return;
        }

        ApplyHeadRotation(root);
        ApplyToeHeelRaise(Time.deltaTime);
        ApplyFingers(Time.deltaTime);
    }

    // ---------------- Fingers (hand tracking) ----------------

    void ApplyFingers(float dt)
    {
        if (!followFingers) { fingerWeight[0] = fingerWeight[1] = 0f; return; }

        // In a mirror, the user's right hand drives the reflection's left hand.
        bool swap = mirrorFacing;
        for (int side = 0; side < 2; side++)
        {
            bool userRight = swap ? side == 0 : side == 1;
            OVRHand hand = userRight ? rightOVRHand : leftOVRHand;
            OVRSkeleton skel = userRight ? rightOVRSkeleton : leftOVRSkeleton;
            if (skel == null) { skel = FindUserSkeleton(hand, userRight ? rightHandAnchor : leftHandAnchor); if (userRight) rightOVRSkeleton = skel; else leftOVRSkeleton = skel; }

            bool tracked = hand != null && skel != null && hand.IsTracked && hand.IsDataHighConfidence &&
                           skel.IsInitialized && skel.IsDataValid;
            if (tracked && !fingersCalibrated) CalibrateFingers();
            if (tracked && fingersValid && ReadUserFingers(side, userRight ? 1 : 0, skel, dt))
                fingerWeight[side] = Mathf.MoveTowards(fingerWeight[side], 1f, dt / Mathf.Max(0.01f, fingerBlendSeconds));
            else
                fingerWeight[side] = Mathf.MoveTowards(fingerWeight[side], 0f, dt / Mathf.Max(0.01f, fingerBlendSeconds));
            if (fingerWeight[side] <= 0f) fingerHasTarget[side] = false;
        }
        if (!fingersValid || (fingerWeight[0] <= 0f && fingerWeight[1] <= 0f)) return;

        // Pose the fingers through the humanoid muscles, keep only the finger bones, and put everything else back.
        SaveFingerPoseState();
        fingerPoseHandler.GetHumanPose(ref fingerPose);
        for (int side = 0; side < 2; side++)
        {
            if (fingerWeight[side] <= 0f) continue;
            for (int i = 0; i < 15; i++) fingerPose.muscles[stretchMuscle[side][i]] = fingerStretch[side][i];
            for (int f = 0; f < 5; f++) fingerPose.muscles[spreadMuscle[side][f]] = fingerSpread[side][f];
        }
        fingerPoseHandler.SetHumanPose(ref fingerPose);

        var posed = new Quaternion[2][];
        for (int side = 0; side < 2; side++)
        {
            posed[side] = new Quaternion[15];
            for (int i = 0; i < 15; i++) posed[side][i] = avatarFingerBones[side][i].localRotation;
        }
        RestoreFingerPoseState();
        for (int side = 0; side < 2; side++)
        {
            if (fingerWeight[side] <= 0f) continue;
            for (int i = 0; i < 15; i++)
            {
                var bone = avatarFingerBones[side][i];
                bone.localRotation = Quaternion.Slerp(bone.localRotation, posed[side][i], fingerWeight[side]);
            }
        }
    }

    /// <summary>Reads one tracked hand and updates the avatar side's smoothed finger muscle targets.</summary>
    bool ReadUserFingers(int side, int userHand, OVRSkeleton skel, float dt)
    {
        var chain = UserFingerChains(userHand, skel);
        if (chain == null) return false;

        var stretch = new float[15];
        for (int f = 0; f < 5; f++)
        {
            for (int j = 0; j < 3; j++)
            {
                Vector3 a = chain[f * 5 + j].position, b = chain[f * 5 + j + 1].position, c = chain[f * 5 + j + 2].position;
                float bend = Vector3.Angle(b - a, c - b);
                stretch[f * 3 + j] = MuscleForBend(side, f * 3 + j, bend);
            }
        }
        // The thumb's base joint swings across the palm rather than bending like a knuckle, so its angle from the
        // wrist doesn't measure it: it follows the rest of the thumb (tucks in as the thumb curls).
        stretch[0] = 0.5f * (stretch[1] + stretch[2]);

        // Spread: index-to-little angle for the four fingers, thumb-to-index angle for the thumb.
        Vector3 Dir(int f) => chain[f * 5 + 2].position - chain[f * 5 + 1].position;
        float wide = Mathf.InverseLerp(fingerSpreadTogetherToWide.x, fingerSpreadTogetherToWide.y, Vector3.Angle(Dir(1), Dir(4)));
        float thumbWide = Mathf.InverseLerp(thumbSpreadTuckedToWide.x, thumbSpreadTuckedToWide.y, Vector3.Angle(Dir(0), Dir(1)));
        var spread = new float[5];
        spread[0] = Mathf.Lerp(thumbSpreadMuscle.x, thumbSpreadMuscle.y, thumbWide);
        for (int f = 1; f < 5; f++) spread[f] = Mathf.Lerp(fingerSpreadMuscle.x, fingerSpreadMuscle.y, wide);

        float t = fingerHasTarget[side] ? 1f - Mathf.Exp(-fingerSmoothing * dt) : 1f;
        for (int i = 0; i < 15; i++) fingerStretch[side][i] = Mathf.Lerp(fingerStretch[side][i], stretch[i], t);
        for (int f = 0; f < 5; f++) fingerSpread[side][f] = Mathf.Lerp(fingerSpread[side][f], spread[f], t);
        fingerHasTarget[side] = true;
        return true;
    }

    /// <summary>
    /// For one user hand: per finger (thumb, index, middle, ring, little) the wrist, the three joints and the tip,
    /// from the hand-tracking skeleton (OVR or OpenXR bone set). Null until the skeleton has its bones.
    /// </summary>
    Transform[] UserFingerChains(int userHand, OVRSkeleton skel)
    {
        if (cachedSkeleton[userHand] == skel && cachedChains[userHand] != null && cachedChains[userHand][0] != null)
            return cachedChains[userHand];

        var t = skel.GetSkeletonType();
        bool xr = t == OVRSkeleton.SkeletonType.XRHandLeft || t == OVRSkeleton.SkeletonType.XRHandRight;
        OVRSkeleton.BoneId[] ids = xr
            ? new[]
            {
                OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_ThumbMetacarpal, OVRSkeleton.BoneId.XRHand_ThumbProximal, OVRSkeleton.BoneId.XRHand_ThumbDistal, OVRSkeleton.BoneId.XRHand_ThumbTip,
                OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_IndexProximal, OVRSkeleton.BoneId.XRHand_IndexIntermediate, OVRSkeleton.BoneId.XRHand_IndexDistal, OVRSkeleton.BoneId.XRHand_IndexTip,
                OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_MiddleProximal, OVRSkeleton.BoneId.XRHand_MiddleIntermediate, OVRSkeleton.BoneId.XRHand_MiddleDistal, OVRSkeleton.BoneId.XRHand_MiddleTip,
                OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_RingProximal, OVRSkeleton.BoneId.XRHand_RingIntermediate, OVRSkeleton.BoneId.XRHand_RingDistal, OVRSkeleton.BoneId.XRHand_RingTip,
                OVRSkeleton.BoneId.XRHand_Wrist, OVRSkeleton.BoneId.XRHand_LittleProximal, OVRSkeleton.BoneId.XRHand_LittleIntermediate, OVRSkeleton.BoneId.XRHand_LittleDistal, OVRSkeleton.BoneId.XRHand_LittleTip,
            }
            : new[]
            {
                OVRSkeleton.BoneId.Hand_WristRoot, OVRSkeleton.BoneId.Hand_Thumb1, OVRSkeleton.BoneId.Hand_Thumb2, OVRSkeleton.BoneId.Hand_Thumb3, OVRSkeleton.BoneId.Hand_ThumbTip,
                OVRSkeleton.BoneId.Hand_WristRoot, OVRSkeleton.BoneId.Hand_Index1, OVRSkeleton.BoneId.Hand_Index2, OVRSkeleton.BoneId.Hand_Index3, OVRSkeleton.BoneId.Hand_IndexTip,
                OVRSkeleton.BoneId.Hand_WristRoot, OVRSkeleton.BoneId.Hand_Middle1, OVRSkeleton.BoneId.Hand_Middle2, OVRSkeleton.BoneId.Hand_Middle3, OVRSkeleton.BoneId.Hand_MiddleTip,
                OVRSkeleton.BoneId.Hand_WristRoot, OVRSkeleton.BoneId.Hand_Ring1, OVRSkeleton.BoneId.Hand_Ring2, OVRSkeleton.BoneId.Hand_Ring3, OVRSkeleton.BoneId.Hand_RingTip,
                OVRSkeleton.BoneId.Hand_WristRoot, OVRSkeleton.BoneId.Hand_Pinky1, OVRSkeleton.BoneId.Hand_Pinky2, OVRSkeleton.BoneId.Hand_Pinky3, OVRSkeleton.BoneId.Hand_PinkyTip,
            };

        var bones = skel.Bones;
        if (bones == null || bones.Count == 0) return null;
        var chain = new Transform[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            foreach (var b in bones) if (b.Id == ids[i]) { chain[i] = b.Transform; break; }
            if (chain[i] == null) return null;
        }
        cachedSkeleton[userHand] = skel;
        cachedChains[userHand] = chain;
        return chain;
    }

    /// <summary>The finger muscle value that bends this avatar joint by the given angle (from the calibration table).</summary>
    float MuscleForBend(int side, int joint, float bend)
    {
        float[] angles = fingerCalAngle[side][joint];
        int start = fingerCalStart[side][joint];
        if (bend <= angles[start]) return fingerCalMuscle[start];
        for (int k = start + 1; k < angles.Length; k++)
        {
            if (bend <= angles[k])
            {
                float t = (bend - angles[k - 1]) / Mathf.Max(1e-4f, angles[k] - angles[k - 1]);
                return Mathf.Lerp(fingerCalMuscle[k - 1], fingerCalMuscle[k], t);
            }
        }
        return fingerCalMuscle[angles.Length - 1];
    }

    /// <summary>
    /// Measures, once, how far each of the avatar's finger joints bends for each finger muscle value, so the user's
    /// joint angles from hand tracking can be turned into muscle values for this avatar's own finger limits.
    /// </summary>
    void CalibrateFingers()
    {
        fingersCalibrated = true;
        fingersValid = false;
        if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return;

        avatarFingerBones = new Transform[2][];
        stretchMuscle = new int[2][];
        spreadMuscle = new int[2][];
        var tips = new Transform[2][];
        Transform[] hands = { animator.GetBoneTransform(HumanBodyBones.LeftHand), animator.GetBoneTransform(HumanBodyBones.RightHand) };
        if (hands[0] == null || hands[1] == null) return;
        for (int side = 0; side < 2; side++)
        {
            string prefix = side == 0 ? "Left " : "Right ";
            int firstBone = side == 0 ? (int)HumanBodyBones.LeftThumbProximal : (int)HumanBodyBones.RightThumbProximal;
            avatarFingerBones[side] = new Transform[15];
            stretchMuscle[side] = new int[15];
            spreadMuscle[side] = new int[5];
            tips[side] = new Transform[5];
            for (int f = 0; f < 5; f++)
            {
                for (int j = 0; j < 3; j++)
                {
                    var bone = animator.GetBoneTransform((HumanBodyBones)(firstBone + f * 3 + j));
                    int m = MuscleIndex($"{prefix}{FingerNames[f]} {j + 1} Stretched");
                    if (bone == null || m < 0) return;
                    avatarFingerBones[side][f * 3 + j] = bone;
                    stretchMuscle[side][f * 3 + j] = m;
                }
                spreadMuscle[side][f] = MuscleIndex($"{prefix}{FingerNames[f]} Spread");
                if (spreadMuscle[side][f] < 0) return;
                var distal = avatarFingerBones[side][f * 3 + 2];
                tips[side][f] = distal.childCount > 0 ? distal.GetChild(0) : null;
            }
        }

        fingerPoseHandler = new HumanPoseHandler(animator.avatar, transform);
        fingerPose = new HumanPose();
        var save = new System.Collections.Generic.List<Transform>(GetComponentsInChildren<Transform>(true));
        fingerSaveTransforms = save.ToArray();
        fingerSavedPos = new Vector3[fingerSaveTransforms.Length];
        fingerSavedRot = new Quaternion[fingerSaveTransforms.Length];

        const int samples = 21;
        fingerCalMuscle = new float[samples];
        fingerCalAngle = new float[2][][];
        for (int side = 0; side < 2; side++)
        {
            fingerCalAngle[side] = new float[15][];
            for (int i = 0; i < 15; i++) fingerCalAngle[side][i] = new float[samples];
        }

        SaveFingerPoseState();
        fingerPoseHandler.GetHumanPose(ref fingerPose);
        for (int k = 0; k < samples; k++)
        {
            float m = 1f - 2f * k / (samples - 1); // +1 (straight / open) to -1 (curled)
            fingerCalMuscle[k] = m;
            for (int side = 0; side < 2; side++)
            {
                for (int i = 0; i < 15; i++) fingerPose.muscles[stretchMuscle[side][i]] = m;
                for (int f = 0; f < 5; f++) fingerPose.muscles[spreadMuscle[side][f]] = 0f;
            }
            fingerPoseHandler.SetHumanPose(ref fingerPose);
            for (int side = 0; side < 2; side++)
            {
                for (int f = 0; f < 5; f++)
                {
                    var b = avatarFingerBones[side];
                    Vector3 p0 = hands[side].position, p1 = b[f * 3].position, p2 = b[f * 3 + 1].position, p3 = b[f * 3 + 2].position;
                    // The distal bone's direction: towards its end bone, or the way the intermediate bone points from it.
                    Vector3 d3 = tips[side][f] != null
                        ? tips[side][f].position - p3
                        : b[f * 3 + 2].rotation * (Quaternion.Inverse(b[f * 3 + 1].rotation) * (p3 - p2));
                    fingerCalAngle[side][f * 3][k] = Vector3.Angle(p1 - p0, p2 - p1);
                    fingerCalAngle[side][f * 3 + 1][k] = Vector3.Angle(p2 - p1, p3 - p2);
                    fingerCalAngle[side][f * 3 + 2][k] = Vector3.Angle(p3 - p2, d3);
                }
            }
        }
        RestoreFingerPoseState();

        // Keep each table increasing: from the straightest sample towards the curled end. Muscle values past the
        // straightest one (over-extension) are not used, so a flat hand shows straight fingers.
        fingerCalStart = new int[2][];
        for (int side = 0; side < 2; side++)
        {
            fingerCalStart[side] = new int[15];
            for (int i = 0; i < 15; i++)
            {
                float[] a = fingerCalAngle[side][i];
                int straightest = 0;
                for (int k = 1; k < samples; k++) if (a[k] < a[straightest]) straightest = k;
                for (int k = straightest + 1; k < samples; k++) a[k] = Mathf.Max(a[k], a[k - 1] + 1e-3f);
                fingerCalStart[side][i] = straightest;
            }
        }
        fingersValid = true;
    }

    void SaveFingerPoseState()
    {
        for (int i = 0; i < fingerSaveTransforms.Length; i++)
        {
            fingerSavedPos[i] = fingerSaveTransforms[i].localPosition;
            fingerSavedRot[i] = fingerSaveTransforms[i].localRotation;
        }
    }

    void RestoreFingerPoseState()
    {
        for (int i = 0; i < fingerSaveTransforms.Length; i++)
        {
            fingerSaveTransforms[i].localPosition = fingerSavedPos[i];
            fingerSaveTransforms[i].localRotation = fingerSavedRot[i];
        }
    }

    // ---------------- Toe & heel raises ----------------

    void ApplyToeHeelRaise(float dt)
    {
        if (poseMatcher == null) poseMatcher = FindFirstObjectByType<PoseMatcher>();
        bool active = poseMatcher != null && poseMatcher.IsToeHeelExercise && !isSeated;
        footRaiseWeight = Mathf.MoveTowards(footRaiseWeight, active ? 1f : 0f, dt / Mathf.Max(0.01f, footRaiseBlendSeconds));
        if (footRaiseWeight <= 0.0001f) return;
        if (!raisePosesMeasured) MeasureRaisePoses();
        if (!raisePosesValid) return;

        int kind = poseMatcher != null && !poseMatcher.UserRaiseIsToe ? 2 : 1;
        float amount = poseMatcher != null ? poseMatcher.UserRaiseAmount : 0f;
        ApplyRaisePose(kind, amount, footRaiseWeight);
    }

    /// <summary>
    /// Poses the feet: kind 1 = onto the toes, 2 = back onto the heels; amount 0 = feet flat, 1 = full raise; weight
    /// blends from the animated pose. The body moves up or down so the feet stay on the floor.
    /// </summary>
    public void ApplyRaisePose(int kind, float amount, float weight)
    {
        if (!raisePosesMeasured) MeasureRaisePoses();
        if (!raisePosesValid) return;
        amount = Mathf.Clamp01(amount);
        for (int b = 0; b < raiseBones.Length; b++)
        {
            Quaternion target = Quaternion.Slerp(raiseRotations[0][b], raiseRotations[kind][b], amount);
            raiseBones[b].localRotation = Quaternion.Slerp(raiseBones[b].localRotation, target, weight);
        }
        float lift = Mathf.Lerp(raiseLift[0], raiseLift[kind], amount) * weight;
        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        if (hips != null) hips.position += Vector3.up * lift;
    }

    /// <summary>
    /// Measures the three foot poses on this avatar, from its current (animated) pose: sets the foot and toe muscles to
    /// the instructor's values (ToeHeelRaiseTiming), reads the bone rotations and how far the lowest point of the feet
    /// moves relative to the hips, then puts every bone back.
    /// </summary>
    void MeasureRaisePoses()
    {
        raisePosesMeasured = true;
        raisePosesValid = false;
        if (animator == null) animator = GetComponent<Animator>();
        if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return;
        raiseBones = new Transform[RaiseBones.Length];
        for (int b = 0; b < RaiseBones.Length; b++)
        {
            raiseBones[b] = animator.GetBoneTransform(RaiseBones[b]);
            if (raiseBones[b] == null) return;
        }
        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        var renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (hips == null || renderers.Length == 0) return;

        int[] footMuscles = { MuscleIndex("Left Foot Up-Down"), MuscleIndex("Right Foot Up-Down") };
        int[] toeMuscles = { MuscleIndex("Left Toes Up-Down"), MuscleIndex("Right Toes Up-Down") };
        if (footMuscles[0] < 0 || footMuscles[1] < 0 || toeMuscles[0] < 0 || toeMuscles[1] < 0) return;

        // Save every bone so the avatar is left exactly as it was
        var all = GetComponentsInChildren<Transform>();
        var savedPos = new Vector3[all.Length];
        var savedRot = new Quaternion[all.Length];
        for (int i = 0; i < all.Length; i++) { savedPos[i] = all[i].localPosition; savedRot[i] = all[i].localRotation; }

        var handler = new HumanPoseHandler(animator.avatar, transform);
        var pose = new HumanPose();
        handler.GetHumanPose(ref pose);
        Vector3 bodyPosition = pose.bodyPosition;
        Quaternion bodyRotation = pose.bodyRotation;
        float animatedSole = LowestFootPoint(renderers) - hips.position.y;

        float[,] muscles =
        {
            { ToeHeelRaiseTiming.FlatFoot, ToeHeelRaiseTiming.FlatToes },
            { ToeHeelRaiseTiming.ToeRaiseFoot, ToeHeelRaiseTiming.ToeRaiseToes },
            { ToeHeelRaiseTiming.HeelRaiseFoot, ToeHeelRaiseTiming.HeelRaiseToes },
        };
        raiseRotations = new Quaternion[3][];
        raiseLift = new float[3];
        for (int k = 0; k < 3; k++)
        {
            foreach (int m in footMuscles) pose.muscles[m] = muscles[k, 0];
            foreach (int m in toeMuscles) pose.muscles[m] = muscles[k, 1];
            pose.bodyPosition = bodyPosition;
            pose.bodyRotation = bodyRotation;
            handler.SetHumanPose(ref pose);
            raiseRotations[k] = new Quaternion[raiseBones.Length];
            for (int b = 0; b < raiseBones.Length; b++) raiseRotations[k][b] = raiseBones[b].localRotation;

            // Back to the animated pose with only the feet changed (as ApplyRaisePose does). The sole moved down
            // relative to the hips by this much: the body rises by the same to keep it on the floor.
            for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; }
            for (int b = 0; b < raiseBones.Length; b++) raiseBones[b].localRotation = raiseRotations[k][b];
            raiseLift[k] = animatedSole - (LowestFootPoint(renderers) - hips.position.y);
        }
        handler.Dispose();

        for (int i = 0; i < all.Length; i++) { all[i].localPosition = savedPos[i]; all[i].localRotation = savedRot[i]; }
        raisePosesValid = true;
    }

    static int MuscleIndex(string name) => System.Array.IndexOf(HumanTrait.MuscleName, name);

    static float LowestFootPoint(SkinnedMeshRenderer[] renderers)
    {
        float min = float.MaxValue;
        var mesh = new Mesh();
        foreach (var smr in renderers)
        {
            smr.BakeMesh(mesh, true);
            var m = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) min = Mathf.Min(min, m.MultiplyPoint3x4(vertices[i]).y);
        }
        if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh);
        return min;
    }

    // The avatar's head copies the headset's rotation relative to the user's body, mirrored left/right:
    // turns and ear-to-shoulder tilts reverse, nods stay the same, as in a mirror.
    void ApplyHeadRotation(Transform root)
    {
        if (avatarHead == null || centerEyeAnchor == null || headIKWeight <= 0.001f) return;

        Quaternion userHead = Quaternion.Inverse(UserBody) * centerEyeAnchor.rotation;
        if (mirrorFacing) userHead = new Quaternion(userHead.x, -userHead.y, -userHead.z, userHead.w);

        // The user's head rotation, applied in the avatar's body frame on top of its straight-ahead head.
        Quaternion target = root.rotation * userHead * headRestLocal;
        avatarHead.rotation = Quaternion.Slerp(avatarHead.rotation, target, headIKWeight);
    }

    bool IsTracked(Transform anchor, OVRHand hand, OVRInput.Controller controller)
    {
        if (anchor == null || !anchor.gameObject.activeInHierarchy) return false;
        if (hand != null && hand.IsTracked) return true;
        return OVRInput.GetControllerPositionTracked(controller);
    }

    // Arm hanging relaxed at the avatar's side. side: -1 for the avatar's left arm, +1 for its right.
    Vector3 RestPose(Vector3 avatarShoulder, float side) =>
        avatarShoulder + AvatarRotation * new Vector3(side * 0.06f, -avatarArmLength * 0.95f, 0.06f);

    /// <param name="userSide">-1 when the user's left hand drives this arm, +1 for their right hand.</param>
    /// <param name="avatarSide">-1 for the avatar's left arm, +1 for its right arm.</param>
    void UpdateHandTarget(Transform anchor, OVRHand hand, OVRInput.Controller controller, float userSide,
                          Vector3 avatarShoulder, float avatarSide, float dt,
                          ref Vector3 currentTarget, ref float currentWeight, ref float lostTime)
    {
        Vector3 desired;

        if (centerEyeAnchor != null && IsTracked(anchor, hand, controller))
        {
            lostTime = 0f;

            // User's body frame (facing the mirror), so turning or tilting the head does not move the arms.
            // The shoulders hang below the base of the neck and tilt forward with the user's torso lean.
            Quaternion body = UserBody;
            Quaternion lean = Quaternion.AngleAxis(userLean, Vector3.right);
            Vector3 userShoulder = NeckBase() + body * (lean * new Vector3(userSide * userShoulderHalfWidth,
                                   -(userShoulderDrop - eyeAboveAndInFrontOfNeck.x), -(userShoulderBack - eyeAboveAndInFrontOfNeck.y)));
            Vector3 reach = Quaternion.Inverse(body) * (anchor.position - userShoulder); // x right, y up, z forward

            // Fit the user's reach to the avatar's arm.
            reach *= avatarArmLength / Mathf.Max(0.1f, userArmLength);
            reach = Vector3.ClampMagnitude(reach, avatarArmLength * 0.98f);

            // Reflect left/right: reaching toward the mirror is the reflection reaching toward its front.
            if (mirrorFacing) reach.x = -reach.x;

            desired = avatarShoulder + AvatarRotation * reach;
        }
        else
        {
            lostTime += dt;
            if (lostTime < trackingLossHold) return; // hold the last pose through brief tracking drops
            desired = RestPose(avatarShoulder, avatarSide);
        }

        float t = 1f - Mathf.Exp(-blendSpeed * dt);
        currentTarget = Vector3.Lerp(currentTarget, desired, t);
        currentWeight = Mathf.MoveTowards(currentWeight, handIKWeight, dt * blendSpeed);
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (animator == null || !measured) return;
        var root = Root;

        // Torso lean: hinge the whole upper body forward about the pelvis, back straight, feet kept where they were.
        if (avatarLean > 0.05f && hasFeet)
        {
            Vector3 leftFoot = root.TransformPoint(leftFootLocal);
            Vector3 rightFoot = root.TransformPoint(rightFootLocal);

            Vector3 avatarRight = root.rotation * Vector3.right;
            animator.bodyRotation = Quaternion.AngleAxis(avatarLean, avatarRight) * animator.bodyRotation;

            foreach (var (goal, pos) in new[] { (AvatarIKGoal.LeftFoot, leftFoot), (AvatarIKGoal.RightFoot, rightFoot) })
            {
                animator.SetIKPositionWeight(goal, 1f);
                animator.SetIKRotationWeight(goal, 0f);
                animator.SetIKPosition(goal, pos);
            }
            // Knees keep pointing forward
            Vector3 fwd = root.rotation * Vector3.forward;
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftKnee, 1f);
            animator.SetIKHintPosition(AvatarIKHint.LeftKnee, leftFoot + fwd * 0.4f + Vector3.up * 0.3f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightKnee, 1f);
            animator.SetIKHintPosition(AvatarIKHint.RightKnee, rightFoot + fwd * 0.4f + Vector3.up * 0.3f);
        }
        else
        {
            animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftFoot, 0f);
            animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, 0f);
            animator.SetIKRotationWeight(AvatarIKGoal.RightFoot, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.LeftKnee, 0f);
            animator.SetIKHintPositionWeight(AvatarIKHint.RightKnee, 0f);
        }
        Vector3 leftShoulder = root.TransformPoint(leftShoulderLocal);
        Vector3 rightShoulder = root.TransformPoint(rightShoulderLocal);

        // Elbows bend down, slightly outward and back.
        Vector3 leftHint = leftShoulder + AvatarRotation * new Vector3(-0.15f, -avatarArmLength * 0.5f, -0.25f);
        Vector3 rightHint = rightShoulder + AvatarRotation * new Vector3(0.15f, -avatarArmLength * 0.5f, -0.25f);

        animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, leftWeight);
        animator.SetIKPosition(AvatarIKGoal.LeftHand, leftTarget);
        animator.SetIKHintPositionWeight(AvatarIKHint.LeftElbow, leftWeight * 0.7f);
        animator.SetIKHintPosition(AvatarIKHint.LeftElbow, leftHint);

        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, rightWeight);
        animator.SetIKPosition(AvatarIKGoal.RightHand, rightTarget);
        animator.SetIKHintPositionWeight(AvatarIKHint.RightElbow, rightWeight * 0.7f);
        animator.SetIKHintPosition(AvatarIKHint.RightElbow, rightHint);
        // The head is turned in LateUpdate (ApplyHeadRotation), which can also tilt it ear to shoulder.
    }
}
