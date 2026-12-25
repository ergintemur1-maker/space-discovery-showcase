using System.Text;
using NUnit.Framework;
using StarDiscovery.Core;
using StarDiscovery.Game.Locations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Casts rays from the eye of each graybox scene and compares the geometry's roofline to the horizon mask.
    /// Alqueva only: istanbul_street has the Galata panoramas (PanoramaTests; Task 8 adds RooflineTests there).
    /// </summary>
    public class GrayboxTests
    {
        public const double ToleranceDeg = 1.0;

        [TestCase("alqueva")]
        public void RooflineMatchesHorizonMask(string id)
        {
            string previous = EditorSceneManager.GetActiveScene().path;
            try
            {
                EditorSceneManager.OpenScene("Assets/Scenes/Loc_" + id + ".unity", OpenSceneMode.Single);
                var rig = Object.FindFirstObjectByType<LocationRig>();
                Assert.IsNotNull(rig, "No LocationRig in " + id);
                var loc = ContentDb.FromJson(Resources.Load<TextAsset>("Data/content").text).Location(id);
                Physics.SyncTransforms();
                Vector3 eye = rig.EyePosition;

                var sb = new StringBuilder(id + " (az: mask / geometry), every 1 degree" + "\n");
                int bad = 0;
                double maxDiff = 0.0;
                for (int az = 0; az < 360; az++)
                {
                    double mask = loc.MaskAltAt(az);
                    double geo = HighestBlockingAlt(eye, az);
                    double diff = System.Math.Abs(geo - mask);
                    if (diff > maxDiff) maxDiff = diff;
                    bool ok = diff <= ToleranceDeg;
                    if (!ok) bad++;
                    sb.AppendFormat("{0,3}: {1,5:0.00} / {2,5:0.00}{3}" + "\n", az, mask, geo, ok ? "" : "  <-- OUT");
                }
                sb.AppendFormat("max |geometry - mask| = {0:0.000}" + "\n", maxDiff);
                Debug.Log(sb.ToString());
                System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../Temp/graybox-" + id + ".txt"), sb.ToString());
                Assert.AreEqual(0, bad, sb.ToString());
            }
            finally
            {
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
            }
        }

        /// <summary>Highest elevation (degrees) at which a ray from the eye along azimuth az is blocked; 0 if none.</summary>
        public static double HighestBlockingAlt(Vector3 eye, double azDeg)
        {
            float az = (float)azDeg * Mathf.Deg2Rad;
            for (double alt = 60.0; alt >= 0.0; alt -= 0.05)
            {
                float a = (float)alt * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Sin(az) * Mathf.Cos(a), Mathf.Sin(a), Mathf.Cos(az) * Mathf.Cos(a));
                if (Physics.Raycast(eye, dir, 5000f, ~0, QueryTriggerInteraction.Ignore)) return alt;
            }
            return 0.0;
        }
    }
}
