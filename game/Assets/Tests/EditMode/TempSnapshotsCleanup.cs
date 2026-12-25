using System.IO;
using NUnit.Framework;
using StarDiscovery.Game;

namespace StarDiscovery.Tests
{
    /// <summary>
    /// Fixtures whose temp save sits straight in the temp folder write their look pictures to %TEMP%\snapshots (beside
    /// that save). After the whole run that folder goes, so no pictures pile up there.
    /// </summary>
    [SetUpFixture]
    public class TempSnapshotsCleanup
    {
        /// <summary>The temp folder's snapshots folder (the fixtures' pictures).</summary>
        public static string Folder => Path.Combine(Path.GetTempPath(), Snapshots.FolderName);

        [OneTimeTearDown]
        public void DeleteTempSnapshots()
        {
            try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
            catch (IOException) { }
            catch (System.UnauthorizedAccessException) { }
        }
    }
}
