using System;
using System.IO;
using System.Text;

namespace VpnDesk
{
    internal static class ScanRequests
    {
        public static string Enqueue(string appRoot, string folder)
        {
            var full = Path.GetFullPath(folder);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
            var directory = Path.Combine(appRoot, "data", "scan-requests"); Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".request");
            var temp = path + ".tmp"; File.WriteAllText(temp, full, Encoding.UTF8); File.Move(temp, path); return path;
        }
        public static string[] Pending(string appRoot)
        {
            var directory = Path.Combine(appRoot, "data", "scan-requests");
            return Directory.Exists(directory) ? Directory.GetFiles(directory, "*.request") : new string[0];
        }
    }
}
