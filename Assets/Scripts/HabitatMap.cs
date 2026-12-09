using UnityEngine;

// Reads the generated landscape while the game runs, so the animals can tell one place from another.
// For any point it measures a few simple features, each between 0 and 1:
//   water      1 on a lake shore, 0 from 40 m away
//   forest     how many trees stand around the point
//   forestEdge highest where wood and open ground meet (half covered)
//   open       flat ground with few trees: a meadow
//   nearCamp   1 at the camp edge, 0 at the far end of the spawn area
//   altitude   0 on the valley floor, 1 from 40 m higher up
// An animal's habitat preferences are weights on these features (see AnimalSpawner.Habitat).
public class HabitatMap
{
    public struct Features
    {
        public float water, forest, forestEdge, open, nearCamp, altitude;
        public float slope; // degrees, used to keep animals off cliffs
    }

    private const float CellSize = 4f;        // the tree counting grid
    private const float ForestRadius = 15f;   // how far around a point the trees are counted
    private const float FullForest = 12f;     // this many trees around a point = forest 1
    private const float WaterReach = 40f;     // the lake's influence fades out over this distance
    private const float ValleyFloor = 9f;     // lowest land height made by the terrain generator
    private const float HighGround = 40f;     // this much above the valley floor = altitude 1

    private readonly Terrain terrain;
    private readonly InlandWater water;
    private readonly Vector3 camp;
    private readonly float campNear, campFar;
    private readonly int[,] trees;
    private readonly Vector2 gridOrigin;
    private readonly int gridSize;

    public HabitatMap(Vector3 camp, float campNear, float campFar)
    {
        terrain = Terrain.activeTerrain;
        water = Object.FindAnyObjectByType<InlandWater>();
        this.camp = camp;
        this.campNear = campNear;
        this.campFar = campFar;

        // Count the generated trees once, in a coarse grid, so each lookup is cheap
        Vector3 size = terrain != null ? terrain.terrainData.size : new Vector3(800f, 0f, 800f);
        Vector3 origin = terrain != null ? terrain.transform.position : -size * 0.5f;
        gridOrigin = new Vector2(origin.x, origin.z);
        gridSize = Mathf.CeilToInt(Mathf.Max(size.x, size.z) / CellSize);
        trees = new int[gridSize, gridSize];

        GameObject vegetation = GameObject.Find("Generated Vegetation");
        Transform treeGroup = vegetation != null ? vegetation.transform.Find("Trees") : null;
        if (treeGroup == null) return;
        foreach (Transform tree in treeGroup)
        {
            Vector2Int cell = Cell(tree.position);
            if (InGrid(cell)) trees[cell.x, cell.y]++;
        }
    }

    public Features Read(Vector3 point)
    {
        var features = new Features();

        // Water: distance from the nearest lake shore
        float shore = float.PositiveInfinity;
        if (water != null && water.basins != null)
        {
            var flat = new Vector2(point.x, point.z);
            foreach (InlandWater.Basin basin in water.basins)
            {
                float rings = basin.NormalizedDistance(flat) - 1f; // 0 on the shore, 1 one lake radius away
                shore = Mathf.Min(shore, Mathf.Max(0f, rings) * Mathf.Min(basin.radii.x, basin.radii.y));
            }
        }
        features.water = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(shore / WaterReach));

        // Forest: trees around the point
        features.forest = Mathf.Clamp01(CountTrees(point) / FullForest);
        features.forestEdge = 4f * features.forest * (1f - features.forest);

        // Ground shape
        float height = point.y;
        if (terrain != null)
        {
            Vector3 local = point - terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            features.slope = terrain.terrainData.GetSteepness(local.x / size.x, local.z / size.z);
            height = terrain.SampleHeight(point) + terrain.transform.position.y;
        }
        float flatness = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(8f, 20f, features.slope));
        features.open = (1f - features.forest) * flatness;
        features.altitude = Mathf.Clamp01((height - ValleyFloor) / HighGround);

        // Distance from the camp
        float distance = Vector2.Distance(new Vector2(point.x, point.z), new Vector2(camp.x, camp.z));
        features.nearCamp = 1f - Mathf.Clamp01(Mathf.InverseLerp(campNear, campFar, distance));
        return features;
    }

    private float CountTrees(Vector3 point)
    {
        int reach = Mathf.CeilToInt(ForestRadius / CellSize);
        Vector2Int centre = Cell(point);
        int count = 0;
        for (int x = -reach; x <= reach; x++)
        for (int z = -reach; z <= reach; z++)
        {
            var cell = new Vector2Int(centre.x + x, centre.y + z);
            if (InGrid(cell) && (x * x + z * z) * CellSize * CellSize <= ForestRadius * ForestRadius)
                count += trees[cell.x, cell.y];
        }
        return count;
    }

    private Vector2Int Cell(Vector3 position) => new Vector2Int(
        Mathf.FloorToInt((position.x - gridOrigin.x) / CellSize),
        Mathf.FloorToInt((position.z - gridOrigin.y) / CellSize));

    private bool InGrid(Vector2Int cell) => cell.x >= 0 && cell.y >= 0 && cell.x < gridSize && cell.y < gridSize;
}
