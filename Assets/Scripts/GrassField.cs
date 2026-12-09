using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

// The grass of the terrain as something animals can eat.
// The grass is stored by the terrain in cells of 1.5 m, each with 0-4 tufts. Animals eat tufts
// around their mouth, and every tuft grows back after regrowSeconds. The game works on a copy of
// the terrain data, so the terrain asset in the project never changes.
public class GrassField : MonoBehaviour
{
    [Tooltip("Seconds for one eaten tuft to grow back (a cell with 4 tufts needs 4 times as long)")]
    public float regrowSeconds = 30f;
    [Tooltip("A spot is worth walking to only with at least this many tufts in the 3x3 cells around it")]
    public int minTuftsForSpot = 4;

    private static GrassField instance;
    public static GrassField Instance
    {
        get
        {
            if (instance == null) instance = FindAnyObjectByType<GrassField>();
            if (instance == null) instance = new GameObject("GrassField").AddComponent<GrassField>();
            return instance;
        }
    }

    public int OriginalTufts { get; private set; }
    public int CurrentTufts { get; private set; }

    private Terrain terrain;
    private TerrainData data;
    private int resolution;
    private int[] grassLayers = new int[0];
    private int[][,] original;
    private int[][,] current;
    private readonly Dictionary<int, float> eatenCells = new Dictionary<int, float>(); // cell -> last time it changed
    private float nextRegrowCheck;

    void Awake()
    {
        instance = this;
        terrain = Terrain.activeTerrain;
        if (terrain == null) { enabled = false; return; }

        // Work on a copy: changing the terrain data in the editor would change the asset on disk
        data = Instantiate(terrain.terrainData);
        terrain.terrainData = data;
        TerrainCollider terrainCollider = terrain.GetComponent<TerrainCollider>();
        if (terrainCollider != null) terrainCollider.terrainData = data;

        // Only the grass layers can be eaten, not flowers, mushrooms or ferns
        DetailPrototype[] prototypes = data.detailPrototypes;
        grassLayers = Enumerable.Range(0, prototypes.Length)
            .Where(i => prototypes[i].prototype != null && prototypes[i].prototype.name.ToLower().Contains("grass"))
            .ToArray();

        resolution = data.detailResolution;
        original = new int[grassLayers.Length][,];
        current = new int[grassLayers.Length][,];
        for (int i = 0; i < grassLayers.Length; i++)
        {
            original[i] = data.GetDetailLayer(0, 0, resolution, resolution, grassLayers[i]);
            current[i] = (int[,])original[i].Clone();
            foreach (int tufts in original[i]) OriginalTufts += tufts;
        }
        CurrentTufts = OriginalTufts;
        Debug.Log($"GrassField: {grassLayers.Length} grass layers, {OriginalTufts} tufts");
    }

    // Looks for a grassy spot within radius. Without a preference it takes the spot with the most grass;
    // with one (e.g. the species' habitat rating) any spot with enough grass will do, and the preferred one wins.
    public bool FindGrass(Vector3 from, float radius, out Vector3 spot, System.Func<Vector3, float> preference = null)
    {
        spot = from;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < 30; i++)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            Vector3 point = from + new Vector3(offset.x, 0f, offset.y);
            if (!ToCell(point, out int x, out int z)) continue;
            int tufts = TuftsAround(x, z);
            if (tufts < minTuftsForSpot) continue;
            float score = preference == null ? tufts : Mathf.Min(tufts, 12) / 12f + preference(point);
            if (score <= bestScore) continue;
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) continue;
            bestScore = score;
            spot = hit.position;
        }
        return bestScore > float.NegativeInfinity;
    }

    public int TuftsAround(Vector3 point) => ToCell(point, out int x, out int z) ? TuftsAround(x, z) : 0;

    // One bite: one tuft less in each grassy cell of the 3x3 around the mouth. Returns how many tufts were eaten.
    public int Eat(Vector3 mouth)
    {
        if (!enabled || !ToCell(mouth, out int cx, out int cz)) return 0;
        int x0 = Mathf.Max(0, cx - 1), z0 = Mathf.Max(0, cz - 1);
        int x1 = Mathf.Min(resolution - 1, cx + 1), z1 = Mathf.Min(resolution - 1, cz + 1);
        int eaten = 0;
        for (int i = 0; i < grassLayers.Length; i++)
        {
            bool changed = false;
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (current[i][z, x] == 0) continue;
                current[i][z, x]--;
                eatenCells[z * resolution + x] = Time.time;
                eaten++;
                changed = true;
            }
            if (changed) WriteRegion(i, x0, z0, x1, z1);
        }
        CurrentTufts -= eaten;
        return eaten;
    }

    void Update()
    {
        if (Time.time < nextRegrowCheck || eatenCells.Count == 0) return;
        nextRegrowCheck = Time.time + 1f;

        foreach (int cell in eatenCells.Keys.ToList())
        {
            if (Time.time - eatenCells[cell] < regrowSeconds) continue;
            int x = cell % resolution, z = cell / resolution;
            bool stillShort = false;
            for (int i = 0; i < grassLayers.Length; i++)
            {
                if (current[i][z, x] >= original[i][z, x]) continue;
                current[i][z, x]++;
                CurrentTufts++;
                WriteRegion(i, x, z, x, z);
                stillShort |= current[i][z, x] < original[i][z, x];
            }
            if (stillShort) eatenCells[cell] = Time.time;
            else eatenCells.Remove(cell);
        }
    }

    int TuftsAround(int cx, int cz)
    {
        int tufts = 0;
        for (int i = 0; i < grassLayers.Length; i++)
        for (int z = Mathf.Max(0, cz - 1); z <= Mathf.Min(resolution - 1, cz + 1); z++)
        for (int x = Mathf.Max(0, cx - 1); x <= Mathf.Min(resolution - 1, cx + 1); x++)
            tufts += current[i][z, x];
        return tufts;
    }

    bool ToCell(Vector3 point, out int x, out int z)
    {
        Vector3 local = point - terrain.transform.position;
        Vector3 size = data.size;
        x = Mathf.FloorToInt(local.x / size.x * resolution);
        z = Mathf.FloorToInt(local.z / size.z * resolution);
        return x >= 0 && z >= 0 && x < resolution && z < resolution;
    }

    void WriteRegion(int layerIndex, int x0, int z0, int x1, int z1)
    {
        var region = new int[z1 - z0 + 1, x1 - x0 + 1];
        for (int z = z0; z <= z1; z++)
        for (int x = x0; x <= x1; x++)
            region[z - z0, x - x0] = current[layerIndex][z, x];
        data.SetDetailLayer(x0, z0, grassLayers[layerIndex], region);
    }
}
