using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// One per location scene: the player's standing point (origin of the horizon mask), the telescope stand and the
    /// bench/desk research spot. The graybox geometry is built so that, from <see cref="EyePosition"/>, its roofline
    /// follows Location.HorizonMaskDeg.
    /// </summary>
    public sealed class LocationRig : MonoBehaviour
    {
        public const float EyeHeight = 1.7f;

        [SerializeField] private Transform standingPoint;
        [SerializeField] private Transform telescopeStand;
        [SerializeField] private Transform researchSpot;

        public Transform StandingPoint => standingPoint;
        public Transform TelescopeStand => telescopeStand;
        public Transform ResearchSpot => researchSpot;

        public Vector3 EyePosition => standingPoint.position + Vector3.up * EyeHeight;

        public void Configure(Transform standing, Transform scope, Transform research)
        {
            standingPoint = standing; telescopeStand = scope; researchSpot = research;
        }
    }
}
