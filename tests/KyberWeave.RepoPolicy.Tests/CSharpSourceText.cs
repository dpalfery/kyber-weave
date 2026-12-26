using Xunit;

namespace KyberWeave.Tests;

/// <summary>Cuts C# source text apart for the scans that read product source as their subject.</summary>
internal static class CSharpSourceText
{
    /// <summary>The body of the first private method with a name, braces included.</summary>
    /// <param name="source">The file's text.</param>
    /// <param name="methodName">The method.</param>
    /// <returns>The body.</returns>
    internal static string ExtractPrivateMethod(string source, string methodName)
    {
        int searchFrom = 0;
        while (true)
        {
            int methodNameIndex = source.IndexOf(
                $"{methodName}(",
                searchFrom,
                StringComparison.Ordinal);
            Assert.True(methodNameIndex >= 0, $"Method '{methodName}' was not found.");
            int lineStart = source.LastIndexOf('\n', methodNameIndex) + 1;
            string declarationPrefix = source[lineStart..methodNameIndex];
            if (declarationPrefix.Contains("private", StringComparison.Ordinal))
            {
                int bodyStart = source.IndexOf('{', methodNameIndex);
                Assert.True(bodyStart >= 0);
                int depth = 0;
                for (int index = bodyStart; index < source.Length; index++)
                {
                    depth += source[index] switch
                    {
                        '{' => 1,
                        '}' => -1,
                        _ => 0
                    };
                    if (depth == 0)
                        return source[bodyStart..(index + 1)];
                }
            }

            searchFrom = methodNameIndex + methodName.Length;
        }
    }
}
