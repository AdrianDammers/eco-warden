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

    [MenuItem("Eco-Warden/Parametri PCG")]
    internal static void ShowWindow() => GetWindow<ForestTerrainWindow>("Parametri PCG");

    private void OnEnable()
    {
        parameters ??= ForestTerrainGenerator.LoadParameters();
        parameters.RestoreLegacyValleyDefaults();
        minSize = new Vector2(340f, 335f);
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
            parameters.scale = EditorGUILayout.Slider("Scala", parameters.scale, 0.5f, 15f);
            parameters.octaves = EditorGUILayout.IntSlider("Ottave", parameters.octaves, 1, 6);
            parameters.lacunarity = EditorGUILayout.Slider("Lacunarità", parameters.lacunarity, 1f, 3f);
            parameters.persistence = EditorGUILayout.Slider("Persistenza", parameters.persistence, 0f, 1f);
            parameters.heightCurve = EditorGUILayout.CurveField("Curva delle altezze", parameters.heightCurve,
                Color.green, new Rect(0f, 0f, 1f, 1f), GUILayout.Height(42f));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Vallata e bordi", EditorStyles.boldLabel);
            parameters.valleyRelief = EditorGUILayout.Slider(new GUIContent("Rilievo al centro (m)",
                "Ampiezza delle ondulazioni nel fondovalle."), parameters.valleyRelief, 0f, ForestTerrainGenerator.MaxRelief);
            parameters.outerRelief = EditorGUILayout.Slider(new GUIContent("Rilievo ai bordi (m)",
                "Ampiezza massima del rilievo oltre la fascia di transizione."), parameters.outerRelief, 0f, ForestTerrainGenerator.MaxRelief);
            parameters.valleyRadius = EditorGUILayout.Slider(new GUIContent("Inizio salita (m)",
                "Distanza dal centro fino alla quale vale il rilievo del fondovalle."),
                parameters.valleyRadius, 0f, ForestTerrainGenerator.MaxTransitionDistance - 2f);
            parameters.transitionEnd = EditorGUILayout.Slider(new GUIContent("Fine salita (m)",
                "Distanza dal centro alla quale il rilievo raggiunge il valore dei bordi."),
                parameters.transitionEnd, parameters.valleyRadius + 1f, ForestTerrainGenerator.MaxTransitionDistance);

            if (EditorGUI.EndChangeCheck())
            {
                status = "Parametri modificati. Aggiorna l’anteprima o salva il terreno nella scena.";
                statusType = MessageType.Info;
            }

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(StageUtility.GetCurrentStage() != StageUtility.GetMainStage() &&
                       StageUtility.GetCurrentStage() != stage))
            {
                if (GUILayout.Button("Aggiorna anteprima"))
                    Run(ShowPreview);

                if (GUILayout.Button("Salva questo terreno nella scena"))
                    Run(() => SaveTerrain(startPlayMode: false));

                if (GUILayout.Button("Salva e avvia Play"))
                    Run(() => SaveTerrain(startPlayMode: true));
            }

            if (stage != null && StageUtility.GetCurrentStage() == stage && GUILayout.Button("Chiudi anteprima"))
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
        status = "Anteprima nella vista Scena. Usa Salva e avvia Play per provare questi valori in partita.";
        statusType = MessageType.Info;
    }

    private void SaveTerrain(bool startPlayMode)
    {
        TerrainParameters selected = ReadParameters();
        ClosePreview();
        bool saved = ForestTerrainGenerator.Generate(selected);
        status = saved
            ? "Terreno e parametri salvati in SampleScene. Premi Play per provarlo."
            : "Salvataggio annullato. I valori del pannello restano disponibili.";
        statusType = MessageType.Info;
        if (saved && startPlayMode)
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
    }

    private TerrainParameters ReadParameters()
    {
        if (parameters.heightCurve.length == 0)
            throw new InvalidOperationException("Aggiungi almeno un punto alla curva delle altezze.");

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

    protected override GUIContent CreateHeaderContent() => new GUIContent("Anteprima PCG");

    internal void ReplaceTerrain(TerrainParameters parameters)
    {
        var (newTerrain, newWater) = ForestTerrainGenerator.BuildPreview(parameters);
        ReleaseTerrain();
        terrainData = newTerrain;
        waterMesh = newWater;

        terrainObject = CreatePreviewObject("Terreno", ForestTerrainGenerator.TerrainOrigin);
        Terrain terrain = terrainObject.AddComponent<Terrain>();
        terrain.terrainData = terrainData;
        terrain.materialTemplate = ForestTerrainGenerator.TerrainMaterial;
        terrain.Flush();

        Material waterMaterial = ForestTerrainGenerator.WaterMaterial;
        if (waterMaterial != null)
        {
            waterObject = CreatePreviewObject("Lago e ruscello", Vector3.up * ForestTerrainGenerator.WaterElevation);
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
