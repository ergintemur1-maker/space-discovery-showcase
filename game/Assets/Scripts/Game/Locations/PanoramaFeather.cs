using UnityEngine;

namespace StarDiscovery.Game.Locations
{
    /// <summary>
    /// The flat ring that feathers the 3D cobble disc's edge into the panorama (shader StarDiscovery/PanoramaFeather,
    /// textures and weights pushed by PanoramaRig like its own). Sits at the disc centre (the Foreground root),
    /// <see cref="Lift"/> above the disc, from <see cref="InnerRadius"/> to <see cref="OuterRadius"/>; the material's
    /// _FeatherInner/_FeatherOuter set where its alpha goes from 0 to 1. The mesh is built at run time (not saved).
    /// Why: by day and dusk the disc is lit by the realtime Sun and a flat sky ambient, the panorama by Cycles (its own
    /// Sun position, shadows, sky). Their means match at the edge, but direction by direction they differ by up to
    /// ~30 %, which read as a ring; fading over ~0.75 m hides it.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PanoramaFeather : MonoBehaviour
    {
        public const float InnerRadius = 3.1f;
        /// <summary>A little past the disc (r 4.0): over the panorama the ring draws the panorama itself.</summary>
        public const float OuterRadius = 4.05f;
        /// <summary>Above the disc top (the disc lies at y 0.012 over the Foreground root).</summary>
        public const float Lift = 0.014f;
        public const int Segments = 360;
        public const int Rings = 4;

        private Mesh _mesh;

        /// <summary>The ring this component built and owns (null while disabled).</summary>
        public Mesh RingMesh => _mesh;

        private void OnEnable()
        {
            if (_mesh == null)
            {
                _mesh = Build();
                _mesh.hideFlags = HideFlags.DontSave;
            }
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        // Freed on disable, not only on destroy: a script reload disables every component and then enables it again
        // with its non-serialized fields cleared, so a ring kept until OnDestroy was orphaned (DontSave, never
        // unloaded) and a new one built on every reload.
        private void OnDisable()
        {
            if (_mesh == null) return;
            var mf = GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh == _mesh) mf.sharedMesh = null;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
            _mesh = null;
        }

        /// <summary>The ring in local space (centre at the origin, y = Lift), upward facing.</summary>
        public static Mesh Build()
        {
            int cols = Segments + 1, rows = Rings + 1;
            var v = new Vector3[cols * rows];
            var n = new Vector3[v.Length];
            for (int r = 0; r < rows; r++)
            {
                float rad = Mathf.Lerp(InnerRadius, OuterRadius, (float)r / Rings);
                for (int s = 0; s < cols; s++)
                {
                    float a = 2f * Mathf.PI * s / Segments;
                    v[r * cols + s] = new Vector3(rad * Mathf.Sin(a), Lift, rad * Mathf.Cos(a));
                    n[r * cols + s] = Vector3.up;
                }
            }
            var t = new int[Segments * Rings * 6];
            int k = 0;
            for (int r = 0; r < Rings; r++)
                for (int s = 0; s < Segments; s++)
                {
                    int i0 = r * cols + s, i1 = i0 + 1, i2 = i0 + cols, i3 = i2 + 1;
                    // clockwise seen from above (Unity front faces)
                    t[k++] = i0; t[k++] = i1; t[k++] = i2;
                    t[k++] = i1; t[k++] = i3; t[k++] = i2;
                }
            var m = new Mesh { name = "PanoramaFeatherRing" };
            m.vertices = v;
            m.normals = n;
            m.triangles = t;
            m.RecalculateBounds();
            return m;
        }
    }
}
