using System;
using System.IO;
using Microsoft.AspNetCore.Hosting;

namespace CentralLicenceApp.Helpers
{
    /// <summary>Checks for files stored under wwwroot (uploads such as signatures, logos).</summary>
    public static class WebFile
    {
        /// <summary>
        /// True when <paramref name="webPath"/> (e.g. "/uploads/signatures/x.jpg" or "~/uploads/...")
        /// points to an existing file inside wwwroot. Used to avoid broken images when the database
        /// has a path but the file is not on this server (the database is shared, uploads are not).
        /// </summary>
        public static bool Exists(IWebHostEnvironment env, string? webPath)
        {
            if (string.IsNullOrWhiteSpace(webPath) || string.IsNullOrEmpty(env.WebRootPath)) return false;

            var relative = webPath.Trim().TrimStart('~').Split('?', '#')[0].TrimStart('/', '\\');
            if (relative.Length == 0) return false;

            var root = Path.GetFullPath(env.WebRootPath);
            var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

            // Stay inside wwwroot.
            var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            return full.StartsWith(rootWithSep, StringComparison.Ordinal) && File.Exists(full);
        }
    }
}
