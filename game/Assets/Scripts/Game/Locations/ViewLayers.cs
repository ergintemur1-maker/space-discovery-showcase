using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// Which camera sees what (user layers in TagManager):
    /// - Panorama: the street panorama sphere as the naked eye sees it (StarDiscovery/Panorama). Naked eye only.
    /// - PanoramaScope: the same panorama drawn for the telescope (StarDiscovery/PanoramaScope: defocus blur from the
    ///   depth map, high-res tower inset). Telescope only.
    /// - RooflineOnly: the hidden roofline mesh (a soft dark edge built from the horizon mask). Telescope only, and only
    ///   where the location has no panorama; with a panorama it stays as the rules' twin (collider, tests), undrawn.
    /// - Foreground: the real 3D bench, notebook, near lamp and cobbles. Naked eye only (they are below the telescope's
    ///   field anyway; a bench in it would be a giant blur).
    /// Everything else (sky dome, stars, planets, overlays) stays on Default and is seen by both.
    /// </summary>
    public static class ViewLayers
    {
        public const string Panorama = "Panorama";
        public const string PanoramaScope = "PanoramaScope";
        public const string RooflineOnly = "RooflineOnly";
        public const string Foreground = "Foreground";

        /// <summary>Bit for a named layer, 0 if the layer is not defined.</summary>
        public static int Bit(string name)
        {
            int l = LayerMask.NameToLayer(name);
            return l < 0 ? 0 : 1 << l;
        }

        /// <summary>Naked-eye camera: everything but the telescope-only layers.</summary>
        public static int NakedMask => ~(Bit(RooflineOnly) | Bit(PanoramaScope));

        /// <summary>
        /// Finder / eyepiece camera: never the naked-eye panorama or the foreground. With a panorama the telescope
        /// panorama shows the roofs (RooflineOnly culled); without one the roofline ring does.
        /// </summary>
        public static int ScopeMask(bool panorama) =>
            ~(Bit(Panorama) | Bit(Foreground) | (panorama ? Bit(RooflineOnly) : Bit(PanoramaScope)));
    }
}
