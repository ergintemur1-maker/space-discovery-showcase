using UnityEngine;

namespace StarDiscovery.Game.Sky
{
    /// <summary>
    /// UV sphere, radius 0.5, for equirectangular maps. Longitude 0 (u = 0.5) faces local -Z, east longitude +90
    /// (u = 0.75) is local +X, the north pole is local +Y. With LookRotation(observer-to-body, north) the near side
    /// (longitude 0) faces the observer with north up and east longitudes on the observer's right.
    /// </summary>
    public static class SphereMesh
    {
        public static Mesh Build(int rings, int segments, string name)
        {
            int cols = segments + 1, rows = rings + 1;
            var pos = new Vector3[rows * cols];
            var nrm = new Vector3[rows * cols];
            var uv = new Vector2[rows * cols];
            for (int r = 0; r < rows; r++)
            {
                float lat = Mathf.PI * ((float)r / rings - 0.5f);
                for (int j = 0; j < cols; j++)
                {
                    float lon = -Mathf.PI + 2f * Mathf.PI * j / segments;
                    var d = new Vector3(Mathf.Sin(lon) * Mathf.Cos(lat), Mathf.Sin(lat), -Mathf.Cos(lon) * Mathf.Cos(lat));
                    int v = r * cols + j;
                    pos[v] = d * 0.5f;
                    nrm[v] = d;
                    uv[v] = new Vector2((float)j / segments, (float)r / rings);
                }
            }
            var idx = new int[rings * segments * 6];
            int t = 0;
            for (int r = 0; r < rings; r++)
            {
                for (int j = 0; j < segments; j++)
                {
                    int a = r * cols + j, b = a + 1, c = a + cols, d = c + 1;
                    // Clockwise seen from outside (Unity front faces).
                    idx[t++] = a; idx[t++] = c; idx[t++] = d;
                    idx[t++] = a; idx[t++] = d; idx[t++] = b;
                }
            }
            var m = new Mesh { name = name };
            m.vertices = pos;
            m.normals = nrm;
            m.uv = uv;
            m.triangles = idx;
            m.RecalculateBounds();
            return m;
        }
    }
}
