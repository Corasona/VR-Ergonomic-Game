using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

[Serializable]
public struct ExerciseStep
{
    public string exerciseTitle;
    public string animationStateName;
    [TextArea(3, 5)]
    public string writtenInstructions;
    public float durationSeconds;
    public AnimationClip shadowInstructorAnimation;
    [Tooltip("Repetitions to count (e.g. 20 squats). 0 = no counter. Counted by PoseMatcher for eye-level exercises.")]
    public int targetReps;
    [Tooltip("Shown in place of the instructions at the halfway mark, e.g. \"Switch arms! ...\". Empty = no halfway cue.")]
    [TextArea(2, 4)]
    public string halfwayInstructions;
}

public class ExerciseSessionManager : MonoBehaviour
{
    public enum SessionMode { Seated, Standing }

    [Header("UI References")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI instructionsText;
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private TextMeshProUGUI setProgressText;
    [Tooltip("'Skip to next' button shown under the exercise description; calls SkipToNextStep().")]
    [SerializeField] private GameObject skipButton;

    [Header("Screen & Canvas References")]
    [SerializeField] private GameObject startScreenCanvas;
    [SerializeField] private GameObject workoutHUD;
    [SerializeField] private GameObject backToMainCanvas;

    [Header("Shadow Instructor Animator")]
    [SerializeField] private Animator shadowAnimator;

    [Header("Dependencies")]
    [SerializeField] private PoseMatcher poseMatcher;
    [SerializeField] private TelemetryManager telemetryManager;

    [Header("Exercise Routines")]
    [SerializeField] private List<ExerciseStep> seatedRoutine = new List<ExerciseStep>();
    [SerializeField] private List<ExerciseStep> standingRoutine = new List<ExerciseStep>();

    public List<ExerciseStep> SeatedRoutine => seatedRoutine;
    public List<ExerciseStep> StandingRoutine => standingRoutine;
    public bool IsSessionActive => isSessionActive;
    public SessionMode CurrentMode => currentMode;
    /// <summary>True from choosing a set until returning to the main menu (includes the "Session Complete" screen).</summary>
    public bool IsSessionOnScreen => isSessionOnScreen;

    [Header("Session Events")]
    public UnityEvent onSessionStarted;
    public UnityEvent<int, int> onStepChanged; // (currentStepIndex, totalSteps)
    public UnityEvent onSessionCompleted;
    /// <summary>Raised when an exercise reaches its halfway cue (e.g. "Switch arms!"), with that exercise.</summary>
    public event Action<ExerciseStep> HalfwayCueShown;

    /// <summary>The routine of the current (or last) session.</summary>
    public List<ExerciseStep> ActiveRoutine => activeRoutine;

    // Runtime State
    private List<ExerciseStep> activeRoutine;
    private SessionMode currentMode;
    private int currentStepIndex = 0;
    private float currentStepTimer = 0f;
    private float totalSessionTimer = 0f;
    private bool isSessionActive = false;
    private bool isSessionOnScreen = false;
    private bool hasSwitchedArm = false;

    // Repetition counter (e.g. squats), shown under the instructions
    private int shownRepCount = -1;
    private float repsDoneTime = -1f; // when the target reps were reached (-1 = not yet); the next exercise follows shortly after
    private bool stepCompletedByReps = false;

    [Tooltip("Seconds the 'Well done!' message shows after the last repetition before the next exercise starts.")]
    [SerializeField] private float advanceDelayAfterReps = 2f;

    // Accuracy Tracking
    private int totalFramesChecked = 0;
    private int matchedFramesCount = 0;

    // Per-exercise accuracy for the current session (saved with the session, shown in the Progress panel)
    private int stepFramesChecked = 0;
    private int stepMatchedFrames = 0;
    private float stepElapsed = 0f;
    private readonly List<ExerciseResult> exerciseResults = new List<ExerciseResult>();

    private void Start()
    {
        InitializeShadowInstructor();

        if (poseMatcher == null)
        {
            poseMatcher = FindFirstObjectByType<PoseMatcher>();
        }

        // The workout HUD (exercise title, instructions, timer, progress, Skip button) and the back-to-menu button
        // only appear once a training set is chosen (StartSession shows them).
        if (!isSessionActive)
        {
            if (workoutHUD != null) workoutHUD.SetActive(false);
            if (backToMainCanvas != null) backToMainCanvas.SetActive(false);
        }
    }

    private void InitializeShadowInstructor()
    {
        if (shadowAnimator != null)
        {
            // Ensure leg locking script does not override procedural seated posture & leg extensions
            var legLock = shadowAnimator.GetComponent<LockAvatarLegs>();
            if (legLock != null && legLock.enabled)
            {
                legLock.enabled = false;
            }

            // Start in Idle state on Start Screen
            if (shadowAnimator.HasState(0, Animator.StringToHash("Idle")))
            {
                shadowAnimator.Play("Idle", 0, 0f);
            }
        }
    }

    private void Update()
    {
        if (!isSessionActive) return;

        // 1. Session & Step Timers
        currentStepTimer -= Time.deltaTime;
        totalSessionTimer += Time.deltaTime;

        UpdateTimerUI();

        // 2. Sample Frame Matching for Analytics: share of frames where the user's avatar matched the instructor's joints
        stepElapsed += Time.deltaTime;
        if (poseMatcher != null)
        {
            totalFramesChecked++;
            stepFramesChecked++;
            if (poseMatcher.IsPoseMatched)
            {
                matchedFramesCount++;
                stepMatchedFrames++;
            }
        }

        // 2b. Repetition counter for counted exercises (squats: measured from the change in eye level)
        UpdateRepCounter();

        // 3. Halfway cue for switching sides (e.g. "Switch arms!"), set per exercise
        if (!hasSwitchedArm && activeRoutine != null && currentStepIndex < activeRoutine.Count)
        {
            ExerciseStep step = activeRoutine[currentStepIndex];
            if (currentStepTimer <= step.durationSeconds * 0.5f)
            {
                hasSwitchedArm = true;
                if (instructionsText && !string.IsNullOrEmpty(step.halfwayInstructions))
                {
                    instructionsText.text = step.halfwayInstructions;
                }
                if (!string.IsNullOrEmpty(step.halfwayInstructions)) HalfwayCueShown?.Invoke(step);
            }
        }

        // 4. Step Completion Transition: the timer ran out, or all repetitions are done (e.g. 20 squats)
        if (currentStepTimer <= 0f)
        {
            AdvanceToNextStep();
        }
        else if (repsDoneTime >= 0f && Time.time - repsDoneTime >= advanceDelayAfterReps)
        {
            stepCompletedByReps = true;
            AdvanceToNextStep();
        }
    }

    /// <summary>
    /// Starts a workout session based on selected posture mode.
    /// </summary>
    public void StartSession(SessionMode mode)
    {
        currentMode = mode;
        activeRoutine = (mode == SessionMode.Seated) ? seatedRoutine : standingRoutine;

        if (activeRoutine == null || activeRoutine.Count == 0)
        {
            Debug.LogError("Cannot start exercise session: Selected routine is empty.");
            return;
        }

        if (startScreenCanvas != null) startScreenCanvas.SetActive(false);
        if (workoutHUD != null) workoutHUD.SetActive(true);
        if (backToMainCanvas != null) backToMainCanvas.SetActive(true);

        // Reset Trackers
        currentStepIndex = 0;
        totalSessionTimer = 0f;
        totalFramesChecked = 0;
        matchedFramesCount = 0;
        exerciseResults.Clear();
        hasSwitchedArm = false;
        isSessionActive = true;
        isSessionOnScreen = true;

        onSessionStarted?.Invoke();
        LoadCurrentStep();
    }

    /// <summary>
    /// Stops the active exercise timer/routine, resets state, hides workout HUD, and returns to StartScreenCanvas.
    /// </summary>
    public void ReturnToMainMenu()
    {
        isSessionActive = false;
        isSessionOnScreen = false;
        currentStepIndex = 0;
        currentStepTimer = 0f;
        totalSessionTimer = 0f;
        totalFramesChecked = 0;
        matchedFramesCount = 0;
        hasSwitchedArm = false;

        if (shadowAnimator != null)
        {
            if (shadowAnimator.HasState(0, Animator.StringToHash("Idle")))
            {
                shadowAnimator.CrossFadeInFixedTime("Idle", 0.25f);
            }
            else
            {
                shadowAnimator.Play(0, 0, 0f);
            }
        }

        if (poseMatcher != null)
        {
            poseMatcher.ResetMatching();
        }

        if (workoutHUD != null)
        {
            workoutHUD.SetActive(false);
        }
        else if (titleText != null)
        {
            var canvas = titleText.GetComponentInParent<Canvas>();
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        if (backToMainCanvas != null)
        {
            backToMainCanvas.SetActive(false);
        }

        if (startScreenCanvas != null)
        {
            startScreenCanvas.SetActive(true);
        }
        else
        {
            var startUI = FindFirstObjectByType<StartScreenMenuUI>(FindObjectsInactive.Include);
            if (startUI != null && startUI.gameObject != null)
            {
                startUI.gameObject.SetActive(true);
            }
        }

        if (timerText != null)
        {
            timerText.text = "00:00";
        }
    }

    private void LoadCurrentStep()
    {
        hasSwitchedArm = false;
        shownRepCount = -1;
        repsDoneTime = -1f;
        stepCompletedByReps = false;
        stepFramesChecked = 0;
        stepMatchedFrames = 0;
        stepElapsed = 0f;
        ExerciseStep step = activeRoutine[currentStepIndex];
        currentStepTimer = step.durationSeconds;

        // Update Text Mesh Pro Labels
        if (titleText) titleText.text = step.exerciseTitle;
        if (instructionsText) instructionsText.text = step.writtenInstructions;
        if (setProgressText) setProgressText.text = $"Step {currentStepIndex + 1} of {activeRoutine.Count}";
        if (skipButton) skipButton.SetActive(true);

        // Notify PoseMatcher of new active step
        if (poseMatcher != null)
        {
            poseMatcher.SetCurrentStep(currentMode, currentStepIndex, step.animationStateName);
        }

        // Play Shadow Figure Animation
        if (shadowAnimator)
        {
            var legLock = shadowAnimator.GetComponent<LockAvatarLegs>();
            if (legLock != null && legLock.enabled)
            {
                legLock.enabled = false;
            }

            if (!string.IsNullOrEmpty(step.animationStateName) && shadowAnimator.HasState(0, Animator.StringToHash(step.animationStateName)))
            {
                shadowAnimator.Play(step.animationStateName, 0, 0f);
                shadowAnimator.Update(0f);
            }
            else if (step.shadowInstructorAnimation != null && shadowAnimator.HasState(0, Animator.StringToHash(step.shadowInstructorAnimation.name)))
            {
                shadowAnimator.Play(step.shadowInstructorAnimation.name, 0, 0f);
                shadowAnimator.Update(0f);
            }
            else
            {
                string cleanTitle = step.exerciseTitle;
                int dotIdx = cleanTitle.IndexOf('.');
                if (dotIdx >= 0 && dotIdx < cleanTitle.Length - 1)
                {
                    cleanTitle = cleanTitle.Substring(dotIdx + 1).Trim();
                }
                if (shadowAnimator.HasState(0, Animator.StringToHash(cleanTitle)))
                {
                    shadowAnimator.CrossFadeInFixedTime(cleanTitle, 0.25f);
                }
                else
                {
                    Debug.LogWarning($"ShadowInstructor Animator missing state: {step.animationStateName}");
                }
            }
        }

        onStepChanged?.Invoke(currentStepIndex, activeRoutine.Count);
    }

    /// <summary>
    /// Skips the current exercise and loads the next one (or completes the session after the last exercise).
    /// Hooked up to the "Skip to next" button under the exercise description.
    /// </summary>
    public void SkipToNextStep()
    {
        if (!isSessionActive || activeRoutine == null) return;
        AdvanceToNextStep();
    }

    private void AdvanceToNextStep()
    {
        RecordCurrentStepResult();
        currentStepIndex++;

        if (currentStepIndex < activeRoutine.Count)
        {
            LoadCurrentStep();
        }
        else
        {
            CompleteSession();
        }
    }

    private void CompleteSession()
    {
        isSessionActive = false;

        float averageAccuracy = (totalFramesChecked > 0)
            ? (float)matchedFramesCount / totalFramesChecked * 100f
            : 0f;

        if (titleText) titleText.text = "Session Complete!";
        if (instructionsText)
        {
            instructionsText.text = $"Great job! Your {currentMode} ergonomic stretch training is finished with an accuracy score of {averageAccuracy:F0}%.";
        }
        if (timerText) timerText.text = "00:00";
        if (setProgressText) setProgressText.text = $"{activeRoutine.Count} / {activeRoutine.Count} Complete";
        if (skipButton) skipButton.SetActive(false); // nothing left to skip on the completion screen

        if (shadowAnimator != null)
        {
            // After a seated set the instructor stays seated; otherwise it stands ("Idle", as on the start screen)
            if (currentMode == SessionMode.Seated && shadowAnimator.HasState(0, Animator.StringToHash("Seated_Idle")))
            {
                shadowAnimator.CrossFadeInFixedTime("Seated_Idle", 0.25f);
            }
            else if (shadowAnimator.HasState(0, Animator.StringToHash("Idle")))
            {
                shadowAnimator.CrossFadeInFixedTime("Idle", 0.25f);
            }
            else
            {
                shadowAnimator.Play(0, 0, 0f);
            }
        }

        if (poseMatcher != null)
        {
            poseMatcher.ResetMatching();
        }

        if (telemetryManager != null)
        {
            string userId = SystemInfo.deviceUniqueIdentifier;
            telemetryManager.UploadWorkoutData(userId, currentMode.ToString(), totalSessionTimer / 60f, averageAccuracy, exerciseResults);
        }

        onSessionCompleted?.Invoke();
    }

    /// <summary>Stores the accuracy of the exercise that is ending (finished or skipped).</summary>
    private void RecordCurrentStepResult()
    {
        if (activeRoutine == null || currentStepIndex < 0 || currentStepIndex >= activeRoutine.Count) return;
        ExerciseStep step = activeRoutine[currentStepIndex];
        exerciseResults.Add(new ExerciseResult
        {
            exercise = CleanExerciseName(step.exerciseTitle),
            accuracy = stepFramesChecked > 0 ? (float)stepMatchedFrames / stepFramesChecked * 100f : 0f,
            seconds = stepElapsed,
            skipped = currentStepTimer > 0.05f && !stepCompletedByReps
        });
    }

    /// <summary>"1. Seated Head Turns" -> "Seated Head Turns".</summary>
    public static string CleanExerciseName(string title)
    {
        if (string.IsNullOrEmpty(title)) return "Exercise";
        int dot = title.IndexOf(". ");
        if (dot > 0 && dot <= 3 && int.TryParse(title.Substring(0, dot), out _)) return title.Substring(dot + 2).Trim();
        return title.Trim();
    }

    private void UpdateRepCounter()
    {
        if (activeRoutine == null || currentStepIndex >= activeRoutine.Count) return;
        ExerciseStep step = activeRoutine[currentStepIndex];
        if (step.targetReps <= 0 || poseMatcher == null || !poseMatcher.IsEyeLevelExercise) return;

        int reps = Mathf.Min(poseMatcher.RepCount, step.targetReps);
        if (reps >= step.targetReps && repsDoneTime < 0f) repsDoneTime = Time.time;
        if (reps == shownRepCount || !instructionsText) return;
        shownRepCount = reps;
        instructionsText.text = reps >= step.targetReps
            ? $"{step.writtenInstructions}\n\nDone: {reps} / {step.targetReps}. Well done!"
            : $"{step.writtenInstructions}\n\nCompleted: {reps} / {step.targetReps}";
    }

    private void UpdateTimerUI()
    {
        if (!timerText) return;

        int minutes = Mathf.FloorToInt(currentStepTimer / 60f);
        int seconds = Mathf.FloorToInt(currentStepTimer % 60f);
        timerText.text = string.Format("{0:00}:{1:00}", minutes, seconds);
    }

    [ContextMenu("Populate Default Ergonomic Routines")]
    public void SetupDefaultRoutines()
    {
        // Seated Routine: 9 exercises, 570s (within the 10-minute session)
        seatedRoutine = new List<ExerciseStep>
        {
            new ExerciseStep {
                exerciseTitle = "1. Seated Head Turns",
                animationStateName = "Seated_HeadTurns",
                writtenInstructions = "Sit tall facing forward. Slowly turn your head to look over your right shoulder, hold briefly, then turn slowly to look over your left shoulder.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "2. Seated Lateral Neck Tilts",
                animationStateName = "Seated_LateralNeckTilts",
                writtenInstructions = "Keep your shoulders relaxed and facing forward. Gently tilt your right ear toward your right shoulder, return to center, then tilt your left ear toward your left shoulder.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "3. Seated Arm & Hand Shake-Out",
                animationStateName = "Seated_ArmHandShakeOut",
                writtenInstructions = "Extend both arms forward in front of your chest and gently shake out your hands, wrists, and forearms to release tension.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "4. Wrist & Forearm Flexion Stretch",
                animationStateName = "Seated_WristForearmFlexion",
                writtenInstructions = "Extend one arm forward at chest height. Use your opposite hand to gently pull the fingers downward, then upward toward you. Hold 5 seconds each way, then switch arms.",
                durationSeconds = 90f,
                halfwayInstructions = "Switch arms! Extend your opposite arm forward at chest height. Use your other hand to gently pull fingers downward, then upward toward you."
            },
            new ExerciseStep {
                exerciseTitle = "5. Seated Cross-Body Shoulder Pull",
                animationStateName = "Seated_CrossBodyShoulderPull",
                writtenInstructions = "Sit tall and bring your left arm straight across your chest. Use your right hand near the elbow to gently hold the stretch, then switch arms.",
                durationSeconds = 90f,
                halfwayInstructions = "Switch arms! Bring your opposite arm straight across your chest. Use your other hand near the elbow to gently hold the stretch."
            },
            new ExerciseStep {
                exerciseTitle = "6. Seated Reverse Shoulder Fly",
                animationStateName = "Seated_ReverseShoulderFly",
                writtenInstructions = "Lean slightly forward with your back straight and hands together in front of your knees. Raise both arms out wide in a slight forward V-shape to shoulder height, pause, and lower slowly.",
                durationSeconds = 60f
            },
            new ExerciseStep {
                exerciseTitle = "7. Seated Forward Toe Reach",
                animationStateName = "Seated_ForwardToeReach",
                writtenInstructions = "Extend one leg straight with your heel on the floor. Keeping your back straight, hinge forward and reach both hands downward toward your front shin/toes. Hold, then switch legs.",
                durationSeconds = 90f,
                halfwayInstructions = "Switch legs! Extend your other leg straight with your heel on the floor. Hinge forward with a straight back and reach both hands toward your front shin/toes."
            },
            new ExerciseStep {
                exerciseTitle = "8. Shoulder Stretch",
                animationStateName = "Seated_ShoulderStretch",
                writtenInstructions = "With hands in front of body, interlace fingers and turn palms away from body. Gently straighten elbows and reach. Hold stretch for 10-20 seconds. Repeat at least twice.",
                durationSeconds = 60f
            },
            new ExerciseStep {
                exerciseTitle = "9. Finger Splay",
                animationStateName = "Seated_FingerSplay",
                writtenInstructions = "Spread your fingers wide, then make a loose fist. Repeat several times.",
                durationSeconds = 60f
            }
        };

        // Standing Routine (12 exercises, 570s: within the 10-minute session)
        standingRoutine = new List<ExerciseStep>
        {
            new ExerciseStep {
                exerciseTitle = "1. Squats",
                animationStateName = "Standing_Squats",
                writtenInstructions = "Stand with your feet hip-width apart. Push your hips back and bend your knees as if sitting into a chair, arms reaching forward, then stand back up. Do 20 squats.",
                durationSeconds = 60f,
                targetReps = 20
            },
            new ExerciseStep {
                exerciseTitle = "2. Overhead Reach & Lateral Bend",
                animationStateName = "Standing_OverheadReachLateralBend",
                writtenInstructions = "Interlace fingers overhead, reach upward, and gently lean your torso left then right.",
                durationSeconds = 45f
            },
            new ExerciseStep {
                exerciseTitle = "3. Standing Head Turns",
                animationStateName = "Standing_HeadTurns",
                writtenInstructions = "Stand tall facing forward with your arms relaxed at your sides. Slowly turn your head to look over your right shoulder, hold briefly, then turn slowly to look over your left shoulder.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "4. Standing Lateral Neck Tilts",
                animationStateName = "Standing_LateralNeckTilts",
                writtenInstructions = "Stand tall with your shoulders relaxed and facing forward. Gently tilt your right ear toward your right shoulder, return to center, then tilt your left ear toward your left shoulder.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "5. Toe & Heel Raises",
                animationStateName = "Standing_CalfRaises",
                writtenInstructions = "Stand tall with your feet hip-width apart. Slowly rise onto your toes, hold for a moment, then lower. Then rock back onto your heels, lifting your toes, hold, and lower. Hold onto a chair or wall for balance if needed.",
                durationSeconds = 45f
            },
            new ExerciseStep {
                exerciseTitle = "6. Standing Arm & Hand Shake-Out",
                animationStateName = "Standing_ArmHandShakeOut",
                writtenInstructions = "Stand tall with your feet hip-width apart. Extend both arms forward in front of your chest and gently shake out your hands, wrists, and forearms to release tension.",
                durationSeconds = 32f
            },
            new ExerciseStep {
                exerciseTitle = "7. Standing Wrist & Forearm Flexion Stretch",
                animationStateName = "Standing_WristForearmFlexion",
                writtenInstructions = "Stand tall. Extend one arm forward at chest height. Use your opposite hand to gently pull the fingers downward, then upward toward you. Hold 5 seconds each way, then switch arms.",
                durationSeconds = 60f,
                halfwayInstructions = "Switch arms! Extend your opposite arm forward at chest height. Use your other hand to gently pull fingers downward, then upward toward you."
            },
            new ExerciseStep {
                exerciseTitle = "8. Standing Cross-Body Shoulder Pull",
                animationStateName = "Standing_CrossBodyShoulderPull",
                writtenInstructions = "Stand tall and bring your left arm straight across your chest. Use your right hand near the elbow to gently hold the stretch, then switch arms.",
                durationSeconds = 60f,
                halfwayInstructions = "Switch arms! Bring your opposite arm straight across your chest. Use your other hand near the elbow to gently hold the stretch."
            },
            new ExerciseStep {
                exerciseTitle = "9. Standing Reverse Shoulder Fly",
                animationStateName = "Standing_ReverseShoulderFly",
                writtenInstructions = "Stand with feet hip-width apart and knees soft. Push your hips back and lean forward with a flat back, arms hanging down. Raise both arms out to the sides to shoulder height, pause, and lower slowly.",
                durationSeconds = 48f
            },
            new ExerciseStep {
                exerciseTitle = "10. Standing Hamstring Stretch",
                animationStateName = "Standing_HamstringStretch",
                writtenInstructions = "Step one foot slightly forward with the heel on the floor and toes up. Bend your back knee slightly and, keeping your back straight, hinge forward at the hips and slide your hands down your front thigh toward the knee. Hold, then switch legs.",
                durationSeconds = 60f,
                halfwayInstructions = "Switch legs! Step your other foot forward with the heel on the floor and toes up. Bend your back knee slightly, hinge forward with a straight back and slide your hands toward your front knee."
            },
            new ExerciseStep {
                exerciseTitle = "11. Standing Shoulder Stretch",
                animationStateName = "Standing_ShoulderStretch",
                writtenInstructions = "Stand tall. With hands in front of body, interlace fingers and turn palms away from body. Gently straighten elbows and reach. Hold stretch for 10-20 seconds. Repeat at least twice.",
                durationSeconds = 40f
            },
            new ExerciseStep {
                exerciseTitle = "12. Standing Finger Splay",
                animationStateName = "Standing_FingerSplay",
                writtenInstructions = "Stand tall with your shoulders relaxed. Spread your fingers wide, then make a loose fist. Repeat several times.",
                durationSeconds = 40f
            }
        };
    }
}
