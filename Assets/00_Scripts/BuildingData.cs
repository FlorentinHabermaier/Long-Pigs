using UnityEngine;

[CreateAssetMenu(menuName ="Data/Building")]
public class BuildingData : ScriptableObject
{
    [field: SerializeField] 
    public string Description { get; private set; }

    [field: SerializeField] 
    public int Cost { get; private set; }

    [field: SerializeField] 
    public BuildingModel Model { get; private set; }

    /// <summary>
    /// Optional runtime price rule (e.g. each extra pen costs more, prices follow the act). Returns the current
    /// price for a building type, or a negative value to keep the base <see cref="Cost"/>.
    /// </summary>
    public static System.Func<BuildingData, int> CostOverride;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => CostOverride = null;

    /// <summary>What placing one more of this building costs right now (base cost unless a price rule applies).</summary>
    public int CurrentCost
    {
        get
        {
            int cost = Cost;
            if (CostOverride != null)
            {
                int o = CostOverride(this);
                if (o >= 0) cost = o;
            }
            return Mathf.Max(0, cost);
        }
    }

    /// <summary>
    /// Creates a runtime-only BuildingData (never saved as an asset). Used by the code-only bootstrap to build
    /// the building catalog without touching Building1/2.asset. The serialized layout of the class is unchanged.
    /// </summary>
    public static BuildingData CreateRuntime(string description, int cost, BuildingModel model)
    {
        BuildingData data = CreateInstance<BuildingData>();
        data.name = string.IsNullOrEmpty(description) ? "RuntimeBuilding" : description;
        data.hideFlags = HideFlags.DontSave;
        data.Description = description;
        data.Cost = Mathf.Max(0, cost);
        data.Model = model;
        return data;
    }
}
