using UnityEngine;

[RequireComponent(typeof(Camera))]
public class BlurEdgesController : MonoBehaviour
{
    public Material blurMaterial; // Material mit dem BlurEdges-Shader

    private Camera mainCamera;

    void Start()
    {
        mainCamera = GetComponent<Camera>();
    }

    void Update()
    {
        if (blurMaterial != null)
        {
            // MVP-Matrix berechnen und an den Shader übergeben
            Matrix4x4 mvpMatrix = mainCamera.projectionMatrix * mainCamera.worldToCameraMatrix;
            blurMaterial.SetMatrix("_MVPMatrix", mvpMatrix);
        }
    }
}