using UnityEngine;

public class DepthOfFieldController : MonoBehaviour
{
    public Camera mainCamera; // Die Kamera, die den Effekt steuert
    public LayerMask groundLayer; // Layer für den Boden
    public float maxFocusDistance = 100f; // Maximale Fokusdistanz
    public UnityEngine.Rendering.Volume postProcessingVolume; // Post-Processing Volume
    private UnityEngine.Rendering.Universal.DepthOfField depthOfField;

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
        Ray ray = new Ray(mainCamera.transform.position, mainCamera.transform.forward);
        if (Physics.Raycast(ray, out RaycastHit hit, maxFocusDistance, groundLayer))
        {
            float focusDistance = hit.distance;

            // Fokusdistanz anpassen
            if (depthOfField != null)
            {
                depthOfField.focusDistance.value = focusDistance;
            }
        }
    }
}