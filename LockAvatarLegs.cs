using UnityEngine;

[RequireComponent(typeof(Animator))]
public class LockAvatarLegs : MonoBehaviour
{
    public bool lockLegs = true;
    private Animator anim;
    private Transform hips, lUpper, rUpper, lLower, rLower;
    private Quaternion hipsRest, lUpperRest, rUpperRest, lLowerRest, rLowerRest;
    private bool initialized;

    void Start()
    {
        anim = GetComponent<Animator>();
        if (anim != null && anim.isHuman)
        {
            hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            lUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rUpper = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            lLower = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            rLower = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg);

            if (hips) hipsRest = hips.localRotation;
            if (lUpper) lUpperRest = lUpper.localRotation;
            if (rUpper) rUpperRest = rUpper.localRotation;
            if (lLower) lLowerRest = lLower.localRotation;
            if (rLower) rLowerRest = rLower.localRotation;
            initialized = true;
        }
    }

    void LateUpdate()
    {
        if (!lockLegs || !initialized) return;

        if (hips) hips.localRotation = hipsRest;
        if (lUpper) lUpper.localRotation = lUpperRest;
        if (rUpper) rUpper.localRotation = rUpperRest;
        if (lLower) lLower.localRotation = lLowerRest;
        if (rLower) rLower.localRotation = rLowerRest;
    }
}