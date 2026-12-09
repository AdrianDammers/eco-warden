using UnityEngine;
using UnityEngine.AI;

// Hunger and thirst. They grow over time; when one is full the animal walks to grass or to a lake
// shore, lowers its head and eats or drinks. AnimalFSM asks this script when to start (Wander -> Graze
// or Drink) and runs it while it lasts. Fleeing interrupts it: AnimalFSM simply changes state.
// Which species graze and drink is set in their AnimalData.
[RequireComponent(typeof(AnimalFSM))]
public class AnimalNeeds : MonoBehaviour
{
    [Header("Needs (0 = full, 1 = goes looking)")]
    [Range(0f, 1.5f)] public float hunger;
    [Range(0f, 1.5f)] public float thirst;
    public float hungerTime = 90f;  // seconds from full to hungry
    public float thirstTime = 150f; // seconds from full to thirsty

    [Header("Grazing")]
    public float grassSearchRadius = 20f; // if there is nothing this close, it looks twice as far
    public float nextPatchRadius = 8f;    // when a patch is finished, look this close for the next one
    public float biteInterval = 1.5f;
    public float hungerPerTuft = 0.08f;   // how much one eaten tuft fills

    [Header("Drinking")]
    public float waterSearchRadius = 80f; // lakes further than this are ignored
    public float drinkTime = 6f;          // seconds of drinking from thirsty to full
    public float standDepth = 0.2f;       // stands with its front in water up to this deep, so its head reaches the water

    [Header("Movement")]
    public float giveUpAfter = 60f;       // seconds to reach the spot before giving up
    public float closeEnough = 3f;        // if the animal gets stuck this close to the spot, it eats or drinks there
    public float retryAfter = 10f;        // when nothing was found, wait before looking again
    public float headSpeed = 1.5f;        // how fast the head goes down and up (0-1 per second)
    public float maxMealTime = 30f;       // safety net: a meal never lasts longer than this

    public bool Grazes { get; private set; }
    public bool Drinks { get; private set; }
    public bool IsEatingOrDrinking => phase == Phase.Feeding;

    private enum Phase { None, Walking, Feeding }
    private Phase phase;
    private AnimalFSM fsm;
    private AnimalData species;
    private NavMeshAgent agent;
    private InlandWater water;
    private float phaseStart, nextBite, retryAt;
    private Vector3 waterPoint;
    private float drinkLevel; // water surface of the lake it drinks from
    private Vector3 spot;
    private float lastDistanceLeft, nextProgressCheck;

    // Head: the neck is bent from its root so that the head reaches the ground
    private Transform neckRoot, head;
    private float headWeight;
    private Quaternion lastAnimated, lastApplied;

    void Start()
    {
        fsm = GetComponent<AnimalFSM>();
        agent = GetComponent<NavMeshAgent>();
        water = FindAnyObjectByType<InlandWater>();

        species = GetComponent<Animal>() != null ? GetComponent<Animal>().species : null;
        Grazes = species != null && species.grazes;
        Drinks = species != null && species.drinks && water != null && water.basins != null && water.basins.Length > 0;
        if (Grazes) _ = GrassField.Instance; // make sure the grass is ready

        // Not everybody hungry at the same moment, and not at the same pace
        hunger = Random.Range(0f, 0.7f);
        thirst = Random.Range(0f, 0.7f);
        hungerTime *= Random.Range(0.8f, 1.2f);
        thirstTime *= Random.Range(0.8f, 1.2f);

        FindNeck();
    }

    void Update()
    {
        if (Grazes) hunger = Mathf.Min(1.5f, hunger + Time.deltaTime / hungerTime);
        if (Drinks) thirst = Mathf.Min(1.5f, thirst + Time.deltaTime / thirstTime);

        // Fled, got sick or died: whatever it was doing is over
        if (!fsm.enabled || (fsm.currentState != AnimalFSM.State.Graze && fsm.currentState != AnimalFSM.State.Drink))
            phase = Phase.None;
    }

