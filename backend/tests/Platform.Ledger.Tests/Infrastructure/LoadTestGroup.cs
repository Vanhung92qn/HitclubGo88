namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// Load tests (fuzz, deadlock hammer, benchmark) open dozens of connections and depend on timing. They run alone,
/// after every parallel test: they cannot exhaust <c>max_connections</c> for other tests, and other tests cannot
/// skew what they measure.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class LoadTestGroup;
