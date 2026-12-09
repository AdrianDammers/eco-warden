using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Shows the score in the top right corner and a short coloured message
// after every shot or treatment: green = good choice, red = bad choice.
// It builds its own Canvas, so nothing has to be set up in the scene.
// Put this on the ScoreManager object (or any object in the scene).
public class HudUI : MonoBehaviour
{
    public float messageTime = 2.5f;   // seconds the message stays on screen
    public Color goodColor = new Color(0.35f, 0.9f, 0.4f);
    public Color badColor = new Color(1f, 0.35f, 0.3f);

    private TextMeshProUGUI scoreText;
    private TextMeshProUGUI messageText;
    private Coroutine hideRoutine;

    void Awake()
    {
        // Canvas that always lies on top of the game view
        GameObject canvasObject = new GameObject("HUD");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;

        // Scale the text with the screen size
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        // Score in the top right corner, message a bit below the crosshair
        scoreText = MakeText(canvas.transform, "Score", new Vector2(1f, 1f), new Vector2(-40, -30), 36, TextAlignmentOptions.TopRight);
        messageText = MakeText(canvas.transform, "Message", new Vector2(0.5f, 0.5f), new Vector2(0, -120), 40, TextAlignmentOptions.Center);

        scoreText.text = "Score: 0";
        messageText.text = "";
    }

    void OnEnable()
    {
        ScoreManager.OnScoreChanged += ShowScore;
        ScoreManager.OnFeedback += ShowMessage;
    }

    void OnDisable()
    {
        ScoreManager.OnScoreChanged -= ShowScore;
        ScoreManager.OnFeedback -= ShowMessage;
    }

    void ShowScore(int score)
    {
        scoreText.text = "Score: " + score;
    }

    void ShowMessage(string message, int points)
    {
        messageText.text = $"{message}  {points:+#;-#;0}";
        messageText.color = points >= 0 ? goodColor : badColor;

        // Restart the timer if a new message comes before the old one is gone
        if (hideRoutine != null) StopCoroutine(hideRoutine);
        hideRoutine = StartCoroutine(HideAfter(messageTime));
    }

    IEnumerator HideAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        messageText.text = "";
    }

    TextMeshProUGUI MakeText(Transform parent, string objectName, Vector2 anchor, Vector2 offset, float size, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        RectTransform rect = text.rectTransform;
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = anchor;
        rect.anchoredPosition = offset;
        rect.sizeDelta = new Vector2(1000, 60);

        text.fontSize = size;
        text.alignment = alignment;
        text.outlineWidth = 0.2f;          // dark outline so it's readable on bright ground
        text.outlineColor = Color.black;
        return text;
    }
}
