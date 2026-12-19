using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using SEE;
using SEE.Controls;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.Graphs;
using SEE.GraphElementRefs;
using SEE.Tools.CypherQueryEngine;
using SEE.Utils;

namespace SEE.UI.Window.CypherQueryWindow
{
    /// <summary>
    /// Represents one row of a Cypher query result table.
    /// </summary>
    public class CypherQueryWindowRow : MonoBehaviour
    {
        /// <summary>
        /// List of all CypherQueryCells in row.
        /// </summary>
        public List<CypherQueryWindowCell> Cells {get;set;}= new();

        /// <summary>
        /// The project path to the cell prefab.
        /// </summary>
        private const string cypherQueryWindowCellPrefab = "Prefabs/UI/CypherQueryWindow/CypherQueryWindowCell";

        /// <summary>
        /// Adds a cell to this row and initializes it with the given value.
        /// </summary>
        /// <param name="value">The value displayed by the cell.</param>
        /// <param name="reference">
        /// The graph element reference, if the value represents a graph element.
        /// </param>
        public void AddCell(object value, GraphElementRef reference = null)
        {
            GameObject cellObject = PrefabInstantiator.InstantiatePrefab(
                cypherQueryWindowCellPrefab,
                transform,
                false
            );

            CypherQueryWindowCell cell = cellObject.MustGetComponent<CypherQueryWindowCell>();

            cell.Initialize(value, reference);
            Cells.Add(cell);
        }

        /// <summary>
        /// Adds a cell with just a string as part of the HeaderRow.
        /// This means a headerCell is at the top of the column and contains the name of the column.
        /// </summary>
        /// <param name="str">The name of the Column</param>
        public void AddHeaderCell(string str)
        {
            GameObject cellObject = PrefabInstantiator.InstantiatePrefab(
                cypherQueryWindowCellPrefab,
                transform,
                false
            );
            CypherQueryWindowCell cell = cellObject.MustGetComponent<CypherQueryWindowCell>();

            cell.InitializeHeader(str);
            Cells.Add(cell);
        }
    }
}
