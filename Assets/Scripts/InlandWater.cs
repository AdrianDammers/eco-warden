using UnityEngine;

public class InlandWater : MonoBehaviour
{
    public const float MaxWadeDepth = 0.45f;
    public const float Footprint = 1.24f;

    [System.Serializable]
    public struct Basin
    {
        public Vector2 center;
        public Vector2 radii;
        public float level;

        public Basin(Vector2 center, Vector2 radii, float level)
        {
            this.center = center;
            this.radii = radii;
            this.level = level;
        }

        public float NormalizedDistance(Vector2 point) =>
            new Vector2((point.x - center.x) / radii.x, (point.y - center.y) / radii.y).magnitude;

        public bool Contains(Vector2 point) => NormalizedDistance(point) <= Footprint;
    }

    public Terrain terrain;
    public Basin[] basins;

    public bool AllowsMovement(Vector3 current, Vector3 destination)
    {
        Vector3 origin = terrain.transform.position;
        Vector3 local = destination - origin;
        Vector3 size = terrain.terrainData.size;
        if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z)
            return true;

        float level = transform.position.y;
        if (basins != null && basins.Length > 0)
        {
            var point = new Vector2(destination.x, destination.z);
            level = float.NegativeInfinity;
            foreach (Basin basin in basins)
                if (basin.Contains(point))
                    level = Mathf.Max(level, basin.level);
        }

        float floor = terrain.SampleHeight(destination) + origin.y;
        return floor >= level - MaxWadeDepth || floor > terrain.SampleHeight(current) + origin.y;
    }
}
