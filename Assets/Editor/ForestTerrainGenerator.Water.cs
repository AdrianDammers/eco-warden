using System;
using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

public static partial class ForestTerrainGenerator
{
    private const float WaterLevel = 8f;
    private const float WaterXMin = -174f;
    private const float WaterXMax = -9f;
    private const float WaterZMin = -121f;
    private const float WaterZMax = -14f;
    private const float StreamEndX = -166f;
    private static readonly Vector2 LakeCenter = new Vector2(-73f, -65f);
    private static readonly Vector2 LakeRadii = new Vector2(51f, 36f);

    private static float CarveWaterways(Vector2 point, float land, Vector2 offset)
    {
        Vector2 delta = point - LakeCenter;
        float lakeDistance = new Vector2(delta.x / LakeRadii.x, delta.y / LakeRadii.y).magnitude;
        float bankVariation = Mathf.PerlinNoise(offset.x + point.x * 0.021f, offset.y + point.y * 0.021f) - 0.5f;
        float lakeBank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.54f, 1.38f, lakeDistance + 0.14f * bankVariation));
        float elevation = Mathf.Lerp(WaterLevel - 5.5f, land, lakeBank);
        if (point.x < StreamEndX || point.x >= LakeCenter.x)
            return elevation;

        float alongStream = Mathf.InverseLerp(LakeCenter.x, StreamEndX, point.x);
        float riverCenter = LakeCenter.y - 27f * alongStream + 11f * Mathf.Sin(alongStream * Mathf.PI);
        float halfWidth = Mathf.Lerp(7f, 4f, alongStream);
        float bankDistance = Mathf.Abs(point.y - riverCenter);
        float riverBank = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f * halfWidth, 3f * halfWidth, bankDistance));
        float channel = Mathf.Lerp(WaterLevel - 2.5f, land, riverBank);
        float endFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, alongStream));
        float elevationFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WaterLevel + 17f, WaterLevel + 30f, land));
        return Mathf.Min(elevation, Mathf.Lerp(land, channel, (1f - endFade) * (1f - elevationFade)));
    }

    private static void BakeNavigation(NavMeshSurface surface, TerrainData terrain)
    {
        // Rasterize the shallow-water limit for this bake without adding runtime volumes to the scene.
        const int cellSize = 3;
        int blockedArea = NavMesh.GetAreaFromName("Not Walkable");
        var exclusions = new GameObject("Water navigation exclusions");
        try
        {
            for (float x = WaterXMin + cellSize * 0.5f; x < WaterXMax; x += cellSize)
            {
                float runStart = WaterZMin;
                for (float z = WaterZMin; z <= WaterZMax + cellSize; z += cellSize)
                {
                    float depth = WaterLevel - GetSurfaceHeight(terrain, Origin, new Vector3(x, 0f, z + cellSize * 0.5f));
                    if (z < WaterZMax && depth > InlandWater.MaxWadeDepth)
                        continue;

                    if (z > runStart)
                    {
                        var slice = new GameObject("Water exclusion");
                        slice.transform.SetParent(exclusions.transform);
                        slice.transform.position = new Vector3(x, WaterLevel - 3f, (runStart + z) * 0.5f);
                        var volume = slice.AddComponent<NavMeshModifierVolume>();
                        volume.size = new Vector3(cellSize, 9f, z - runStart);
                        volume.center = Vector3.zero;
                        volume.area = blockedArea;
                    }
                    runStart = z + cellSize;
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
        const string objectName = "Lake and River";
        GameObject water = scene.GetRootGameObjects().SingleOrDefault(root => root.name == objectName);
        if (water == null)
        {
            water = new GameObject(objectName);
            water.AddComponent<MeshFilter>();
            water.AddComponent<MeshRenderer>();
            water.AddComponent<InlandWater>();
        }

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
        EditorUtility.SetDirty(body);
        return body;
    }

    private static Mesh BuildWaterMesh(TerrainData terrain)
    {
        const int step = 2;
        int columns = Mathf.CeilToInt((WaterXMax - WaterXMin) / step) + 1;
        int rows = Mathf.CeilToInt((WaterZMax - WaterZMin) / step) + 1;
        var vertices = new Vector3[columns * rows];
        var colors = new Color[vertices.Length];
        for (int z = 0; z < rows; z++)
        for (int x = 0; x < columns; x++)
        {
            int index = z * columns + x;
            vertices[index] = new Vector3(WaterXMin + x * step, 0f, WaterZMin + z * step);
            float depth = WaterLevel - GetSurfaceHeight(terrain, Origin, vertices[index]);
            colors[index] = new Color(Mathf.Clamp01(depth / 5.5f), 0f, 0f, 1f);
        }

        // Dry cells can be skipped. Terrain depth still clips the water exactly along the banks.
        var triangles = new List<int>();
        for (int z = 0; z < rows - 1; z++)
        for (int x = 0; x < columns - 1; x++)
        {
            int first = z * columns + x;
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
        if (triangles.Count == 0)
            throw new InvalidOperationException("No water surface was generated.");

        var mesh = new Mesh { name = "InlandWater", vertices = vertices, colors = colors };
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        return mesh;
    }
}
