using UnityEngine;

public class DepthOfFieldController : MonoBehaviour
{
    public Camera mainCamera; // Die Kamera, die den Effekt steuert
    public LayerMask groundLayer; // Layer für den Boden
    public float maxFocusDistance = 100f; // Maximale Fokusdistanz
    public UnityEngine.Rendering.Volume postProcessingVolume; // Post-Processing Volume
    private UnityEngine.Rendering.Universal.DepthOfField depthOfField;

    public int rayCount = 5; // Anzahl der Strahlen
    public float raySpreadAngle = 5f; // Winkel, um den die Strahlen verteilt werden

    void Start()
    {
        // Zugriff auf den Tiefenschärfe-Effekt im Post-Processing Volume
        if (mainCamera == null) mainCamera = Camera.main;
        if (postProcessingVolume != null && postProcessingVolume.profile != null && postProcessingVolume.profile.TryGet(out depthOfField))
        {
            depthOfField.active = true;
        }
    }

    void Update()
    {
        UpdateFocusDistance();
    }

    private void UpdateFocusDistance()
    {
        if (mainCamera == null || depthOfField == null) return;

        float totalDistance = 0f;
        int hitCount = 0;

        // Strahlen um das Zentrum werfen
        for (int i = 0; i < rayCount; i++)
        {
            float angle = (i - (rayCount - 1) / 2f) * raySpreadAngle;
            Quaternion rotation = Quaternion.Euler(0, angle, 0);
            Vector3 direction = rotation * mainCamera.transform.forward;

            Ray ray = new Ray(mainCamera.transform.position, direction);
            if (Physics.Raycast(ray, out RaycastHit hit, maxFocusDistance, groundLayer))
            {
                totalDistance += hit.distance;
                hitCount++;
            }
        }

        if (hitCount > 0)
        {
            float averageDistance = totalDistance / hitCount;

            // Fokusdistanz anpassen
            if (depthOfField != null)
            {
                depthOfField.focusDistance.value = averageDistance;
            }
        }
    }
}