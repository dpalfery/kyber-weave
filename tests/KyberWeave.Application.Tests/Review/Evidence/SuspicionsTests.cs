using KyberWeave.Application.Review.Evidence;
using KyberWeave.Application.Review.Rules;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using Xunit;

namespace KyberWeave.Application.Tests.Review.Evidence;

/// <summary>Code that is often wrong is found in each language, and the usual harmless forms of it are not.</summary>
public sealed class SuspicionsTests
{
    [Theory]
    [InlineData("a.cs", "try { Go(); } catch { }", "i")]
    [InlineData("a.cs", "try { Go(); }\ncatch (IOException)\n{\n}", "i")]
    [InlineData("a.cs", "try { Go(); } catch { /* the file is gone, which is fine */ }", "")]
    [InlineData("a.cs", "try { Go(); }\n// The file is gone, which is fine.\ncatch\n{\n}", "")]
    [InlineData("a.cs", "try { Go(); } catch { Log(); }", "")]
    [InlineData("a.ts", "try { go(); } catch (e) { }", "i")]
    [InlineData("a.ts", "go().catch(() => {});", "i")]
    [InlineData("a.ts", "go().catch(() => undefined)", "i")]
    [InlineData("a.ts", "go().catch(() => { /* fine */ });", "")]
    [InlineData("a.ts", "const a = \"catch { }\";", "")]
    [InlineData("a.swift", "do { try go() } catch { }", "i")]
    public void ADroppedErrorIsFound(string path, string code, string letters) => Assert.Equal(letters, In(path, code));

    [Theory]
    [InlineData("return new R { Failures = 0, Name = a };", "j")]
    [InlineData("return new R { Failures = (int?)null };", "j")]
    [InlineData("return new { failures = 0, name = a };", "j")]
    [InlineData("if (a) return new R { Failures = 0 };\nreturn new R { Failures = count };", "")]
    [InlineData("return r with { Failures = 0 };", "")]
    [InlineData("R r = new() { Failures = 0 };\nr.Failures = count;\nreturn r;", "")]
    [InlineData("R r = new() { Failures = 0 };\nr.Failures++;\nreturn r;", "")]
    [InlineData("R r = new() { Failures = 0 };\nr.Failures += count;\nreturn r;", "")]
    [InlineData("R r = new() { Failures = 0 };\nr.Failures = 0;\nreturn r;", "j")]
    [InlineData("int failures = 0;", "")]
    public void AValueThatNeverChangesIsFound(string code, string letters) => Assert.Equal(letters, In("a.cs", code));

    [Theory]
    [InlineData("a.cs", "int a = settings.Load().A;\nint b = settings.Load().B;", "k")]
    [InlineData("a.cs", "int a = settings.Load().A;\n\n\n\n\n\nint b = settings.Load().B;", "")]
    [InlineData("a.cs", "int a = settings.Load(1).A;\nint b = settings.Load(1).B;", "")]
    [InlineData("a.cs", "int a = reader.ReadInt32();\nint b = reader.ReadInt32();", "")]
    [InlineData("a.cs", "if (json.GetString() is null) return a;\nreturn json.GetString();", "")]
    [InlineData("a.cs", "string a = x.GetType();\nstring b = x.GetType();", "")]
    [InlineData("a.ts", "const a = store.getState();\nconst b = store.getState();", "k")]
    [InlineData("a.ts", "// store.getState()\nconst b = store.getState();", "")]
    public void ASecondReadRightAfterTheFirstIsFound(string path, string code, string letters) => Assert.Equal(letters, In(path, code));

    [Fact]
    public void TheSameReadInTwoMethodsIsNotASecondOne()
    {
        const string code = "class A\n{\n    int B() => s.Load();\n    int C() => s.Load();\n}\n";

        Assert.Empty(Suspicions.In(Source("a.cs", code) with { Methods = [new MethodFacts("B", 3, 3), new MethodFacts("C", 4, 4)] }));
    }

    /// <summary>The index can be older than the file, and then nobody knows whether both reads are in one method.</summary>
    [Fact]
    public void ASecondReadIsNotAskedAboutWhenTheMethodsAreUnknown() =>
        Assert.Empty(Suspicions.In(Source("a.ts", "function b() { return store.getState(); }\nfunction c() { return store.getState(); }\n") with { Methods = [] }));

    [Fact]
    public void WhatWasThereBeforeIsNotAsked() =>
        Assert.Empty(Suspicions.In(Source("a.cs", "class A\n{\n    void B()\n    {\n        try { Go(); } catch { }\n    }\n}\n") with { Added = new HashSet<int> { 2 } }));

    private static string In(string path, string code)
    {
        string text = path.EndsWith(".cs", StringComparison.Ordinal) ? $"class A\n{{\n    object B()\n    {{\n{code}\n    }}\n}}\n" : code;
        return string.Concat(Suspicions.In(Source(path, text)).Select(one => one.Letter));
    }

    private static ChangedSource Source(string path, string text)
    {
        string[] lines = text.Split('\n');
        return new ChangedSource(new ReviewChangedFile(path, null, ReviewChangeKind.Added, []), text)
        {
            Language = SourceLanguage.Of(path),
            Lines = lines,
            Code = IndexedOutline.CodeOnly(path, text).Split('\n'),
            Added = Enumerable.Range(1, lines.Length).ToHashSet(),
            Methods = [new MethodFacts("B", 1, lines.Length)]
        };
    }
}
