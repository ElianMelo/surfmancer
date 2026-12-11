using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// A body of water (visual: Stylized Water 3 object as a child). The trigger box covers the water volume;
    /// its top sits just above the surface. Touching it refills every ice charge.
    /// The transform's Y is the water surface height.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class WaterBody : MonoBehaviour
    {
        public float SurfaceY => transform.position.y;

        void Reset()
        {
            var box = GetComponent<BoxCollider>();
            box.isTrigger = true;
        }

        void OnTriggerEnter(Collider other)
        {
            var surfer = other.GetComponentInParent<SurferController>();
            if (surfer == null) return;
            surfer.EnterWater(this);

            var builder = surfer.GetComponent<IceTrackBuilder>();
            if (builder != null && builder.charges < builder.maxCharges)
            {
                builder.RefillCharges();
                SurfGame.Notify("CHARGES REFILLED", new Color(0.45f, 0.9f, 1f));
            }

            Vector3 p = surfer.transform.position;
            p.y = SurfaceY;
            SurfFX.Instance?.Splash(p, surfer.Speed);
        }

        void OnTriggerExit(Collider other)
        {
            var surfer = other.GetComponentInParent<SurferController>();
            if (surfer != null) surfer.ExitWater(this);
        }
    }
}
