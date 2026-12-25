using System;
using System.IO;

namespace StarDiscovery.Core.Tests
{
    public static class TestPaths
    {
        public static string RepoRoot { get; } = FindRepoRoot();

        public static string DataDir => Path.Combine(RepoRoot, "game", "Assets", "Resources", "Data");

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "game"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Repo root (folder containing game/) not found.");
        }
    }
}
