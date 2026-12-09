using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Spreads the animals out over the map when the game starts.
// 1. Makes extra copies of the animals listed in "Extra Animals".
// 2. Moves every animal (old ones + copies) to a random walkable point
//    between minDistance and maxDistance from the centre (the camp).
// Put this on one empty GameObject in the scene.
[DefaultExecutionOrder(-100)] // run before the animals' own Start
public class AnimalSpawner : MonoBehaviour
{
    [System.Serializable]
    public class ExtraAnimal
    {
        [Tooltip("An animal in the scene to copy, e.g. Deer_001")]
        public Animal template;
        public int copies = 3;
    }

    [Header("Where")]
    [Tooltip("Centre of the spawn area. Leave empty to use the player's start position.")]
    public Transform center;
    public float minDistance = 40f;   // keeps the camp clearing free
    public float maxDistance = 150f;  // keeps the animals within reach
    public float minSpacing = 8f;     // keeps the animals a bit apart

    [Header("What")]
    public ExtraAnimal[] extraAnimals;

    private readonly List<Vector3> usedPoints = new List<Vector3>();

    void Start()
    {
        Vector3 centre = GetCenter();

        // 1. Make the extra copies (next to the original, in the same parent)
        foreach (ExtraAnimal extra in extraAnimals)
        {
            if (extra.template == null) continue;

            for (int i = 0; i < extra.copies; i++)
            {
                Animal copy = Instantiate(extra.template, extra.template.transform.parent);
                copy.name = extra.template.name + " (spawned " + (i + 1) + ")";
            }
        }

        // 2. Move every animal to its own random point
        Animal[] animals = FindObjectsByType<Animal>(FindObjectsSortMode.None);
        foreach (Animal animal in animals)
        {
            if (TryFindSpawnPoint(centre, out Vector3 point))
                MoveAnimal(animal, point);
            else
                Debug.LogWarning("No free spawn point found for " + animal.name);
        }

        Debug.Log("AnimalSpawner: spread out " + animals.Length + " animals");
    }

    bool TryFindSpawnPoint(Vector3 centre, out Vector3 point)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            // A random direction and a random distance from the centre
            Vector2 dir = Random.insideUnitCircle.normalized;
            float distance = Random.Range(minDistance, maxDistance);
            Vector3 guess = centre + new Vector3(dir.x, 0f, dir.y) * distance;

            // Start from the height of the terrain at that spot
            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
                guess.y = terrain.SampleHeight(guess) + terrain.transform.position.y;

            // Snap to the closest walkable point (same idea as the wander in AnimalFSM)
            if (!NavMesh.SamplePosition(guess, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                continue; // e.g. in a lake or on a steep slope, try again

            if (TooCloseToOthers(hit.position))
                continue;

            usedPoints.Add(hit.position);
            point = hit.position;
            return true;
        }

        point = Vector3.zero;
        return false;
    }

    bool TooCloseToOthers(Vector3 position)
    {
        foreach (Vector3 used in usedPoints)
        {
            if (Vector3.Distance(position, used) < minSpacing)
                return true;
        }
        return false;
    }

    void MoveAnimal(Animal animal, Vector3 point)
    {
        // The CharacterController would block a "teleport", so turn it off for a moment
        CharacterController body = animal.GetComponent<CharacterController>();
        if (body != null) body.enabled = false;

        animal.transform.SetPositionAndRotation(point, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));

        if (body != null) body.enabled = true;

        // Tell the NavMeshAgent it was moved, otherwise it still thinks it's at the old spot
        NavMeshAgent agent = animal.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled)
            agent.Warp(point);
    }

    Vector3 GetCenter()
    {
        if (center != null) return center.position;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform.position : transform.position;
    }

    // Red circle = inner limit, green circle = outer limit (select the spawner to see them)
    void OnDrawGizmosSelected()
    {
        Vector3 c = GetCenter();
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(c, minDistance);
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(c, maxDistance);
    }
}
