using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fills the start screen's Progress panel each time it opens: how many trainings were finished this month, and the
/// last few sessions, each with an accuracy bar and its best and lowest-accuracy exercises.
///
/// Sessions are read from the JSON files TelemetryManager saves on this device ("Player Preferences" folder).
/// Exercises skipped almost straight away are left out of best / lowest, as there was no time to score them.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class ProgressPanelUI : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    [SerializeField] private TelemetryManager telemetryManager;
    [Tooltip("Text at the top of the panel: monthly count and heading.")]
    [SerializeField] private TMP_Text headerText;

    [Header("Content")]
    [SerializeField] private int sessionsShown = 5;
    [SerializeField] private int monthlyGoal = 30;
    [Tooltip("Exercises that ran for less than this (seconds) are not ranked as best or lowest.")]
    [SerializeField] private float minSecondsToRank = 5f;

    [Header("Layout (panel units)")]
    [SerializeField] private float headerHeight = 75f;
    [SerializeField] private float rowHeight = 88f;
    [SerializeField] private float sidePadding = 30f;
    [SerializeField] private float labelColumnWidth = 290f;

    [Header("Colours")]
    [SerializeField] private Color textColor = new Color(0.196f, 0.196f, 0.196f);
    [SerializeField] private Color barBackground = new Color(0f, 0f, 0f, 0.22f);
    [SerializeField] private Color highAccuracy = new Color(0.86f, 1f, 0.62f);
    [SerializeField] private Color midAccuracy = new Color(1f, 0.86f, 0.36f);
    [SerializeField] private Color lowAccuracy = new Color(1f, 0.56f, 0.42f);
    [SerializeField] private float highThreshold = 75f;
    [SerializeField] private float lowThreshold = 50f;
    [SerializeField] private string bestColorHex = "#1B5E20";
    [SerializeField] private string lowestColorHex = "#8B1A1A";

    private RectTransform rowsRoot;
    private TMP_FontAsset font;

    void OnEnable()
    {
        Refresh();
    }

    /// <summary>Reloads the saved sessions and rebuilds the panel.</summary>
    public void Refresh()
    {
        if (telemetryManager == null) telemetryManager = FindFirstObjectByType<TelemetryManager>();
        if (headerText == null) headerText = FindHeaderText();
        if (font == null && headerText != null) font = headerText.font;

        List<WorkoutSessionRecord> sessions = telemetryManager != null
            ? telemetryManager.LoadSavedSessions()
            : new List<WorkoutSessionRecord>();

        DateTime now = DateTime.Now;
        int thisMonth = 0;
        foreach (var s in sessions)
        {
            DateTime t = s.LocalTime;
            if (t.Year == now.Year && t.Month == now.Month) thisMonth++;
        }

        if (headerText != null)
        {
            headerText.text = $"{thisMonth} out of {monthlyGoal} trainings completed this month!\n" +
                              $"<size=75%>Last {Mathf.Min(sessionsShown, sessions.Count)} sessions</size>";
            if (sessions.Count == 0) headerText.text = $"{thisMonth} out of {monthlyGoal} trainings completed this month!";
        }

        BuildRows(sessions);
    }

    TMP_Text FindHeaderText()
    {
        foreach (Transform child in transform)
        {
            if (child.GetComponent<Button>() != null) continue; // not the Close button's label
            var t = child.GetComponent<TMP_Text>();
            if (t != null) return t;
        }
        return null;
    }

    void BuildRows(List<WorkoutSessionRecord> sessions)
    {
        if (rowsRoot == null)
        {
            var go = new GameObject("SessionRows", typeof(RectTransform));
            go.layer = gameObject.layer;
            rowsRoot = (RectTransform)go.transform;
            rowsRoot.SetParent(transform, false);
            rowsRoot.anchorMin = new Vector2(0f, 1f);
            rowsRoot.anchorMax = new Vector2(1f, 1f);
            rowsRoot.pivot = new Vector2(0.5f, 1f);
        }
        rowsRoot.anchoredPosition = new Vector2(0f, -headerHeight);
        rowsRoot.sizeDelta = new Vector2(-2f * sidePadding, rowHeight * sessionsShown);

        for (int i = rowsRoot.childCount - 1; i >= 0; i--) Destroy(rowsRoot.GetChild(i).gameObject);

        if (sessions.Count == 0)
        {
            var empty = CreateText(rowsRoot, "Empty", "No finished sessions yet.\nComplete a seated or standing set to see your progress here.", 24f, TextAlignmentOptions.Center);
            Stretch(empty.rectTransform, 0f, 0f, 1f, 1f);
            return;
        }

        int count = Mathf.Min(sessionsShown, sessions.Count);
        for (int i = 0; i < count; i++) BuildRow(sessions[i], i);
    }

    void BuildRow(WorkoutSessionRecord s, int index)
    {
        var row = new GameObject($"Session{index + 1}", typeof(RectTransform));
        row.layer = gameObject.layer;
        var rt = (RectTransform)row.transform;
        rt.SetParent(rowsRoot, false);
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -index * rowHeight);
        rt.sizeDelta = new Vector2(0f, rowHeight - 6f);

        // Thin separator between rows
        if (index > 0)
        {
            var line = CreateImage(rt, "Separator", new Color(0f, 0f, 0f, 0.12f));
            line.rectTransform.anchorMin = new Vector2(0f, 1f);
            line.rectTransform.anchorMax = new Vector2(1f, 1f);
            line.rectTransform.pivot = new Vector2(0.5f, 0f);
            line.rectTransform.anchoredPosition = new Vector2(0f, 3f);
            line.rectTransform.sizeDelta = new Vector2(0f, 2f);
        }

        // Left column: date and set
        DateTime t = s.LocalTime;
        string when = t == DateTime.MinValue ? "Unknown date" : t.ToString("ddd d MMM, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        string minutes = s.durationMinutes >= 1f ? $"{s.durationMinutes:F0} min" : "<1 min";
        var label = CreateText(rt, "When", $"<b>{when}</b>\n{s.mode} · {minutes}", 22f, TextAlignmentOptions.MidlineLeft);
        label.rectTransform.anchorMin = new Vector2(0f, 0f);
        label.rectTransform.anchorMax = new Vector2(0f, 1f);
        label.rectTransform.pivot = new Vector2(0f, 0.5f);
        label.rectTransform.anchoredPosition = Vector2.zero;
        label.rectTransform.sizeDelta = new Vector2(labelColumnWidth, 0f);

        // Right column: accuracy bar + percentage, then best and lowest exercise
        float pctWidth = 90f;
        var barBg = CreateImage(rt, "AccuracyBar", barBackground);
        var bb = barBg.rectTransform;
        bb.anchorMin = new Vector2(0f, 1f);
        bb.anchorMax = new Vector2(1f, 1f);
        bb.pivot = new Vector2(0f, 1f);
        bb.offsetMin = new Vector2(labelColumnWidth, -30f);
        bb.offsetMax = new Vector2(-pctWidth, -6f);

        float accuracy = Mathf.Clamp(s.averageAccuracy, 0f, 100f);
        var fill = CreateImage(bb, "Fill", AccuracyColor(accuracy));
        fill.rectTransform.anchorMin = Vector2.zero;
        fill.rectTransform.anchorMax = new Vector2(accuracy / 100f, 1f);
        fill.rectTransform.offsetMin = Vector2.zero;
        fill.rectTransform.offsetMax = Vector2.zero;

        var pct = CreateText(rt, "Accuracy", $"<b>{accuracy:F0}%</b>", 26f, TextAlignmentOptions.MidlineRight);
        pct.rectTransform.anchorMin = new Vector2(1f, 1f);
        pct.rectTransform.anchorMax = new Vector2(1f, 1f);
        pct.rectTransform.pivot = new Vector2(1f, 1f);
        pct.rectTransform.anchoredPosition = new Vector2(0f, -2f);
        pct.rectTransform.sizeDelta = new Vector2(pctWidth - 8f, 32f);

        var details = CreateText(rt, "BestAndLowest", BestAndLowest(s), 19f, TextAlignmentOptions.TopLeft);
        details.rectTransform.anchorMin = new Vector2(0f, 0f);
        details.rectTransform.anchorMax = new Vector2(1f, 1f);
        details.rectTransform.offsetMin = new Vector2(labelColumnWidth, 0f);
        details.rectTransform.offsetMax = new Vector2(0f, -34f);
        details.overflowMode = TextOverflowModes.Ellipsis;
    }

    string BestAndLowest(WorkoutSessionRecord s)
    {
        ExerciseResult best = null, lowest = null;
        foreach (var e in s.exercises)
        {
            if (e == null || e.seconds < minSecondsToRank) continue;
            if (best == null || e.accuracy > best.accuracy) best = e;
            if (lowest == null || e.accuracy < lowest.accuracy) lowest = e;
        }
        if (best == null) return "<i>No per-exercise scores for this session.</i>";

        string text = $"<color={bestColorHex}><b>Best:</b> {ShortName(best.exercise, s.mode)} {best.accuracy:F0}%</color>";
        if (lowest != null && lowest != best)
            text += $"\n<color={lowestColorHex}><b>Lowest:</b> {ShortName(lowest.exercise, s.mode)} {lowest.accuracy:F0}%</color>";
        return text;
    }

    // "Seated Head Turns" in a seated session -> "Head Turns" (the set is already shown on the left).
    static string ShortName(string exercise, string mode)
    {
        if (string.IsNullOrEmpty(exercise)) return "Exercise";
        if (!string.IsNullOrEmpty(mode) && exercise.StartsWith(mode + " ", StringComparison.OrdinalIgnoreCase))
            return exercise.Substring(mode.Length + 1);
        return exercise;
    }

    Color AccuracyColor(float accuracy) =>
        accuracy >= highThreshold ? highAccuracy : accuracy >= lowThreshold ? midAccuracy : lowAccuracy;

    TextMeshProUGUI CreateText(Transform parent, string name, string text, float size, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = gameObject.layer;
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.color = textColor;
        t.alignment = align;
        t.richText = true;
        t.raycastTarget = false;
        t.textWrappingMode = TextWrappingModes.Normal;
        return t;
    }

    Image CreateImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = gameObject.layer;
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static void Stretch(RectTransform rt, float minX, float minY, float maxX, float maxY)
    {
        rt.anchorMin = new Vector2(minX, minY);
        rt.anchorMax = new Vector2(maxX, maxY);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
