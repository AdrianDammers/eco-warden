using UnityEngine;

public class InlandWater : MonoBehaviour
{
    public const float MaxWadeDepth = 0.45f;
    public Terrain terrain;

    public bool AllowsMovement(Vector3 current, Vector3 destination)
    {
        Vector3 origin = terrain.transform.position;
        Vector3 local = destination - origin;
        Vector3 size = terrain.terrainData.size;
        if (local.x < 0f || local.z < 0f || local.x > size.x || local.z > size.z)
            return true;

        float floor = terrain.SampleHeight(destination) + origin.y;
        return floor >= transform.position.y - MaxWadeDepth || floor > terrain.SampleHeight(current) + origin.y;
    }
}
