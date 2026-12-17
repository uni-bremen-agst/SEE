using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SEE.Issues
{
    /// <summary>
    /// A way of finding out which parts of the software an issue relates to.
    /// </summary>
    public interface IIssueLinkStrategy
    {
        /// <summary>
        /// The name of this strategy as shown to users.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Returns what <paramref name="issue"/> refers to according to this strategy.
        /// The result may contain references to things no node exists for.
        /// </summary>
        /// <param name="issue">The issue whose references are to be found.</param>
        /// <param name="cancellationToken">Token to cancel the search.</param>
        /// <returns>The references found; may be empty.</returns>
        UniTask<IList<NodeReference>> FindReferencesAsync(Issue issue, CancellationToken cancellationToken = default);
    }
}
