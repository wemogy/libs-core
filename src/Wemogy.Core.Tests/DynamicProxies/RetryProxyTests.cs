using System;
using System.Threading.Tasks;
using FluentAssertions;
using Polly.Contrib.WaitAndRetry;
using Wemogy.Core.DynamicProxies;
using Wemogy.Core.DynamicProxies.Extensions;
using Wemogy.Core.Errors;
using Wemogy.Core.Errors.Exceptions;
using Wemogy.Core.Tests.DynamicProxies.TestData;
using Xunit;

namespace Wemogy.Core.Tests.DynamicProxies;

public class RetryProxyTests
{
    private readonly Func<Exception> _exceptionFactory = () => Error.PreconditionFailed(
        "PreconditionFailed",
        "PreconditionFailed");

    [Fact]
    public async Task RetryProxy_ShouldWorkWhenAlwaysSuccessful()
    {
        // Arrange
        var flakyService = new FlakyService(
            0,
            _exceptionFactory);
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromSeconds(2),
                5));
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var doSomethingException = Record.Exception(() => wrappedFlakyService.DoSomething());
        flakyService.Reset();
        var doSomethingAsyncException = await Record.ExceptionAsync(() => wrappedFlakyService.DoSomethingAsync());
        flakyService.Reset();
        var getSomethingResult = wrappedFlakyService.GetSomething();
        flakyService.Reset();
        var getSomethingAsyncResult = await wrappedFlakyService.GetSomethingAsync();
        flakyService.Reset();

        // Assert
        doSomethingException.Should().BeNull();
        doSomethingAsyncException.Should().BeNull();
        getSomethingResult.Should().Be(FlakyService.GetSomethingResult);
        getSomethingAsyncResult.Should().Be(FlakyService.GetSomethingResult);
    }

    [Fact]
    public async Task RetryProxy_ShouldWorkWhenFailsUnderMaxFailedAttempts()
    {
        // Arrange
        var flakyService = new FlakyService(
            3,
            _exceptionFactory);
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromMilliseconds(200),
                5));
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var doSomethingException = Record.Exception(() => wrappedFlakyService.DoSomething());
        flakyService.Reset();
        var doSomethingAsyncException = await Record.ExceptionAsync(() => wrappedFlakyService.DoSomethingAsync());
        flakyService.Reset();
        var getSomethingResult = wrappedFlakyService.GetSomething();
        flakyService.Reset();
        var getSomethingAsyncResult = await wrappedFlakyService.GetSomethingAsync();
        flakyService.Reset();

        // Assert
        doSomethingException.Should().BeNull();
        doSomethingAsyncException.Should().BeNull();
        getSomethingResult.Should().Be(FlakyService.GetSomethingResult);
        getSomethingAsyncResult.Should().Be(FlakyService.GetSomethingResult);
    }

    [Fact]
    public async Task RetryProxy_ShouldWorkWhenFailsAboveMaxFailedAttempts()
    {
        // Arrange
        var flakyService = new FlakyService(
            5,
            _exceptionFactory);
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromMilliseconds(200),
                1));
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var doSomethingException = Record.Exception(() => wrappedFlakyService.DoSomething());
        flakyService.Reset();
        var doSomethingAsyncException = await Record.ExceptionAsync(() => wrappedFlakyService.DoSomethingAsync());
        flakyService.Reset();
        var getSomethingException = Record.Exception(() => wrappedFlakyService.GetSomething());
        flakyService.Reset();
        var getSomethingAsyncException = await Record.ExceptionAsync(() => wrappedFlakyService.GetSomethingAsync());
        flakyService.Reset();

        // Assert
        doSomethingException.Should().NotBeNull();
        doSomethingException.Should().BeOfType<PreconditionFailedErrorException>();
        doSomethingAsyncException.Should().NotBeNull();
        doSomethingAsyncException.Should().BeOfType<PreconditionFailedErrorException>();
        getSomethingException.Should().NotBeNull();
        getSomethingException.Should().BeOfType<PreconditionFailedErrorException>();
        getSomethingAsyncException.Should().NotBeNull();
        getSomethingAsyncException.Should().BeOfType<PreconditionFailedErrorException>();
    }

    [Fact]
    public void RetryProxy_ShouldRetryWhenThePredicateHolds()
    {
        // Arrange
        var flakyService = new FlakyService(
            2,
            () => Error.PreconditionFailed(
                "Transient",
                "Transient"));
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromMilliseconds(10),
                3),
            e => e.Code == "Transient");
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var getSomethingResult = wrappedFlakyService.GetSomething();

        // Assert
        getSomethingResult.Should().Be(FlakyService.GetSomethingResult);
        flakyService.Attempts.Should().Be(3);
    }

    [Fact]
    public void RetryProxy_ShouldNotRetryWhenThePredicateDoesNotHold()
    {
        // Arrange: the same exception type the proxy handles, but a cause the predicate rejects -
        // a deterministic failure that a replay would only confirm, at the cost of the backoff
        var flakyService = new FlakyService(
            1,
            () => Error.PreconditionFailed(
                "Deterministic",
                "Deterministic"));
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromMilliseconds(10),
                3),
            e => e.Code == "Transient");
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var getSomethingException = Record.Exception(() => wrappedFlakyService.GetSomething());

        // Assert: it surfaced on the first attempt, instead of after three more
        getSomethingException.Should().BeOfType<PreconditionFailedErrorException>();
        flakyService.Attempts.Should().Be(1);
    }

    [Fact]
    public void RetryProxy_ShouldOnlyRetryTheMethodsInTheFilter()
    {
        // Arrange
        var flakyService = new FlakyService(
            1,
            _exceptionFactory);
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
                Backoff.ExponentialBackoff(
                    TimeSpan.FromMilliseconds(10),
                    3))
            .OnlyForMethodsWithName(nameof(IFlakyService.GetSomething));
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var getSomethingResult = wrappedFlakyService.GetSomething();
        var getSomethingAttempts = flakyService.Attempts;
        flakyService.Reset();
        var doSomethingException = Record.Exception(() => wrappedFlakyService.DoSomething());

        // Assert: the filtered method recovered, the one outside the filter was passed through
        // untouched and threw on its first attempt
        getSomethingResult.Should().Be(FlakyService.GetSomethingResult);
        getSomethingAttempts.Should().Be(2);
        doSomethingException.Should().BeOfType<PreconditionFailedErrorException>();
        flakyService.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task RetryProxy_ShouldApplyThePredicateToAsynchronousMethods()
    {
        // Arrange: an asynchronous method hands the failure back as a faulted task instead of
        // throwing into the policy's delegate, so the predicate is exercised on that path too -
        // once for Task, once for Task<TResult>
        var transientService = new FlakyService(
            1,
            () => Error.PreconditionFailed(
                "Transient",
                "Transient"));
        var deterministicService = new FlakyService(
            1,
            () => Error.PreconditionFailed(
                "Deterministic",
                "Deterministic"));
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
            Backoff.ExponentialBackoff(
                TimeSpan.FromMilliseconds(10),
                3),
            e => e.Code == "Transient");
        var wrappedTransientService = retryProxy.Wrap<IFlakyService>(transientService);
        var wrappedDeterministicService = retryProxy.Wrap<IFlakyService>(deterministicService);

        // Act
        var getSomethingAsyncResult = await wrappedTransientService.GetSomethingAsync();
        var getSomethingAsyncAttempts = transientService.Attempts;
        transientService.Reset();
        var doSomethingAsyncException =
            await Record.ExceptionAsync(() => wrappedTransientService.DoSomethingAsync());
        var doSomethingAsyncAttempts = transientService.Attempts;

        var rejectedGetException =
            await Record.ExceptionAsync(() => wrappedDeterministicService.GetSomethingAsync());
        var rejectedGetAttempts = deterministicService.Attempts;
        deterministicService.Reset();
        var rejectedDoException =
            await Record.ExceptionAsync(() => wrappedDeterministicService.DoSomethingAsync());

        // Assert: the accepted cause recovered on the second attempt, the rejected one surfaced
        // on the first instead of after three more
        getSomethingAsyncResult.Should().Be(FlakyService.GetSomethingResult);
        getSomethingAsyncAttempts.Should().Be(2);
        doSomethingAsyncException.Should().BeNull();
        doSomethingAsyncAttempts.Should().Be(2);

        rejectedGetException.Should().BeOfType<PreconditionFailedErrorException>();
        rejectedGetAttempts.Should().Be(1);
        rejectedDoException.Should().BeOfType<PreconditionFailedErrorException>();
        deterministicService.Attempts.Should().Be(1);
    }

    [Fact]
    public async Task RetryProxy_ShouldOnlyRetryTheAsynchronousMethodsInTheFilter()
    {
        // Arrange
        var flakyService = new FlakyService(
            1,
            _exceptionFactory);
        var retryProxy = new RetryProxy<PreconditionFailedErrorException>(
                Backoff.ExponentialBackoff(
                    TimeSpan.FromMilliseconds(10),
                    3))
            .OnlyForMethodsWithName(nameof(IFlakyService.GetSomethingAsync));
        var wrappedFlakyService = retryProxy.Wrap<IFlakyService>(flakyService);

        // Act
        var getSomethingAsyncResult = await wrappedFlakyService.GetSomethingAsync();
        var getSomethingAsyncAttempts = flakyService.Attempts;
        flakyService.Reset();
        var doSomethingAsyncException =
            await Record.ExceptionAsync(() => wrappedFlakyService.DoSomethingAsync());

        // Assert: the filtered method recovered, the one outside the filter was passed through
        // untouched and faulted on its first attempt
        getSomethingAsyncResult.Should().Be(FlakyService.GetSomethingResult);
        getSomethingAsyncAttempts.Should().Be(2);
        doSomethingAsyncException.Should().BeOfType<PreconditionFailedErrorException>();
        flakyService.Attempts.Should().Be(1);
    }
}
