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

        public Muscle[] slide =
        {
            new Muscle("Spine Front-Back", 0.35f),
            new Muscle("Chest Front-Back", 0.25f),
            new Muscle("Spine Twist Left-Right", 0.25f),
            new Muscle("Head Nod Down-Up", -0.3f),
            // front (right) leg: thigh forward, knee deeply bent
            new Muscle("Right Upper Leg Front-Back", 0.65f),
            new Muscle("Right Lower Leg Stretch", -0.85f),
            new Muscle("Right Foot Up-Down", 0.2f),
            // back (left) leg: trailing behind, slightly bent
            new Muscle("Left Upper Leg Front-Back", -0.35f),
            new Muscle("Left Upper Leg In-Out", 0.25f),
            new Muscle("Left Lower Leg Stretch", -0.35f),
            // lead (right) arm reaching forward
            new Muscle("Right Arm Front-Back", 0.7f),
            new Muscle("Right Arm Down-Up", 0.2f),
            new Muscle("Right Forearm Stretch", 0.6f),
            // trailing (left) arm thrown back and up
            new Muscle("Left Arm Front-Back", -0.6f),
            new Muscle("Left Arm Down-Up", 0.6f),
            new Muscle("Left Forearm Stretch", 0.8f),
            // open hands
            new Muscle("Left Hand In-Out", 0.3f),
            new Muscle("Right Hand In-Out", 0.3f),
        };

        Animator animator;
        HumanPoseHandler handler;
        HumanPose pose;
        int[] indices;
        float current;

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
        }

        void OnDestroy() => handler?.Dispose();

        void LateUpdate()
        {
            if (handler == null) return;

            float target = weight;
            if (surfer != null && surfer.State == SurferController.MoveState.Ground) target *= 0.3f;
            current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-blendSpeed * Time.deltaTime));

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
        }
    }
}
