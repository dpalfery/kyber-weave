using KyberWeave.Application.Review.Evidence;
using KyberWeave.Domain.Review.Evidence;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Evidence;

/// <summary>Every place where a method can end is found with its conditions, in C# by its parser and elsewhere by the layout.</summary>
public sealed class MethodReaderTests
{
    [Fact]
    public void EachBranchOfACSharpMethodIsAWayOut()
    {
        MethodFacts method = Assert.Single(Read(
            "A.cs",
            """
            class A
            {
                /// <summary>Gives the text, or <see cref="Empty"/> when there is none.</summary>
                string B(string? a)
                {
                    if (a is null)
                        throw new ArgumentNullException(nameof(a));
                    try
                    {
                        return a.Length > 3 ? a[..3] : a;
                    }
                    catch (IOException)
                    {
                        return Empty;
                    }
                }
            }
            """));

        Assert.Equal(("B", 4, 16), (method.Name, method.Line, method.EndLine));
        Assert.Equal("Gives the text, or Empty when there is none.", method.Promise);
        Assert.Equal(
            ["7 throw new ArgumentNullException(nameof(a)) [a is null]", "10 return a[..3] [a.Length > 3]", "10 return a [not (a.Length > 3)]", "14 return Empty [catch (IOException)]"],
            method.WaysOut.Select(Show));
        Assert.Equal("IOException", Assert.Single(method.Caught).Text);
    }

    /// <summary>What a lambda gives back is not what its method gives back, and a function inside another is a method of its own.</summary>
    [Fact]
    public void OnlyTheMethodsOwnEndingsCount()
    {
        IReadOnlyList<MethodFacts> methods = Read("A.cs", "class A\n{\n    void B()\n    {\n        C(one => { return 1; });\n        int D() => 2;\n    }\n}");

        Assert.Equal(["B: 7 reaches its end []", "D: 6 return 2 []"], methods.Select(one => $"{one.Name}: {string.Join("; ", one.WaysOut.Select(Show))}"));
    }

    [Fact]
    public void ARustFunctionEndsWithItsLastExpression()
    {
        const string text =
            """
            /// The delay before a restart.
            fn delay(
                failures: u32,
            ) -> Duration {
                if failures == 0 {
                    return Duration::ZERO;
                }
                let seconds = read()?;
                Duration::from_secs(seconds)
                    .min(MAX)
            }
            """;

        MethodFacts method = Assert.Single(Read("a.rs", text, new SourceSpan("delay", 2, 11)));

        Assert.Equal("The delay before a restart.", method.Promise);
        Assert.Equal(["6 return Duration::ZERO; [if failures == 0]", "8 let seconds = read()?; []", "9 Duration::from_secs(seconds) []"], method.WaysOut.Select(Show));
    }

    [Theory]
    [InlineData("a.tsx", "function A() {\n  if (!ready) {\n    return null;\n  }\n  return <p>return</p>;\n}", "3 return null; [if (!ready)]|5 return <p>return</p>; []")]
    [InlineData("a.py", "def a(b):\n    if not b:\n        raise ValueError(\"return\")\n    # return nothing\n    return b", "3 raise ValueError(\"return\") [if not b:]|5 return b []")]
    [InlineData("a.swift", "func a() throws {\n    guard let b else {\n        throw Oops()\n    }\n}", "3 throw Oops() [guard let b else]")]
    public void OtherLanguagesAreReadByTheirLayout(string path, string text, string expected) =>
        Assert.Equal(expected.Split('|'), Assert.Single(Read(path, text, new SourceSpan("a", 1, text.Split('\n').Length))).WaysOut.Select(Show));

    [Fact]
    public void APlaceThatTheFileDoesNotHaveIsLeftOut() => Assert.Empty(Read("a.py", "def a(): pass", new SourceSpan("a", 1, 9)));

    private static IReadOnlyList<MethodFacts> Read(string path, string text, params SourceSpan[] spans) => MethodReader.Read(path, text, spans);

    private static string Show(WayOut way) => $"{way.Line} {way.Code} [{string.Join("; ", way.When)}]";
}
