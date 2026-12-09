using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using TerrainParameters = ForestTerrainSettings.Parameters;

internal sealed class ForestTerrainWindow : EditorWindow
{
    [SerializeField] private TerrainParameters parameters;
    private ForestTerrainPreviewStage stage;
    private string status;
    private MessageType statusType;

    [MenuItem("Eco-Warden/PCG Settings")]
    internal static void ShowWindow() => GetWindow<ForestTerrainWindow>("PCG Settings");

    private void OnEnable()
    {
        parameters ??= ForestTerrainGenerator.LoadParameters();
        parameters.RestoreLegacyValleyDefaults();
        minSize = new Vector2(340f, 430f);
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    private void OnDisable()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        ClosePreview();
    }

    private void OnGUI()
    {
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            EditorGUI.BeginChangeCheck();
            parameters.seed = EditorGUILayout.IntField(new GUIContent("Seed",
                "Same seed, same landscape. Change it to get a different terrain, lakes and vegetation."), parameters.seed);
            parameters.scale =EditorGUILayout.Slider("Scale", parameters.scale, 0.5f, 15f);
            parameters.octaves = EditorGUILayout.IntSlider("Octaves", parameters.octaves, 1, 6);
            parameters.lacunarity = EditorGUILayout.Slider("Lacunarity", parameters.lacunarity, 1f, 3f);
            parameters.persistence = EditorGUILayout.Slider("Persistence", parameters.persistence, 0f, 1f);
            parameters.heightCurve = EditorGUILayout.CurveField("Height Curve", parameters.heightCurve,
                Color.green, new Rect(0f, 0f, 1f, 1f), GUILayout.Height(42f));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Valley and Edges", EditorStyles.boldLabel);
            parameters.valleyRelief = EditorGUILayout.Slider(new GUIContent("Valley Relief (m)",
                "Height variation across the valley floor."), parameters.valleyRelief, 0f, ForestTerrainGenerator.MaxRelief);
            parameters.outerRelief = EditorGUILayout.Slider(new GUIContent("Edge Relief (m)",
                "Maximum height variation beyond the transition zone."), parameters.outerRelief, 0f, ForestTerrainGenerator.MaxRelief);
            parameters.valleyRadius = EditorGUILayout.Slider(new GUIContent("Rise Start (m)",
                "Distance from the center where the terrain starts to rise."),
                parameters.valleyRadius, 0f, ForestTerrainGenerator.MaxTransitionDistance - 2f);
            parameters.transitionEnd = EditorGUILayout.Slider(new GUIContent("Rise End (m)",
                "Distance from the center where the terrain reaches full edge relief."),
                parameters.transitionEnd, parameters.valleyRadius + 1f, ForestTerrainGenerator.MaxTransitionDistance);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Lakes", EditorStyles.boldLabel);
            parameters.lakeCount = EditorGUILayout.IntSlider(new GUIContent("Count",
                "Lakes are placed in the lowest, flattest hollows of the valley, outside the camp clearing."),
                parameters.lakeCount, 0, 5);
            float minRadius = parameters.lakeMinRadius;
            float maxRadius = parameters.lakeMaxRadius;
            EditorGUILayout.MinMaxSlider(new GUIContent($"Radius ({minRadius:F0}-{maxRadius:F0} m)",
                "Each lake gets a random size in this range."), ref minRadius, ref maxRadius, 15f, 70f);
            parameters.lakeMinRadius = minRadius;
            parameters.lakeMaxRadius = maxRadius;

            if (EditorGUI.EndChangeCheck())
            {
                status = "Settings changed. Update the preview or save the terrain to the scene.";
                statusType = MessageType.Info;
            }

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(StageUtility.GetCurrentStage() != StageUtility.GetMainStage() &&
                       StageUtility.GetCurrentStage() != stage))
            {
                if (GUILayout.Button("Update Preview"))
                    Run(ShowPreview);

                if (GUILayout.Button("Save Terrain to Scene"))
                    Run(() => SaveTerrain(startPlayMode: false));

                if (GUILayout.Button("Save and Play"))
                    Run(() => SaveTerrain(startPlayMode: true));
            }

