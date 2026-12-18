using System.Text;

namespace SourceGit.Models
{
    /// <summary>
    ///     git's C-style quoting for paths in patch headers: a path containing '"', '\', a control character or a
    ///     non-ASCII byte is wrapped in double quotes with C escapes / octal bytes (what git writes with core.quotePath).
    /// </summary>
    public static class GitPathQuote
    {
        public static bool NeedsQuoting(string path)
        {
            foreach (var c in path)
            {
                if (c < 0x20 || c == 0x7f || c == '"' || c == '\\' || c > 0x7f)
                    return true;
            }

            return false;
        }

        /// <summary>For `---` / `+++` lines: quoted only when needed.</summary>
        public static string Header(string path)
        {
            return NeedsQuoting(path) ? Always(path) : path;
        }

        /// <summary>Always wrapped in quotes (the `diff --git` line), escaped as git does.</summary>
        public static string Always(string path)
        {
            var sb = new StringBuilder(path.Length + 2).Append('"');
            foreach (var b in Encoding.UTF8.GetBytes(path))
            {
                switch (b)
                {
                    case (byte)'"':
                        sb.Append("\\\"");
                        break;
                    case (byte)'\\':
                        sb.Append("\\\\");
                        break;
                    case 7:
                        sb.Append("\\a");
                        break;
                    case 8:
                        sb.Append("\\b");
                        break;
                    case 9:
                        sb.Append("\\t");
                        break;
                    case 10:
                        sb.Append("\\n");
                        break;
                    case 11:
                        sb.Append("\\v");
                        break;
                    case 12:
                        sb.Append("\\f");
                        break;
                    case 13:
                        sb.Append("\\r");
                        break;
                    default:
                        if (b < 0x20 || b >= 0x7f)
                            sb.Append('\\').Append((char)('0' + (b >> 6))).Append((char)('0' + ((b >> 3) & 7))).Append((char)('0' + (b & 7)));
                        else
                            sb.Append((char)b);
                        break;
                }
            }

            return sb.Append('"').ToString();
        }
    }
}
