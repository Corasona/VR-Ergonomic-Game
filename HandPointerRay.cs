using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// Right-hand UI pointer: draws a ray and clicks world-space UI buttons (Button + collider) with an index-thumb pinch
/// (or the trigger / A button on a Touch controller).
///
/// Stability measures (so a pinch doesn't knock the ray off the button):
///  - The ray comes from Meta's system pointer pose (shoulder-to-hand, already filtered by the runtime) instead of the
///    index finger, so curling the index finger to pinch barely moves it. Index bones are only a fallback.
///  - The ray direction is smoothed (light smoothing while moving fast, heavier while nearly still).
///  - As soon as a pinch starts, the ray and the hovered button are frozen until the pinch is released.
///  - A click goes to the button hovered when the pinch started, or one hovered in the last moment before it.
///  - Pinch press/release use separate thresholds, so a half-pinch can't fire several clicks.
///  - Small or far buttons are easier to hit: the ray snaps to a button within a couple of degrees of it.
/// </summary>
[RequireComponent(typeof(LineRenderer))]
public class HandPointerRay : MonoBehaviour
{
    [Header("Hand References")]
    [SerializeField] private OVRHand rightHand;
    [SerializeField] private OVRSkeleton rightSkeleton;
    [Tooltip("Tracking space the hand pose is reported in. Found automatically from the OVRCameraRig if empty.")]
    [SerializeField] private Transform trackingSpace;

    [Header("Ray")]
    [Tooltip("Long enough to reach the workout panel (~5.5m away).")]
    [SerializeField] private float rayLength = 10f;
    [Tooltip("A button within this angle of the ray counts as hovered, which makes small or far buttons easier to hit.")]
    [SerializeField] private float snapAngleDegrees = 2.5f;
    [Tooltip("Smoothing speed while the hand is nearly still (lower = steadier).")]
    [SerializeField] private float slowSmoothing = 6f;
    [Tooltip("Smoothing speed while the hand moves fast (higher = more responsive).")]
    [SerializeField] private float fastSmoothing = 30f;

    [Header("Pinch")]
    [Tooltip("Pinch strength at which the ray and hovered button freeze (pinch is starting).")]
    [SerializeField, Range(0f, 1f)] private float freezeStrength = 0.3f;
    [Tooltip("Pinch strength that counts as a click.")]
    [SerializeField, Range(0f, 1f)] private float pressStrength = 0.8f;
    [Tooltip("Pinch strength below which the pinch is released and a new click is possible.")]
    [SerializeField, Range(0f, 1f)] private float releaseStrength = 0.4f;
    [Tooltip("A button hovered this recently still receives the click if the ray slipped off it as the pinch began.")]
    [SerializeField] private float hoverMemorySeconds = 0.3f;
    [Tooltip("A partial pinch that never completes stops freezing the ray after this long (e.g. a relaxed, half-closed hand).")]
    [SerializeField] private float maxFreezeWithoutPinchSeconds = 0.6f;

    private LineRenderer lineRenderer;
    private Button currentHoveredButton;
    private Button lastHoveredButton;
    private float lastHoveredTime = -10f;

    private bool isPressed;          // click already fired for this pinch
    private bool isFrozen;           // pinch in progress: ray + target locked
    private float freezeStartTime;
    private bool wasPinchStarting;
    private Vector3 smoothedOrigin;
    private Vector3 smoothedDirection;
    private bool hasSmoothed;

    private Transform indexTipTransform;
    private Transform indexProximalTransform;

    private readonly List<Button> buttonCache = new List<Button>();
    private float buttonCacheTime = -10f;

    private static readonly Color IdleColor = new Color(0.3f, 0.9f, 1f, 0.9f);

    void Awake()
    {
        lineRenderer = GetComponent<LineRenderer>();
        lineRenderer.positionCount = 2;
        lineRenderer.startWidth = 0.008f;
        lineRenderer.endWidth = 0.003f;
        lineRenderer.useWorldSpace = true;

        Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlitShader == null) unlitShader = Shader.Find("Sprites/Default");
        lineRenderer.material = new Material(unlitShader);
        lineRenderer.material.color = IdleColor;

        if (rightHand == null)
        {
            rightHand = GetComponentInChildren<OVRHand>();
            if (rightHand == null)
            {
                var handObj = GameObject.Find("[BuildingBlock] Hand Tracking right");
                if (handObj != null) rightHand = handObj.GetComponent<OVRHand>();
            }
        }

        if (rightSkeleton == null && rightHand != null)
        {
            rightSkeleton = rightHand.GetComponent<OVRSkeleton>();
        }

