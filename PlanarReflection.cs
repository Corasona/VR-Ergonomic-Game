using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class PlanarReflection : MonoBehaviour
{
    [SerializeField] private Transform mirrorPlane;
    [SerializeField] private RenderTexture reflectionTexture;
    [SerializeField] private float verticalFieldOfView = 52.0f;
    [SerializeField] private float fixedDistanceBehindMirror = 2.5f;
    [SerializeField] private float cameraHeight = 1.45f; // Chest/waist height
    [SerializeField] private float frameClipPadding = 0.15f; // Clips out the wooden mirror frame
    [Tooltip("Objects the player sees directly but the mirror must not show (e.g. ShadowInstructor, whose back faces the mirror camera; InstructorReflection shows its front instead).")]
    [SerializeField] private Transform[] hideInReflection;

    private readonly System.Collections.Generic.List<Renderer> hiddenRenderers = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<bool> hiddenRendererState = new System.Collections.Generic.List<bool>();

    private Camera reflectionCamera;
    private Camera mainCamera;
    private bool isRendering = false;

    void OnEnable()
    {
        mainCamera = Camera.main;
        GameObject navCam = new GameObject("Mirror Reflection Camera", typeof(Camera), typeof(UniversalAdditionalCameraData));
        reflectionCamera = navCam.GetComponent<Camera>();
        reflectionCamera.enabled = false;

        var urpCamData = navCam.GetComponent<UniversalAdditionalCameraData>();
        if (urpCamData != null)
        {
            urpCamData.renderShadows = false;
            urpCamData.renderPostProcessing = false;
        }

        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        if (reflectionCamera != null)
        {
            Destroy(reflectionCamera.gameObject);
        }
    }

    void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        // Guard against recursive re-entrance and self-rendering
        if (isRendering) return;
        if (cam == reflectionCamera) return;

        // Only render reflection when the main camera (or VR eye camera) renders
        if (!mainCamera || !mirrorPlane || !reflectionTexture) return;
        if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView) return;

        // Sync target texture
        reflectionCamera.targetTexture = reflectionTexture;

        // Ensure culling mask includes Default, MirrorOnly, and Hand tracking layers
        reflectionCamera.cullingMask = ~0;

        // 1. FIXED, steady camera position and rotation facing directly outward from MirrorQuad (-mirrorPlane.forward)
        Vector3 mirrorPos = mirrorPlane.position;
        Vector3 outwardDir = -mirrorPlane.forward; // Facing toward room (-Z)

        // Position camera behind the mirror along its outward normal axis
        Vector3 fixedCamPos = mirrorPos - outwardDir * fixedDistanceBehindMirror;
        fixedCamPos.y = cameraHeight;
        reflectionCamera.transform.position = fixedCamPos;

        // Camera faces directly outward toward the room (0 pitch, 0 roll)
        reflectionCamera.transform.rotation = Quaternion.LookRotation(outwardDir, Vector3.up);

        // 2. Set Near Clip Plane right past the mirror plane + wooden frame thickness
        // This prevents the mirror frame from appearing inside the reflection!
        reflectionCamera.ResetProjectionMatrix();
        reflectionCamera.fieldOfView = verticalFieldOfView;
        reflectionCamera.aspect = (float)reflectionTexture.width / (float)reflectionTexture.height;
        reflectionCamera.nearClipPlane = fixedDistanceBehindMirror + frameClipPadding;
        reflectionCamera.farClipPlane = 50.0f;

        // Temporarily disable mirror renderer to prevent self-occlusion
        MeshRenderer mirrorRenderer = mirrorPlane.GetComponent<MeshRenderer>();
        if (mirrorRenderer) mirrorRenderer.enabled = false;
        HideFromReflection();

        isRendering = true;
        try
        {
            // Render reflection within URP context
            UniversalRenderPipeline.RenderSingleCamera(context, reflectionCamera);
        }
        finally
        {
            // Re-enable mirror renderer and clear rendering flag
            if (mirrorRenderer) mirrorRenderer.enabled = true;
            RestoreHiddenRenderers();
            isRendering = false;
        }
    }

    void HideFromReflection()
    {
        hiddenRenderers.Clear();
        hiddenRendererState.Clear();
        if (hideInReflection == null) return;
        foreach (var root in hideInReflection)
        {
            if (root == null) continue;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                hiddenRenderers.Add(r);
                hiddenRendererState.Add(r.forceRenderingOff);
                r.forceRenderingOff = true;
            }
        }
    }

    void RestoreHiddenRenderers()
    {
        for (int i = 0; i < hiddenRenderers.Count; i++)
            if (hiddenRenderers[i] != null) hiddenRenderers[i].forceRenderingOff = hiddenRendererState[i];
        hiddenRenderers.Clear();
        hiddenRendererState.Clear();
    }
}