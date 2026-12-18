using System.Collections.Generic;
using UnityEngine;

/// <summary>Everything the player can build, in hotkey order (index 0 = key 1). Assigned on the scene's BuildingSystem.</summary>
[CreateAssetMenu(menuName = "Long Pigs/Buildings/Catalog", fileName = "BuildingCatalog")]
public class BuildingCatalog : ScriptableObject
{
    [SerializeField] private List<BuildingData> buildings = new List<BuildingData>();

    public IReadOnlyList<BuildingData> Buildings => buildings;
}
