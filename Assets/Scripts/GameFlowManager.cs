using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Runs one round of the game, the "serious game" loop:
// 1. Learn:  start at camp, the rifle is locked until every page in the field guide is read
// 2. Hunt:   the rifle unlocks and the day slowly turns into evening
// 3. Return: "Darkness is falling", no hunting after dark, walk back to camp
// 4. Recap:  at camp, show what the player did right and wrong
// Builds its own UI and campfire, so nothing has to be set up in the scene.
// Put this on the ScoreManager object (or any object in the scene).
public class GameFlowManager : MonoBehaviour
{
    public enum Phase { Learn, Hunt, Return, Recap }
    public Phase phase = Phase.Learn;

    [Header("Learn")]
    [Tooltip("animalID of every page the player must open before the rifle unlocks")]
    public List<string> pagesToRead = new List<string> { "tiger", "deer", "horse", "chicken" };

    [Header("Hunt")]
    public float huntDuration = 300f;   // seconds of daylight
    public float duskLength = 60f;      // the light fades during the last part of the day
    [Range(0f, 1f)] public float nightLight = 0.25f;

    [Header("Camp")]
    public float campRadius = 12f;      // how close to the fire counts as "back at camp"

    // What happened during the day (for the recap)
    private readonly HashSet<string> pagesRead = new HashSet<string>();
    private readonly Dictionary<string, int> shotPerSpecies = new Dictionary<string, int>();
    private readonly List<string> mistakes = new List<string>();
    private int goodChoices;
    private int treated;

    private Transform player;
    private Vector3 campPosition;
    private PlayerRifle rifle;
    private ScoreManager scoreManager;
    private float huntTimer;

    // Light at the start of the day, so we can fade from it
    private Light sun;
    private float sunStartIntensity;
    private float ambientStartIntensity;
    private Color fogStartColor;

    private TextMeshProUGUI objectiveText;
    private TextMeshProUGUI bannerText;
    private TextMeshProUGUI arrowText;
    private TextMeshProUGUI recapText;
    private GameObject recapPanel;
    private Coroutine bannerRoutine;

    void OnEnable()
    {
        AnimalGuideUI.OnAnimalOpened += HandlePageOpened;
        ScoreManager.OnFeedback += HandleFeedback;
        Animal.OnAnimalShot += HandleAnimalShot;
        Animal.OnAnimalTreated += HandleAnimalTreated;
    }

    void OnDisable()
    {
        AnimalGuideUI.OnAnimalOpened -= HandlePageOpened;
        ScoreManager.OnFeedback -= HandleFeedback;
        Animal.OnAnimalShot -= HandleAnimalShot;
        Animal.OnAnimalTreated -= HandleAnimalTreated;
    }

    void Start()
    {
        GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
        player = playerObject.transform;
        campPosition = player.position + player.forward * 3f; // fire just in front of the player

        rifle = FindAnyObjectByType<PlayerRifle>();
        scoreManager = FindAnyObjectByType<ScoreManager>();

        sun = RenderSettings.sun;
        if (sun == null) sun = FindAnyObjectByType<Light>();
        if (sun != null) sunStartIntensity = sun.intensity;
        ambientStartIntensity = RenderSettings.ambientIntensity;
        fogStartColor = RenderSettings.fogColor;

        BuildUI();
        BuildCampfire();
        StartLearn();
    }

    void Update()
    {
        switch (phase)
        {
            case Phase.Hunt:
                huntTimer += Time.deltaTime;
                float left = Mathf.Max(0f, huntDuration - huntTimer);
                objectiveText.text = $"Hunt invasive species, respect the quotas, treat sick animals (E)\nSunset in {(int)left / 60}:{(int)left % 60:00}";
                UpdateDaylight();
                if (left <= 0f) StartReturn();
                break;

            case Phase.Return:
                UpdateDaylight();
                Vector3 toCamp = campPosition - player.position;
                toCamp.y = 0f;
                objectiveText.text = $"Return to camp: {toCamp.magnitude:0} m";
                PointArrowTowards(toCamp);
                if (toCamp.magnitude < campRadius) ShowRecap();
                break;

            case Phase.Recap:
                if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                    SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                break;
        }
    }

    // ---------- Phases ----------

