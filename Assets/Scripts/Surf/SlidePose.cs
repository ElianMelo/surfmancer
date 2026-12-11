using System;
using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Procedural sliding stance for the jointed surfer figure (no animation clips needed).
    /// Each joint blends between a relaxed "stand" rotation and the "slide" rotation:
    /// a deep crouch, front knee bent, back leg trailing, lead arm forward and trailing arm thrown back.
    /// The crouch deepens with speed while riding ice, and the feet are kept on the collider's base.
    /// </summary>
    public class SlidePose : MonoBehaviour
    {
        [Serializable]
        public class Joint
        {
            public string name;
            public Transform bone;
            public Vector3 stand;
            public Vector3 slide;
        }

        public SurferController surfer;
        public Transform hips;
        public Transform leftFoot;
        public Transform rightFoot;
        [Tooltip("Local Y (in this visual root's space) where the soles should rest.")]
        public float soleHeight = -0.9f;
        public Joint[] joints = Array.Empty<Joint>();

        [Header("Feel")]
        public float rideCrouch = 1f;
        public float airCrouch = 0.55f;
        public float groundCrouch = 0.25f;
        public float speedForDeepest = 50f;
        public float blendSpeed = 6f;
        public float sway = 2.5f;

        float crouch;
        Vector3 hipsBase;

        void Start()
        {
            if (hips != null) hipsBase = hips.localPosition;
        }

        void LateUpdate()
        {
            float target = groundCrouch;
            if (surfer != null)
            {
                switch (surfer.State)
                {
                    case SurferController.MoveState.Ride:
                        target = Mathf.Lerp(0.75f, rideCrouch, Mathf.Clamp01(surfer.Speed / speedForDeepest));
                        break;
                    case SurferController.MoveState.Air:
                    case SurferController.MoveState.Water:
                        target = airCrouch;
                        break;
                }
            }
            crouch = Mathf.Lerp(crouch, target, 1f - Mathf.Exp(-blendSpeed * Time.deltaTime));

            float wobble = Mathf.Sin(Time.time * 3.1f) * sway * crouch;
            foreach (var j in joints)
            {
                if (j.bone == null) continue;
                Vector3 e = Vector3.Lerp(j.stand, j.slide, crouch);
                j.bone.localRotation = Quaternion.Euler(e.x + wobble * 0.3f, e.y, e.z + wobble * 0.2f);
            }

            GroundFeet();
        }

        // Drop the hips so the lowest foot sits on the capsule base.
        void GroundFeet()
        {
            if (hips == null || leftFoot == null || rightFoot == null) return;
            hips.localPosition = hipsBase;
            Transform root = transform; // the visual root: its local up follows the track when banking
            float lowest = Mathf.Min(root.InverseTransformPoint(leftFoot.position).y, root.InverseTransformPoint(rightFoot.position).y);
            float offset = soleHeight - lowest;
            Vector3 lift = root.TransformVector(new Vector3(0f, offset, 0f));
            hips.position += lift;
        }
    }
}
