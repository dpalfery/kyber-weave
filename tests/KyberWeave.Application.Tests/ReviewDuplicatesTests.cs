using KyberWeave.Cli.Commands.Review;
using KyberWeave.Contracts.Repositories;
using KyberWeave.Core.Configuration;
using KyberWeave.Core.Review;
using KyberWeave.Domain.CodeGraph;
using Xunit;
using YamlDotNet.Core;

namespace KyberWeave.Tests;

/// <summary>
/// The duplicates gate is only useful if it never merges two bodies that differ. Recall is a
/// tuning question and can be argued about; a false cluster is a finding the council reports
/// against code that is fine, so these tests pin precision first and threshold behaviour
/// second. Every case is a source fixture on disk plus a synthetic node set — no CodeGraph
/// index and no sqlite3.
/// </summary>
public sealed class ReviewDuplicatesTests : IDisposable
{
    private readonly InMemoryReviewServices _services = new();

    public void Dispose()
    {
        _services.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Body = """
        public int Total(IReadOnlyList<int> values)
        {
            int sum = 0;
            foreach (int value in values)
                sum += value;
            return sum;
        }
        """;

    private void Write(string relativePath, string content)
    {
        string full = Path.Combine(_services.Root, relativePath);
        _services.Files.CreateDirectory(Path.GetDirectoryName(full)!);
        _services.Files.WriteAllText(full, content);
    }

    private int LineCount(string relativePath) =>
        _services.Files.ReadLines(Path.Combine(_services.Root, relativePath)).Count();

    private static CodeGraphNode Method(string name, string file, int startLine, int endLine) =>
        Node("method", name, file, startLine, endLine);

    private static CodeGraphNode Node(string kind, string name, string file, int startLine, int endLine) =>
        new($"id-{kind}-{name}-{startLine}", kind, name, $"N.{name}", file, "csharp", startLine, endLine);

    private DuplicateReport Detect(IReadOnlyList<CodeGraphNode> nodes, int minimumLines = 4) =>
        _services.Duplicates.Detect(
            _services.Root,
            nodes,
            new ReviewDuplicates(minimumLines),
            ".codegraph/codegraph.db",
            indexModifiedUtc: null);

    [Fact]
    public void TwoIdenticalBodiesInDifferentFilesFormOneCluster()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        DuplicateCluster cluster = Assert.Single(report.Clusters);
        Assert.Equal(2, cluster.Members.Count);
        Assert.Equal(["A.cs", "B.cs"], cluster.Members.Select(m => m.File));
    }

    /// <summary>
    /// The duplicates gate reads each symbol's file whole, so a file over the size cap every other read of a named
    /// path applies is treated as unreadable: its symbols are not compared. A file at the cap is still read.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void AFileOverTheSizeCapIsNotReadAndItsSymbolsAreNotCompared(int bytesOverTheCap, int clusters)
    {
        int total = checked((int)ReviewSeatInput.MaxFileBytes + bytesOverTheCap);
        Write("A.cs", Body + "\n" + new string('/', total - Body.Length - 1));
        Write("B.cs", Body);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        Assert.Equal(clusters, report.Clusters.Count);
    }

