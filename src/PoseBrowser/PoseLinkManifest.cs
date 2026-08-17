using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Sidecar manifest for pose link folders: <c>_pose_links.json</c> next to a library folder.
    /// Lists library-relative paths that appear as links (edits hit the original file).
    /// </summary>
    internal static class PoseLinkManifest
    {
        public const string FileName = "_pose_links.json";

        public static string ManifestPath(string folderFullPath) =>
            Path.Combine(folderFullPath, FileName);

        public static bool TryLoad(string folderFullPath, out List<string> relativePaths)
        {
            relativePaths = new List<string>();
            try
            {
                string path = ManifestPath(folderFullPath);
                if (!File.Exists(path))
                    return false;
                string json = File.ReadAllText(path, Encoding.UTF8);
                return TryParse(json, relativePaths);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning("[PoseBrowser] PoseLinkManifest load: " + ex.Message);
                return false;
            }
        }

        public static void Save(string folderFullPath, IList<string> relativePaths)
        {
            Directory.CreateDirectory(folderFullPath);
            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (relativePaths != null)
            {
                foreach (var raw in relativePaths)
                {
                    string key = PoseGroupDatabase.NormalizeMemberPath(raw ?? "");
                    if (string.IsNullOrEmpty(key) || !seen.Add(key))
                        continue;
                    unique.Add(key);
                }
            }

            var sb = new StringBuilder();
            sb.Append("{\"links\":[");
            for (var i = 0; i < unique.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(Escape(unique[i])).Append('"');
            }
            sb.Append("]}");
            File.WriteAllText(ManifestPath(folderFullPath), sb.ToString(), Encoding.UTF8);
        }

        public static void RemoveLink(string folderFullPath, string relativePath)
        {
            TryLoad(folderFullPath, out var list);
            string key = PoseGroupDatabase.NormalizeMemberPath(relativePath ?? "");
            list.RemoveAll(p => string.Equals(
                PoseGroupDatabase.NormalizeMemberPath(p), key, StringComparison.OrdinalIgnoreCase));
            Save(folderFullPath, list);
        }

        private static bool TryParse(string json, List<string> into)
        {
            if (string.IsNullOrEmpty(json)) return false;
            int arr = json.IndexOf('"') >= 0 ? json.IndexOf('[') : -1;
            // Prefer "links" array
            int linksKey = json.IndexOf("\"links\"", StringComparison.OrdinalIgnoreCase);
            if (linksKey >= 0)
                arr = json.IndexOf('[', linksKey);
            if (arr < 0) return false;
            int end = json.IndexOf(']', arr);
            if (end < 0) return false;
            string body = json.Substring(arr + 1, end - arr - 1);
            int i = 0;
            while (i < body.Length)
            {
                while (i < body.Length && (body[i] == ',' || char.IsWhiteSpace(body[i]))) i++;
                if (i >= body.Length || body[i] != '"') break;
                i++;
                var sb = new StringBuilder();
                while (i < body.Length && body[i] != '"')
                {
                    if (body[i] == '\\' && i + 1 < body.Length)
                    {
                        i++;
                        sb.Append(body[i]);
                    }
                    else
                        sb.Append(body[i]);
                    i++;
                }
                if (i < body.Length && body[i] == '"') i++;
                string key = PoseGroupDatabase.NormalizeMemberPath(sb.ToString());
                if (!string.IsNullOrEmpty(key))
                    into.Add(key);
            }
            return true;
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
