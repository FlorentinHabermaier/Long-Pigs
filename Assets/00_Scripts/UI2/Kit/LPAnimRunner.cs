using UnityEngine;

/// <summary>Hidden driver of <see cref="LPAnim"/> (unscaled time). Survives scene loads; dead targets are dropped.</summary>
[AddComponentMenu("")]
[DefaultExecutionOrder(-50)]
public class LPAnimRunner : MonoBehaviour
{
    private static LPAnimRunner instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    public static void EnsureExists()
    {
        if (instance != null) return;
        if (!Application.isPlaying) return;
        var go = new GameObject("LPAnimRunner") { hideFlags = HideFlags.HideInHierarchy };
        DontDestroyOnLoad(go);
        instance = go.AddComponent<LPAnimRunner>();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        LPAnim.Tick(Mathf.Min(Time.unscaledDeltaTime, 0.1f));
    }
}
