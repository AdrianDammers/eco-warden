using UnityEngine;
using UnityEngine.AI;
using ithappy.Animals_FREE;

public class AnimalFSM : MonoBehaviour
{
    public enum State { Wander, Flee, Sick, Graze, Drink }
    public State currentState = State.Wander;

    [Header("References")]
    public NavMeshAgent agent;
    public CreatureMover mover;
    public AnimalPerception perception;
    public Transform player;

    [Header("Parameters")]
    public float safeDistance = 15.0f;  // stop fleeing when the player is further away than this...
    public float minFleeTime = 4.0f;    // ...and the animal has fled for at least this long
    public float fleeStep = 7.0f;       // how far ahead each flee point is picked
    public float fleeRepathTime = 0.5f; // how often a new flee point is picked
    public float arriveDistance = 0.5f; // close enough to the destination = stop
    public float wanderRadius = 10f;
    public float wanderTimer = 5f;

    [Header("Sick")]
    public bool startsSick = false;                 // tick to make this animal sick from the start
    [Range(0f, 1f)] public float sickChance = 0f;   // or a random chance to start sick (0.2 = 20 %)
    public float sickWanderRadius = 2f;             // sick animals only take short steps...
    public float sickWanderTimer = 8f;              // ...and rarely
    public float markerHeight = 2.2f;               // height of the red cross above the animal

    public bool IsSick => currentState == State.Sick;

    private float timer;
    private float fleeTimer;
    private float fleeRepathTimer;
    private GameObject sickMarker;
    private AnimalNeeds needs; // hunger and thirst: when to graze or drink, and how
    private AnimalData species;

    void Start()
    {
        // Remove the asset's conflicting input script to avoid console errors
        var playerInputScript = GetComponent<MovePlayerInput>();
        if (playerInputScript != null)
        {
            Destroy(playerInputScript);
        }

        // Automatically assign components if left empty in the inspector
        if (agent == null) agent = GetComponent<NavMeshAgent>();
        if (mover == null) mover = GetComponent<CreatureMover>();
        if (perception == null) perception = GetComponent<AnimalPerception>();
        species = GetComponent<Animal>() != null ? GetComponent<Animal>().species : null;
        needs = GetComponent<AnimalNeeds>();
        if (needs == null) needs = gameObject.AddComponent<AnimalNeeds>();

        timer = wanderTimer;

        if (agent != null)
        {
            // The agent only plans the path. CreatureMover moves and rotates the animal.
            agent.updatePosition = false;
            agent.updateRotation = false;
        }

        // Automatically find the player using the "Player" tag
        FindPlayer();

        if (startsSick || Random.value < sickChance)
        {
            BecomeSick();
        }
    }

    // ---------- SICK STATE ----------
    public void BecomeSick()
    {
        currentState = State.Sick;
        timer = sickWanderTimer;
        if (sickMarker == null) sickMarker = BuildSickMarker();
    }

    // Called when the player treats the animal
    public void Cure()
    {
        if (!IsSick) return;
        currentState = State.Wander;
        timer = wanderTimer;
        if (sickMarker != null) Destroy(sickMarker);
    }

    // Remove the cross if the animal dies (Animal.cs disables this script)
    void OnDisable()
    {
        if (sickMarker != null) Destroy(sickMarker);
    }

