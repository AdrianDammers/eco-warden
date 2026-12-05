using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Random = System.Random;

public static partial class ForestTerrainGenerator
{
    private const string VegetationRoot = "Generated Vegetation";
    private const string NaturePrefabs = "Assets/Pure Poly/Free Low Poly Nature Pack/Prefabs/";
    private const string ForestModels = "Assets/Vegetation/Toolbench/";
    private const string FernModel = "Assets/Vegetation/Quaternius/Fern.fbx";
    private const int DetailResolution = 512;
    private const float PlayerClearingRadius = 55f;
    private static readonly Vector2 GroveNoiseOffset = new Vector2(91.3f, 35.7f);

    [MenuItem("Eco-Warden/Rigenera vegetazione")]
    internal static void RefreshVegetation()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        StageUtility.GoToMainStage();
        Scene scene = EditorSceneManager.OpenScene(ScenePath);
        GameObject[] roots = scene.GetRootGameObjects();
        Terrain terrain = roots.Single(root => root.name == "Terrain").GetComponent<Terrain>();
        if (terrain == null || terrain.terrainData == null)
            throw new InvalidOperationException("Salva prima un terreno dal pannello Parametri PCG.");

        Transform player = roots.Single(root => root.CompareTag("Player")).transform;
        var animals = roots.Single(root => root.name == "Animals").GetComponentsInChildren<NavMeshAgent>();
        var surface = terrain.GetComponent<NavMeshSurface>();
        TerrainData data = terrain.terrainData;
        float[,,] weights = data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight);
        try
        {
            var groves = BuildVegetation(terrain, weights, player, animals);
            RebuildVegetationNavigation(surface, data, animals);
            BuildTerrainDetails(data, weights, groves);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            SaveVegetationNavigation(surface);
            terrain.Flush();

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("Impossibile salvare la vegetazione in SampleScene.");
        }
        catch
        {
            EditorSceneManager.OpenScene(ScenePath);
            throw;
        }
    }

    [MenuItem("Eco-Warden/Rigenera vegetazione", true)]
    private static bool CanRefreshVegetation() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static void RebuildVegetationNavigation(NavMeshSurface surface, TerrainData terrain, NavMeshAgent[] animals)
    {
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.RemoveData();
        surface.navMeshData = null;
        Physics.SyncTransforms();
        BakeNavigation(surface, terrain);
        if (surface.navMeshData == null)
            throw new InvalidOperationException("Could not bake navigation for the generated forest.");

        try
        {
            ValidateAnimalPaths(animals, terrain);
        }
        catch
        {
            surface.RemoveData();
            Object.DestroyImmediate(surface.navMeshData);
            throw;
        }
    }

    private static void SaveVegetationNavigation(NavMeshSurface surface)
    {
        NavMeshData data = surface.navMeshData;
        surface.RemoveData();
        surface.navMeshData = SaveAsset(data, OutputFolder + "ForestNavMesh.asset");
        surface.AddData();
    }

    private static List<(Vector2 center, float radius)> BuildVegetation(
        Terrain terrain, float[,,] weights, Transform player, NavMeshAgent[] animals)
    {
        GameObject[] treePrefabs = { LoadNaturePrefab("PP_Birch_Tree_05"), LoadNaturePrefab("PP_Birch_Tree_06"),
            LoadNaturePrefab("PP_Tree_02"), LoadNaturePrefab("PP_Tree_10") };
        GameObject shrub = LoadPlantAsset(ForestModels + "bush.fbx");
        GameObject floweringShrub = LoadPlantAsset(ForestModels + "bush_flowering.fbx");

        Scene scene = terrain.gameObject.scene;
        GameObject previous = scene.GetRootGameObjects().SingleOrDefault(root => root.name == VegetationRoot);
        if (previous != null)
            Object.DestroyImmediate(previous);

        var root = new GameObject(VegetationRoot);
        SceneManager.MoveGameObjectToScene(root, scene);
        Transform trees = new GameObject("Trees").transform;
        Transform shrubs = new GameObject("Shrubs").transform;
        trees.SetParent(root.transform, false);
        shrubs.SetParent(root.transform, false);
        terrain.detailObjectDistance = 115f;

        var random = new Random(Seed ^ 0x67B4);
        var treePositions = new List<Vector2>();
        Vector2 playerPosition = XZ(player.position);
        Vector2[] animalPositions = animals.Select(animal => XZ(animal.transform.position)).ToArray();
        TerrainData data = terrain.terrainData;
        var groves = FindGroves(data, weights, playerPosition);

        const int treeGrid = 156;
        for (int z = 0; z < treeGrid; z++)
        for (int x = 0; x < treeGrid; x++)
        {
            Vector2 uv = JitteredCell(x, z, treeGrid, random);
            Vector2 point = uv * Size.x - Vector2.one * MapHalfSize;
            float forest = GroveCover(groves, point, uv);
            if (forest <= 0f || (point - playerPosition).sqrMagnitude < PlayerClearingRadius * PlayerClearingRadius ||
                IsOpenLakeBank(point))
                continue;

            float height = GetTerrainHeight(data, uv);
            if (height < WaterLevelAt(point) + 2f || height > 83f || data.GetSteepness(uv.x, uv.y) > 27f)
                continue;

            float grass = GrassWeight(weights, uv);
            if (random.NextDouble() >= 0.92f * forest * grass ||
                animalPositions.Any(animal => (point - animal).sqrMagnitude < 9f * 9f) ||
                treePositions.Any(tree => (point - tree).sqrMagnitude < 5f * 5f))
                continue;

            GameObject treeObject = PlacePlant(treePrefabs[random.Next(treePrefabs.Length)], trees, point, height,
                Mathf.Lerp(0.95f, 1.65f, (float)random.NextDouble()), random);
            var trunk = treeObject.AddComponent<CapsuleCollider>();
            trunk.radius = 0.30f;
            trunk.height = 2.5f;
            trunk.center = Vector3.up * 1.25f;
            treePositions.Add(point);
        }

        var shrubRandom = new Random(Seed ^ 0x14A3);
        const int shrubGrid = 150;
        for (int z = 0; z < shrubGrid; z++)
        for (int x = 0; x < shrubGrid; x++)
        {
            Vector2 uv = JitteredCell(x, z, shrubGrid, shrubRandom);
            Vector2 point = uv * Size.x - Vector2.one * MapHalfSize;
            float height = GetTerrainHeight(data, uv);
            if (height < WaterLevelAt(point) + 1f || height > 100f || data.GetSteepness(uv.x, uv.y) > 31f ||
                (point - playerPosition).sqrMagnitude < 32f * 32f)
                continue;

            float forest = GroveCover(groves, point, uv);
            float groveEdge = 4f * forest * (1f - forest);
            float bank = NearWater(point);
            float bankPatch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.43f, 0.64f,
                SampleFractalNoise(uv, GroveNoiseOffset, 15f)));
            float shrubDensity = 0.50f * groveEdge + 0.10f * forest + 0.42f * bank * bankPatch;
            if (shrubRandom.NextDouble() >= GrassWeight(weights, uv) * shrubDensity ||
                treePositions.Any(tree => (point - tree).sqrMagnitude < 2.6f * 2.6f))
                continue;

            GameObject shrubPrefab = shrubRandom.NextDouble() < 0.18f ? floweringShrub : shrub;
            PlacePlant(shrubPrefab, shrubs, point, height, Mathf.Lerp(0.85f, 1.45f, (float)shrubRandom.NextDouble()), shrubRandom);
        }

        int props = BuildForestProps(root.transform, data, weights, groves, treePositions, playerPosition);
        Debug.Log($"Vegetazione PCG: {groves.Count} boschi, {trees.childCount} alberi, {shrubs.childCount} cespugli e {props} rocce, tronchi e ceppi.");
        return groves;
    }

    private static int BuildForestProps(Transform root, TerrainData data, float[,,] weights,
        List<(Vector2 center, float radius)> groves, List<Vector2> trees, Vector2 player)
    {
        GameObject[] deadwood = { LoadPlantAsset(ForestModels + "log.fbx"), LoadPlantAsset(ForestModels + "stump.fbx") };
        GameObject[] rocks = { LoadNaturePrefab("PP_Rock_Moss_Grown_09"), LoadNaturePrefab("PP_Rock_Pile_Forest_Moss_05"),
            LoadNaturePrefab("PP_Rock_Moss_Grown_11") };
        Transform props = new GameObject("Forest Props").transform;
        props.SetParent(root, false);
        var random = new Random(Seed ^ 0x4A94);
        const int grid = 95;

        for (int z = 0; z < grid; z++)
        for (int x = 0; x < grid; x++)
        {
            Vector2 uv = JitteredCell(x, z, grid, random);
            Vector2 point = uv * Size.x - Vector2.one * MapHalfSize;
            float height = GetTerrainHeight(data, uv);
            if (height < WaterLevelAt(point) + 2f || height > 95f || (point - player).sqrMagnitude < 24f * 24f)
                continue;

            float slope = data.GetSteepness(uv.x, uv.y);
            float forest = GroveCover(groves, point, uv);
            float bank = NearWater(point);
            float woodChance = slope < 16f ? 0.11f * forest * GrassWeight(weights, uv) : 0f;
            float rockChance = slope < 29f ? 0.095f * forest + 0.16f * bank : 0f;
            double roll = random.NextDouble();
            if (roll >= woodChance + rockChance || trees.Any(tree => (point - tree).sqrMagnitude < 3.2f * 3.2f))
                continue;

            GameObject[] models = roll < woodChance ? deadwood : rocks;
            GameObject prop = PlacePlant(models[random.Next(models.Length)], props, point, height,
                Mathf.Lerp(0.75f, 1.30f, (float)random.NextDouble()), random);
            Vector3 normal = data.GetInterpolatedNormal(uv.x, uv.y);
            prop.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal) * prop.transform.rotation;
        }

        return props.childCount;
    }

    private static List<(Vector2 center, float radius)> FindGroves(TerrainData data, float[,,] weights, Vector2 player)
    {
        var groves = new List<(Vector2 center, float radius)>();
        var random = new Random(Seed ^ 0x6759);
        for (int i = 0; i < 1600 && groves.Count < 12; i++)
        {
            // Give the edge of the starting meadow first choice, then sample the rest of the map.
            Vector2 point;
            if (i < 160 && groves.Count < 4)
            {
                float angle = 2f * Mathf.PI * (float)random.NextDouble();
                float distance = Mathf.Lerp(151f, 207f, (float)random.NextDouble());
                point = player + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            }
            else
            {
                point = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * Size.x
                    - Vector2.one * MapHalfSize;
            }

            float radius = Mathf.Lerp(83f, 112f, (float)random.NextDouble());
            if (Mathf.Abs(point.x) > MapHalfSize - radius || Mathf.Abs(point.y) > MapHalfSize - radius ||
                (point - player).magnitude < PlayerClearingRadius + radius ||
                groves.Any(grove => Vector2.Distance(grove.center, point) < grove.radius + radius + 14f))
                continue;

            Vector2 uv = (point + Vector2.one * MapHalfSize) / Size.x;
            float height = GetTerrainHeight(data, uv);
            if (height > WaterLevelAt(point) + 3f && height < 68f &&
                data.GetSteepness(uv.x, uv.y) < 19f && GrassWeight(weights, uv) > 0.65f)
                groves.Add((point, radius));
        }

        return groves;
    }

    private static float GroveCover(List<(Vector2 center, float radius)> groves, Vector2 point, Vector2 uv)
    {
        float distance = float.PositiveInfinity;
        foreach (var grove in groves)
            distance = Mathf.Min(distance, Vector2.Distance(grove.center, point) / grove.radius);

        if (distance > 1.15f)
            return 0f;

        float borderNoise = (SampleFractalNoise(uv, GroveNoiseOffset, 13f) - 0.5f) * 0.30f;
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.66f, 1f, distance + borderNoise));
    }

    private static void BuildTerrainDetails(TerrainData data, float[,,] weights, List<(Vector2 center, float radius)> groves)
    {
        var prototypes = new[]
        {
            Detail("PP_Grass_11", 0.8f, 1.35f, 1), Detail("PP_Grass_15", 0.8f, 1.45f, 2),
            Detail("PP_Daffodil_03", 0.7f, 1.1f, 3), Detail("PP_Hyacinth_04", 0.7f, 1.1f, 4),
            Detail("PP_Mushroom_Fantasy_Orange_09", 0.45f, 0.75f, 5),
            Detail("PP_Mushroom_Fantasy_Purple_05", 0.45f, 0.75f, 6),
            Detail(LoadPlantAsset(FernModel), 0.55f, 0.95f, 7)
        };
        foreach (DetailPrototype prototype in prototypes)
            if (!prototype.Validate(out string error))
                throw new InvalidOperationException($"Invalid terrain detail {prototype.prototype.name}: {error}");

        data.SetDetailResolution(DetailResolution, 16);
        data.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
        data.detailPrototypes = prototypes;
        var density = new int[prototypes.Length][,];
        for (int i = 0; i < density.Length; i++)
            density[i] = new int[DetailResolution, DetailResolution];

        float halfCell = Size.x / (2f * DetailResolution);
        var random = new Random(Seed ^ 0x3B17);
        int clumps = 0, flowers = 0, mushrooms = 0, ferns = 0;
        for (int z = 0; z < DetailResolution; z++)
        for (int x = 0; x < DetailResolution; x++)
        {
            var uv = new Vector2(x + 0.5f, z + 0.5f) / DetailResolution;
            Vector2 point = uv * Size.x - Vector2.one * MapHalfSize;
            float waterLevel = WaterLevelAt(point);
            float height = GetTerrainHeight(data, uv);
            float slope = data.GetSteepness(uv.x, uv.y);
            if (height < waterLevel + 0.8f || height > 115f || slope > 32f)
                continue;

            float grass = GrassWeight(weights, uv);
            float patch = SampleFractalNoise(uv, new Vector2(13.7f, 57.5f), 13f);
            float cover = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.44f, 0.63f, patch));
            float forest = GroveCover(groves, point, uv);
            float groveEdge = 4f * forest * (1f - forest);
            float moisture = NearWater(point);
            float chance = grass * grass * (0.02f + 0.72f * cover + 0.36f * groveEdge + 0.20f * moisture);
            if (height > waterLevel + 0.8f + halfCell * Mathf.Tan(slope * Mathf.Deg2Rad) && random.NextDouble() < chance)
            {
                density[random.NextDouble() < 0.35f + 0.45f * moisture ? 1 : 0][z, x] =
                    1 + Mathf.RoundToInt(3f * Mathf.Max(cover, groveEdge));
                clumps++;
            }

            if (height < 62f && slope < 21f && random.NextDouble() < 0.065f * cover * cover * grass * (1f - forest))
            {
                density[random.Next(2, 4)][z, x] = 1;
                flowers++;
            }

            if (height < 62f && slope < 23f && random.NextDouble() < 0.037f * grass *
                (moisture + forest))
            {
                density[random.Next(4, 6)][z, x] = 1;
                mushrooms++;
            }

            float fernPatch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.41f, 0.66f,
                SampleFractalNoise(uv, new Vector2(30.2f, 84.9f), 25f)));
            if (height > waterLevel + 1.6f && height < 68f && slope < 25f &&
                random.NextDouble() < 0.36f * fernPatch * grass * Mathf.Max(forest, 0.6f * moisture))
            {
                density[6][z, x] = 1;
                ferns++;
            }
        }

        for (int i = 0; i < prototypes.Length; i++)
            data.SetDetailLayer(0, 0, i, density[i]);

        Debug.Log($"Dettagli PCG: erba in {clumps} celle, {flowers} gruppi di fiori, {mushrooms} funghi e {ferns} felci.");
    }

    private static DetailPrototype Detail(string name, float minScale, float maxScale, int seed) =>
        Detail(LoadNaturePrefab(name), minScale, maxScale, seed);

    private static DetailPrototype Detail(GameObject prefab, float minScale, float maxScale, int seed) => new DetailPrototype
    {
        prototype = prefab, usePrototypeMesh = true, renderMode = DetailRenderMode.VertexLit,
        useInstancing = true, noiseSeed = Seed + seed, minWidth = minScale, maxWidth = maxScale,
        minHeight = minScale, maxHeight = maxScale, positionJitter = 0.8f
    };

    private static GameObject LoadNaturePrefab(string name) => LoadPlantAsset(NaturePrefabs + name + ".prefab");

    private static GameObject LoadPlantAsset(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path)
        ?? throw new InvalidOperationException($"Missing vegetation asset {path}.");

    private static GameObject PlacePlant(GameObject prefab, Transform parent, Vector2 point, float height, float scale, Random random)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(new Vector3(point.x, height - 0.06f, point.y),
            Quaternion.Euler(0f, 360f * (float)random.NextDouble(), 0f));
        instance.transform.localScale *= scale;
        foreach (Collider collider in instance.GetComponentsInChildren<Collider>())
            collider.enabled = false;
        return instance;
    }

    private static Vector2 JitteredCell(int x, int z, int grid, Random random) =>
        new Vector2(x + Mathf.Lerp(0.12f, 0.88f, (float)random.NextDouble()),
            z + Mathf.Lerp(0.12f, 0.88f, (float)random.NextDouble())) / grid;

    private static float GetTerrainHeight(TerrainData terrain, Vector2 uv) => terrain.GetInterpolatedHeight(uv.x, uv.y) + Origin.y;

    private static Vector2 XZ(Vector3 point) => new Vector2(point.x, point.z);

    private static float GrassWeight(float[,,] weights, Vector2 uv)
    {
        int x = Mathf.Min((int)(uv.x * weights.GetLength(1)), weights.GetLength(1) - 1);
        int z = Mathf.Min((int)(uv.y * weights.GetLength(0)), weights.GetLength(0) - 1);
        return Mathf.Clamp01(weights[z, x, 0] + weights[z, x, 1] + weights[z, x, 4]);
    }
}
