/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Cgs.UI
{
    /// <summary>Emphasizes the label in "Label: value" lines of rich text.</summary>
    public static class LabeledText
    {
        private const string LabelStart = "<b><color=#FFD27F>";
        private const string LabelEnd = "</color></b>";

        // Some languages use the full-width colon
        private static readonly char[] Colons = { ':', '\uFF1A' };

        // Unity's other tag, quad, is left out because it stands alone, so it cannot be unbalanced
        private static readonly Regex MarkupTag =
            new("<(/?)(b|i|size|color|material)\\b[^<>]*>", RegexOptions.IgnoreCase);

        /// <summary>Formats each line of the text, using its first colon as the end of the label.</summary>
        public static string FormatLines(string text)
        {
            return string.Join("\n", text.Split('\n').Select(line =>
            {
                line = line.TrimEnd('\r');
                var colon = line.IndexOfAny(Colons);
                return colon < 0 ? SafeMarkup(line) : FormatLine(line, line[(colon + 1)..].TrimStart());
            }));
        }

        // Every language puts the value last, but the delimiter before it differs, so what precedes the value is the label
        public static string FormatLine(string line, string value)
        {
            value ??= string.Empty;
            if (!line.EndsWith(value, StringComparison.Ordinal))
                return SafeMarkup(line);
            var prefix = line[..^value.Length];
            var label = prefix.TrimEnd();
            return LabelStart + SafeMarkup(label) + LabelEnd + prefix[label.Length..] + SafeMarkup(value);
        }

        // One unbalanced tag makes Unity show every tag in the text as is, so show the tags of such text literally
        public static string SafeMarkup(string text)
        {
            var openTags = new Stack<string>();
            foreach (var groups in MarkupTag.Matches(text).Select(tag => tag.Groups))
            {
                var name = groups[2].Value.ToLowerInvariant();
                if (groups[1].Length == 0)
                    openTags.Push(name);
                else if (openTags.Count == 0 || openTags.Pop() != name)
                    return ShowTags(text);
            }

            return openTags.Count == 0 ? text : ShowTags(text);
        }

        // An empty tag pair after the bracket is invisible, but keeps Unity from reading the rest as a tag
        private static string ShowTags(string text) => MarkupTag.Replace(text, tag => "<<b></b>" + tag.Value[1..]);
    }
}
