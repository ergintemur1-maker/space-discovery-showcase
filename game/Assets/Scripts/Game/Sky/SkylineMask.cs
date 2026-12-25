using StarDiscovery.Core;
using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// Placeholder skyline: a dark ring around the eye whose top edge follows Location.MaskAltAt, so nothing below the
    /// horizon mask is drawn. Separate component so Task 17's real graybox buildings can replace it (just delete it).
    /// Sits inside the solar-body distance so it hides the Moon and planets too.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SkylineMask : MonoBehaviour
    {
        public const float Radius = 60f;
        public const float StepDeg = 2f;
        public const float BottomAltDeg = -30f;

        private Mesh _mesh;
        public string BuiltFor { get; private set; }

        public void Build(Location loc)
        {
            int n = Mathf.RoundToInt(360f / StepDeg);
            var pos = new Vector3[(n + 1) * 2];
            var idx = new int[n * 6];
            float bottom = Radius * Mathf.Tan(BottomAltDeg * Mathf.Deg2Rad);
            for (int i = 0; i <= n; i++)
            {
                float az = i * StepDeg;
                float alt = (float)loc.MaskAltAt(az);
                float a = az * Mathf.Deg2Rad;
                var h = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * Radius;
                pos[i * 2] = h + Vector3.up * bottom;
                pos[i * 2 + 1] = h + Vector3.up * (Radius * Mathf.Tan(alt * Mathf.Deg2Rad));
            }
            for (int i = 0; i < n; i++)
            {
                int b0 = i * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                int k = i * 6;
                idx[k] = b0; idx[k + 1] = t0; idx[k + 2] = t1;
                idx[k + 3] = b0; idx[k + 4] = t1; idx[k + 5] = b1;
            }
            if (_mesh == null) _mesh = new Mesh { name = "SkylineMask" };
            _mesh.Clear();
            _mesh.vertices = pos;
            _mesh.triangles = idx;
            _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            BuiltFor = loc.Id;
        }

        /// <summary>Keeps the ring centred on the eye (the mask is defined from the standing point).</summary>
        public void Follow(Vector3 eye) => transform.SetPositionAndRotation(eye, Quaternion.identity);

        private void OnDestroy()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
        }
    }
}
