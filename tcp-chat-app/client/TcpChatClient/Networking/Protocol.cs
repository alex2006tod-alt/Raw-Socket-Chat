using System.Text;

namespace TcpChatClient.Networking;

/// <summary>
/// Newline-delimited text protocol matching the Java ChatServer.
/// Wire format: COMMAND|arg1|arg2|...\n
/// </summary>
public static class Protocol
{
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var sb = new StringBuilder(value.Length + 8);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '|': sb.Append(@"\|"); break;
                case '\n': sb.Append(@"\n"); break;
                case '\r': sb.Append(@"\r"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    public static string Encode(params string[] fields)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0) sb.Append('|');
            sb.Append(Escape(fields[i]));
        }
        return sb.ToString();
    }

    public static string Encode(IEnumerable<string> fields)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (string field in fields)
        {
            if (!first) sb.Append('|');
            sb.Append(Escape(field));
            first = false;
        }
        return sb.ToString();
    }

    public static List<string> Decode(string? line)
    {
        var fields = new List<string>();
        if (line is null)
            return fields;

        var current = new StringBuilder();
        bool escaping = false;

        foreach (char c in line)
        {
            if (escaping)
            {
                switch (c)
                {
                    case '\\': current.Append('\\'); break;
                    case '|': current.Append('|'); break;
                    case 'n': current.Append('\n'); break;
                    case 'r': current.Append('\r'); break;
                    default:
                        current.Append('\\');
                        current.Append(c);
                        break;
                }
                escaping = false;
            }
            else if (c == '\\')
            {
                escaping = true;
            }
            else if (c == '|')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        if (escaping)
            current.Append('\\');

        fields.Add(current.ToString());
        return fields;
    }
}
