
using UnityEngine;

public enum AnimalStatus
{
    Protected,
    Invasive,
    Native,
    Domestic
}

[CreateAssetMenu(
    fileName = "NewAnimal",
    menuName = "Eco-Warden/Animal Data"
)]
public class AnimalData : ScriptableObject
{
    [Header("Identification")]
    public string animalID;
    public string speciesName;
    public string scientificName;
    public Sprite image;

    [Header("Conservation")]
    public AnimalStatus status;

    [Tooltip("How many of this species the player may hunt per day. 0 = not allowed. Only used for Native animals.")]
    public int huntingQuota = 0;

    [TextArea(3, 6)]
    public string description;

    [TextArea(2, 4)]
    public string identificationFeatures;

    public string habitat;
    public string behaviour;

    [TextArea(2, 4)]
    public string gameplayHint;
}
