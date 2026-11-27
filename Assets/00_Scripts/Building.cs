using UnityEngine;

public class Building : MonoBehaviour
{
    public string Description => data.Description;
    public int Cost => data.Cost;

    /// <summary>Money actually paid for this building (0 for the free starter buildings). Demolish refunds a share of it.</summary>
    public int PaidCost { get; private set; }

    public void SetPaidCost(int cost) => PaidCost = Mathf.Max(0, cost);

    public int Level {get; private set;} = 1;
    
    private BuildingModel model;
    private BuildingData data;
    
    public void Setup(BuildingData data)
    {
        this.data = data;
        model = Instantiate(data.Model, transform.position, Quaternion.identity, transform);
    }

    public Vector3 GetUIAnchorPosition()
    {
        if (model == null)
            return transform.position;

        Renderer[] renderers = model.GetComponentsInChildren<Renderer>();

        if (renderers.Length == 0)
            return transform.position;

        Bounds bounds = renderers[0].bounds;

        foreach (Renderer renderer in renderers)
        {
            bounds.Encapsulate(renderer.bounds);
        }

        return new Vector3(
            bounds.center.x,
            bounds.max.y,
            bounds.center.z
        );
    }
}
