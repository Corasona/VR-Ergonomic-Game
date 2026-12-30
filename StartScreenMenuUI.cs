using UnityEngine;

public class StartScreenMenuUI : MonoBehaviour
{
    [Header("Dependencies")]
    [SerializeField] private ExerciseSessionManager sessionManager;
    [SerializeField] private HeightCalibrator heightCalibrator;
    [SerializeField] private GameObject startScreenCanvas;
    [SerializeField] private GameObject workoutHUD;

    /// <summary>
    /// Returns to main start screen, hiding workout HUD and stopping active session.
    /// </summary>
    public void ReturnToMainMenu()
    {
        if (sessionManager != null)
        {
            sessionManager.ReturnToMainMenu();
        }
        else
        {
            if (workoutHUD != null) workoutHUD.SetActive(false);
            if (startScreenCanvas != null) startScreenCanvas.SetActive(true);
        }
    }

    /// <summary>
    /// Triggered by the 'Height Calibration' Pinch Button: measures the user's height and arm length so the mirror
    /// avatar and the feedback frame fit their body.
    /// </summary>
    public void OpenHeightCalibration()
    {
        if (heightCalibrator != null)
        {
            heightCalibrator.StartCalibration();
        }
    }

    /// <summary>
    /// Triggered by the 'Seated' Pinch Button
    /// </summary>
    public void SelectSeatedMode()
    {
        // 1. Recenter and adjust heights for seated mode
        if (heightCalibrator != null)
        {
            heightCalibrator.CalibrateUserPosture(isSeatedMode: true);
        }

        // 2. Hide Start Screen UI
        if (startScreenCanvas != null)
        {
            startScreenCanvas.SetActive(false);
        }

        // 3. Launch 10-minute seated workout session
        if (sessionManager != null)
        {
            sessionManager.StartSession(ExerciseSessionManager.SessionMode.Seated);
        }
    }

    /// <summary>
    /// Triggered by the 'Standing' Pinch Button
    /// </summary>
    public void SelectStandingMode()
    {
        // 1. Recenter and adjust heights for standing mode
        if (heightCalibrator != null)
        {
            heightCalibrator.CalibrateUserPosture(isSeatedMode: false);
        }

        // 2. Hide Start Screen UI
        if (startScreenCanvas != null)
        {
            startScreenCanvas.SetActive(false);
        }

        // 3. Launch 10-minute standing workout session
        if (sessionManager != null)
        {
            sessionManager.StartSession(ExerciseSessionManager.SessionMode.Standing);
        }
    }
}