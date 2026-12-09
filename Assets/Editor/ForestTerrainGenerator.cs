using System;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using TerrainParameters = ForestTerrainSettings.Parameters;

public static partial class ForestTerrainGenerator
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string OutputFolder = "Assets/Scenes/SampleScene/";
    private const string TerrainMaterialPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/TerrainLit.mat";
    private const string TerrainAssetPath = OutputFolder + "ForestTerrain.asset";
    private const string SettingsPath = OutputFolder + "ForestTerrainSettings.asset";
    // Set from the settings at the start of each generation; every random step derives from it.
    private static int Seed = TerrainParameters.DefaultSeed;
    private const int HeightResolution = 513;
    private const int TextureResolution = 512;
    private const float MapHalfSize = 384f;
    internal const float MaxTransitionDistance = MapHalfSize;
    internal const float MaxRelief = 220f;
    private static readonly Vector3 Origin = new Vector3(-MapHalfSize, -10f, -MapHalfSize);
    private static readonly Vector3 Size = new Vector3(MapHalfSize * 2f, 240f, MapHalfSize * 2f);

    internal static TerrainParameters LoadParameters() =>
        AssetDatabase.LoadAssetAtPath<ForestTerrainSettings>(SettingsPath)?.values.Copy() ?? new TerrainParameters();

    [MenuItem("Eco-Warden/Generate Forest Terrain")]
    public static void Generate() => Generate(LoadParameters());

    internal static bool Generate(TerrainParameters parameters)
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return false;

        try
        {
            GenerateScene(parameters);
        }
        catch
        {
            EditorSceneManager.OpenScene(ScenePath);
            throw;
        }

        var settings = ScriptableObject.CreateInstance<ForestTerrainSettings>();
        settings.name = "ForestTerrainSettings";
        settings.values = parameters.Copy();
        SaveAsset(settings, SettingsPath);
        return true;
    }

    private static void GenerateScene(TerrainParameters parameters)
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath);
        GameObject[] roots = scene.GetRootGameObjects();
        GameObject ground = roots.Single(root => root.name == "Terrain");
        GameObject environment = roots.SingleOrDefault(root => root.name == "Environment");
        PlayerController player = roots.Single(root => root.CompareTag("Player")).GetComponent<PlayerController>();
        NavMeshSurface surface = ground.GetComponent<NavMeshSurface>();
        NavMeshAgent[] animals = roots.Single(root => root.name == "Animals").GetComponentsInChildren<NavMeshAgent>();
        Material terrainMaterial = AssetDatabase.LoadAssetAtPath<Material>(TerrainMaterialPath)
            ?? throw new InvalidOperationException("The URP TerrainLit material is missing.");
        Terrain terrain = ground.GetComponent<Terrain>();
        TerrainData previous = terrain != null ? terrain.terrainData : null;
        Vector3 previousOrigin = ground.transform.position;

        TerrainData generated = BuildTerrain(parameters);
        PreserveGroundOffset(player.transform, previous, previousOrigin, generated);
        if (environment != null)
            AlignEnvironment(environment.transform, previous, previousOrigin, generated);
        foreach (NavMeshAgent animal in animals)
        {
            MoveOutOfLakes(animal.transform); // the lakes move with the seed, an animal may now be standing in one
            SetElevation(animal.transform, GetSurfaceHeight(generated, Origin, animal.transform.position));
        }

        if (terrain == null)
        {
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<MeshCollider>());
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<MeshRenderer>());
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<MeshFilter>());
            terrain = ground.AddComponent<Terrain>();
        }

        ground.transform.SetPositionAndRotation(Origin, Quaternion.identity);
        ground.transform.localScale = Vector3.one;
        TerrainCollider collider = ground.GetComponent<TerrainCollider>();
        if (collider == null)
            collider = ground.AddComponent<TerrainCollider>();

        terrain.terrainData = generated;
        terrain.materialTemplate = terrainMaterial;
        collider.terrainData = generated;
        terrain.Flush();
        player.EnsureAboveTerrain(terrain);
        PrefabUtility.RecordPrefabInstancePropertyModifications(player.transform);

        generated.terrainLayers = CreateSurfaceLayers();
        float[,,] alphamaps = BuildAlphamaps(generated);
        var groves = BuildVegetation(terrain, alphamaps, player.transform, animals);
        RebuildVegetationNavigation(surface, generated, animals);

        Mesh waterMesh = BuildWaterMesh(generated);
        float[,] heights = generated.GetHeights(0, 0, HeightResolution, HeightResolution);
        TerrainData savedTerrain = SaveAsset(generated, TerrainAssetPath);
        savedTerrain.SetHeights(0, 0, heights);
        BuildTerrainDetails(savedTerrain, alphamaps, groves);
        SaveAlphamaps(savedTerrain, alphamaps);
        terrain.terrainData = savedTerrain;
        collider.terrainData = savedTerrain;
        terrain.Flush();
        player.water = SaveWaterSurface(scene, terrain, waterMesh);
        EditorUtility.SetDirty(player);
        SaveVegetationNavigation(surface);

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("Could not save the Eco-Warden scene.");

        Debug.Log($"Generated Eco-Warden terrain with seed {Seed} and {Lakes.Length} lakes. Verified connected NavMesh paths for {animals.Length} animals.");
    }

    internal static (TerrainData terrain, Mesh water) BuildPreview(TerrainParameters parameters)
    {
        TerrainData terrain = BuildTerrain(parameters);
        try
        {
            var savedTerrain = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainAssetPath);
            TerrainLayer[] layers = savedTerrain != null ? savedTerrain.terrainLayers : null;
            if (layers?.Length == SurfaceLayerCount || layers?.Length == PreviousSurfaceLayerCount)
            {
                terrain.terrainLayers = layers;
                terrain.SetAlphamaps(0, 0, BuildAlphamaps(terrain));
            }
            return (terrain, BuildWaterMesh(terrain));
        }
        catch
        {
            UnityEngine.Object.DestroyImmediate(terrain);
            throw;
        }
    }

    internal static Material TerrainMaterial => AssetDatabase.LoadAssetAtPath<Material>(TerrainMaterialPath);
    internal static Material WaterMaterial => AssetDatabase.LoadAssetAtPath<Material>(OutputFolder + "InlandWater.mat");
    internal static Vector3 TerrainOrigin => Origin;
    internal static float WaterElevation => WaterLevel;
    internal static InlandWater.Basin[] GeneratedLakes => Lakes.Select(lake => lake.basin).ToArray();

    private static TerrainData BuildTerrain(TerrainParameters parameters)
    {
        var terrain = new TerrainData
        {
            name = "ForestTerrain",
            heightmapResolution = HeightResolution,
            alphamapResolution = TextureResolution,
            size = Size
        };

        Seed = parameters.seed;
        var random = new System.Random(Seed);
        var offset = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * 256f;
        Lakes = PlaceLakes(parameters, offset);
        var heights = new float[HeightResolution, HeightResolution];

        for (int z = 0; z < HeightResolution; z++)
        for (int x = 0; x < HeightResolution; x++)
        {
            var point = new Vector2(x, z) / (HeightResolution - 1);
            heights[z, x] = Mathf.Clamp01((GetElevation(point, offset, parameters) - Origin.y) / Size.y);
        }
        terrain.SetHeights(0, 0, heights);
        return terrain;
    }

    private static float GetElevation(Vector2 point, Vector2 offset, TerrainParameters parameters)
    {
        var worldPoint = new Vector2(Origin.x + point.x * Size.x, Origin.z + point.y * Size.z);
        return CarveLakes(worldPoint, LandElevation(worldPoint, offset, parameters), offset);
    }

    // Height of the land at a world point before the lakes are carved
    private static float LandElevation(Vector2 worldPoint, Vector2 offset, TerrainParameters parameters)
    {
        var point = new Vector2((worldPoint.x - Origin.x) / Size.x, (worldPoint.y - Origin.z) / Size.z);
        float noise = SampleFractalNoise(point, offset, parameters.scale, parameters.octaves,
            parameters.lacunarity, parameters.persistence);
        float progress = Mathf.InverseLerp(parameters.valleyRadius, parameters.transitionEnd, worldPoint.magnitude);
        float relief = Mathf.Lerp(parameters.valleyRelief, parameters.outerRelief, Mathf.SmoothStep(0f, 1f, progress));
        return 9f + relief * Mathf.Clamp01(parameters.heightCurve.Evaluate(noise));
    }

    // Pushes a point that ended up inside a lake out onto the bank, away from the lake's centre
    private static void MoveOutOfLakes(Transform target)
    {
        foreach (var (basin, _) in Lakes)
        {
            var point = new Vector2(target.position.x, target.position.z);
            float distance = basin.NormalizedDistance(point);
            if (distance > 1.6f)
                continue;

            Vector2 direction = point - basin.center;
            if (direction.sqrMagnitude < 0.01f)
                direction = Vector2.right;
            direction = new Vector2(direction.x / basin.radii.x, direction.y / basin.radii.y).normalized;
            Vector2 bank = basin.center + 1.7f * new Vector2(direction.x * basin.radii.x, direction.y * basin.radii.y);
            target.position = new Vector3(bank.x, target.position.y, bank.y);
        }
    }

    private static float SampleFractalNoise(Vector2 point, Vector2 offset, float scale,
        int octaves = TerrainParameters.DefaultOctaves, float lacunarity = TerrainParameters.DefaultLacunarity,
        float persistence = TerrainParameters.DefaultPersistence)
    {
        float sum = 0f;
        float totalWeight = 0f;
        float weight = 1f;
        for (int octave = 0; octave < octaves; octave++)
        {
            Vector2 sample = offset + point * scale;
            float noise = Mathf.Clamp01(Mathf.PerlinNoise(sample.x, sample.y));
            sum += noise * weight;
            totalWeight += weight;
            weight *= persistence;
            scale *= lacunarity;
        }
        return sum / totalWeight;
    }

    private static void AlignEnvironment(Transform group, TerrainData previous, Vector3 previousOrigin, TerrainData generated)
    {
        foreach (Transform child in group)
        {
            if (PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject) || child.childCount == 0)
                PreserveGroundOffset(child, previous, previousOrigin, generated);
            else
                AlignEnvironment(child, previous, previousOrigin, generated);
        }
    }

    private static void PreserveGroundOffset(Transform target, TerrainData previous, Vector3 previousOrigin, TerrainData generated)
    {
        Vector3 position = target.position;
        float oldHeight = previous != null ? GetSurfaceHeight(previous, previousOrigin, position) : previousOrigin.y;
        float heightChange = GetSurfaceHeight(generated, Origin, position) - oldHeight;
        SetElevation(target, position.y + heightChange);
    }

    private static float GetSurfaceHeight(TerrainData terrain, Vector3 origin, Vector3 position)
    {
        Vector3 offset = position - origin;
        return origin.y + terrain.GetInterpolatedHeight(
            Mathf.Clamp01(offset.x / terrain.size.x), Mathf.Clamp01(offset.z / terrain.size.z));
    }

    private static void SetElevation(Transform target, float height)
    {
        Vector3 position = target.position;
        position.y = height;
        target.position = position;
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }

    private static void ValidateAnimalPaths(NavMeshAgent[] animals, TerrainData terrain)
    {
        if (animals.Length == 0)
            throw new InvalidOperationException("The Eco-Warden scene has no animal navigation agents.");

        var positions = new Vector3[animals.Length];
        for (int i = 0; i < animals.Length; i++)
        {
            NavMeshAgent animal = animals[i];
            var filter = new NavMeshQueryFilter { agentTypeID = animal.agentTypeID, areaMask = animal.areaMask };
            if (!NavMesh.SamplePosition(animal.transform.position, out NavMeshHit hit, 2f, filter))
                throw new InvalidOperationException($"No walkable terrain near {animal.name}.");

            positions[i] = hit.position;
            if (Vector2.Distance(new Vector2(hit.position.x, hit.position.z),
                    new Vector2(animal.transform.position.x, animal.transform.position.z)) > 0.15f)
            {
                animal.transform.position = hit.position;
                SetElevation(animal.transform, GetSurfaceHeight(terrain, Origin, hit.position));
            }
        }

        var path = new NavMeshPath();
        for (int i = 1; i < positions.Length; i++)
        {
            var filter = new NavMeshQueryFilter { agentTypeID = animals[i].agentTypeID, areaMask = animals[i].areaMask };
            if (!NavMesh.CalculatePath(positions[i], positions[0], filter, path) || path.status != NavMeshPathStatus.PathComplete)
                throw new InvalidOperationException($"The spawn of {animals[i].name} is disconnected from the other animals.");
        }
    }

    private static T SaveAsset<T>(T generated, string path) where T : UnityEngine.Object
    {
        T existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(generated, path);
            return generated;
        }

        EditorUtility.CopySerialized(generated, existing);
        EditorUtility.SetDirty(existing);
        AssetDatabase.SaveAssetIfDirty(existing);
        UnityEngine.Object.DestroyImmediate(generated);
        return existing;
    }
}
