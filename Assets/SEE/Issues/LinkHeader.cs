using System;
using System.Text.RegularExpressions;

namespace SEE.Issues
{
    /// <summary>
    /// Evaluates HTTP Link headers as specified by RFC 8288, which GitHub and GitLab
    /// use for pagination.
    /// </summary>
    /// <example>
    /// <c>&lt;https://api.github.com/repositories/1/issues?page=2&gt;; rel="next",
    /// &lt;https://api.github.com/repositories/1/issues?page=5&gt;; rel="last"</c>
    /// </example>
    public static class LinkHeader
    {
        /// <summary>
        /// Matches one link of a Link header. Group "url" is the target URL;
        /// group "rel" is the space-separated list of relation types.
        /// </summary>
        private static readonly Regex linkRegex
            = new(@"<(?<url>[^>]*)>[^,]*?;\s*rel\s*=\s*""(?<rel>[^""]*)""", RegexOptions.Compiled);

        /// <summary>
        /// Returns the URL of the link with relation type <paramref name="relation"/>
        /// in <paramref name="header"/>, or null if there is none.
        /// </summary>
        /// <param name="header">The value of a Link header; may be null.</param>
        /// <param name="relation">The relation type, e.g., "next".</param>
        /// <returns>The URL of the link or null.</returns>
        public static string GetUrl(string header, string relation)
        {
            if (string.IsNullOrEmpty(header))
            {
                return null;
            }
            foreach (Match match in linkRegex.Matches(header))
            {
                string[] relations = match.Groups["rel"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (Array.Exists(relations, r => r.Equals(relation, StringComparison.OrdinalIgnoreCase)))
                {
                    return match.Groups["url"].Value;
                }
            }
            return null;
        }

        /// <summary>
        /// Returns the URL of the next page in <paramref name="header"/>, or null if
        /// there is none.
        /// </summary>
        /// <param name="header">The value of a Link header; may be null.</param>
        /// <returns>The URL of the next page or null.</returns>
        public static string GetNextUrl(string header)
        {
            return GetUrl(header, "next");
        }
    }
}
