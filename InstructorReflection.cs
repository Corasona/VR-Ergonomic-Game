using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shows the ShadowInstructor's front in the mirror, next to the UserMirrorAvatar.
///
/// The mirror (PlanarReflection) is a camera behind the MirrorQuad looking back into the room, so it sees the
/// back of anything that faces the user. This script builds a copy of the instructor's model on the MirrorOnly
/// layer (invisible to the player's camera), turns it to face the mirror camera, places it beside the user's
/// avatar and copies the real instructor's pose onto it every frame. It also shares the instructor's materials,
/// so pose-match feedback (outline colour) shows on the reflection too.
///
/// Hide the real instructor from the mirror camera with PlanarReflection's "Hide In Reflection" list.
/// </summary>
[DefaultExecutionOrder(10000)] // after the Animator and LockAvatarLegs have posed the instructor
public class InstructorReflection : MonoBehaviour
{
    [Tooltip("The real instructor (root with the Animator), e.g. ShadowInstructor.")]
    public Transform sourceInstructor;
    [Tooltip("The reflection copy is placed relative to this, e.g. UserMirrorAvatar.")]
    public Transform placeNextTo;
    [Tooltip("Where the instructor's hips go, relative to the user avatar's hips (world space). Its feet are put on the same ground as the avatar's. The mirror shows world +X on the viewer's left, so negative X puts the instructor on the viewer's right.")]
    public Vector3 offset = new Vector3(-0.75f, 0f, 0f);
    [Tooltip("Yaw that faces the mirror camera. 0 faces +Z, the way the mirror camera looks back at the room.")]
    public float facingYaw = 0f;
    [Tooltip("Layer the copy is drawn on: one the mirror camera renders and the player's camera does not.")]
    public string reflectionLayer = "MirrorOnly";
    [Tooltip("The copy stands at the real instructor's height plus this (metres) while the instructor sits: how much higher the stone slab is under the copy's seated feet than under the real instructor's.")]
    public float seatedSlabHeightDifference = 0.04f;
    [Tooltip("The same while the instructor stands (its standing feet are on a lower part of the slab).")]
    public float standingSlabHeightDifference = 0f;

    private Transform cloneRoot;
    private Animator sourceAnimator, avatarAnimator;
    private Vector3 rootPosition;
    private bool placed;
    private readonly List<Transform> sourceBones = new List<Transform>();
    private readonly List<Transform> cloneBones = new List<Transform>();
    private readonly List<Renderer> sourceRenderers = new List<Renderer>();
    private readonly List<Renderer> cloneRenderers = new List<Renderer>();

    void Start()
    {
        if (sourceInstructor == null)
        {
            var found = GameObject.Find("ShadowInstructor");
            if (found != null) sourceInstructor = found.transform;
        }
        if (placeNextTo == null)
        {
            var found = GameObject.Find("UserMirrorAvatar");
            if (found != null) placeNextTo = found.transform;
        }
        if (sourceInstructor == null)
        {
            Debug.LogWarning("InstructorReflection: no source instructor assigned or found.", this);
            enabled = false;
            return;
        }
        sourceAnimator = sourceInstructor.GetComponentInChildren<Animator>();
        if (placeNextTo != null) avatarAnimator = placeNextTo.GetComponentInChildren<Animator>();
        BuildClone();
    }

    void BuildClone()
    {
        int layer = LayerMask.NameToLayer(reflectionLayer);
        if (layer < 0) Debug.LogWarning($"InstructorReflection: layer '{reflectionLayer}' does not exist.", this);

        cloneRoot = new GameObject(sourceInstructor.name + " (Mirror Reflection)").transform;
        cloneRoot.SetParent(transform, false);

        // Copy only the model children (mesh + skeleton): no Animator controller, colliders or gameplay scripts.
        foreach (Transform child in sourceInstructor)
        {
            var copy = Instantiate(child.gameObject, cloneRoot, false);
            copy.name = child.name;
            CollectPairs(child, copy.transform);
        }

        foreach (var t in cloneRoot.GetComponentsInChildren<Transform>(true))
        {
            if (layer >= 0) t.gameObject.layer = layer;
            // The copy is posed by this script; anything else on it would fight the pose or duplicate gameplay.
            foreach (var behaviour in t.GetComponents<Behaviour>()) behaviour.enabled = false;
            foreach (var col in t.GetComponents<Collider>()) col.enabled = false;
        }

        foreach (var r in sourceInstructor.GetComponentsInChildren<Renderer>(true))
        {
            var match = FindCounterpart(r.transform);
            var cloneRenderer = match != null ? match.GetComponent<Renderer>() : null;
            if (cloneRenderer == null) continue;
            if (cloneRenderer is SkinnedMeshRenderer skinned) skinned.updateWhenOffscreen = true;
            sourceRenderers.Add(r);
            cloneRenderers.Add(cloneRenderer);
        }
    }

