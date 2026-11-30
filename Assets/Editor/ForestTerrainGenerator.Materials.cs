using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static partial class ForestTerrainGenerator
{
    private const string SurfaceFolder = OutputFolder + "Surface";
    private const int SurfaceTextureSize = 256;
    private const int PreviousSurfaceLayerCount = 5;
    private const int SurfaceLayerCount = 6;
    private static readonly Vector2 Sunward = new Vector2(0.5f, -0.8660254f);

    [MenuItem("Eco-Warden/Aggiorna materiali del terreno")]
    internal static void RefreshTerrainMaterials()
    {
        var terrain = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainAssetPath);
        if (terrain == null)
            throw new System.InvalidOperationException("Salva prima un terreno dal pannello Parametri PCG.");

        terrain.terrainLayers = CreateSurfaceLayers();
        SaveAlphamaps(terrain, BuildAlphamaps(terrain));
        SceneView.RepaintAll();
        Debug.Log("Materiali del terreno aggiornati.");
    }

    [MenuItem("Eco-Warden/Aggiorna materiali del terreno", true)]
    private static bool CanRefreshTerrainMaterials() => !EditorApplication.isPlayingOrWillChangePlaymode;

    private static void SaveAlphamaps(TerrainData terrain, float[,,] alphamaps)
    {
        terrain.SetAlphamaps(0, 0, alphamaps);
        EditorUtility.SetDirty(terrain);
        foreach (Texture2D alphamap in terrain.alphamapTextures)
            EditorUtility.SetDirty(alphamap);
        AssetDatabase.SaveAssetIfDirty(terrain);
    }

    private static float[,,] BuildAlphamaps(TerrainData terrain)
    {
        bool hasPaleRock = terrain.terrainLayers.Length == SurfaceLayerCount;
        var materials = new float[TextureResolution, TextureResolution,
            hasPaleRock ? SurfaceLayerCount : PreviousSurfaceLayerCount];
        var random = new System.Random(Seed ^ 0x51F15E);
        var offset = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * 256f;
        Vector2 regionalOffset = offset + new Vector2(42.8f, 67.4f);
        for (int z = 0; z < TextureResolution; z++)
        for (int x = 0; x < TextureResolution; x++)
        {
            var uv = new Vector2(x + 0.5f, z + 0.5f) / TextureResolution;
            float height = terrain.GetInterpolatedHeight(uv.x, uv.y) + Origin.y;
            float slope = terrain.GetSteepness(uv.x, uv.y);
            Vector3 normal = terrain.GetInterpolatedNormal(uv.x, uv.y);
            float exposure = Vector2.Dot(new Vector2(normal.x, normal.z), Sunward);
            float broad = 2f * SampleFractalNoise(uv, offset, 6.5f) - 1f;
            float medium = 2f * SampleFractalNoise(uv, offset + new Vector2(24.1f, 13.8f), 17f) - 1f;
            float fine = 2f * SampleFractalNoise(uv, offset + new Vector2(6.3f, 51.7f), 41f) - 1f;
            float effectiveHeight = height + 18f * broad + 7f * medium;
            float effectiveSlope = slope + 7f * medium + 4f * fine;
            var worldPoint = new Vector2(Origin.x + uv.x * Size.x, Origin.z + uv.y * Size.z);
            float mountain = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(130f, 315f, worldPoint.magnitude));

            float upland = Sigmoid((effectiveHeight - 34f) / 17f + 0.65f * (effectiveSlope - 14f) / 12f +
                0.8f * mountain + 5.5f * exposure);
            float rockPotential = 0.34f + 0.63f * Sigmoid((effectiveHeight - 54f) / 15f + 0.45f * mountain);
            float stone = rockPotential * Sigmoid((effectiveSlope - 35f) / 4.5f + 0.35f * mountain + 0.88f * exposure);
            float lowestNearby = LowestShoreSample(terrain, uv, height);
            float waterProximity = Sigmoid((WaterLevel - lowestNearby) / 0.55f);
            float bankWidth = 2.45f + 1.65f * medium + 0.95f * fine;
            float shore = 0.93f * waterProximity * Sigmoid((WaterLevel + bankWidth - height) / 0.8f);
            float grass = (1f - shore) * (1f - stone);
            float lakeProximity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(35f, 100f, Vector2.Distance(worldPoint, LakeCenter)));
            float wetMeadow = lakeProximity * Mathf.Clamp01(0.74f + 0.14f * medium);
            float dryGrass = grass * (1f - wetMeadow);

            materials[z, x, 0] = dryGrass * (1f - upland);
            materials[z, x, 1] = dryGrass * upland;
            float rockWeight = (1f - shore) * stone;
            materials[z, x, 2] = rockWeight;
            materials[z, x, 3] = shore;
            materials[z, x, 4] = grass * wetMeadow;
            if (hasPaleRock)
            {
                float regional = 2f * SampleFractalNoise(uv, regionalOffset, 3.3f) - 1f;
                float paleRock = Sigmoid(8f * regional + 1.3f * medium + 0.9f * exposure);
                materials[z, x, 2] = rockWeight * (1f - paleRock);
                materials[z, x, 5] = rockWeight * paleRock;
            }
        }
        return materials;
    }

    private static float LowestShoreSample(TerrainData terrain, Vector2 uv, float height)
    {
        const float radius = 5f;
        float du = radius / Size.x;
        float dv = radius / Size.z;
        float west = terrain.GetInterpolatedHeight(Mathf.Clamp01(uv.x - du), uv.y) + Origin.y;
        float east = terrain.GetInterpolatedHeight(Mathf.Clamp01(uv.x + du), uv.y) + Origin.y;
        float south = terrain.GetInterpolatedHeight(uv.x, Mathf.Clamp01(uv.y - dv)) + Origin.y;
        float north = terrain.GetInterpolatedHeight(uv.x, Mathf.Clamp01(uv.y + dv)) + Origin.y;
        return Mathf.Min(height, Mathf.Min(Mathf.Min(west, east), Mathf.Min(south, north)));
    }

    private static float Sigmoid(float value) => 1f / (1f + Mathf.Exp(-value));

    private static TerrainLayer[] CreateSurfaceLayers()
    {
        if (!AssetDatabase.IsValidFolder(SurfaceFolder))
            AssetDatabase.CreateFolder(OutputFolder.TrimEnd('/'), "Surface");

        return new[]
        {
            CreateSurfaceLayer("Meadow", new Color32(44, 75, 38, 255), new Color32(107, 146, 62, 255), 10f, 1.6f, 0),
            CreateSurfaceLayer("Upland", new Color32(81, 105, 45, 255), new Color32(153, 178, 88, 255), 12f, 1.9f, 1),
            CreateSurfaceLayer("WeatheredRock", new Color32(44, 54, 65, 255), new Color32(113, 126, 135, 255), 16f, 3.7f, 2),
            CreateSurfaceLayer("SandyBank", new Color32(102, 85, 57, 255), new Color32(175, 151, 105, 255), 8f, 1.15f, 3),
            CreateSurfaceLayer("WetMeadow", new Color32(30, 63, 43, 255), new Color32(96, 140, 83, 255), 9f, 1.5f, 4),
            CreateSurfaceLayer("PaleRock", new Color32(117, 121, 107, 255), new Color32(201, 199, 177, 255), 22f, 2.0f, 5)
        };
    }

    private static TerrainLayer CreateSurfaceLayer(string name, Color dark, Color light, float tileSize, float normalStrength, int variant)
    {
        int size = SurfaceTextureSize;
        var albedo = new Color[size * size];
        var heights = new float[size * size];
        var normals = new Color[heights.Length];
        var random = new System.Random(Seed + 719 * variant);
        var offset = new Vector2((float)random.NextDouble(), (float)random.NextDouble()) * 256f;

        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            int index = z * size + x;
            var uv = new Vector2(x, z) / size;
            float patch = PeriodicNoise(uv, offset, 4.0f);
            float detail = PeriodicNoise(uv, offset + new Vector2(17.3f, 11.2f), 15f);
            float grain = PeriodicNoise(uv, offset + new Vector2(6.8f, 31.4f), 61f);
            float mix = 0.48f * patch + 0.34f * detail + 0.18f * grain;
            float bump = 0.25f * patch + 0.46f * detail + 0.29f * grain;
            if (variant == 2)
            {
                float fracture = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.03f, 0.22f, Mathf.Abs(detail - 0.5f)));
                mix = 0.77f * mix + 0.23f * fracture;
                bump = 0.74f * bump + 0.26f * fracture;
            }
            albedo[index] = Color.Lerp(dark, light, Mathf.SmoothStep(0f, 1f, mix));
            heights[index] = bump;
        }

        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            float dx = heights[z * size + (x + 1) % size] - heights[z * size + (x + size - 1) % size];
            float dz = heights[((z + 1) % size) * size + x] - heights[((z + size - 1) % size) * size + x];
            Vector3 n = new Vector3(-dx * normalStrength, -dz * normalStrength, 1f).normalized;
            normals[z * size + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
        }

        var layer = new TerrainLayer
        {
            name = name,
            diffuseTexture = ImportSurfaceTexture(name + "-Albedo", albedo, false),
            normalMapTexture = ImportSurfaceTexture(name + "-Normal", normals, true),
            diffuseRemapMax = Vector4.one,
            normalScale = 1f,
            tileSize = new Vector2(tileSize, tileSize)
        };
        return SaveAsset(layer, $"{SurfaceFolder}/{name}.terrainlayer");
    }

    private static float PeriodicNoise(Vector2 uv, Vector2 offset, float scale)
    {
        Vector2 p = uv * scale + offset;
        float blendX = Mathf.SmoothStep(0f, 1f, uv.x);
        float blendZ = Mathf.SmoothStep(0f, 1f, uv.y);
        float first = Mathf.Lerp(Mathf.PerlinNoise(p.x, p.y), Mathf.PerlinNoise(p.x - scale, p.y), blendX);
        float second = Mathf.Lerp(Mathf.PerlinNoise(p.x, p.y - scale), Mathf.PerlinNoise(p.x - scale, p.y - scale), blendX);
        return Mathf.Lerp(first, second, blendZ);
    }

    private static Texture2D ImportSurfaceTexture(string name, Color[] pixels, bool normal)
    {
        string path = $"{SurfaceFolder}/{name}.png";
        var image = new Texture2D(SurfaceTextureSize, SurfaceTextureSize, TextureFormat.RGBA32, false, normal);
        image.SetPixels(pixels);
        image.Apply();
        byte[] bytes = image.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(image);

        if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes))
        {
            File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        TextureImporterType type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (importer.textureType != type || importer.sRGBTexture == normal || importer.filterMode != FilterMode.Trilinear ||
            importer.wrapMode != TextureWrapMode.Repeat || importer.anisoLevel != 4 || !importer.mipmapEnabled)
        {
            importer.textureType = type;
            importer.sRGBTexture = !normal;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
