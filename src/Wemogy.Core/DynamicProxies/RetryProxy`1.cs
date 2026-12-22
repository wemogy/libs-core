using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Castle.DynamicProxy;
using Polly;
using Polly.Retry;

namespace Wemogy.Core.DynamicProxies
{
    /// <summary>
    ///     Retries the methods of the wrapped interface when they throw <typeparamref name="TException"/>.
    ///     <para>
    ///         By default every method of the interface is retried, and every
    ///         <typeparamref name="TException"/> is treated as retryable. Neither is always right: a
    ///         method that takes a precondition from its caller cannot succeed on a replay, and an
    ///         exception type usually covers both the transient cause worth retrying and the
    ///         deterministic one that only burns attempts and backoff. Narrow the proxy with a
    ///         <c>shouldRetry</c> predicate, with <see cref="OnlyForMethodsWithName"/>, or with both.
    ///     </para>
    /// </summary>
    /// <typeparam name="TException">The exception type that triggers a retry</typeparam>
    public class RetryProxy<TException> : AsyncInterceptorBase
        where TException : Exception
    {
        private readonly AsyncRetryPolicy _retryPolicy;

        // a hash set rather than a list: this runs on every intercepted call, and a proxy that
        // wraps a busy interface would otherwise pay a scan per invocation
        private readonly HashSet<string> _methodNameFilter;

        /// <summary>
        ///     Initializes a new instance of the <see cref="RetryProxy{TException}"/> class that
        ///     retries every <typeparamref name="TException"/> thrown by any method.
        /// </summary>
        /// <param name="delay">One delay per retry, e.g. from <c>Backoff.ExponentialBackoff</c></param>
        public RetryProxy(IEnumerable<TimeSpan> delay)
            : this(
                delay,
                _ => true)
        {
        }

        /// <summary>
        ///     Initializes a new instance of the <see cref="RetryProxy{TException}"/> class that
        ///     retries a <typeparamref name="TException"/> only when <paramref name="shouldRetry"/>
        ///     holds, so a deterministic failure of the same type surfaces on the first attempt
        ///     instead of being replayed.
        /// </summary>
        /// <param name="delay">One delay per retry, e.g. from <c>Backoff.ExponentialBackoff</c></param>
        /// <param name="shouldRetry">Decides whether a caught exception is worth retrying</param>
        public RetryProxy(IEnumerable<TimeSpan> delay, Func<TException, bool> shouldRetry)
        {
            _retryPolicy = Policy
                .Handle(shouldRetry)
                .WaitAndRetryAsync(delay);
            _methodNameFilter = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>
        ///     Limits the retry to the methods with the given names, by simple name, so every
        ///     overload of a name is covered. Methods outside the filter are passed through
        ///     untouched, exactly as if the interface were not wrapped at all.
        ///     <para>
        ///         Use this when retrying is only correct for some of the methods, e.g. when one
        ///         re-reads its state before it writes and therefore has a fresh precondition on the
        ///         next attempt, while another writes a precondition its caller supplied and would
        ///         just replay the same doomed request.
        ///     </para>
        /// </summary>
        /// <param name="methodNames">The simple names of the methods to retry</param>
        /// <returns>The same proxy, so the call can be chained onto the constructor</returns>
        public RetryProxy<TException> OnlyForMethodsWithName(params string[] methodNames)
        {
            foreach (var methodName in methodNames)
            {
                _methodNameFilter.Add(methodName);
            }

            return this;
        }

        protected override Task InterceptAsync(
            IInvocation invocation,
            IInvocationProceedInfo proceedInfo,
            Func<IInvocation, IInvocationProceedInfo, Task> proceed)
        {
            if (!ShouldRetryMethod(invocation))
            {
                return proceed(
                    invocation,
                    proceedInfo);
            }

            return _retryPolicy.ExecuteAsync(
                () => proceed(
                    invocation,
                    proceedInfo));
        }

        protected override Task<TResult> InterceptAsync<TResult>(
            IInvocation invocation,
            IInvocationProceedInfo proceedInfo,
            Func<IInvocation, IInvocationProceedInfo, Task<TResult>> proceed)
        {
            if (!ShouldRetryMethod(invocation))
            {
                return proceed(
                    invocation,
                    proceedInfo);
            }

            return _retryPolicy.ExecuteAsync(
                () => proceed(
                    invocation,
                    proceedInfo));
        }

        private bool ShouldRetryMethod(IInvocation invocation)
        {
            // an empty filter means the proxy was not narrowed, so every method is retried
            return _methodNameFilter.Count == 0 || _methodNameFilter.Contains(invocation.Method.Name);
        }
    }
}