    void CollectPairs(Transform source, Transform clone)
    {
        sourceBones.Add(source);
        cloneBones.Add(clone);
        int n = Mathf.Min(source.childCount, clone.childCount);
        for (int i = 0; i < n; i++) CollectPairs(source.GetChild(i), clone.GetChild(i));
    }

    Transform FindCounterpart(Transform source)
    {
        int i = sourceBones.IndexOf(source);
        return i >= 0 ? cloneBones[i] : null;
    }

    // 1 while the instructor sits, 0 while it stands, in between while it changes pose. Read from how high its hips are
    // above its root: standing about 0.06 to 0.25 (lowest in the hip hinge), seated about -0.21 to -0.17.
    float SeatedAmount()
    {
        if (sourceAnimator == null || !sourceAnimator.isHuman) return 0f;
        Transform hips = sourceAnimator.GetBoneTransform(HumanBodyBones.Hips);
        if (hips == null) return 0f;
        return Mathf.InverseLerp(0.03f, -0.10f, hips.position.y - sourceInstructor.position.y);
    }

    void LateUpdate()
    {
        if (cloneRoot == null || sourceInstructor == null) return;

        bool visible = sourceInstructor.gameObject.activeInHierarchy;
        if (cloneRoot.gameObject.activeSelf != visible) cloneRoot.gameObject.SetActive(visible);
        if (!visible) return;

        // Facing the mirror camera, at the instructor's scale. The position is fixed once the body is lined up.
        if (!placed) rootPosition = (placeNextTo != null ? placeNextTo.position : sourceInstructor.position) + offset;
        // Height follows the real instructor, whose animations keep its feet on the slab (seated and standing).
        rootPosition.y = sourceInstructor.position.y + Mathf.Lerp(standingSlabHeightDifference, seatedSlabHeightDifference, SeatedAmount());
        cloneRoot.SetPositionAndRotation(rootPosition, Quaternion.Euler(0f, facingYaw, 0f));
        cloneRoot.localScale = sourceInstructor.lossyScale;

        // Pose: copy every bone's local transform from the real instructor.
        for (int i = 0; i < sourceBones.Count; i++)
        {
            var s = sourceBones[i];
            var c = cloneBones[i];
            if (s == null || c == null) continue;
            c.SetLocalPositionAndRotation(s.localPosition, s.localRotation);
            c.localScale = s.localScale;
            if (c.gameObject.activeSelf != s.gameObject.activeSelf) c.gameObject.SetActive(s.gameObject.activeSelf);
        }

        // Appearance: share the instructor's live materials and visibility.
        for (int i = 0; i < sourceRenderers.Count; i++)
        {
            var s = sourceRenderers[i];
            var c = cloneRenderers[i];
            if (s == null || c == null) continue;
            c.enabled = s.enabled;
            if (c.sharedMaterial != s.sharedMaterial) c.sharedMaterials = s.sharedMaterials;
        }

        if (!placed) LineUpWithAvatar();
    }

    // Runs once, on the first posed frame: the instructor's model sits well off its root object, so move the
    // copy until its hips are beside the avatar's hips. Its height is not taken from the avatar: it follows the
    // real instructor (see LateUpdate), so the instructor's own hip and foot movement (hinges, calf raises) shows.
    void LineUpWithAvatar()
    {
        placed = true;
        if (sourceAnimator == null || !sourceAnimator.isHuman) return;

        Transform hips = FindCounterpart(sourceAnimator.GetBoneTransform(HumanBodyBones.Hips));
        Transform footL = FindCounterpart(sourceAnimator.GetBoneTransform(HumanBodyBones.LeftFoot));
        Transform footR = FindCounterpart(sourceAnimator.GetBoneTransform(HumanBodyBones.RightFoot));
        if (hips == null || footL == null || footR == null) return;

        Vector3 targetHips = avatarAnimator != null && avatarAnimator.isHuman
            ? avatarAnimator.GetBoneTransform(HumanBodyBones.Hips).position + offset
            : rootPosition;

        rootPosition += new Vector3(targetHips.x - hips.position.x, 0f, targetHips.z - hips.position.z);
        cloneRoot.position = rootPosition;
    }

    void OnDestroy()
    {
        if (cloneRoot != null) Destroy(cloneRoot.gameObject);
    }
}
