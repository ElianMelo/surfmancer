using UnityEngine;

namespace Surfmancer
{
    /// <summary>
    /// Context-sensitive charges: inside this zone the surfer's max charges change (and refill).
    /// Leaving restores the builder's base max.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ChargeZone : MonoBehaviour
    {
        public string zoneName = "DEEP FREEZE";
        public int maxCharges = 5;
        public bool refillOnEnter = true;

        void OnTriggerEnter(Collider other)
        {
            var builder = other.GetComponentInParent<IceTrackBuilder>();
            if (builder == null) return;
            builder.SetMaxCharges(maxCharges, refillOnEnter);
            SurfGame.Notify($"{zoneName}: {maxCharges} CHARGES", new Color(0.6f, 0.75f, 1f));
        }

        void OnTriggerExit(Collider other)
        {
            var builder = other.GetComponentInParent<IceTrackBuilder>();
            if (builder == null) return;
            builder.SetMaxCharges(builder.baseMaxCharges, false);
            SurfGame.Notify($"LEFT {zoneName}", new Color(0.6f, 0.75f, 1f));
        }
    }
}
