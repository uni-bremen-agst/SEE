using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SEE.Issues
{
    /// <summary>
    /// Helpers for reading the JSON responses of issue trackers.
    /// All of them report malformed or incomplete JSON as an <see cref="IssueTrackerException"/>
    /// with kind <see cref="IssueTrackerErrorKind.InvalidResponse"/>.
    /// </summary>
    public static class IssueJson
    {
        /// <summary>
        /// Matches a time-zone offset without colon at the end of a date, e.g., "-0500".
        /// Group 1 is the time before the offset, group 2 the hours with sign, group 3 the minutes.
        /// </summary>
        private static readonly Regex offsetWithoutColon = new(@"(T[\d:.]+)([+-]\d{2})(\d{2})$", RegexOptions.Compiled);

        /// <summary>
        /// Parses <paramref name="text"/> as JSON.
        /// </summary>
        /// <remarks>
        /// Date strings are kept as strings, so that <see cref="GetDate"/> can parse them
        /// without loss of the time-zone offset.
        /// </remarks>
        /// <param name="text">The JSON text.</param>
        /// <param name="trackerName">The name of the issue tracker, used in error messages.</param>
        /// <returns>The parsed JSON.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="text"/> is not valid JSON.</exception>
        public static JToken Parse(string text, string trackerName)
        {
            try
            {
                using JsonTextReader reader = new(new StringReader(text))
                {
                    DateParseHandling = DateParseHandling.None
                };
                JToken result = JToken.ReadFrom(reader);
                // Reject trailing content, which JToken.ReadFrom would silently ignore.
                if (reader.Read())
                {
                    throw new JsonReaderException("Unexpected content after the JSON value.");
                }
                return result;
            }
            catch (JsonReaderException e)
            {
                throw Invalid(trackerName, $"malformed JSON ({e.Message})", e);
            }
        }

        /// <summary>
        /// Parses <paramref name="text"/> as a JSON array.
        /// </summary>
        /// <param name="text">The JSON text.</param>
        /// <param name="trackerName">The name of the issue tracker, used in error messages.</param>
        /// <returns>The parsed array.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="text"/> is not a
        /// valid JSON array.</exception>
        public static JArray ParseArray(string text, string trackerName)
        {
            return Parse(text, trackerName) as JArray
                ?? throw Invalid(trackerName, "expected a JSON array");
        }

        /// <summary>
        /// Parses <paramref name="text"/> as a JSON object.
        /// </summary>
        /// <param name="text">The JSON text.</param>
        /// <param name="trackerName">The name of the issue tracker, used in error messages.</param>
        /// <returns>The parsed object.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="text"/> is not a
        /// valid JSON object.</exception>
        public static JObject ParseObject(string text, string trackerName)
        {
            return Parse(text, trackerName) as JObject
                ?? throw Invalid(trackerName, "expected a JSON object");
        }

        /// <summary>
        /// Returns the string value of property <paramref name="name"/> of <paramref name="json"/>,
        /// or null if the property is missing or null. Numbers and booleans are converted to strings.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The value of the property or null.</returns>
        /// <exception cref="IssueTrackerException">If the property is an object or array.</exception>
        public static string GetOptionalString(JObject json, string name)
        {
            JToken token = json[name];
            if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
            {
                return null;
            }
            if (token is not JValue value)
            {
                throw Invalid(null, $"property '{name}' is not a scalar value");
            }
            return value.Type == JTokenType.Boolean
                ? ((bool)value ? "true" : "false")
                : Convert.ToString(value.Value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Returns the string value of property <paramref name="name"/> of <paramref name="json"/>.
        /// Numbers and booleans are converted to strings.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The value of the property.</returns>
        /// <exception cref="IssueTrackerException">If the property is missing, null,
        /// an object, or an array.</exception>
        public static string GetString(JObject json, string name)
        {
            return GetOptionalString(json, name) ?? throw Invalid(null, $"property '{name}' is missing");
        }

        /// <summary>
        /// Returns the value of property <paramref name="name"/> of <paramref name="json"/>
        /// as an integer.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <param name="defaultValue">The value to be returned if the property is missing or null.</param>
        /// <returns>The value of the property or <paramref name="defaultValue"/>.</returns>
        /// <exception cref="IssueTrackerException">If the property is not an integer.</exception>
        public static int GetInt(JObject json, string name, int defaultValue = 0)
        {
            string value = GetOptionalString(json, name);
            if (value == null)
            {
                return defaultValue;
            }
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
            {
                throw Invalid(null, $"property '{name}' is not an integer: '{value}'");
            }
            return result;
        }

        /// <summary>
        /// Returns the value of property <paramref name="name"/> of <paramref name="json"/>
        /// as a point in time, or null if the property is missing or null.
        /// </summary>
        /// <remarks>
        /// Accepts ISO 8601 dates, also with a time-zone offset without colon
        /// (e.g., "2021-03-23T05:07:54.000-0500"), which Jira uses.
        /// </remarks>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The point in time or null.</returns>
        /// <exception cref="IssueTrackerException">If the property is not a valid date.</exception>
        public static DateTimeOffset? GetOptionalDate(JObject json, string name)
        {
            string value = GetOptionalString(json, name);
            if (value == null)
            {
                return null;
            }
            // Insert the colon into an offset like -0500, which DateTimeOffset does not accept.
            string normalized = offsetWithoutColon.Replace(value, "$1$2:$3");
            if (!DateTimeOffset.TryParse(normalized, CultureInfo.InvariantCulture,
                                         DateTimeStyles.AssumeUniversal, out DateTimeOffset result))
            {
                throw Invalid(null, $"property '{name}' is not a date: '{value}'");
            }
            return result;
        }

        /// <summary>
        /// Returns the value of property <paramref name="name"/> of <paramref name="json"/>
        /// as a point in time.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The point in time.</returns>
        /// <exception cref="IssueTrackerException">If the property is missing, null,
        /// or not a valid date.</exception>
        public static DateTimeOffset GetDate(JObject json, string name)
        {
            return GetOptionalDate(json, name) ?? throw Invalid(null, $"property '{name}' is missing");
        }

        /// <summary>
        /// Returns property <paramref name="name"/> of <paramref name="json"/> as a JSON
        /// object, or null if the property is missing or null.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The nested object or null.</returns>
        /// <exception cref="IssueTrackerException">If the property is neither an object nor null.</exception>
        public static JObject GetOptionalObject(JObject json, string name)
        {
            JToken token = json[name];
            return token?.Type switch
            {
                null or JTokenType.Null or JTokenType.Undefined => null,
                JTokenType.Object => (JObject)token,
                _ => throw Invalid(null, $"property '{name}' is not an object")
            };
        }

        /// <summary>
        /// Returns property <paramref name="name"/> of <paramref name="json"/> as a JSON
        /// array, or an empty array if the property is missing or null.
        /// </summary>
        /// <param name="json">The object holding the property.</param>
        /// <param name="name">The name of the property.</param>
        /// <returns>The nested array, possibly empty.</returns>
        /// <exception cref="IssueTrackerException">If the property is neither an array nor null.</exception>
        public static JArray GetArray(JObject json, string name)
        {
            JToken token = json[name];
            return token?.Type switch
            {
                null or JTokenType.Null or JTokenType.Undefined => new JArray(),
                JTokenType.Array => (JArray)token,
                _ => throw Invalid(null, $"property '{name}' is not an array")
            };
        }

        /// <summary>
        /// Returns an exception reporting an invalid response.
        /// </summary>
        /// <param name="trackerName">The name of the issue tracker, or null if unknown.</param>
        /// <param name="problem">What is wrong with the response.</param>
        /// <param name="innerException">The exception that revealed the problem, if any.</param>
        /// <returns>The exception.</returns>
        public static IssueTrackerException Invalid(string trackerName, string problem, Exception innerException = null)
        {
            string source = trackerName == null ? "The issue tracker" : trackerName;
            return new IssueTrackerException(IssueTrackerErrorKind.InvalidResponse,
                                             $"{source} sent an unexpected response: {problem}.",
                                             innerException: innerException);
        }
    }
}