    // Called by AnimalFSM in Wander. Picks a spot and starts walking there; returns the new state.
    public bool TryStartFeeding(out AnimalFSM.State state)
    {
        state = AnimalFSM.State.Wander;
        if (Time.time < retryAt || agent == null) return false;

        bool hungry = Grazes && hunger >= 1f;
        bool thirsty = Drinks && thirst >= 1f;
        if (!hungry && !thirsty) return false;

        // The stronger need goes first; if there is nothing for it, try the other one
        bool drinkFirst = thirsty && (!hungry || thirst >= hunger);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool drink = attempt == 0 ? drinkFirst : !drinkFirst;
            if (drink && thirsty && FindDrinkSpot(out Vector3 shore))
            {
                StartWalking(shore);
                state = AnimalFSM.State.Drink;
                return true;
            }
            if (!drink && hungry && (GrassField.Instance.FindGrass(transform.position, grassSearchRadius, out Vector3 grass, HabitatRating) ||
                                     GrassField.Instance.FindGrass(transform.position, 2f * grassSearchRadius, out grass, HabitatRating)))
            {
                StartWalking(grass);
                state = AnimalFSM.State.Graze;
                return true;
            }
        }
        retryAt = Time.time + retryAfter;
        return false;
    }

    // Called by AnimalFSM every frame in Graze or Drink. Returns false when it is over.
    public bool UpdateFeeding(AnimalFSM.State state)
    {
        if (phase == Phase.Walking)
        {
            if (Time.time - phaseStart > giveUpAfter) { retryAt = Time.time + retryAfter; return false; }
            bool walking = agent.pathPending || (agent.hasPath && agent.remainingDistance > fsm.arriveDistance);

            // Stuck (a bank too steep, another animal in the way): close enough is fine, otherwise give up
            if (Time.time >= nextProgressCheck)
            {
                float left = Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(spot.x, spot.z));
                bool stuck = left > lastDistanceLeft - 0.3f;
                lastDistanceLeft = left;
                nextProgressCheck = Time.time + 3f;
                if (stuck && walking)
                {
                    if (left > closeEnough) { agent.ResetPath(); retryAt = Time.time + retryAfter; return false; }
                    agent.ResetPath();
                    walking = false;
                }
            }
            if (walking) return true;
            phase = Phase.Feeding;
            phaseStart = Time.time;
            nextBite = Time.time + biteInterval;
        }
        if (phase != Phase.Feeding) return false;
        if (Time.time - phaseStart > maxMealTime)
        {
            if (state == AnimalFSM.State.Drink) thirst = 0f;
            retryAt = Time.time + retryAfter;
            return false;
        }

        if (state == AnimalFSM.State.Drink)
        {
            // Turn towards the water and drink until full
            Vector3 toWater = waterPoint - transform.position;
            toWater.y = 0f;
            if (toWater.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toWater), 3f * Time.deltaTime);
            if (headWeight > 0.9f) thirst -= Time.deltaTime / drinkTime;
            if (thirst > 0f) return true;
            thirst = 0f;
            return false;
        }

        // Grazing: a bite now and then, until full or until the grass here is gone
        if (Time.time < nextBite) return true;
        nextBite = Time.time + biteInterval;
        int eaten = GrassField.Instance.Eat(MouthPosition());
        hunger = Mathf.Max(0f, hunger - eaten * hungerPerTuft);
        if (hunger <= 0f) return false;
        if (eaten > 0) return true;

        // This patch is finished: take a few steps to the next one
        if (GrassField.Instance.FindGrass(transform.position, nextPatchRadius, out Vector3 next, HabitatRating))
        {
            StartWalking(next);
            return true;
        }
        retryAt = Time.time + retryAfter;
        return false;
    }

    // How well a place suits this species (from the spawner's habitat settings): grass in its own zone comes first
    // (Habitat Pull 0 on the spawner switches every habitat attraction off, this one included)
    float HabitatRating(Vector3 point) =>
        AnimalSpawner.Instance != null && AnimalSpawner.Instance.habitatPull > 0f ? AnimalSpawner.Instance.HabitatRating(species, point) : 0f;

    void StartWalking(Vector3 destination)
    {
        spot = destination;
        agent.SetDestination(destination);
        phase = Phase.Walking;
        phaseStart = Time.time;
        lastDistanceLeft = float.MaxValue;
        nextProgressCheck = Time.time + 3f;
    }

    // The point on the nearest lake shore where the water is shallow enough to stand in
    bool FindDrinkSpot(out Vector3 shore)
    {
        shore = transform.position;
        float bestDistance = waterSearchRadius;
        bool found = false;
        Terrain terrain = Terrain.activeTerrain;
        var me = new Vector2(transform.position.x, transform.position.z);
        foreach (InlandWater.Basin basin in water.basins)
        {
            Vector2 away = me - basin.center;
            if (away.sqrMagnitude < 0.01f) away = Vector2.right;
            float nd = basin.NormalizedDistance(me);
            // Walk outwards from the centre along the line to the animal until the water is shallow and walkable
            for (float t = 0.85f; t <= 1.4f; t += 0.02f)
            {
                Vector2 p = basin.center + away * (t / nd);
                var point = new Vector3(p.x, 0f, p.y);
                point.y = terrain.SampleHeight(point) + terrain.transform.position.y;
                if (basin.level - point.y > standDepth) continue;
                if (Vector2.Distance(me, p) >= bestDistance) break;
                if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 1f, NavMesh.AllAreas)) continue;
                bestDistance = Vector2.Distance(me, p);
                shore = hit.position;
                Vector2 inwards = basin.center + away * ((t - 0.2f) / nd);
                waterPoint = new Vector3(inwards.x, basin.level, inwards.y);
                drinkLevel = basin.level;
                found = true;
                break;
            }
        }
        return found;
    }

    Vector3 MouthPosition() => head != null ? head.position : transform.position + transform.forward;

    // The head is the "scull" bone (herbivores) or the bone that carries the "jaw" (tiger);
    // the neck is the chain of single-child bones above it
    void FindNeck()
    {
        foreach (Transform bone in GetComponentsInChildren<Transform>(true))
        {
            if (bone.name == "scull") { head = bone; break; }
            if (bone.name == "jaw" && head == null) head = bone.parent;
        }
        if (head == null) return;
        neckRoot = head.parent;
        while (neckRoot.parent != null && neckRoot.parent.childCount == 1 && neckRoot.parent != transform)
            neckRoot = neckRoot.parent;
        lastAnimated = lastApplied = neckRoot.localRotation;
    }

    void LateUpdate()
    {
        float target = phase == Phase.Feeding && fsm.enabled ? 1f : 0f;
        headWeight = Mathf.MoveTowards(headWeight, target, headSpeed * Time.deltaTime);
        if (neckRoot == null) return;

        // If the Animator did not write the pose this frame (off screen), start again from the last animated pose
        if (neckRoot.localRotation == lastApplied) neckRoot.localRotation = lastAnimated;
        lastAnimated = neckRoot.localRotation;
        if (headWeight > 0.001f)
        {
            // Angle that brings the head down to a bit above the ground, turning the neck around its root
            Terrain terrain = Terrain.activeTerrain;
            Vector3 pivot = neckRoot.position;
            Vector3 toHead = head.position - pivot;
            float forward = Vector3.Dot(toHead, transform.forward);
            float up = toHead.y;
            float length = new Vector2(forward, up).magnitude;
            float ground = terrain != null ? terrain.SampleHeight(head.position) + terrain.transform.position.y : transform.position.y;
            if (fsm.currentState == AnimalFSM.State.Drink) ground = Mathf.Max(ground, drinkLevel); // down to the water surface
            float clearance = 0.3f * Mathf.Max(0.1f, pivot.y - ground);
            float wantedUp = Mathf.Clamp(ground + clearance - pivot.y, -length, length);
            // The neck may point at most 60 degrees below the horizon: a short neck (the moose) would otherwise fold the head back
            float wantedElevation = Mathf.Max(-60f, Mathf.Asin(wantedUp / Mathf.Max(length, 0.001f)) * Mathf.Rad2Deg);
            float angle = Mathf.Atan2(up, forward) * Mathf.Rad2Deg - wantedElevation;
            angle = Mathf.Clamp(angle, 0f, 85f) * Mathf.SmoothStep(0f, 1f, headWeight);
            neckRoot.rotation = Quaternion.AngleAxis(angle, transform.right) * neckRoot.rotation;
        }
        lastApplied = neckRoot.localRotation;
    }
}
