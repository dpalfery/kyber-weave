namespace KyberWeave.Tests;

/// <summary>Output in the shape the test runners print, for the tests that digest it.</summary>
internal static class TestRunnerOutputSamples
{
    /// <summary>One failed test as <c>dotnet test</c> prints it.</summary>
    internal static string VsTestFailure(string name, string assertion) => $"""
          Failed {name} [12 ms]
          Error Message:
           {assertion}
          Expected: 2
          Actual:   3
          Stack Trace:
             at {name}() in /repo/tests/OrdersTests.cs:line 40
        """;
}
