using UnityEngine;

public class SpawnAligner : MonoBehaviour
{
    [SerializeField] private Transform ovrCameraRig;
    [SerializeField] private Transform centerEyeAnchor;
    private bool hasAligned = false;

    void Update()
    {
        if (hasAligned || ovrCameraRig == null || centerEyeAnchor == null) return;

        // Wait until the headset reports an actual tracked rotation
        if (centerEyeAnchor.localRotation != Quaternion.identity)
        {
            float yawOffset = -centerEyeAnchor.eulerAngles.y;
            ovrCameraRig.Rotate(0f, yawOffset, 0f, Space.World);
            hasAligned = true;
        }
    }
}