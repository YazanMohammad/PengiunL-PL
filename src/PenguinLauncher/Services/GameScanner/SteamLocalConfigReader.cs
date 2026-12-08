using System.Text;
using PenguinLauncher.Helpers;

namespace PenguinLauncher.Services.GameScanner;

/// <summary>
/// Read-only localconfig reader. Unlike the shared write-oriented VDF helper,
/// this keeps escaped quotes and comment contents out of structural tokens.
/// It is used only for local account association hints, never to rewrite Steam files.
/// </summary>
internal static class SteamLocalConfigReader
{
    public static VdfParser.VdfNode Parse(string content)
    {
        var position = 0;
        var root = new VdfParser.VdfNode();
        ReadObject(root, nested: false, depth: 0);
        return root;

        void ReadObject(VdfParser.VdfNode node, bool nested, int depth)
        {
            if (depth > 128) throw new FormatException("Localconfig nesting is too deep.");
            while (ReadToken() is { } key)
            {
                if (key.Symbol)
                {
                    if (key.Text == "}" && nested) return;
                    throw new FormatException("Unexpected localconfig brace.");
                }

                var value = ReadToken() ?? throw new FormatException("Missing localconfig value.");
                var child = new VdfParser.VdfNode();
                if (value.Symbol)
                {
                    if (value.Text != "{") throw new FormatException("Missing localconfig value.");
                    ReadObject(child, nested: true, depth: depth + 1);
                }
                else
                {
                    child.Value = value.Text;
                }
                node.Children[key.Text] = child;
            }
            if (nested) throw new FormatException("Unclosed localconfig section.");
        }

        (string Text, bool Symbol)? ReadToken()
        {
            while (position < content.Length)
            {
                if (char.IsWhiteSpace(content[position]))
                {
                    position++;
                    continue;
                }
                if (content[position] == '/' && position + 1 < content.Length)
                {
                    if (content[position + 1] == '/')
                    {
                        position += 2;
                        while (position < content.Length && content[position] != '\n') position++;
                        continue;
                    }
                    if (content[position + 1] == '*')
                    {
                        var end = content.IndexOf("*/", position + 2, StringComparison.Ordinal);
                        if (end < 0) throw new FormatException("Unclosed localconfig comment.");
                        position = end + 2;
                        continue;
                    }
                }
                break;
            }
            if (position == content.Length) return null;

            var first = content[position++];
            if (first is '{' or '}') return (first.ToString(), true);
            if (first == '"')
            {
                var text = new StringBuilder();
                while (position < content.Length)
                {
                    var current = content[position++];
                    if (current == '"') return (text.ToString(), false);
                    if (current == '\\')
                    {
                        if (position == content.Length) throw new FormatException("Unclosed localconfig string.");
                        var escaped = content[position++];
                        if (escaped is not ('"' or '\\')) text.Append('\\');
                        text.Append(escaped);
                    }
                    else
                    {
                        text.Append(current);
                    }
                }
                throw new FormatException("Unclosed localconfig string.");
            }

            var start = position - 1;
            while (position < content.Length && !char.IsWhiteSpace(content[position]) &&
                   content[position] is not ('{' or '}')) position++;
            return (content[start..position], false);
        }
    }
}
