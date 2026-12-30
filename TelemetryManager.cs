using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

[Serializable]
public class WorkoutSessionData
{
    public string userId;
    public string mode;            // "Seated" or "Standing"
    public float durationMinutes;  // e.g. 15.0
    public float averageAccuracy;  // Percent match rate
    public string timestamp;
}

/// <summary>Accuracy of one exercise in a finished session.</summary>
[Serializable]
public class ExerciseResult
{
    public string exercise;        // e.g. "Seated Head Turns"
    public float accuracy;         // Percent of frames the pose matched the instructor
    public float seconds;          // How long the exercise ran before it ended or was skipped
    public bool skipped;           // Ended early with the "Skip to next" button
}

/// <summary>A finished session as saved on this device: the uploaded fields plus each exercise's accuracy.</summary>
[Serializable]
public class WorkoutSessionRecord : WorkoutSessionData
{
    public List<ExerciseResult> exercises = new List<ExerciseResult>();

    /// <summary>When the session finished, in local time (DateTime.MinValue if the timestamp can't be read).</summary>
    public DateTime LocalTime =>
        DateTime.TryParse(timestamp, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : DateTime.MinValue;
}

public class TelemetryManager : MonoBehaviour
{
    private string endpoint = "https://your-database-id.supabase.co/rest/v1/workout_logs";

    [Header("Local Session Files")]
    [Tooltip("Save each finished session as a JSON file.")]
    [SerializeField] private bool saveSessionsLocally = true;
    [Tooltip("Folder the session files go in. In the Editor it is created next to the project's Assets folder; " +
             "in a build (PC or Quest) inside the app's persistent data folder.")]
    [SerializeField] private string sessionsFolderName = "Player Preferences";

    /// <summary>Full path of the folder session files are saved in.</summary>
    public string SessionsFolder
    {
        get
        {
#if UNITY_EDITOR
            string root = Directory.GetParent(Application.dataPath).FullName; // project folder
#else
            string root = Application.persistentDataPath;
#endif
            return Path.Combine(root, sessionsFolderName);
        }
    }

    public void UploadWorkoutData(string uId, string postureMode, float duration, float accuracy,
                                  List<ExerciseResult> exercises = null)
    {
        WorkoutSessionData log = new WorkoutSessionData
        {
            userId = uId,
            mode = postureMode,
            durationMinutes = duration,
            averageAccuracy = accuracy,
            timestamp = DateTime.UtcNow.ToString("o")
        };

        if (saveSessionsLocally)
        {
            var record = new WorkoutSessionRecord
            {
                userId = log.userId,
                mode = log.mode,
                durationMinutes = log.durationMinutes,
                averageAccuracy = log.averageAccuracy,
                timestamp = log.timestamp,
                exercises = exercises != null ? new List<ExerciseResult>(exercises) : new List<ExerciseResult>()
            };
            SaveSessionToFile(record);
        }
        // The upload keeps its original fields only (the per-exercise list is saved on this device).
        StartCoroutine(PostTelemetry(JsonUtility.ToJson(log)));
    }

    /// <summary>All sessions saved on this device, newest first (unreadable files are skipped).</summary>
    public List<WorkoutSessionRecord> LoadSavedSessions()
    {
        var sessions = new List<WorkoutSessionRecord>();
        string folder = SessionsFolder;
        if (!Directory.Exists(folder)) return sessions;
        foreach (string file in Directory.GetFiles(folder, "Session_*.json"))
        {
            try
            {
                var record = JsonUtility.FromJson<WorkoutSessionRecord>(File.ReadAllText(file, Encoding.UTF8));
                if (record == null) continue;
                if (record.exercises == null) record.exercises = new List<ExerciseResult>();
                sessions.Add(record);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Skipping unreadable session file {file}: {e.Message}");
            }
        }
        sessions.Sort((a, b) => b.LocalTime.CompareTo(a.LocalTime));
        return sessions;
    }

    /// <summary>Writes one session to its own JSON file, e.g. Player Preferences/Session_2026-12-26_14-05-33_Seated.json.</summary>
    private void SaveSessionToFile(WorkoutSessionRecord log)
    {
        try
        {
            string folder = SessionsFolder;
            Directory.CreateDirectory(folder);
            string fileName = $"Session_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}_{log.mode}.json";
            string path = Path.Combine(folder, fileName);
            File.WriteAllText(path, JsonUtility.ToJson(log, true), Encoding.UTF8);
            Debug.Log($"Workout session saved to {path}");
        }
        catch (Exception e)
        {
            Debug.LogError($"Could not save workout session locally: {e.Message}");
        }
    }

    private System.Collections.IEnumerator PostTelemetry(string jsonBody)
    {
        using (UnityWebRequest request = new UnityWebRequest(endpoint, "POST"))
        {
            byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("apikey", "YOUR_ANALYTICS_KEY");

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
                Debug.Log("Workout telemetry synchronized successfully.");
            else
                Debug.LogError($"Analytics error: {request.error}");
        }
    }
}