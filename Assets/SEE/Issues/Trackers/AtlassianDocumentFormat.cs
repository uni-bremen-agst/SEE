using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Converts between plain text and the Atlassian Document Format (ADF), in which
    /// Jira Cloud represents descriptions and comments.
    /// </summary>
    /// <remarks>
    /// See https://developer.atlassian.com/cloud/jira/platform/apis/document/structure/
    /// for the format. The conversion to text keeps the structure readable in a
    /// Markdown-like notation (headings, lists, code); formatting such as colors is dropped.
    /// </remarks>
    public static class AtlassianDocumentFormat
    {
        /// <summary>
        /// Returns the text of the ADF document <paramref name="document"/>.
        /// </summary>
        /// <param name="document">An ADF document; may be null.</param>
        /// <returns>The text of the document; empty if <paramref name="document"/> is
        /// null or not an object.</returns>
        public static string ToText(JToken document)
        {
            if (document is not JObject root)
            {
                return string.Empty;
            }
            return Blocks(root).Trim();
        }

        /// <summary>
        /// Returns an ADF document containing <paramref name="text"/>: one paragraph per
        /// block of lines separated by blank lines, with line breaks kept.
        /// </summary>
        /// <param name="text">The text; may be null.</param>
        /// <returns>The document, or null if <paramref name="text"/> is null or blank.</returns>
        public static JObject FromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            string[] paragraphs = text.Replace("\r\n", "\n")
                                      .Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
                                      .Select(p => p.Trim('\n'))
                                      .Where(p => p.Length > 0)
                                      .ToArray();
            JArray content = new();
            foreach (string paragraph in paragraphs)
            {
                JArray inline = new();
                string[] lines = paragraph.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                    {
                        inline.Add(new JObject { ["type"] = "hardBreak" });
                    }
                    // ADF rejects text nodes with empty text.
                    if (lines[i].Length > 0)
                    {
                        inline.Add(new JObject { ["type"] = "text", ["text"] = lines[i] });
                    }
                }
                content.Add(new JObject { ["type"] = "paragraph", ["content"] = inline });
            }
            return new JObject
            {
                ["type"] = "doc",
                ["version"] = 1,
                ["content"] = content
            };
        }

        /// <summary>
        /// Returns the text of the block nodes in the content of <paramref name="node"/>,
        /// separated by blank lines.
        /// </summary>
        /// <param name="node">A node containing block nodes.</param>
        /// <returns>The text of the blocks.</returns>
        private static string Blocks(JObject node)
        {
            return string.Join("\n\n", Children(node).Select(Block).Where(b => b.Length > 0));
        }

        /// <summary>
        /// Returns the text of the block node <paramref name="node"/>.
        /// </summary>
        /// <param name="node">A block node.</param>
        /// <returns>The text of the block.</returns>
        private static string Block(JObject node)
        {
            switch (TypeOf(node))
            {
                case "paragraph":
                    return Inline(node);
                case "heading":
                    int level = Math.Clamp(AttributeInt(node, "level", 1), 1, 6);
                    return new string('#', level) + " " + Inline(node);
                case "bulletList":
                    return ListItems(node, _ => "- ");
                case "orderedList":
                    int start = AttributeInt(node, "order", 1);
                    return ListItems(node, i => $"{start + i}. ");
                case "codeBlock":
                    return $"```{Attribute(node, "language")}\n{Inline(node)}\n```";
                case "blockquote":
                    return string.Join("\n", Blocks(node).Split('\n').Select(line => "> " + line));
                case "rule":
                    return "---";
                case "table":
                    return string.Join("\n", Children(node).Select(row => string.Join(" | ", Children(row).Select(Blocks))));
                case "mediaSingle":
                case "mediaGroup":
                case "media":
                    return "[attachment]";
                default:
                    // Panels, expands, and unknown blocks: keep their content.
                    return Children(node).Any(child => IsBlock(child)) ? Blocks(node) : Inline(node);
            }
        }

        /// <summary>
        /// Returns the items of the list <paramref name="list"/>, each prefixed by the
        /// marker <paramref name="marker"/> yields for its index. Continuation lines of
        /// an item, including nested lists, are indented.
        /// </summary>
        /// <param name="list">A bullet or ordered list.</param>
        /// <param name="marker">Yields the marker for the item with the given index.</param>
        /// <returns>The text of the list.</returns>
        private static string ListItems(JObject list, Func<int, string> marker)
        {
            StringBuilder result = new();
            int index = 0;
            foreach (JObject item in Children(list))
            {
                string prefix = marker(index++);
                string[] lines = string.Join("\n", Children(item).Select(Block).Where(b => b.Length > 0)).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (result.Length > 0)
                    {
                        result.Append('\n');
                    }
                    result.Append(i == 0 ? prefix : new string(' ', prefix.Length)).Append(lines[i]);
                }
            }
            return result.ToString();
        }

        /// <summary>
        /// Returns the text of the inline nodes in the content of <paramref name="node"/>.
        /// </summary>
        /// <param name="node">A node containing inline nodes.</param>
        /// <returns>The text of the inline nodes.</returns>
        private static string Inline(JObject node)
        {
            StringBuilder result = new();
            foreach (JObject child in Children(node))
            {
                switch (TypeOf(child))
                {
                    case "text":
                        result.Append(MarkedText(child));
                        break;
                    case "hardBreak":
                        result.Append('\n');
                        break;
                    case "mention":
                    case "status":
                        result.Append(Attribute(child, "text"));
                        break;
                    case "emoji":
                        result.Append(Attribute(child, "text") ?? Attribute(child, "shortName"));
                        break;
                    case "inlineCard":
                        result.Append(Attribute(child, "url"));
                        break;
                    case "date":
                        result.Append(FormatTimestamp(Attribute(child, "timestamp")));
                        break;
                    default:
                        result.Append(Inline(child));
                        break;
                }
            }
            return result.ToString();
        }

        /// <summary>
        /// Returns the text of the text node <paramref name="node"/> with code marks
        /// shown as backticks and links shown in Markdown notation.
        /// </summary>
        /// <param name="node">A text node.</param>
        /// <returns>The text.</returns>
        private static string MarkedText(JObject node)
        {
            string text = IssueJson.GetOptionalString(node, "text") ?? string.Empty;
            foreach (JObject mark in IssueJson.GetArray(node, "marks").OfType<JObject>())
            {
                switch (TypeOf(mark))
                {
                    case "code":
                        text = $"`{text}`";
                        break;
                    case "link":
                        string href = Attribute(mark, "href");
                        if (!string.IsNullOrEmpty(href) && href != text)
                        {
                            text = $"[{text}]({href})";
                        }
                        break;
                }
            }
            return text;
        }

        /// <summary>
        /// Returns the date of an ADF date node, given as milliseconds since the Unix
        /// epoch, in ISO 8601 notation (e.g., "2026-12-17"). Returns
        /// <paramref name="timestamp"/> unchanged if it is not a number.
        /// </summary>
        /// <param name="timestamp">The timestamp; may be null.</param>
        /// <returns>The date.</returns>
        private static string FormatTimestamp(string timestamp)
        {
            return long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long milliseconds)
                ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : timestamp;
        }

        /// <summary>
        /// The types of the ADF nodes that are blocks rather than inline content.
        /// </summary>
        private static readonly HashSet<string> blockTypes = new()
        {
            "paragraph", "heading", "bulletList", "orderedList", "codeBlock", "blockquote", "rule",
            "table", "mediaSingle", "mediaGroup", "panel", "expand", "nestedExpand", "decisionList", "taskList"
        };

        /// <summary>
        /// Whether <paramref name="node"/> is a block node.
        /// </summary>
        /// <param name="node">An ADF node.</param>
        /// <returns>True for a block node.</returns>
        private static bool IsBlock(JObject node)
        {
            return blockTypes.Contains(TypeOf(node));
        }

        /// <summary>
        /// Returns the child nodes of <paramref name="node"/>.
        /// </summary>
        /// <param name="node">An ADF node.</param>
        /// <returns>The child nodes; empty if there are none.</returns>
        private static IEnumerable<JObject> Children(JObject node)
        {
            return node["content"] is JArray content ? content.OfType<JObject>() : Enumerable.Empty<JObject>();
        }

        /// <summary>
        /// Returns the type of <paramref name="node"/>, or the empty string if it has none.
        /// </summary>
        /// <param name="node">An ADF node or mark.</param>
        /// <returns>The type.</returns>
        private static string TypeOf(JObject node)
        {
            return node["type"] is JValue { Type: JTokenType.String } type ? (string)type : string.Empty;
        }

        /// <summary>
        /// Returns the attribute <paramref name="name"/> of <paramref name="node"/> as
        /// a string, or null if there is none.
        /// </summary>
        /// <param name="node">An ADF node or mark.</param>
        /// <param name="name">The name of the attribute.</param>
        /// <returns>The value of the attribute or null.</returns>
        private static string Attribute(JObject node, string name)
        {
            return node["attrs"] is JObject attributes && attributes[name] is JValue { Value: not null } value
                ? Convert.ToString(value.Value, CultureInfo.InvariantCulture)
                : null;
        }

        /// <summary>
        /// Returns the attribute <paramref name="name"/> of <paramref name="node"/> as
        /// an integer, or <paramref name="defaultValue"/> if there is no such integer attribute.
        /// </summary>
        /// <param name="node">An ADF node.</param>
        /// <param name="name">The name of the attribute.</param>
        /// <param name="defaultValue">The value to be returned if there is no such attribute.</param>
        /// <returns>The value of the attribute or <paramref name="defaultValue"/>.</returns>
        private static int AttributeInt(JObject node, string name, int defaultValue)
        {
            return int.TryParse(Attribute(node, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value
                : defaultValue;
        }
    }
}
