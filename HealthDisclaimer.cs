using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// "Health Disclaimer" pop-up shown every time the application opens. While it is open the rest of the start screen
/// is hidden (so nothing behind it can be pressed); "I understand" closes it and brings the main screen back.
/// </summary>
public class HealthDisclaimer : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI bodyText;
    [SerializeField] private string title = "Health Disclaimer";
    [SerializeField, TextArea(6, 20)] private string body;
    [Tooltip("Start screen elements hidden while the disclaimer is open (restored when it is closed).")]
    [SerializeField] private GameObject[] hideWhileOpen;

    private readonly List<GameObject> hiddenByUs = new List<GameObject>();

    public bool IsOpen => gameObject.activeSelf;

    private void Awake()
    {
        Show();
    }

    public void Show()
    {
        if (titleText != null) titleText.text = title;
        if (bodyText != null && !string.IsNullOrEmpty(body)) bodyText.text = body;
        hiddenByUs.Clear();
        if (hideWhileOpen != null)
        {
            foreach (var go in hideWhileOpen)
            {
                if (go != null && go.activeSelf)
                {
                    go.SetActive(false);
                    hiddenByUs.Add(go);
                }
            }
        }
        gameObject.SetActive(true);
    }

    /// <summary>Triggered by the "I understand" button.</summary>
    public void Accept()
    {
        foreach (var go in hiddenByUs)
            if (go != null) go.SetActive(true);
        hiddenByUs.Clear();
        gameObject.SetActive(false);
    }
}