            if (stage != null && StageUtility.GetCurrentStage() == stage && GUILayout.Button("Close Preview"))
                ClosePreview();
        }

        if (!string.IsNullOrEmpty(status))
            EditorGUILayout.HelpBox(status, statusType);
    }

    private void ShowPreview()
    {
        var snapshot = ReadParameters();
        bool openStage = stage == null || StageUtility.GetCurrentStage() != stage;
        if (openStage)
        {
            stage = CreateInstance<ForestTerrainPreviewStage>();
            StageUtility.GoToStage(stage, true);
        }

        stage.ReplaceTerrain(snapshot);
        if (openStage)
        {
            SceneView sceneView = SceneView.lastActiveSceneView ?? GetWindow<SceneView>();
            sceneView.LookAt(new Vector3(0f, 30f, 0f), Quaternion.Euler(48f, 34f, 0f), 680f, true);
            sceneView.Focus();
        }
        SceneView.RepaintAll();
        status = "Preview is open in the Scene view. Select Save and Play to test these settings in game.";
        statusType = MessageType.Info;
    }

    private void SaveTerrain(bool startPlayMode)
    {
        TerrainParameters selected = ReadParameters();
        ClosePreview();
        bool saved = ForestTerrainGenerator.Generate(selected);
        status = saved
            ? "Terrain and settings saved to SampleScene. Press Play to test them."
            : "Save canceled. Your settings are still available in this panel.";
        statusType = MessageType.Info;
        if (saved && startPlayMode)
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private TerrainParameters ReadParameters()
    {
        if (parameters.heightCurve.length == 0)
            throw new InvalidOperationException("Add at least one key to the height curve.");

        return parameters.Copy();
    }

    private void ClosePreview()
    {
        if (stage != null && StageUtility.GetCurrentStage() == stage)
            StageUtility.GoToMainStage();
        stage = null;
        status = null;
    }

    private void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode)
            ClosePreview();
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            status = error.Message;
            statusType = MessageType.Error;
            Debug.LogException(error);
        }
    }
}

internal sealed class ForestTerrainPreviewStage : PreviewSceneStage
{
    private TerrainData terrainData;
    private Mesh waterMesh;
    private GameObject terrainObject;
    private GameObject waterObject;

    protected override GUIContent CreateHeaderContent() => new GUIContent("PCG Preview");

    internal void ReplaceTerrain(TerrainParameters parameters)
    {
        var (newTerrain, newWater) = ForestTerrainGenerator.BuildPreview(parameters);
        ReleaseTerrain();
        terrainData = newTerrain;
        waterMesh = newWater;

        terrainObject = CreatePreviewObject("Terrain", ForestTerrainGenerator.TerrainOrigin);
        Terrain terrain = terrainObject.AddComponent<Terrain>();
        terrain.terrainData = terrainData;
        terrain.materialTemplate = ForestTerrainGenerator.TerrainMaterial;
        terrain.Flush();

        Material waterMaterial = ForestTerrainGenerator.WaterMaterial;
        if (waterMaterial != null)
        {
            waterObject = CreatePreviewObject("Lakes", Vector3.up * ForestTerrainGenerator.WaterElevation);
            waterObject.AddComponent<MeshFilter>().sharedMesh = waterMesh;
            waterObject.AddComponent<MeshRenderer>().sharedMaterial = waterMaterial;
        }
    }

    protected override void OnCloseStage()
    {
        ReleaseTerrain();
        base.OnCloseStage();
    }

    private GameObject CreatePreviewObject(string name, Vector3 position)
    {
        var previewObject = new GameObject(name);
        SceneManager.MoveGameObjectToScene(previewObject, scene);
        previewObject.transform.position = position;
        return previewObject;
    }

    private void ReleaseTerrain()
    {
        DestroyImmediate(terrainObject);
        DestroyImmediate(waterObject);
        DestroyImmediate(terrainData);
        DestroyImmediate(waterMesh);
    }
}