        if (trackingSpace == null)
        {
            var rig = GetComponentInParent<OVRCameraRig>();
            if (rig == null) rig = FindFirstObjectByType<OVRCameraRig>();
            trackingSpace = rig != null ? rig.trackingSpace : transform.parent;
        }
    }

    void LateUpdate()
    {
        bool handTracked = rightHand != null && rightHand.IsTracked;

        // 1. Pinch state (read first: a pinch in progress freezes the ray)
        float pinchStrength;
        bool pinchHeld;
        if (handTracked)
        {
            pinchStrength = rightHand.GetFingerPinchStrength(OVRHand.HandFinger.Index);
            pinchHeld = rightHand.GetFingerIsPinching(OVRHand.HandFinger.Index) || pinchStrength >= pressStrength;
        }
        else
        {
            bool button = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) ||
                          OVRInput.Get(OVRInput.Button.One, OVRInput.Controller.RTouch);
            pinchStrength = button ? 1f : 0f;
            pinchHeld = button;
        }

        // 2. Raw ray from the hand
        if (!TryGetRawRay(handTracked, out Vector3 rawOrigin, out Vector3 rawDirection))
        {
            lineRenderer.enabled = false;
            ClearHover();
            hasSmoothed = false;
            isFrozen = false;
            isPressed = false;
            wasPinchStarting = false;
            return;
        }

        // 3. Freeze while a pinch is starting / held; otherwise smooth toward the raw ray
        bool wasFrozen = isFrozen;
        bool pinchStarting = handTracked ? (pinchStrength >= freezeStrength || pinchHeld) : pinchHeld;
        if (pinchStarting && !wasPinchStarting) freezeStartTime = Time.time; // timer restarts only when a new pinch begins
        wasPinchStarting = pinchStarting;
        // Freeze while the pinch is closing or held; a half-pinch that never completes releases the ray after a moment
        isFrozen = pinchHeld || (pinchStarting && Time.time - freezeStartTime <= maxFreezeWithoutPinchSeconds);
        if (!hasSmoothed)
        {
            smoothedOrigin = rawOrigin;
            smoothedDirection = rawDirection;
            hasSmoothed = true;
        }
        else
        {
            // Origin always follows the hand (so the line stays attached); only the aim is frozen.
            smoothedOrigin = Vector3.Lerp(smoothedOrigin, rawOrigin, 1f - Mathf.Exp(-fastSmoothing * Time.deltaTime));
            if (!isFrozen)
            {
                float angle = Vector3.Angle(smoothedDirection, rawDirection);
                float speed = angle / Mathf.Max(Time.deltaTime, 0.0001f);           // deg/s
                float k = Mathf.Lerp(slowSmoothing, fastSmoothing, Mathf.InverseLerp(10f, 120f, speed));
                smoothedDirection = Vector3.Slerp(smoothedDirection, rawDirection, 1f - Mathf.Exp(-k * Time.deltaTime)).normalized;
            }
        }

        // 4. Find the hovered button (target is locked while frozen)
        Vector3 endPoint = smoothedOrigin + smoothedDirection * rayLength;
        Button hitButton = FindTarget(smoothedOrigin, smoothedDirection, ref endPoint);
        if (isFrozen && wasFrozen)
        {
            hitButton = currentHoveredButton;
            if (hitButton != null) endPoint = ClosestPointOnButton(hitButton, smoothedOrigin, smoothedDirection, endPoint);
        }
        else if (isFrozen && hitButton == null && lastHoveredButton != null && Time.time - lastHoveredTime <= hoverMemorySeconds)
        {
            // The ray slipped off the button in the moment the pinch began: keep the button that was just hovered.
            hitButton = lastHoveredButton;
            endPoint = ClosestPointOnButton(hitButton, smoothedOrigin, smoothedDirection, endPoint);
        }

        lineRenderer.enabled = true;
        lineRenderer.SetPosition(0, smoothedOrigin);
        lineRenderer.SetPosition(1, endPoint);
        lineRenderer.material.color = hitButton != null ? Color.green : IdleColor;

        // 5. Hover highlight
        if (hitButton != currentHoveredButton)
        {
            ClearHover();
            currentHoveredButton = hitButton;
            if (currentHoveredButton != null && EventSystem.current != null)
            {
                ExecuteEvents.Execute(currentHoveredButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            }
        }
        if (currentHoveredButton != null)
        {
            lastHoveredButton = currentHoveredButton;
            lastHoveredTime = Time.time;
        }

        // 6. Click once per pinch (hysteresis: press at pressStrength, re-arm below releaseStrength)
        if (!isPressed && pinchHeld)
        {
            isPressed = true;
            if (currentHoveredButton != null && currentHoveredButton.isActiveAndEnabled && currentHoveredButton.interactable)
            {
                currentHoveredButton.onClick.Invoke();
            }
        }
        else if (isPressed && !pinchHeld && pinchStrength < releaseStrength)
        {
            isPressed = false;
        }
    }

    /// <summary>World-space ray from the system pointer pose, falling back to index-finger bones / the hand / controller.</summary>
    private bool TryGetRawRay(bool handTracked, out Vector3 origin, out Vector3 direction)
    {
        origin = Vector3.zero;
        direction = Vector3.forward;

        if (handTracked)
        {
            if (rightHand.IsPointerPoseValid && rightHand.PointerPose != null)
            {
                // PointerPose has no parent, so its local pose is in tracking-space coordinates.
                Transform pp = rightHand.PointerPose;
                if (pp.parent == null && trackingSpace != null)
                {
                    origin = trackingSpace.TransformPoint(pp.localPosition);
                    direction = trackingSpace.TransformDirection(pp.localRotation * Vector3.forward);
                }
                else
                {
                    origin = pp.position;
                    direction = pp.forward;
                }
                return IsValidOrigin(origin, direction);
            }

            UpdateBoneReferences();
            if (indexProximalTransform != null)
            {
                origin = indexProximalTransform.position;
                direction = indexTipTransform != null
                    ? (indexTipTransform.position - indexProximalTransform.position).normalized
                    : indexProximalTransform.forward;
                return IsValidOrigin(origin, direction);
            }

            origin = rightHand.transform.position;
            direction = rightHand.transform.forward;
            return IsValidOrigin(origin, direction);
        }

        if (OVRInput.IsControllerConnected(OVRInput.Controller.RTouch))
        {
            origin = transform.position;
            direction = transform.forward;
            return IsValidOrigin(origin, direction);
        }
        return false;
    }

    // Never emit the ray from the floor, (0,0,0), or an untracked pose
    private static bool IsValidOrigin(Vector3 origin, Vector3 direction)
    {
        return origin.y >= 0.35f && origin.sqrMagnitude >= 0.05f && direction.sqrMagnitude > 0.001f;
    }

    /// <summary>Button the ray hits directly, or the one closest to the ray within snapAngleDegrees.</summary>
    private Button FindTarget(Vector3 origin, Vector3 direction, ref Vector3 endPoint)
    {
        // Direct hit: nearest button collider along the ray (other colliders, e.g. the instructor, don't block it)
        Button best = null;
        float bestDistance = float.MaxValue;
        float nearestAny = float.MaxValue;
        var hits = Physics.RaycastAll(origin, direction, rayLength, ~0, QueryTriggerInteraction.Collide);
        foreach (var hit in hits)
        {
            nearestAny = Mathf.Min(nearestAny, hit.distance);
            var button = hit.collider.GetComponentInParent<Button>();
            if (button != null && button.isActiveAndEnabled && hit.distance < bestDistance)
            {
                best = button;
                bestDistance = hit.distance;
            }
        }
        if (best != null)
        {
            endPoint = origin + direction * bestDistance;
            return best;
        }
        if (nearestAny < float.MaxValue) endPoint = origin + direction * nearestAny;

        // Near miss: snap to the button whose collider is within a small angle of the ray
        RefreshButtonCache();
        float bestAngle = snapAngleDegrees;
        foreach (var button in buttonCache)
        {
            if (button == null || !button.isActiveAndEnabled) continue;
            var col = button.GetComponent<Collider>();
            if (col == null || !col.enabled) continue;
            Vector3 along = col.bounds.center - origin;
            float t = Vector3.Dot(along, direction);
            if (t <= 0f || t > rayLength) continue;
            Vector3 closest = col.ClosestPoint(origin + direction * t);
            float angle = Vector3.Angle(direction, closest - origin);
            if (angle < bestAngle)
            {
                bestAngle = angle;
                best = button;
                endPoint = closest;
            }
        }
        return best;
    }

    private Vector3 ClosestPointOnButton(Button button, Vector3 origin, Vector3 direction, Vector3 fallback)
    {
        var col = button != null ? button.GetComponent<Collider>() : null;
        if (col == null) return fallback;
        float t = Mathf.Max(0f, Vector3.Dot(col.bounds.center - origin, direction));
        return col.ClosestPoint(origin + direction * t);
    }

    private void RefreshButtonCache()
    {
        if (Time.unscaledTime - buttonCacheTime < 0.5f) return;
        buttonCacheTime = Time.unscaledTime;
        buttonCache.Clear();
        foreach (var b in FindObjectsByType<Button>(FindObjectsSortMode.None))
        {
            if (b.GetComponent<Collider>() != null) buttonCache.Add(b);
        }
    }

    private void UpdateBoneReferences()
    {
        if (indexTipTransform != null) return;

        if (rightSkeleton == null && rightHand != null)
        {
            rightSkeleton = rightHand.GetComponent<OVRSkeleton>();
        }

        if (rightSkeleton != null && rightSkeleton.IsInitialized)
        {
            foreach (var b in rightSkeleton.Bones)
            {
                if (b.Id == OVRSkeleton.BoneId.Hand_IndexTip)
                {
                    indexTipTransform = b.Transform;
                }
                else if (b.Id == OVRSkeleton.BoneId.Hand_Index1 || b.Id == OVRSkeleton.BoneId.Hand_Index2)
                {
                    indexProximalTransform = b.Transform;
                }
            }
        }
    }

    private void ClearHover()
    {
        if (currentHoveredButton != null && EventSystem.current != null)
        {
            ExecuteEvents.Execute(currentHoveredButton.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
        }
        currentHoveredButton = null;
    }
}
