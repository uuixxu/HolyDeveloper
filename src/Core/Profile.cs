using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace HolyDeveloper.Core
{
    public class ProfileApp
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }   // empty means "latest"
    }

    /// <summary>Everything the user picked. Saved as JSON so it can be reused after a format or sent to a friend.</summary>
    public class ProfileData
    {
        public int FormatVersion { get; set; } = 1;
        public List<ProfileApp> Apps { get; set; } = new List<ProfileApp>();
        public List<string> Tweaks { get; set; } = new List<string>();
        public bool RestorePoint { get; set; } = true;
        public bool GitEnabled { get; set; }
        public string GitName { get; set; }
        public string GitEmail { get; set; }
        public bool GitDefaults { get; set; } = true;
        public bool SshEnabled { get; set; }
        public bool VsCodeEnabled { get; set; }
        public List<string> VsCodeExtensions { get; set; } = new List<string>();
        public bool NpmEnabled { get; set; }
        public string NpmPackages { get; set; }
        public bool PipEnabled { get; set; }
        public string PipPackages { get; set; }

        public void Save(string path) => File.WriteAllText(path, Pretty(new JavaScriptSerializer().Serialize(this)), new UTF8Encoding(false));

        public static ProfileData Load(string path) => new JavaScriptSerializer().Deserialize<ProfileData>(File.ReadAllText(path));

        static string Pretty(string json)
        {
            var sb = new StringBuilder();
            int indent = 0; bool inStr = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    sb.Append(c);
                    if (c == '\\') { sb.Append(json[++i]); }
                    else if (c == '"') inStr = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inStr = true; sb.Append(c); break;
                    case '{': case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(json[++i]); break; }
                        sb.Append('\n').Append(' ', ++indent * 2); break;
                    case '}': case ']': sb.Append('\n').Append(' ', --indent * 2).Append(c); break;
                    case ',': sb.Append(",\n").Append(' ', indent * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }
}
