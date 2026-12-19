using System.Net;
using System.Text.RegularExpressions;

namespace CentralLicenceApp.Helpers
{
    /// <summary>Converts rich-text / email HTML to readable plain text with line breaks kept.</summary>
    public static class HtmlText
    {
        public static string ToPlainText(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return string.Empty;

            var text = Regex.Replace(html, @"<(script|style|head)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<li[^>]*>", "• ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"</(p|div|tr|li|h[1-6]|table|ul|ol|blockquote|pre)>", "\n", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"</t[dh]>", "  ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, "<[^>]+>", "");
            text = WebUtility.HtmlDecode(text).Replace(' ', ' ');
            text = Regex.Replace(text, @"[ \t]+", " ");
            text = Regex.Replace(text, @" *\n *", "\n");
            text = Regex.Replace(text, @"\n{3,}", "\n\n");
            return text.Trim();
        }

        private const RegexOptions IS = RegexOptions.IgnoreCase | RegexOptions.Singleline;

        /// <summary>
        /// Converts email / rich-text HTML to a WhatsApp message keeping its formatting:
        /// bold → *x*, italic → _x_, strike → ~x~, code → ```x```, headings → bold line,
        /// lists → "• " / "1. ", links → "text (url)", line and paragraph breaks kept.
        /// </summary>
        public static string ToWhatsApp(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return string.Empty;

            var t = Regex.Replace(html, @"<(script|style|head|title)\b[^>]*>.*?</\1\s*>", "", IS);
            t = Regex.Replace(t, @"<!--.*?-->", "", IS);
            t = Regex.Replace(t, @"\s+", " ");                         // source line breaks / indentation mean nothing in HTML

            // Links: keep the text and show where it goes.
            t = Regex.Replace(t, @"<a\b[^>]*?href\s*=\s*([""'])(.*?)\1[^>]*>(.*?)</a\s*>", m =>
            {
                var href = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
                var inner = m.Groups[3].Value;
                if (Regex.IsMatch(href, @"\{\{\s*Unsubscribe\s*\}\}", RegexOptions.IgnoreCase)) return "";   // email-only opt-out link
                var label = WebUtility.HtmlDecode(Regex.Replace(inner, "<[^>]+>", "")).Trim();
                if (href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
                    href = href[(href.IndexOf(':') + 1)..];
                else if (!Regex.IsMatch(href, @"^https?://", RegexOptions.IgnoreCase))
                    return inner;                                      // anchors, javascript: etc.
                if (label.Length == 0) return " " + href + " ";
                if (string.Equals(label.TrimEnd('/'), href.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(label.TrimEnd('/'), Regex.Replace(href, @"^https?://", "", RegexOptions.IgnoreCase).TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                    return href;
                return inner + " (" + href + ")";
            }, IS);

            t = Regex.Replace(t, @"\{\{\s*Unsubscribe\s*\}\}", "", RegexOptions.IgnoreCase);   // email-only placeholder

            // Lists: number ordered items, bullet the rest.
            t = Regex.Replace(t, @"<ol\b[^>]*>(.*?)</ol\s*>", m =>
            {
                var n = 0;
                return "\n" + Regex.Replace(m.Groups[1].Value, @"<li\b([^>]*)>", li =>
                    li.Groups[1].Value.Contains("bullet", StringComparison.OrdinalIgnoreCase) ? "\n• " : $"\n{++n}. ", RegexOptions.IgnoreCase) + "\n";
            }, IS);
            t = Regex.Replace(t, @"<li\b[^>]*>", "\n• ", RegexOptions.IgnoreCase);

            // Headings: a bold line of their own.
            t = Regex.Replace(t, @"<h([1-6])\b[^>]*>(.*?)</h\1\s*>", m => "\n" + Mark(m.Groups[2].Value, "*") + "\n", IS);

            // Line / block breaks.
            t = Regex.Replace(t, @"<br\s*/?>\s*(</(p|div|li)\s*>)", "$1", RegexOptions.IgnoreCase);   // Quill's empty-line <p><br></p>
            t = Regex.Replace(t, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"<hr\b[^>]*>", "\n━━━━━━━━━━━━\n", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"<(div|table|ul|ol|blockquote|pre|section|article|header|footer)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"</li\s*>", "", RegexOptions.IgnoreCase);              // each <li> already starts a line
            t = Regex.Replace(t, @"</(p|div|tr|table|ul|ol|blockquote|pre|section|article|header|footer)\s*>", "\n", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"</t[dh]\s*>", "  ", RegexOptions.IgnoreCase);

            // Inline formatting (innermost kinds first so nesting survives: *_x_*).
            t = Regex.Replace(t, @"<code\b[^>]*>(.*?)</code\s*>", m => Mark(m.Groups[1].Value, "```"), IS);
            t = Regex.Replace(t, @"<(s|strike|del)\b[^>]*>(.*?)</\1\s*>", m => Mark(m.Groups[2].Value, "~"), IS);
            t = Regex.Replace(t, @"<(i|em)\b[^>]*>(.*?)</\1\s*>", m => Mark(m.Groups[2].Value, "_"), IS);
            t = Regex.Replace(t, @"<(b|strong)\b[^>]*>(.*?)</\1\s*>", m => Mark(m.Groups[2].Value, "*"), IS);
            t = Regex.Replace(t, @"<span\b[^>]*font-weight\s*:\s*(bold|[6-9]00)[^>]*>(.*?)</span\s*>", m => Mark(m.Groups[2].Value, "*"), IS);

            t = Regex.Replace(t, "<[^>]+>", "");
            t = WebUtility.HtmlDecode(t).Replace('\u00A0', ' ');
            t = Regex.Replace(t, @"[ \t]+", " ");
            t = Regex.Replace(t, @" *\n *", "\n");
            t = Regex.Replace(t, @"\n{3,}", "\n\n");
            return t.Trim();
        }

        /// <summary>Wraps text in a WhatsApp marker, per line, with the marker touching the words (required by WhatsApp).</summary>
        private static string Mark(string inner, string marker)
        {
            var parts = inner.Split('\n');
            for (var i = 0; i < parts.Length; i++)
            {
                var p = Regex.Replace(parts[i], "<[^>]+>", "");
                var m = Regex.Match(p, @"^((?:\s|&nbsp;|&#160;)*)(.*?)((?:\s|&nbsp;|&#160;)*)$", RegexOptions.Singleline);
                parts[i] = m.Groups[2].Value.Length == 0 ? p : m.Groups[1].Value + marker + m.Groups[2].Value + marker + m.Groups[3].Value;
            }
            return string.Join("\n", parts);
        }

        /// <summary>
        /// Makes pasted rich-text HTML (e.g. Terms &amp; Conditions) wrap within a printed page:
        /// non-breaking spaces become normal spaces, and inline width / white-space / margin / font
        /// styles that would push text past the page edge are removed.
        /// </summary>
        public static string ForPrint(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return string.Empty;

            var text = Regex.Replace(html, @"&nbsp;|&#160;|&#x0*a0;| ", " ", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"style\s*=\s*(""[^""]*""|'[^']*')", m =>
            {
                var css = m.Value;
                css = Regex.Replace(css, @"(?<![-\w])(white-space|width|min-width|max-width|margin(-left|-right)?|padding(-left|-right)?|text-indent|font-size|font-family|line-height)\s*:[^;""']*;?",
                    "", RegexOptions.IgnoreCase);
                return css;
            }, RegexOptions.IgnoreCase);
            return text;
        }

        public static string Truncate(string text, int max) =>
            text.Length <= max ? text : text[..max].TrimEnd() + "…";
    }
}
