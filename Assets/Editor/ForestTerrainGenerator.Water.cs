using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using TerrainParameters = ForestTerrainSettings.Parameters;

public static partial class ForestTerrainGenerator
{
    private const float WaterLevel = 8f;
    private const float DepthColorScale = 5.5f;
    // The lakes of the terrain being generated. PlaceLakes fills this before the heightmap is carved,
    // and every later step (water surface, banks, vegetation, navigation) reads it.
    private static (InlandWater.Basin basin, float floor)[] Lakes = Array.Empty<(InlandWater.Basin, float)>();

    // Lake placement
    private const float LakeEdgeClearance = 55f;   // water stays outside the camp clearing (same radius as the vegetation)
    private const float LakeRingReach = 0.25f;     // lakes may sit this far into the rise zone (0 = valley only)
    private const float LakeGridStep = 6f;         // spacing of the candidate centres
    private const float LakeSpacing = 30f;         // dry land between two lakes
    private const float LakeMaxRimSpread = 16f;    // rims more uneven than this are on a slope: rejected
    private const float LakeBankMargin = 2f;       // water stays this far below the lowest point of its rim

    // Finds where the lakes go, from the shape of the terrain before carving.
    // 1. Candidates: a grid of centres in the ring between the camp clearing and the start of the rise.
    // 2. Each candidate is scored by how much lower its centre is than its rim (a natural hollow),
    //    minus how uneven the rim is (a slope). Rims that are too uneven are rejected.
    // 3. The best candidates are taken in order, keeping the lakes apart.
    // 4. The water level is set just below the lowest point of the rim, so the water never spills out.
    private static (InlandWater.Basin basin, float floor)[] PlaceLakes(TerrainParameters parameters, Vector2 offset)
    {
        var random = new System.Random(Seed ^ 0x1A4E);
        float outerLimit = parameters.valleyRadius + LakeRingReach * (parameters.transitionEnd - parameters.valleyRadius);
        var lakes = new List<(InlandWater.Basin basin, float floor)>();

        for (int i = 0; i < parameters.lakeCount; i++)
        {
            float minRadius = Mathf.Min(parameters.lakeMinRadius, parameters.lakeMaxRadius);
            float maxRadius = Mathf.Max(parameters.lakeMinRadius, parameters.lakeMaxRadius);
            var radii = new Vector2(Mathf.Lerp(minRadius, maxRadius, (float)random.NextDouble()),
                                    Mathf.Lerp(minRadius, maxRadius, (float)random.NextDouble()));
            float depth = Mathf.Lerp(4.5f, 7.5f, (float)random.NextDouble());
            int jitterSeed = random.Next();

            float bestScore = float.NegativeInfinity;
            Vector2 bestCentre = default;
            float bestLevel = 0f;
            var jitter = new System.Random(jitterSeed);
            for (float x = -outerLimit; x <= outerLimit; x += LakeGridStep)
            for (float z = -outerLimit; z <= outerLimit; z += LakeGridStep)
            {
                var centre = new Vector2(x, z);
                float noise = (float)jitter.NextDouble(); // drawn for every cell so the order stays the same
                float distance = centre.magnitude;
                float reach = InlandWater.Footprint * Mathf.Max(radii.x, radii.y);
                if (distance > outerLimit || distance - reach < LakeEdgeClearance || Overlaps(lakes, centre, radii))
                    continue;

                if (!RateLakeSite(centre, radii, offset, parameters, out float score, out float rimLow))
                    continue;

                score += 1.5f * noise; // the seed decides between sites that are almost as good
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCentre = centre;
                    bestLevel = Mathf.Max(WaterLevel, rimLow - LakeBankMargin);
                }
            }

            if (float.IsNegativeInfinity(bestScore))
            {
                Debug.LogWarning($"Only {lakes.Count} of {parameters.lakeCount} lakes fit in the valley.");
                break;
            }
            lakes.Add((new InlandWater.Basin(bestCentre, radii, bestLevel), bestLevel - depth));
        }
        return lakes.ToArray();
    }

    private static bool Overlaps(List<(InlandWater.Basin basin, float floor)> lakes, Vector2 centre, Vector2 radii)
    {
        foreach (var (basin, _) in lakes)
        {
            float needed = InlandWater.Footprint * (Mathf.Max(basin.radii.x, basin.radii.y) + Mathf.Max(radii.x, radii.y)) + LakeSpacing;
            if (Vector2.Distance(basin.center, centre) < needed)
                return true;
        }
        return false;
    }

    private static bool RateLakeSite(Vector2 centre, Vector2 radii, Vector2 offset, TerrainParameters parameters,
        out float score, out float rimLow)
    {
        // Ground in the middle of the lake: the centre and four points around it
        float middle = 0f;
        for (int i = 0; i < 5; i++)
        {
            Vector2 step = i == 0 ? Vector2.zero : 0.35f * new Vector2(i == 1 ? radii.x : i == 2 ? -radii.x : 0f,
                                                                       i == 3 ? radii.y : i == 4 ? -radii.y : 0f);
            middle += LandElevation(centre + step, offset, parameters);
        }
        middle /= 5f;

        // Ground along the rim, where the bank of the carved lake meets the land
        rimLow = float.PositiveInfinity;
        float rimHigh = float.NegativeInfinity;
        float rimSum = 0f;
        const int directions = 24;
        for (int i = 0; i < directions; i++)
        {
            float angle = i * Mathf.PI * 2f / directions;
            var direction = new Vector2(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y);
            foreach (float ring in new[] { 1.1f, 1.3f, 1.5f })
            {
                float height = LandElevation(centre + ring * direction, offset, parameters);
                rimLow = Mathf.Min(rimLow, height);
                rimHigh = Mathf.Max(rimHigh, height);
                rimSum += height;
            }
        }

        float spread = rimHigh - rimLow;
        float hollow = rimSum / (directions * 3) - middle;
        score = hollow - 0.35f * spread;
        return spread <= LakeMaxRimSpread;
    }

    private static float CarveLakes(Vector2 point, float land, Vector2 offset)
    {
        float elevation = land;
        float bankVariation = Mathf.PerlinNoise(offset.x + point.x * 0.021f, offset.y + point.y * 0.021f) - 0.5f;
        foreach (var (basin, floor) in Lakes)
        {
            float distance = basin.NormalizedDistance(point) + 0.14f * bankVariation;
            float bankHeight = land;
            if (basin.level > WaterLevel && distance < 1.62f)
            {
                float shoulder = basin.level + 2f + 4f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 1.62f, distance));
                float blend = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.16f, 1.62f, distance));
                bankHeight = Mathf.Lerp(land, Mathf.Min(land, shoulder), blend);
            }

            if (distance < 1.38f)
            {
                float bank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.54f, 1.38f, distance));
                bankHeight = Mathf.Lerp(floor, bankHeight, bank);
            }
            elevation = Mathf.Min(elevation, bankHeight);
        }
        return elevation;
    }

    private static float WaterLevelAt(Vector2 point)
    {
        float level = WaterLevel;
        foreach (var (basin, _) in Lakes)
            if (basin.Contains(point))
                level = Mathf.Max(level, basin.level);
        return level;
    }

    private static bool IsOpenLakeBank(Vector2 point)
    {
        foreach (var (basin, _) in Lakes)
            if (basin.level > WaterLevel && basin.NormalizedDistance(point) < 1.22f)
                return true;
        return false;
    }

    private static float NearWater(Vector2 point, float falloff = 32f)
    {
        float shoreDistance = float.PositiveInfinity;
        foreach (var (basin, _) in Lakes)
        {
            Vector2 delta = point - basin.center;
            float distance = basin.NormalizedDistance(point);
            if (distance <= 0.9f)
                return 1f;
            shoreDistance = Mathf.Min(shoreDistance, delta.magnitude * (1f - 0.9f / distance));
        }
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, falloff, shoreDistance));
    }

    private static void BakeNavigation(NavMeshSurface surface, TerrainData terrain)
    {
        // Rasterize the shallow-water limit for this bake without adding runtime volumes to the scene.
        const int cellSize = 3;
        int blockedArea = NavMesh.GetAreaFromName("Not Walkable");
        var exclusions = new GameObject("Water navigation exclusions");
        try
        {
            foreach (var (basin, floor) in Lakes)
            {
                Vector2 extent = InlandWater.Footprint * basin.radii;
                Vector2 min = basin.center - extent;
                Vector2 max = basin.center + extent;
                float bottom = floor - 2f;
                float top = basin.level + 2f;
                int rows = Mathf.CeilToInt((max.y - min.y) / cellSize);
                for (float x = min.x + cellSize * 0.5f; x < max.x; x += cellSize)
                {
                    int runStart = 0;
                    for (int row = 0; row <= rows; row++)
                    {
                        float z = min.y + row * cellSize;
                        var sample = new Vector2(x, z + cellSize * 0.5f);
                        if (row < rows && LakeDepth(terrain, basin, sample) > InlandWater.MaxWadeDepth)
                            continue;

                        if (row > runStart)
                        {
                            float length = (row - runStart) * cellSize;
                            var slice = new GameObject("Water exclusion");
                            slice.transform.SetParent(exclusions.transform);
                            slice.transform.position = new Vector3(x, (top + bottom) * 0.5f, z - length * 0.5f);
                            var volume = slice.AddComponent<NavMeshModifierVolume>();
                            volume.size = new Vector3(cellSize, top - bottom, length);
                            volume.area = blockedArea;
                        }
                        runStart = row + 1;
                    }
                }
            }
            surface.BuildNavMesh();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(exclusions);
        }
    }

    private static InlandWater SaveWaterSurface(Scene scene, Terrain terrain, Mesh mesh)
    {
        const string objectName = "Lakes";
        GameObject water = scene.GetRootGameObjects().SingleOrDefault(root => root.name == objectName)
            ?? scene.GetRootGameObjects().SingleOrDefault(root => root.name == "Lake and River");
        if (water == null)
        {
            water = new GameObject(objectName);
            water.AddComponent<MeshFilter>();
            water.AddComponent<MeshRenderer>();
            water.AddComponent<InlandWater>();
        }

        water.name = objectName;
        water.transform.position = Vector3.up * WaterLevel;
        water.GetComponent<MeshFilter>().sharedMesh = SaveAsset(mesh, OutputFolder + "InlandWater.asset");
        const string materialPath = OutputFolder + "InlandWater.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            const string shaderPath = "Assets/Shaders/InlandWater.shader";
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath)
                ?? throw new InvalidOperationException($"Missing water shader: {shaderPath}");
            material = new Material(shader) { name = "Inland Water" };
            AssetDatabase.CreateAsset(material, materialPath);
        }
        MeshRenderer renderer = water.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        InlandWater body = water.GetComponent<InlandWater>();
        body.terrain = terrain;
        body.basins = Lakes.Select(lake => lake.basin).ToArray();
        EditorUtility.SetDirty(body);
        return body;
    }

    private static Mesh BuildWaterMesh(TerrainData terrain)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var triangles = new List<int>();
        foreach (var (basin, _) in Lakes)
            AppendLakeMesh(terrain, basin, vertices, colors, triangles);
        if (triangles.Count == 0 && Lakes.Length > 0)
            throw new InvalidOperationException("No water surface was generated.");

        var mesh = new Mesh { name = "InlandWater" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        return mesh;
    }

    private static float LakeDepth(TerrainData terrain, InlandWater.Basin basin, Vector2 point) =>
        basin.Contains(point) ? basin.level - GetSurfaceHeight(terrain, Origin, new Vector3(point.x, 0f, point.y)) : 0f;

    private static void AppendLakeMesh(TerrainData terrain, InlandWater.Basin basin,
        List<Vector3> vertices, List<Color> colors, List<int> triangles)
    {
        const int step = 2;
        Vector2 extent = InlandWater.Footprint * basin.radii;
        Vector2 min = basin.center - extent;
        Vector2 max = basin.center + extent;
        int columns = Mathf.CeilToInt((max.x - min.x) / step) + 1;
        int rows = Mathf.CeilToInt((max.y - min.y) / step) + 1;
        int start = vertices.Count;
        for (int z = 0; z < rows; z++)
        for (int x = 0; x < columns; x++)
        {
            var point = new Vector2(min.x + x * step, min.y + z * step);
            float depth = LakeDepth(terrain, basin, point);
            vertices.Add(new Vector3(point.x, basin.level - WaterLevel, point.y));
            colors.Add(new Color(Mathf.Clamp01(depth / DepthColorScale), 0f, 0f, 1f));
        }

        // Dry cells can be skipped. Terrain depth still clips the water exactly along the banks.
        for (int z = 0; z < rows - 1; z++)
        for (int x = 0; x < columns - 1; x++)
        {
            int first = start + z * columns + x;
            int nextRow = first + columns;
            if (colors[first].r == 0f && colors[first + 1].r == 0f && colors[nextRow].r == 0f && colors[nextRow + 1].r == 0f)
                continue;

            triangles.Add(first);
            triangles.Add(nextRow);
            triangles.Add(first + 1);
            triangles.Add(first + 1);
            triangles.Add(nextRow);
            triangles.Add(nextRow + 1);
        }
    }
}