    void StartLearn()
    {
        phase = Phase.Learn;
        if (rifle != null) rifle.CanShoot = false;
        ShowBanner("Welcome, warden! Read your field guide before you hunt.");
        UpdateLearnObjective();
    }

    void StartHunt()
    {
        phase = Phase.Hunt;
        huntTimer = 0f;
        if (rifle != null) rifle.CanShoot = true;
        ShowBanner("Rifle unlocked. Good hunting!");
    }

    void StartReturn()
    {
        phase = Phase.Return;
        if (rifle != null) rifle.CanShoot = false; // no hunting after dark, like in real life
        ShowBanner("Darkness is falling. Time to return to camp.");
    }

    void ShowRecap()
    {
        phase = Phase.Recap;

        // Stop the player and give back the mouse
        PlayerController controller = FindAnyObjectByType<PlayerController>();
        if (controller != null) controller.enabled = false;
        ToggleUI guideToggle = FindAnyObjectByType<ToggleUI>();
        if (guideToggle != null) guideToggle.enabled = false;
        if (rifle != null) rifle.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        objectiveText.text = "";
        arrowText.text = "";
        recapText.text = BuildRecapText();
        recapPanel.SetActive(true);
    }

    // ---------- Events ----------

    void HandlePageOpened(string animalID)
    {
        if (phase != Phase.Learn) return;

        pagesRead.Add(animalID.ToLower());
        UpdateLearnObjective();

        if (CountPagesRead() >= pagesToRead.Count)
            StartHunt();
    }

    void HandleFeedback(string message, int points)
    {
        if (points >= 0) goodChoices++;
        else mistakes.Add($"{message}  ({points})");
    }

    void HandleAnimalShot(AnimalData species)
    {
        string speciesName = species != null ? species.speciesName : "Unknown";
        shotPerSpecies.TryGetValue(speciesName, out int count);
        shotPerSpecies[speciesName] = count + 1;
    }

    void HandleAnimalTreated(AnimalData species)
    {
        treated++;
    }

    // ---------- Helpers ----------

    int CountPagesRead()
    {
        int count = 0;
        foreach (string page in pagesToRead)
        {
            if (pagesRead.Contains(page.ToLower())) count++;
        }
        return count;
    }

    void UpdateLearnObjective()
    {
        objectiveText.text = $"Press G and read every page in the field guide ({CountPagesRead()}/{pagesToRead.Count})";
    }

    // Fades the sun, ambient light and fog towards night during the last part of the day
    void UpdateDaylight()
    {
        float t = Mathf.InverseLerp(huntDuration - duskLength, huntDuration, huntTimer);
        float factor = Mathf.Lerp(1f, nightLight, t);

        if (sun != null) sun.intensity = sunStartIntensity * factor;
        RenderSettings.ambientIntensity = ambientStartIntensity * factor;
        RenderSettings.fogColor = Color.Lerp(fogStartColor, fogStartColor * nightLight, t);
    }

