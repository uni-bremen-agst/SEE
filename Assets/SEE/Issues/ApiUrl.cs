using System;

namespace SEE.Issues
{
    /// <summary>
    /// Helpers for the URLs of issue tracker APIs.
    /// </summary>
    public static class ApiUrl
    {
        /// <summary>
        /// Whether <paramref name="url"/> lies below <paramref name="baseUrl"/>, i.e., has
        /// the same scheme, host, and port, and a path that starts with the path of
        /// <paramref name="baseUrl"/>.
        /// </summary>
        /// <remarks>
        /// Issue trackers send links to further pages along with their responses. Because
        /// the credentials are sent with every request, only links passing this check
        /// may be followed.
        /// </remarks>
        /// <param name="url">The URL to be checked.</param>
        /// <param name="baseUrl">The base URL of the API.</param>
        /// <returns>True if <paramref name="url"/> lies below <paramref name="baseUrl"/>.</returns>
        public static bool IsBelow(string url, string baseUrl)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                || !Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri baseUri))
            {
                return false;
            }
            string basePath = baseUri.AbsolutePath.TrimEnd('/') + "/";
            return uri.Scheme == baseUri.Scheme
                && string.Equals(uri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)
                && uri.Port == baseUri.Port
                && uri.AbsolutePath.StartsWith(basePath, StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns <paramref name="url"/> without trailing slashes if it is an absolute
        /// HTTP(S) URL.
        /// </summary>
        /// <param name="url">The URL to be checked.</param>
        /// <param name="parameterName">The name of the parameter holding <paramref name="url"/>,
        /// used in the exception.</param>
        /// <returns><paramref name="url"/> without trailing slashes.</returns>
        /// <exception cref="ArgumentException">If <paramref name="url"/> is not an absolute
        /// HTTP(S) URL.</exception>
        public static string Normalize(string url, string parameterName)
        {
            string trimmed = url?.Trim().TrimEnd('/');
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new ArgumentException($"Not an absolute HTTP(S) URL: '{url}'.", parameterName);
            }
            return trimmed;
        }
    }
}
