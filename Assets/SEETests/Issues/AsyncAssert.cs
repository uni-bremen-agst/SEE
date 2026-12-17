using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SEE.Issues
{
    /// <summary>
    /// Assertions on asynchronous operations for the issue tracker tests.
    /// </summary>
    internal static class AsyncAssert
    {
        /// <summary>
        /// Awaits <paramref name="action"/> and returns the <see cref="IssueTrackerException"/>
        /// it throws. Fails the test if it throws none.
        /// </summary>
        /// <typeparam name="T">The result type of <paramref name="action"/>.</typeparam>
        /// <param name="action">The action expected to fail.</param>
        /// <returns>The thrown exception.</returns>
        public static Task<IssueTrackerException> CatchAsync<T>(Func<UniTask<T>> action)
        {
            return CatchAsync<IssueTrackerException, T>(action);
        }

        /// <summary>
        /// Awaits <paramref name="action"/> and returns the exception of type
        /// <typeparamref name="TException"/> it throws. Fails the test if it throws none.
        /// </summary>
        /// <typeparam name="TException">The type of the expected exception.</typeparam>
        /// <typeparam name="T">The result type of <paramref name="action"/>.</typeparam>
        /// <param name="action">The action expected to fail.</param>
        /// <returns>The thrown exception.</returns>
        public static async Task<TException> CatchAsync<TException, T>(Func<UniTask<T>> action)
            where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException e)
            {
                return e;
            }
            Assert.Fail($"Expected an exception of type {typeof(TException).Name}.");
            return null;
        }
    }
}