    // A red cross floating above the animal, built from two cubes
    GameObject BuildSickMarker()
    {
        GameObject marker = new GameObject("SickMarker");
        marker.transform.SetParent(transform, false);
        marker.transform.localPosition = Vector3.up * markerHeight;

        Material red = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        red.color = new Color(0.85f, 0.1f, 0.1f);

        foreach (Vector3 size in new[] { new Vector3(0.5f, 0.15f, 0.15f), new Vector3(0.15f, 0.5f, 0.15f) })
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(bar.GetComponent<Collider>()); // shots and the treat ray should hit the animal, not the cross
            bar.transform.SetParent(marker.transform, false);
            bar.transform.localScale = size;
            bar.GetComponent<Renderer>().sharedMaterial = red;
        }
        return marker;
    }

    void Update()
    {
        if (player == null)
        {
            FindPlayer();
            return;
        }

        float distanceToPlayer = Vector3.Distance(transform.position, player.position);

        // --- SENSE: ask the perception script ---
        // (single | so HeardShot() is always called and resets, even when the player is seen)
        bool noticedPlayer = perception != null && (perception.CanSeePlayer() | perception.HeardShot());

        // --- THINK: state machine logic ---
        if (currentState == State.Sick)
        {
            // Sick animals are too weak to flee: they stay in the Sick state until treated
        }
        else if (noticedPlayer)
        {
            // Seeing or hearing the player always (re)starts the flight
            if (currentState != State.Flee) fleeRepathTimer = fleeRepathTime; // pick a flee point right away
            currentState = State.Flee;
            fleeTimer = 0f;
        }
        else if (currentState == State.Flee)
        {
            fleeTimer += Time.deltaTime;
            // Calm down only when far enough away AND after fleeing for a while
            if (distanceToPlayer > safeDistance && fleeTimer > minFleeTime)
            {
                currentState = State.Wander;
                timer = wanderTimer; // pick a new wander point right away
            }
        }

        bool isRunning = false;

        switch (currentState)
        {
            case State.Wander:
                if (agent != null) agent.speed = 1.5f;
                // Hungry or thirsty: AnimalNeeds picks grass or a lake shore and starts walking there
                if (needs != null && needs.TryStartFeeding(out State feeding))
                {
                    currentState = feeding;
                    break;
                }
                timer += Time.deltaTime;
                if (timer >= wanderTimer)
                {
                    Vector3 wanderTarget = transform.position + Random.insideUnitSphere * wanderRadius;
                    // Prefer places that suit the species (lake shore, forest, meadow...), so animals stay in their zones
                    if (AnimalSpawner.Instance != null)
                        wanderTarget = AnimalSpawner.Instance.PickWanderTarget(species, transform.position, wanderRadius, wanderTarget);
                    if (TryGetNavPoint(wanderTarget, wanderRadius, out Vector3 newPos))
                    {
                        if (agent != null) agent.SetDestination(newPos);
                    }
                    timer = 0;
                }
                isRunning = false;
                break;

            case State.Flee:
                if (agent != null) agent.speed = 4.5f;

                // Direction from the player to the animal = away from the player
                Vector3 awayDir = transform.position - player.position;
                awayDir.y = 0f;
                if (awayDir.sqrMagnitude < 0.01f)
                {
                    awayDir = transform.forward;
                }

                // Pick a new flee point a few times per second, not every frame
                // (a new path every frame made the animals jitter)
                fleeRepathTimer += Time.deltaTime;
                if (fleeRepathTimer >= fleeRepathTime)
                {
                    fleeRepathTimer = 0f;
                    Vector3 fleePos = transform.position + awayDir.normalized * fleeStep;

                    // Only use the point if it is on the NavMesh
                    if (TryGetNavPoint(fleePos, fleeStep, out Vector3 navFleePos))
                    {
                        if (agent != null) agent.SetDestination(navFleePos);
                    }
                }
                isRunning = true;
                break;

            case State.Graze:
            case State.Drink:
                if (agent != null) agent.speed = 1.5f;
                // AnimalNeeds walks to the spot, lowers the head and eats or drinks until full
                if (needs == null || !needs.UpdateFeeding(currentState))
                {
                    currentState = State.Wander;
                    timer = 0f;
                }
                isRunning = false;
                break;

            case State.Sick:
                // Mostly stands still, now and then takes a short, slow step
                timer += Time.deltaTime;
                if (timer >= sickWanderTimer)
                {
                    if (TryGetNavPoint(transform.position + Random.insideUnitSphere * sickWanderRadius, sickWanderRadius, out Vector3 sickPos))
                    {
                        if (agent != null) agent.SetDestination(sickPos);
                    }
                    timer = 0;
                }
                isRunning = false;
                break;
        }

        // Keep the agent's internal position in sync with where the animal really is
        if (agent != null)
        {
            agent.nextPosition = transform.position;
        }

        // Next point along the path
        Vector3 targetPosition = agent != null ? agent.steeringTarget : transform.position;
        Vector3 worldDelta = targetPosition - transform.position;
        worldDelta.y = 0f;

        // Only walk while there is a path that is not finished yet.
        // Without a path, steeringTarget is just the animal's own position, so it
        // "walked" towards itself and turned back and forth on the spot.
        bool hasPath = agent != null && agent.hasPath;
        bool arrived = hasPath && !agent.pathPending && agent.remainingDistance <= arriveDistance;
        if (arrived)
        {
            agent.ResetPath(); // clear the path so the animal doesn't overshoot and walk back
        }
        bool shouldMove = hasPath && !arrived;

        if (mover != null && shouldMove && worldDelta.magnitude > 0.1f)
        {
            // CreatureMover reads the axis relative to the target direction,
            // so "forward" (0, 1) means "move towards the target".
            mover.SetInput(Vector2.up, targetPosition, isRunning, false);
        }
        else if (mover != null)
        {
            mover.SetInput(Vector2.zero, transform.position + transform.forward, false, false);
        }
    }

    void FindPlayer()
    {
        GameObject pObj = GameObject.FindGameObjectWithTag("Player");
        if (pObj != null)
        {
            player = pObj.transform;
        }
    }

    // Finds the closest point on the NavMesh. Returns false if none was found.
    bool TryGetNavPoint(Vector3 position, float searchRadius, out Vector3 result)
    {
        if (NavMesh.SamplePosition(position, out NavMeshHit navHit, searchRadius, NavMesh.AllAreas))
        {
            result = navHit.position;
            return true;
        }
        result = transform.position;
        return false;
    }
}
