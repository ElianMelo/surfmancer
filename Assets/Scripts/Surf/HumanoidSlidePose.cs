using System;
using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Applies the sliding stance to any model imported with Animation Type = Humanoid, through Unity's
    /// muscle system (HumanPoseHandler), so it works with any humanoid rig without an animation clip.
    /// Put it on the model's root next to its Animator (the Animator needs a valid Humanoid Avatar).
    /// Muscle values are -1..1; names are Unity's muscle names (see HumanTrait.MuscleName).
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class HumanoidSlidePose : MonoBehaviour
    {
        [Serializable]
        public struct Muscle
        {
            public string name;
            public float value;
            public Muscle(string name, float value) { this.name = name; this.value = value; }
        }

        public SurferController surfer;
        [Range(0f, 1f)] public float weight = 1f;
        public float blendSpeed = 6f;
        [Tooltip("Slide-pose weight while standing on normal ground (0 = play the idle animation untouched).")]
        [Range(0f, 1f)] public float groundWeight = 0f;
        [Tooltip("Lower the hips after posing so the feet stay where the animation put them (no floating when crouched).")]
        public bool groundFeet = true;

        // Values are absolute muscle targets. Reference points for a Mixamo-style humanoid: a straight standing leg is
        // roughly Upper Leg Front-Back 0.6 / Lower Leg Stretch 1; lower Front-Back swings the thigh forward, lower
        // Stretch bends the knee. The hips keep the idle's own facing, which gives a side-on board stance.
        public Muscle[] slide =
        {
            new Muscle("Spine Front-Back", 0.3f),
            new Muscle("Chest Front-Back", 0.15f),
            new Muscle("Head Nod Down-Up", -0.2f),
            // front (right) leg: thigh forward, knee bent
            new Muscle("Right Upper Leg Front-Back", 0.05f),
            new Muscle("Right Upper Leg In-Out", 0.3f),
            new Muscle("Right Upper Leg Twist In-Out", 0f),
            new Muscle("Right Lower Leg Stretch", 0.15f),
            new Muscle("Right Foot Up-Down", -0.9f),
            // back (left) leg: slightly behind, knee bent
            new Muscle("Left Upper Leg Front-Back", 0.25f),
            new Muscle("Left Upper Leg In-Out", 0.3f),
            new Muscle("Left Upper Leg Twist In-Out", 0f),
            new Muscle("Left Lower Leg Stretch", 0.15f),
            new Muscle("Left Foot Up-Down", -1f),
            // lead (right) arm reaching forward
            new Muscle("Right Arm Front-Back", 0.6f),
            new Muscle("Right Arm Down-Up", 0f),
            new Muscle("Right Forearm Stretch", 0.8f),
            // trailing (left) arm back and out for balance
            new Muscle("Left Arm Front-Back", -0.3f),
            new Muscle("Left Arm Down-Up", 0.2f),
            new Muscle("Left Forearm Stretch", 0.85f),
        };

        Animator animator;
        HumanPoseHandler handler;
        HumanPose pose;
        int[] indices;
        float current;
        Transform hips, leftFoot, rightFoot;

        void Start()
        {
            animator = GetComponent<Animator>();
            if (animator.avatar == null || !animator.avatar.isHuman)
            {
                Debug.LogWarning($"[Surfmancer] {name}: HumanoidSlidePose needs a Humanoid Avatar.", this);
                enabled = false;
                return;
            }

            handler = new HumanPoseHandler(animator.avatar, transform);
            indices = new int[slide.Length];
            for (int i = 0; i < slide.Length; i++)
                indices[i] = Array.IndexOf(HumanTrait.MuscleName, slide[i].name);

            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftToes) ?? animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightFoot = animator.GetBoneTransform(HumanBodyBones.RightToes) ?? animator.GetBoneTransform(HumanBodyBones.RightFoot);
        }

        float LowestFoot() => Mathf.Min(transform.InverseTransformPoint(leftFoot.position).y,
                                        transform.InverseTransformPoint(rightFoot.position).y);

        void OnDestroy() => handler?.Dispose();

        void LateUpdate()
        {
            if (handler == null) return;

            float target = weight;
            if (surfer != null && surfer.State == SurferController.MoveState.Ground) target *= groundWeight;
            current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-blendSpeed * Time.deltaTime));

            bool ground = groundFeet && hips != null && leftFoot != null && rightFoot != null;
            float footBefore = ground ? LowestFoot() : 0f;

            handler.GetHumanPose(ref pose);
            Vector3 bodyPos = pose.bodyPosition;
            Quaternion bodyRot = pose.bodyRotation;
            for (int i = 0; i < slide.Length; i++)
            {
                int m = indices[i];
                if (m < 0) continue;
                pose.muscles[m] = Mathf.Lerp(pose.muscles[m], slide[i].value, current);
            }
            pose.bodyPosition = bodyPos;
            pose.bodyRotation = bodyRot;
            handler.SetHumanPose(ref pose);

            if (ground)
                hips.position += transform.TransformVector(new Vector3(0f, footBefore - LowestFoot(), 0f));
        }
    }
}
