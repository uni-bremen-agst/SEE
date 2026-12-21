using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.Tools.CypherQueryEngine
{
    /// <summary>
    /// Contains the RETURN clause in usable form.
    /// </summary>
    public class ReturnRequest
    {
        /// <summary>
        /// A list of columns, later used in QueryResult
        /// </summary>
        public List<ReturnColumn> Requests { get; set; }

        /// <summary>
        /// Initializes a new ReturnRequest with the specified list of return columns.
        /// </summary>
        /// <param name="requests">The list of columns to be included in the query result.</param>
        public ReturnRequest(List<ReturnColumn> requests)
        {
            Requests = requests;
        }
    }

    /// <summary>
    /// A Column of a table (QueryResult).
    /// Either only has a Variable or has both a Variable and Property.
    /// </summary>
    public class ReturnColumn
    {
        /// <summary>
        /// Variable to search in MATCH Pattern
        /// </summary>
        public string Variable { get; set; }

        /// <summary>
        /// Determines which Property is searched for.
        /// </summary>
        public string? Property { get; set; }

        /// <summary>
        /// Initializes a new ReturnColumn with the specified variable and optional property.
        /// </summary>
        /// <param name="variable">The variable to be returned from the MATCH pattern.</param>
        /// <param name="property">The property to be returned, or null if the entire graph element is requested.</param>
        public ReturnColumn(string variable, string? property)
        {
            Variable = variable;
            Property = property;
        }
    }
}
