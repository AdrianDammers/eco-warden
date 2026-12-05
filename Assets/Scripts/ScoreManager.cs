using System;
using System.Collections.Generic;
using UnityEngine;

// Keeps track of the score. Listens to Animal.OnAnimalShot / OnAnimalTreated
// and gives points or a penalty depending on the species, like real hunting rules:
// - Invasive: always allowed
// - Native:   allowed up to the species' hunting quota (e.g. 2 deer), then a penalty
// - Protected and Domestic: never allowed
// Put this on one empty GameObject in the scene.
public class ScoreManager : MonoBehaviour
{
    // The HUD listens to these
    public static event Action<int> OnScoreChanged;          // new total score
    public static event Action<string, int> OnFeedback;      // message + points (+ good, - bad)

    [Header("Points per status")]
    public int invasivePoints = 10;     // allowed to shoot
    public int quotaPoints = 10;        // native animal within the quota
    public int overQuotaPenalty = -15;  // native animal over the quota
    public int protectedPenalty = -20;  // endangered, worst mistake
    public int nativePenalty = -10;     // native animal with no quota at all
    public int domesticPenalty = -10;   // farm animals, not allowed
    public int treatBonus = 15;         // treating a sick animal

    public int Score { get; private set; }

    // How many of each species the player has shot
    private readonly Dictionary<AnimalData, int> shotCount = new Dictionary<AnimalData, int>();

    void OnEnable()
    {
        Animal.OnAnimalShot += HandleAnimalShot;
        Animal.OnAnimalTreated += HandleAnimalTreated;
    }

    void OnDisable()
    {
        Animal.OnAnimalShot -= HandleAnimalShot;
        Animal.OnAnimalTreated -= HandleAnimalTreated;
    }

    void HandleAnimalTreated(AnimalData species)
    {
        string animalName = species != null ? species.speciesName : "animal";
        AddPoints(treatBonus, "Treated a sick " + animalName.ToLower());
    }

    void HandleAnimalShot(AnimalData species)
    {
        if (species == null) return;

        // Count this shot
        shotCount.TryGetValue(species, out int count);
        count++;
        shotCount[species] = count;

        int points;
        string reason;

        switch (species.status)
        {
            case AnimalStatus.Invasive:
                points = invasivePoints;
                reason = "invasive species";
                break;

            case AnimalStatus.Protected:
                points = protectedPenalty;
                reason = "protected species!";
                break;

            case AnimalStatus.Domestic:
                points = domesticPenalty;
                reason = "domestic animal, not yours to shoot";
                break;

            default: // Native: check the hunting quota
                int quota = species.huntingQuota;
                if (quota == 0)
                {
                    points = nativePenalty;
                    reason = "native species, no hunting allowed";
                }
                else if (count <= quota)
                {
                    points = quotaPoints;
                    reason = $"within quota ({count}/{quota})";
                }
                else
                {
                    points = overQuotaPenalty;
                    reason = $"quota exceeded ({count}/{quota})";
                }
                break;
        }

        AddPoints(points, species.speciesName + ": " + reason);
    }

    void AddPoints(int points, string message)
    {
        Score += points;
        Debug.Log($"{message} {points:+#;-#;0}. Score: {Score}");

        OnScoreChanged?.Invoke(Score);
        OnFeedback?.Invoke(message, points);
    }

    // How many of a species the player has shot (e.g. for a recap screen later)
    public int GetShotCount(AnimalData species)
    {
        return shotCount.TryGetValue(species, out int count) ? count : 0;
    }
}
