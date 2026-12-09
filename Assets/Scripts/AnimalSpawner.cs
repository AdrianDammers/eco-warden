using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

// Spreads the animals out over the map when the game starts.
// 1. Makes extra copies of the animals listed in "Extra Animals".
// 2. Splits each species into groups (herds), with the group sizes set in "Habitats".
// 3. Finds a place for each group: it tries many walkable points between minDistance and
//    maxDistance from the camp, rates each one for the species' habitat (water, forest, meadow...)
//    and picks one of the best. Groups of the same species stay far apart.
// 4. Puts the members of the group close together around that place.
// A species with no entry in "Habitats" is spread out one by one at random, like before.
// During the game the same habitat ratings pull wandering animals back towards their zones
// (AnimalFSM asks PickWanderTarget for each new wander point).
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

    // What a species likes. Each weight goes from -1 (avoids) to 1 (looks for).
    [System.Serializable]
    public class Habitat
    {
        public AnimalData species;
        [Range(-1f, 1f)] public float water;
        [Range(-1f, 1f)] public float forest;
        [Range(-1f, 1f)] public float forestEdge;
        [Range(-1f, 1f)] public float open;
        [Range(-1f, 1f)] public float nearCamp;
        [Range(-1f, 1f)] public float altitude;
        [Min(1)] public int minGroup = 1;
        [Min(1)] public int maxGroup = 1;

        public float Rate(HabitatMap.Features f) =>
            water * f.water + forest * f.forest + forestEdge * f.forestEdge +
            open * f.open + nearCamp * f.nearCamp + altitude * f.altitude;
    }

    [Header("Where")]
    [Tooltip("Centre of the spawn area. Leave empty to use the player's start position.")]
    public Transform center;
    public float minDistance = 40f;   // keeps the camp clearing free
    public float maxDistance = 150f;  // keeps the animals within reach
    public float minSpacing = 8f;     // keeps the groups a bit apart

    [Header("What")]
    public ExtraAnimal[] extraAnimals;

    [Header("Habitats and herds")]
    public Habitat[] habitats;
    public float herdRadius = 12f;           // members of a group stand this close to its centre
    public float sameSpeciesSpacing = 70f;   // two groups of the same species stay this far apart
    public float maxSlope = 25f;             // no animals on steeper ground
    public int candidates = 150;             // places tried for each group
    public int pickAmongBest = 5;            // the group goes to one of this many best places

    [Header("Wandering")]
    [Tooltip("How often a wander point is chosen for the habitat instead of at random (0 = never, 1 = always)")]
    [Range(0f, 1f)] public float habitatPull = 0.8f;
    public int wanderCandidates = 6;         // points compared for each habitat-driven wander step

    public static AnimalSpawner Instance { get; private set; }

    private readonly List<Vector3> usedPoints = new List<Vector3>();
    private HabitatMap map;

    void Awake() => Instance = this;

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

        Animal[] animals = FindObjectsByType<Animal>(FindObjectsInactive.Exclude);
        map = new HabitatMap(centre, minDistance, maxDistance);

        // 2-4. Place each species, group by group
        foreach (var species in animals.GroupBy(a => a.species).OrderBy(g => g.Key != null ? g.Key.animalID : ""))
        {
            Habitat habitat = habitats?.FirstOrDefault(h => h != null && h.species == species.Key);
            if (habitat == null)
            {
                foreach (Animal animal in species)
                    PlaceAlone(animal, centre);
                continue;
            }

            var herdCentres = new List<Vector3>();
            var queue = new Queue<Animal>(species);
            while (queue.Count > 0)
            {
                int size = Mathf.Min(queue.Count, Random.Range(habitat.minGroup, Mathf.Max(habitat.minGroup, habitat.maxGroup) + 1));
                if (queue.Count - size < habitat.minGroup)
                    size = queue.Count; // too few left for another group: they join this one
                var group = new List<Animal>();
                for (int i = 0; i < size; i++) group.Add(queue.Dequeue());

                if (!TryFindHerdPlace(centre, map, habitat, herdCentres, out Vector3 place, out float rating))
                {
                    foreach (Animal animal in group) PlaceAlone(animal, centre);
                    continue;
                }
                herdCentres.Add(place);
                usedPoints.Add(place);
                PlaceGroup(group, place);
                string name = species.Key != null ? species.Key.speciesName : "?";
                Debug.Log($"AnimalSpawner: {name} group of {group.Count} at {place:F0}, habitat {rating:F2}, {Describe(map.Read(place))}");
            }
        }

        Debug.Log("AnimalSpawner: spread out " + animals.Length + " animals");
    }

    // Tries many places and returns one of the best for this habitat
    // How well a point suits a species (0 if the species has no habitat settings)
    public float HabitatRating(AnimalData species, Vector3 point)
    {
        Habitat habitat = species != null ? habitats?.FirstOrDefault(h => h != null && h.species == species) : null;
        return habitat == null || map == null ? 0f : habitat.Rate(map.Read(point));
    }

    // Next wander point for an animal: among a few random points around it, the one that suits its
    // species best. Now and then (1 - habitatPull) just the random point, so animals still roam.
    public Vector3 PickWanderTarget(AnimalData species, Vector3 from, float radius, Vector3 randomTarget)
    {
        Habitat habitat = species != null ? habitats?.FirstOrDefault(h => h != null && h.species == species) : null;
        if (habitat == null || map == null || Random.value > habitatPull) return randomTarget;

        Vector3 best = randomTarget;
        float bestRating = float.NegativeInfinity;
        for (int i = 0; i < wanderCandidates; i++)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            Vector3 point = from + new Vector3(offset.x, 0f, offset.y);
            HabitatMap.Features features = map.Read(point);
            if (features.slope > maxSlope) continue;
            float rating = habitat.Rate(features);
            if (rating > bestRating) { bestRating = rating; best = point; }
        }
        return best;
    }

    bool TryFindHerdPlace(Vector3 centre, HabitatMap map, Habitat habitat, List<Vector3> herdCentres,
        out Vector3 place, out float rating)
    {
        var options = new List<(Vector3 point, float rating)>();
        for (int attempt = 0; attempt < candidates; attempt++)
        {
            if (!TryRandomWalkablePoint(centre, out Vector3 point)) continue;
            if (TooCloseToOthers(point)) continue;
            if (herdCentres.Any(other => Vector3.Distance(point, other) < sameSpeciesSpacing)) continue;

            HabitatMap.Features features = map.Read(point);
            if (features.slope > maxSlope) continue;
            options.Add((point, habitat.Rate(features)));
        }

        if (options.Count == 0)
        {
            place = Vector3.zero;
            rating = 0f;
            return false;
        }

        // Not always the very best place, so the map is a bit different every game
        var best = options.OrderByDescending(o => o.rating).Take(pickAmongBest).ToList();
        var chosen = best[Random.Range(0, best.Count)];
        place = chosen.point;
        rating = chosen.rating;
        return true;
    }

    // The first member stands on the chosen place, the others around it
    void PlaceGroup(List<Animal> group, Vector3 place)
    {
        var taken = new List<Vector3>();
        foreach (Animal animal in group)
        {
            Vector3 point = place;
            for (int attempt = 0; attempt < 20 && taken.Count > 0; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * herdRadius;
                Vector3 guess = place + new Vector3(offset.x, 0f, offset.y);
                if (NavMesh.SamplePosition(guess, out NavMeshHit hit, 4f, NavMesh.AllAreas) &&
                    taken.All(other => Vector3.Distance(hit.position, other) > 3f))
                {
                    point = hit.position;
                    break;
                }
            }
            taken.Add(point);
            MoveAnimal(animal, point);
        }
    }

    // Like before: a random walkable point, kept away from the others
    void PlaceAlone(Animal animal, Vector3 centre)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            if (!TryRandomWalkablePoint(centre, out Vector3 point) || TooCloseToOthers(point))
                continue;
            usedPoints.Add(point);
            MoveAnimal(animal, point);
            return;
        }
        Debug.LogWarning("No free spawn point found for " + animal.name);
    }

    bool TryRandomWalkablePoint(Vector3 centre, out Vector3 point)
    {
        // A random direction and a random distance from the centre
        Vector2 dir = Random.insideUnitCircle.normalized;
        float distance = Random.Range(minDistance, maxDistance);
        Vector3 guess = centre + new Vector3(dir.x, 0f, dir.y) * distance;

        // Start from the height of the terrain at that spot
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
            guess.y = terrain.SampleHeight(guess) + terrain.transform.position.y;

        // Snap to the closest walkable point (same idea as the wander in AnimalFSM).
        // Fails e.g. in a lake or on a steep slope.
        bool found = NavMesh.SamplePosition(guess, out NavMeshHit hit, 5f, NavMesh.AllAreas);
        point = found ? hit.position : Vector3.zero;
        return found;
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

    static string Describe(HabitatMap.Features f) =>
        $"water {f.water:F2} forest {f.forest:F2} edge {f.forestEdge:F2} open {f.open:F2} camp {f.nearCamp:F2} altitude {f.altitude:F2}";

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