    // Turns the arrow so it points to the camp, seen from the way the player is looking.
    // ">" points right, so 90 degrees extra makes it point straight up when the camp is ahead.
    void PointArrowTowards(Vector3 toCamp)
    {
        Vector3 forward = player.forward;
        forward.y = 0f;
        float angle = Vector3.SignedAngle(forward, toCamp, Vector3.up); // + = camp is to the right
        arrowText.text = ">";
        arrowText.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f - angle);
    }

    string BuildRecapText()
    {
        int score = scoreManager != null ? scoreManager.Score : 0;

        string text = "<size=56><b>Day summary</b></size>\n\n";
        text += $"Score: <b>{score}</b>\n";
        text += $"Good decisions: {goodChoices}   Mistakes: {mistakes.Count}   Sick animals treated: {treated}\n\n";

        text += "<b>Animals shot</b>\n";
        if (shotPerSpecies.Count == 0) text += "None\n";
        foreach (KeyValuePair<string, int> pair in shotPerSpecies)
            text += $"{pair.Key} x {pair.Value}\n";

        text += "\n<b>What went wrong</b>\n";
        if (mistakes.Count == 0) text += "Nothing, great work!\n";
        foreach (string mistake in mistakes)
            text += $"<color=#FF6F61>{mistake}</color>\n";

        text += "\n<size=28>Press R to play again</size>";
        return text;
    }

    void ShowBanner(string message)
    {
        bannerText.text = message;
        if (bannerRoutine != null) StopCoroutine(bannerRoutine);
        bannerRoutine = StartCoroutine(HideBannerAfter(5f));
    }

    IEnumerator HideBannerAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        bannerText.text = "";
    }

    // ---------- Building the UI and the campfire ----------

    void BuildUI()
    {
        GameObject canvasObject = new GameObject("GameFlowUI");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30; // on top of the HUD and the guide
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        objectiveText = MakeText(canvas.transform, "Objective", new Vector2(0.5f, 1f), new Vector2(0, -30), new Vector2(1400, 100), 30);
        arrowText = MakeText(canvas.transform, "CampArrow", new Vector2(0.5f, 1f), new Vector2(0, -170), new Vector2(100, 100), 80);
        arrowText.rectTransform.pivot = new Vector2(0.5f, 0.5f); // rotate around the middle
        arrowText.fontStyle = FontStyles.Bold;
        arrowText.color = new Color(1f, 0.7f, 0.3f);
        bannerText = MakeText(canvas.transform, "Banner", new Vector2(0.5f, 0.5f), new Vector2(0, 180), new Vector2(1600, 100), 48);
        bannerText.fontStyle = FontStyles.Bold;
        bannerText.color = new Color(1f, 0.75f, 0.25f); // yellow-orange so phase changes stand out
        bannerText.outlineWidth = 0.3f;

        // Recap: a dark panel over the whole screen
        recapPanel = new GameObject("RecapPanel", typeof(RectTransform));
        recapPanel.transform.SetParent(canvas.transform, false);
        RectTransform panelRect = recapPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        recapPanel.AddComponent<Image>().color = new Color(0.08f, 0.12f, 0.09f, 0.92f);
        recapText = MakeText(recapPanel.transform, "RecapText", new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1400, 900), 32);
        recapPanel.SetActive(false);
    }

    TextMeshProUGUI MakeText(Transform parent, string objectName, Vector2 anchor, Vector2 offset, Vector2 size, float fontSize)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        RectTransform rect = text.rectTransform;
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = anchor;
        rect.anchoredPosition = offset;
        rect.sizeDelta = size;

        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.outlineWidth = 0.2f;
        text.outlineColor = Color.black;
        text.text = "";
        return text;
    }

    // A simple campfire from basic shapes plus an orange light, so the camp is easy to find at night
    void BuildCampfire()
    {
        Vector3 position = campPosition;
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
            position.y = terrain.SampleHeight(position) + terrain.transform.position.y;

        Transform fire = new GameObject("Campfire").transform;
        fire.position = position;

        Material wood = MakeMaterial("Universal Render Pipeline/Lit", new Color(0.35f, 0.22f, 0.12f));
        Material flame = MakeMaterial("Universal Render Pipeline/Unlit", new Color(1f, 0.55f, 0.1f));

        // Three logs in a star shape
        for (int i = 0; i < 3; i++)
            AddPart(fire, PrimitiveType.Cylinder, wood, new Vector3(0f, 0.1f, 0f), new Vector3(0.12f, 0.5f, 0.12f), new Vector3(90f, i * 60f, 0f));
        // Two flames
        AddPart(fire, PrimitiveType.Cube, flame, new Vector3(0f, 0.35f, 0f), new Vector3(0.25f, 0.45f, 0.25f), new Vector3(0f, 45f, 0f));
        AddPart(fire, PrimitiveType.Cube, flame, new Vector3(0f, 0.3f, 0f), new Vector3(0.3f, 0.3f, 0.3f), new Vector3(0f, 0f, 0f));

        Light glow = new GameObject("FireLight").AddComponent<Light>();
        glow.transform.SetParent(fire, false);
        glow.transform.localPosition = new Vector3(0f, 1f, 0f);
        glow.type = LightType.Point;
        glow.color = new Color(1f, 0.6f, 0.25f);
        glow.range = 15f;
        glow.intensity = 3f;
    }

    void AddPart(Transform parent, PrimitiveType type, Material material, Vector3 position, Vector3 scale, Vector3 rotation)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        part.transform.localEulerAngles = rotation;
        part.GetComponent<Renderer>().sharedMaterial = material;
    }

    Material MakeMaterial(string shaderName, Color color)
    {
        Material material = new Material(Shader.Find(shaderName));
        material.color = color;
        return material;
    }
}