    [Fact]
    public void DifferentNamesOverTheSameBodyStillCluster()
    {
        // The signature line is dropped on purpose: a body copied under a new name is the
        // duplication this gate exists to find, and keeping the signature would hide it.
        Write("A.cs", Body);
        Write("B.cs", Body.Replace("Total", "Sum", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Sum", "B.cs", 1, 7)]);

        DuplicateCluster cluster = Assert.Single(report.Clusters);
        Assert.Equal(["Sum", "Total"], cluster.Members.Select(m => m.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("        // a comment nobody reads")]
    [InlineData("")]
    [InlineData("        /// <summary>Adds them up.</summary>")]
    [InlineData("        /* and a block one */")]
    public void CommentAndBlankLineDifferencesDoNotPreventClustering(string inserted)
    {
        Write("A.cs", Body);
        string[] lines = Body.Split('\n');
        Write("B.cs", string.Join('\n', [lines[0], inserted, .. lines[1..]]));

        DuplicateReport report = Detect(
            [Method("Total", "A.cs", 1, LineCount("A.cs")), Method("Total", "B.cs", 1, LineCount("B.cs"))]);

        Assert.Single(report.Clusters);
    }

    [Fact]
    public void IndentationAndInteriorSpacingDifferencesDoNotPreventClustering()
    {
        Write("A.cs", Body);
        Write("B.cs", Body.Replace("sum += value;", "    sum  +=  value;", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        Assert.Single(report.Clusters);
    }

    [Fact]
    public void AGenuinelyDifferentBodyDoesNotCluster()
    {
        Write("A.cs", Body);
        Write("B.cs", Body.Replace("sum += value;", "sum -= value;", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void ATrailingCommentIsTreatedAsADifference()
    {
        // Deliberate, and the reason is in DuplicateDetector's remarks: stripping trailing
        // comments safely means knowing whether '//' sits inside a string literal. Missing a
        // cluster costs recall; merging two bodies that differ costs trust.
        Write("A.cs", Body);
        Write("B.cs", Body.Replace("sum += value;", "sum += value; // accumulate", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void ParameterLinesOfAWrappedSignatureAreNotCountedAsBody()
    {
        const string forwarding = """
            protected Reader(
                string path,
                IBreaker breaker,
                IFiles files)
                : base(path, breaker, files)
            {
            }
            """;
        Write("A.cs", forwarding);
        Write("B.cs", forwarding);

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, 7), Method("Reader", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(0, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("base", "")]
    [InlineData("this", "")]
    [InlineData("base", " { }")]
    public void AConstructorThatOnlyForwardsItsArgumentsIsNotCompared(string target, string inlineBody)
    {
        string forwarding = $"""
            protected Reader(string path, IBreaker breaker, IFiles files, ILog log)
                : {target}(
                    path,
                    breaker,
                    files,
                    log){inlineBody}
            """ + (inlineBody.Length == 0 ? "\n{\n}" : string.Empty);
        Write("A.cs", forwarding);
        Write("B.cs", forwarding);
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, end), Method("Reader", "B.cs", 1, end)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(0, report.SymbolsConsidered);
    }

    private const string WorkingConstructor = """
        protected Reader(
            string path)
            : base(path)
        {
            one = 1;
            two = 2;
            three = 3;
        }
        """;

    [Fact]
    public void AForwardingConstructorThatAlsoDoesWorkIsStillCompared()
    {
        Write("A.cs", WorkingConstructor);
        Write("B.cs", WorkingConstructor);

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, 8), Method("Reader", "B.cs", 1, 8)]);

        Assert.Equal(4, Assert.Single(report.Clusters).NormalizedLines);
    }

    [Fact]
    public void ConstructorsPassingDifferentBaseArgumentsDoNotCluster()
    {
        Write("A.cs", WorkingConstructor);
        Write("B.cs", WorkingConstructor.Replace("base(path)", "base(null)", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, 8), Method("Reader", "B.cs", 1, 8)]);

        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void BaseArgumentsWrappedFromTheSignatureLineAreKept()
    {
        const string wrapped = """
            protected Reader(string path) : base(
                path,
                1)
            {
                one = 1;
                two = 2;
            }
            """;
        Write("A.cs", wrapped);
        Write("B.cs", wrapped.Replace("    1)", "    2)", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, 7), Method("Reader", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("int b")]
    [InlineData("string b = \")\"")]
    [InlineData("string b = \"(\"")]
    [InlineData("char b = '('")]
    [InlineData("(int X, int Y) b")]
    public void AnExpressionStartingOnTheLastParameterLineIsKept(string lastParameter)
    {
        string source = $"""
            private static (int Low, int High) Range(
                int a,
                {lastParameter}) => First(a)
                .Then(1)
                .Then(2)
                .Then(3);
            """;
        Write("A.cs", source);
        Write("B.cs", source);
        Write("C.cs", source.Replace("First", "Other", StringComparison.Ordinal));

        DuplicateReport report = Detect(
            [Method("Range", "A.cs", 1, 6), Method("Range", "B.cs", 1, 6), Method("Range", "C.cs", 1, 6)]);

        DuplicateCluster cluster = Assert.Single(report.Clusters);
        Assert.Equal(["A.cs", "B.cs"], cluster.Members.Select(m => m.File));
        Assert.Equal(4, cluster.NormalizedLines);
    }

    [Fact]
    public void AClosingParenthesisInsideAStringDoesNotEndTheParameterList()
    {
        const string source = """
            private int Range(
                string open = ")",
                int first = 0)
            {
                one = 1;
                two = 2;
                three = 3;
                four = 4;
            }
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("first", "other", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, 9), Method("Range", "B.cs", 1, 9)]);

        Assert.Equal(4, Assert.Single(report.Clusters).NormalizedLines);
    }

    [Theory]
    [InlineData("int x // (\n) {")]
    [InlineData("int x /* ( */) {")]
    [InlineData("int x /* (\nstill ( */) {")]
    public void CommentsInTheSignatureNeverHideADifferingStatement(string signatureEnd)
    {
        string source = "private void Range(\n" + signatureEnd + """

                First(")"); // )
                two = 2;
                three = 3;
                four = 4;
                five = 5;
            }
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("First", "Other", StringComparison.Ordinal));
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, end), Method("Range", "B.cs", 1, end)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("Range(\nchar quote = '\"', char open = '(')")]
    [InlineData("Range(\nchar quote = '\\'', char open = '(')")]
    [InlineData("Range(\nstring path = @\"C:\\\", string open = \"(\")")]
    [InlineData("Range(\nstring path = @\"a\"\"(\")")]
    [InlineData("Range(\nstring open = \"\"\"a \" (\"\"\")")]
    [InlineData("Range(\nstring s = $\"{'\"'}(\")")]
    [InlineData("Range(\nstring s = $\"{{ {Name(\"a\")} \\\"(\")")]
    [InlineData("Range(\nstring s = $@\"{Name(\"a\")}\"\"(\")")]
    [InlineData("Range(\nstring s = $\"{Day:hh\\\"(}\")")]
    [InlineData("Range(\nstring s = $$\"\"\"{} {{Name(\"\"\"(\"\"\")}} \"\"\")")]
    [InlineData("Range/*x*/()")]
    [InlineData("Range /* a */ /* b */ (int x) /* c */")]
    public void NothingInTheSignatureHidesTheExpressionAfterIt(string signature)
    {
        string source = "private static Chain " + signature + """
             => First(")")
                .Then(1)
                .Then(2)
                .Then(3)
                .Then(4);
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("First", "Other", StringComparison.Ordinal));
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, end), Method("Range", "B.cs", 1, end)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Fact]
    public void AnInitializerAfterACommentIsKept()
    {
        const string source = """
            protected Reader(string path)/*x*/:base(Validate(path)) {
                one = 1;
                two = 2;
                three = 3;
                four = 4;
            }
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("Validate", "Other", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, 6), Method("Reader", "B.cs", 1, 6)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("int x) // => old", "int x) // => new")]
    [InlineData("string s = @\"\nold\n// \")", "string s = @\"\nnew\n// \")")]
    [InlineData("int x /* old\n* old */)", "int x /* new\n* new */)")]
    public void LiteralsAndCommentsInTheSignatureDoNotSeparateIdenticalBodies(string first, string second)
    {
        const string body = """

            {
                one = 1;
                two = 2;
                three = 3;
                four = 4;
            }
            """;
        Write("A.cs", "private void Range(\n" + first + body);
        Write("B.cs", "private void Range(\n" + second + body);
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, end), Method("Range", "B.cs", 1, end)]);

        Assert.Equal(4, Assert.Single(report.Clusters).NormalizedLines);
    }

    [Fact]
    public void ABraceThatIsStringContentKeepsBodiesApart()
    {
        const string source = """
            private static string Text(
                int unused) => @"{
            one
            two
            three";
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("{", "", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Text", "A.cs", 1, 5), Method("Text", "B.cs", 1, 5)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Fact]
    public void ABlankLineInsideALiteralKeepsBodiesApart()
    {
        const string source = """
            private static string Text()
            {
                return @"one

                two
                three
                four";
            }
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("one\n\n", "one\n", StringComparison.Ordinal));

        DuplicateReport report = Detect(
            [Method("Text", "A.cs", 1, LineCount("A.cs")), Method("Text", "B.cs", 1, LineCount("B.cs"))]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("$@\"{\n", "\n}\"", true)]
    [InlineData("$\"\"\"\n{\n", "\n}\n\"\"\"", true)]
    [InlineData("$@\"{/*\n", "\n*/first}\"", true)]
    [InlineData("$@\"{First(@\"\n", "\n\")}\"", false)]
    [InlineData("$\"\"\"\n", "\n{first}\n\"\"\"", false)]
    public void ABlankLineInAnInterpolatedStringCountsOnlyAsText(string open, string close, bool clusters)
    {
        string source = "private static string Text()\n{\none = 1;\ntwo = 2;\nreturn " + open + "first" + close + ";\n}";
        Write("A.cs", source);
        Write("B.cs", source.Replace("\nfirst", "\n\nfirst", StringComparison.Ordinal));

        DuplicateReport report = Detect(
            [Method("Text", "A.cs", 1, LineCount("A.cs")), Method("Text", "B.cs", 1, LineCount("B.cs"))]);

        Assert.Equal(2, report.SymbolsConsidered);
        Assert.Equal(clusters ? 1 : 0, report.Clusters.Count);
    }

    [Theory]
    [InlineData("private void Range\n(int value) { First();")]
    [InlineData("private void Range<\nT>(int value) { First();")]
    [InlineData("private void Range\n(int value)\n{\nFirst();")]
    public void ARecursiveCallIsNotTakenForAWrappedSignature(string start)
    {
        string source = start + "\nif (value > 0) Range(value - 1);\none = 1;\ntwo = 2;\nthree = 3;\nfour = 4;\n}";
        Write("A.cs", source);
        Write("B.cs", source.Replace("First", "Other", StringComparison.Ordinal));
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, end), Method("Range", "B.cs", 1, end)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Fact]
    public void LiteralLinesThatLookLikeCommentsOrBracesKeepBodiesApart()
    {
        const string source = """
            private static string Text()
            {
                string text = @"
                // first
                }
                one
                two";
                return text;
            }
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("// first", "// other", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Text", "A.cs", 1, 9), Method("Text", "B.cs", 1, 9)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("path, log, 1, name: null", 0)]
    [InlineData("path, Clock.System, \"a (b\", -1", 0)]
    [InlineData("- 1, +1, 1e-3, .5f", 0)]
    [InlineData("0xFF, 1_000L, 'a', default", 0)]
    [InlineData("path!.Length, log.@event, global::App.Defaults.Path, -0x1F", 0)]
    [InlineData("0x1e-3, log, 1, 2", 2)]
    [InlineData("-count, log, 1, 2", 2)]
    [InlineData("- path.Length, log, 1, 2", 2)]
    [InlineData("$\"{Validate(path)}\", log, 1, 2", 2)]
    [InlineData("Validate(path), log, 1, 2", 2)]
    [InlineData("path, new Options { Size = 1 }, 1, 2", 2)]
    [InlineData("path, log ?? Fallback, 1, 2", 2)]
    public void OnlyInitializersThatPassArgumentsUnchangedAreForwarding(string arguments, int considered)
    {
        string source = "protected Reader(\nstring path,\nILog log)\n: base(\n"
            + arguments.Replace(", ", ",\n", StringComparison.Ordinal) + ")\n{\n}";
        Write("A.cs", source);
        Write("B.cs", source);
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, end), Method("Reader", "B.cs", 1, end)]);

        Assert.Equal(considered, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData(
        "typescript",
        "function pick(\nvalue = 'unused(',\n) {\nfirst(value);\nconst close = 'close)';\nreturn close;\n}")]
    [InlineData("python", "def pick(\nvalue): return first(\n1,\n2,\n3,\n4)")]
    public void OtherLanguagesKeepEveryLineAfterTheFirst(string language, string source)
    {
        Write("a.txt", source);
        Write("b.txt", source.Replace("first", "second", StringComparison.Ordinal));
        int end = LineCount("a.txt");

        DuplicateReport report = Detect(
        [
            Method("pick", "a.txt", 1, end) with { Language = language },
            Method("pick", "b.txt", 1, end) with { Language = language },
        ]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Fact]
    public void ATypeScriptReturnTypeIsNotCountedAsBody()
    {
        const string body = "\none();\ntwo();\nthree();\nreturn four();\n}";
        Write("a.ts", "function first(): { value: number } {" + body);
        Write("b.ts", "function second(): Result {" + body);

        DuplicateReport report = Detect(
        [
            Method("first", "a.ts", 1, 6) with { Language = "typescript" },
            Method("second", "b.ts", 1, 6) with { Language = "typescript" },
        ]);

        Assert.Equal(4, Assert.Single(report.Clusters).NormalizedLines);
    }

    [Fact]
    public void AnExpressionStartingOnASingleLineSignatureIsKept()
    {
        const string source = """
            private static Chain Range(int a) => First(a)
                .Then(1)
                .Then(2)
                .Then(3)
                .Then(4);
            """;
        Write("A.cs", source);
        Write("B.cs", source.Replace("First", "Other", StringComparison.Ordinal));

        DuplicateReport report = Detect([Method("Range", "A.cs", 1, 5), Method("Range", "B.cs", 1, 5)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("T first) where T : struct")]
    [InlineData("T first)\n    where T : struct,\n    IComparable<T>")]
    [InlineData("T first)\n    where T : new()\n    where TOther : class")]
    [InlineData("T first)\n    where T :\n    struct")]
    [InlineData("T first) where T :\n    struct")]
    [InlineData("T first) where\n    T : struct")]
    [InlineData("T first)\n    where\n    T : struct")]
    [InlineData("T first)\n    where\tT : struct")]
    public void GenericConstraintsAreNotCountedAsBody(string signatureEnd)
    {
        string constrained = "public int Total<T>(\n    IReadOnlyList<int> values,\n    " + signatureEnd +
            Body[Body.IndexOf('\n', StringComparison.Ordinal)..];
        Write("A.cs", constrained);
        Write("B.cs", Body);

        DuplicateReport report = Detect(
            [Method("Total", "A.cs", 1, LineCount("A.cs")), Method("Total", "B.cs", 1, 7)]);

        Assert.Equal(4, Assert.Single(report.Clusters).NormalizedLines);
    }

    [Theory]
    [InlineData("Reader(", ":base(")]
    [InlineData("Reader(", ": base (")]
    [InlineData("Reader (", ": this(")]
    [InlineData("Reader(", ":\nbase(")]
    [InlineData("Reader(", ": base\n(")]
    [InlineData("Reader\n(", ": base(")]
    [InlineData("Reader // name\n(", ":\nbase(")]
    public void ForwardingConstructorsAreRecognizedWhateverTheirSpacing(string declaration, string initializer)
    {
        string forwarding = $"""
            protected {declaration}
                string path,
                ILog log)
                {initializer}
                    path,
                    log,
                    1,
                    2)
            """ + "\n{\n}";
        AssertForwarding(forwarding);
        AssertForwarding(forwarding.Replace("log)\n    :", "log) :", StringComparison.Ordinal));
    }

    private void AssertForwarding(string source)
    {
        Write("A.cs", source);
        Write("B.cs", source);
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, end), Method("Reader", "B.cs", 1, end)]);

        Assert.Equal(0, report.SymbolsConsidered);
    }

    [Theory]
    [InlineData("[Obsolete]\nprotected Reader(")]
    [InlineData("[Obsolete(\"Reader(\")] protected Reader(")]
    [InlineData("[Obsolete(\n\"gone\")]\n[Used]\nprotected\nReader(")]
    public void SignaturesThatStartBelowTheFirstLineAreStillFound(string start)
    {
        string forwarding = start + "\nstring path,\nIBreaker breaker,\nIFiles files,\nILog log)\n: base(path)\n{\n}";
        Write("A.cs", forwarding);
        Write("B.cs", forwarding);
        int end = LineCount("A.cs");

        DuplicateReport report = Detect([Method("Reader", "A.cs", 1, end), Method("Reader", "B.cs", 1, end)]);

        Assert.Equal(0, report.SymbolsConsidered);
    }

    [Fact]
    public void TheSameBodyUnderDifferentWrappedParametersStillClusters()
    {
        const string wrapped = """
            public int Total<T>(
                IReadOnlyList<int> values,
                T first)
            {
                int sum = 0;
                foreach (int value in values)
                    sum += value;
                return sum;
            }
            """;
        Write("A.cs", wrapped);
        Write("B.cs", Body);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 9), Method("Total", "B.cs", 1, 7)]);

        Assert.Single(report.Clusters);
    }

    [Fact]
    public void BodiesBelowTheThresholdAreNotCompared()
    {
        // Normalize drops the signature and brace lines, so this counts as one statement
        // (`return 1;`) — below the default threshold of four, and identical everywhere.
        const string small = """
            public int One()
            {
                return 1;
            }
            """;
        Write("A.cs", small);
        Write("B.cs", small);

        DuplicateReport report = Detect([Method("One", "A.cs", 1, 4), Method("One", "B.cs", 1, 4)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(0, report.SymbolsConsidered);
    }

    [Fact]
    public void LoweringTheThresholdBringsShorterBodiesIntoScope()
    {
        // After Normalize drops the signature and braces, two statements remain — enough
        // for a threshold of two, still short of the default of four.
        const string small = """
            public int One()
            {
                int x = 1;
                return x;
            }
            """;
        Write("A.cs", small);
        Write("B.cs", small);
        CodeGraphNode[] nodes = [Method("One", "A.cs", 1, 5), Method("One", "B.cs", 1, 5)];

        Assert.Empty(Detect(nodes).Clusters);
        Assert.Single(Detect(nodes, minimumLines: 2).Clusters);
    }

    [Fact]
    public void ASymbolWhoseFileTheTreeLacksIsCountedAsUnreadableRatherThanSkippedSilently()
    {
        Write("A.cs", Body);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "Gone.cs", 1, 7)]);

        Assert.Equal(1, report.SymbolsUnreadable);
        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void ASymbolInAFileReachedThroughASymbolicLinkIsUnreadableAndNeverCompared()
    {
        Write("A.cs", Body);
        string outside = Path.Combine(_services.Root, "outside", "B.cs");
        _services.Files.CreateDirectory(Path.GetDirectoryName(outside)!);
        _services.Files.WriteAllText(outside, Body);
        _services.Files.CreateFileLink(Path.Combine(_services.Root, "B.cs"), outside);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        Assert.Equal(1, report.SymbolsUnreadable);
        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void ASpanRunningPastTheEndOfTheFileIsUnreadableRatherThanTruncated()
    {
        // Index staleness in its most common form: the file shrank after it was indexed.
        // Hashing the truncated remainder would produce a body that never existed.
        Write("A.cs", Body);

        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 400)]);

        Assert.Equal(1, report.SymbolsUnreadable);
    }

    [Fact]
    public void ClusterIdsAreStableAcrossRunsAndIndependentOfOrdering()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);
        CodeGraphNode a = Method("Total", "A.cs", 1, 7);
        CodeGraphNode b = Method("Total", "B.cs", 1, 7);

        string forward = Assert.Single(Detect([a, b]).Clusters).Id;
        string reversed = Assert.Single(Detect([b, a]).Clusters).Id;

        Assert.Equal(forward, reversed);
        Assert.StartsWith("dup-", forward, StringComparison.Ordinal);
    }

    [Fact]
    public void DetectDoesNotClusterAComparableKindWithAMatchingNonComparableBody()
    {
        // Detect, not the caller, owns ComparableKinds. A mixed list used to cluster
        // a method with a class that happened to share a span.
        Write("A.cs", Body);
        Write("B.cs", Body);

        DuplicateReport report = Detect(
            [Method("Total", "A.cs", 1, 7), Node("class", "Holder", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(1, report.SymbolsConsidered);
    }

    [Fact]
    public void TwoIdenticalNonComparableKindsDoNotFormACluster()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);

        DuplicateReport report = Detect(
            [Node("class", "A", "A.cs", 1, 7), Node("class", "B", "B.cs", 1, 7)]);

        Assert.Empty(report.Clusters);
        Assert.Equal(0, report.SymbolsConsidered);
    }

    [Fact]
    public void FunctionAndMethodKindsAreBothCompared()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);

        DuplicateReport report = Detect(
            [Method("Total", "A.cs", 1, 7), Node("function", "Total", "B.cs", 1, 7)]);

        Assert.Single(report.Clusters);
        Assert.Equal(2, report.SymbolsConsidered);
    }

    [Fact]
    public void TheCommandDrivesDetectionThroughTheEnumeratorPort()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);
        FakeCodeGraphResolver graph = FakeCodeGraphResolver.WithNodes(
            Method("Total", "A.cs", 1, 7),
            Method("Sum", "B.cs", 1, 7));

        DuplicateReport report = _services.Duplicates.Analyze(
            _services.Root, graph, graph, ReviewDuplicates.Default);

        Assert.True(report.IndexAvailable);
        Assert.Single(report.Clusters);
    }

    [Fact]
    public void TheCommandReportsAnUnavailableIndexRatherThanEnumeratingNothing()
    {
        // "No index" and "index with nothing in it" must not read the same downstream: the
        // duplicate-implementation lens skips on the first and reports clean on the second.
        UnavailableGraph graph = new();

        DuplicateReport report = _services.Duplicates.Analyze(
            _services.Root, graph, graph, ReviewDuplicates.Default);

        Assert.False(report.IndexAvailable);
        Assert.Equal(graph.UnavailableReason, report.UnavailableReason);
    }

    private sealed class UnavailableGraph : ICodeGraphResolver, ICodeGraphSymbolEnumerator
    {
        public bool IsAvailable => false;
        public string UnavailableReason => "No CodeGraph index at .codegraph/codegraph.db.";
        public string DatabasePath => ".codegraph/codegraph.db";
        public IReadOnlyList<CodeGraphNode> ResolveSymbol(string name) => [];
        public IReadOnlyList<CodeGraphNode> ResolveRoute(string route) => [];
        public bool HasFilesUnder(string relativePathPrefix) => false;
        public IReadOnlyList<string> CandidateNames(string like) => [];
        public IReadOnlyList<string> AllRoutes() => [];

        public IReadOnlyList<CodeGraphNode> NodesOfKind(string kind) =>
            throw new InvalidOperationException("Analyze must not enumerate an unavailable index.");
    }

    [Fact]
    public void AMissingIndexProducesAnUnavailableReportRatherThanThrowing()
    {
        DuplicateReport report = DuplicateDetector.Unavailable(
            ".codegraph/codegraph.db",
            "No CodeGraph index at .codegraph/codegraph.db.",
            ReviewDuplicates.Default);

        Assert.False(report.IndexAvailable);
        Assert.Contains("No CodeGraph index", report.UnavailableReason, StringComparison.Ordinal);
        Assert.Empty(report.Clusters);
    }

    [Fact]
    public void TheReportRoundTripsThroughJson()
    {
        Write("A.cs", Body);
        Write("B.cs", Body);
        DuplicateReport report = Detect([Method("Total", "A.cs", 1, 7), Method("Total", "B.cs", 1, 7)]);

        DuplicateReport read = ReviewJson.ReadDuplicates(ReviewJson.Write(report));

        Assert.Equal(DuplicateReport.CurrentSchema, read.Schema);
        Assert.Equal(report.Clusters[0].Id, read.Clusters[0].Id);
        Assert.Equal(2, read.Clusters[0].Members.Count);
    }

    [Fact]
    public void AHostThresholdBelowTwoIsRejectedRatherThanSilentlyReplaced()
    {
        // Normalize drops the signature, so a one-line body is a single statement and would
        // match everywhere. A host that asks for one is told, not given a different number.
        YamlException ex = Assert.ThrowsAny<YamlException>(() =>
            ReviewConfigParser.Merge(
                ReviewConfig.ProductDefaults,
                new ReviewYamlSection { Duplicates = new ReviewDuplicatesYaml { MinimumLines = 1 } }));

        Assert.Contains("greater than one", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsentDuplicatesThresholdKeepsTheProductDefault()
    {
        ReviewConfig omitted = ReviewConfigParser.Merge(ReviewConfig.ProductDefaults, new ReviewYamlSection());
        ReviewConfig declaredWithoutValue = ReviewConfigParser.Merge(
            ReviewConfig.ProductDefaults,
            new ReviewYamlSection { Duplicates = new ReviewDuplicatesYaml() });

        Assert.Equal(ReviewDuplicates.Default.MinimumLines, omitted.Duplicates.MinimumLines);
        Assert.Equal(ReviewDuplicates.Default.MinimumLines, declaredWithoutValue.Duplicates.MinimumLines);
    }

    [Fact]
    public void AHostThresholdIsHonouredWhenItIsInRange()
    {
        ReviewConfig config = ReviewConfigParser.Merge(
            ReviewConfig.ProductDefaults,
            new ReviewYamlSection { Duplicates = new ReviewDuplicatesYaml { MinimumLines = 9 } });

        Assert.Equal(9, config.Duplicates.MinimumLines);
    }
}
