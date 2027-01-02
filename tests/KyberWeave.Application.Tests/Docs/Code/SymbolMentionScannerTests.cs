using KyberWeave.Core.Docs.Code;
using Xunit;

namespace KyberWeave.Application.Tests.Docs.Code;

/// <summary>Pins which source lines count as a use the code index did not link.</summary>
public sealed class SymbolMentionScannerTests
{
    private static readonly SourceLocation Definition = new("src/Writer.cs", 3);

    [Theory]
    [InlineData("src/A.cs", "// Writer")]
    [InlineData("src/A.cs", "/* Writer */")]
    [InlineData("src/A.cs", "/* Writer starts here")]
    [InlineData("src/A.cs", "*\tWriter does this")]
    [InlineData("src/A.razor", "@* Writer *@")]
    [InlineData("src/A.xaml", "<!-- Writer -->")]
    [InlineData("src/A.tsx", "{/* Writer */}")]
    [InlineData("src/A.tsx", "{ /* Writer */ }")]
    [InlineData("src/A.ts", "* @see Writer")]
    [InlineData("src/a.pyi", "# Writer")]
    [InlineData("src/A.PY", "# Writer")]
    [InlineData("src/a.pyw", "# Writer")]
    [InlineData("src/a.rb", "# Writer")]
    [InlineData("src/a.rake", "# Writer")]
    [InlineData("src/a.r", "# Writer")]
    [InlineData("src/a.yml", "# Writer")]
    [InlineData("src/a.yaml", "# Writer")]
    [InlineData("src/a.nix", "# Writer")]
    [InlineData("src/a.properties", "# Writer")]
    [InlineData("infra/a.tf", "# Writer")]
    [InlineData("infra/a.tfvars", "# Writer")]
    [InlineData("infra/a.tofu", "# Writer")]
    [InlineData("src/a.php", "# Writer")]
    [InlineData("src/a.module", "# Writer")]
    [InlineData("src/a.install", "# Writer")]
    [InlineData("src/a.theme", "# Writer")]
    [InlineData("src/a.inc", "# Writer")]
    [InlineData("src/a.ts", "* Writer pushed (R5.2). A miss becomes `{ status }` here")]
    [InlineData("src/a.ts", "* Writer (see {@link Writer}) does this")]
    [InlineData("src/a.ts", "* List<Writer> does this")]
    [InlineData("src/a.ts", "* Map<string, List<Writer>> does this")]
    [InlineData("src/a.ts", "* `Writer` does this")]
    [InlineData("src/a.ts", "* {@link Writer}")]
    [InlineData("src/a.ts", "* @param {Writer} w")]
    [InlineData("src/a.ts", "* the writer's text and Writer's own lines")]
    [InlineData("src/a.ts", "* \"quoted text\" that Writer puts here")]
    [InlineData("src/a.ts", "* Writer extends the base class")]
    [InlineData("src/a.ts", "* count < limit: Writer is skipped entirely here")]
    [InlineData("src/a.ts", "* count <= limit: Writer is skipped entirely here")]
    public void ACommentLineIsNotAUse(string file, string source) =>
        Assert.Empty(Unlinked(new SymbolMention(new SourceLocation(file, 9), source)));

    [Theory]
    [InlineData("src/A.cs", "/* legacy */ new Writer();")]
    [InlineData("src/A.cs", "*/ new Writer();")]
    [InlineData("src/A.cs", "* Writer.Factor;")]
    [InlineData("src/A.cs", "* Writer.Factor")]
    [InlineData("src/A.cs", "* (Writer.Factor + 1)")]
    [InlineData("src/A.cs", "* new Writer().Factor")]
    [InlineData("src/A.cs", "* Writer.Create(a, b)")]
    [InlineData("src/A.cs", "* new Writer(a, b).Build()")]
    [InlineData("src/A.cs", "* Scale(x as Writer)")]
    [InlineData("src/A.ts", "* b as Writer)")]
    [InlineData("src/A.cs", "* b is not Writer")]
    [InlineData("src/A.cs", "* b is Writer w")]
    [InlineData("src/A.cs", "* b is not Writer w")]
    [InlineData("src/A.cs", "* b switch { Writer w => w.Factor, Reader r => 1 }")]
    [InlineData("src/A.cs", "* b == Writer.Factor select b")]
    [InlineData("src/A.cs", "* b select new Writer() into y")]
    [InlineData("src/A.cs", "* b group Writer by w into g")]
    [InlineData("src/A.cs", "* b join w in Writer.All on b equals w.Id into all from x in all let y = x")]
    [InlineData("src/A.cs", "* b orderby Writer.Rank descending select b")]
    [InlineData("src/A.kt", "* b until Writer.max step two")]
    [InlineData("src/A.cs", "* Writer class")]
    [InlineData("src/A.js", "* b instanceof Writer)")]
    [InlineData("src/A.js", "* typeof Writer)")]
    [InlineData("src/A.ts", "* b satisfies Writer)")]
    [InlineData("src/A.py", "* b not in Writer)")]
    [InlineData("src/A.py", "* b if Writer else c)")]
    [InlineData("src/A.py", "* b for b in Writer]")]
    [InlineData("src/A.py", "* b async for b in Writer]")]
    [InlineData("src/A.py", "* Writer.factor for b")]
    [InlineData("src/A.py", "* len(b), key=lambda w: Writer.rank")]
    [InlineData("src/A.py", "* len(f'two words') + Writer.factor")]
    [InlineData("src/A.py", "* f'two words'.count(b) + Writer.factor")]
    [InlineData("src/A.rs", "* b as &dyn Writer")]
    [InlineData("src/A.cs", "* \"two (words\".Length + Writer.Factor")]
    [InlineData("src/A.js", "* `two words`.length + Writer.factor")]
    [InlineData("src/A.cs", "* b switch { Writer => 1 }")]
    [InlineData("src/A.js", "* yield Writer")]
    [InlineData("src/A.js", "* items() { yield Writer.Create() }")]
    [InlineData("src/A.js", "* items() { for (const w of all) yield new Writer(w); }")]
    [InlineData("src/A.js", "* [Symbol.iterator]() { const w = new Writer(); yield w; }")]
    [InlineData("src/A.ts", "* items<T>() { const w = new Writer(); yield w; }")]
    [InlineData("src/A.ts", "* items<T extends Writer>() {")]
    [InlineData("src/A.ts", "* items<T extends Writer>(")]
    [InlineData("src/A.ts", "* items<T extends Writer> (")]
    [InlineData("src/A.ts", "* items<T extends Writer>")]
    [InlineData("src/A.ts", "* items <T extends Writer,")]
    [InlineData("src/A.ts", "* items < T extends Writer>(")]
    [InlineData("src/A.ts", "* items < const T extends Writer>")]
    [InlineData("src/A.ts", "* items < A, const B extends Writer,")]
    [InlineData("src/A.ts", "* items < const T = Writer,")]
    [InlineData("src/A.ts", "* items(): Generator <readonly Writer[]>")]
    [InlineData("src/A.ts", "* items(): Generator < readonly Writer[] >")]
    [InlineData("src/A.ts", "* items(): Generator < keyof Writer,")]
    [InlineData("src/A.ts", "* items < in out T extends Writer")]
    [InlineData("src/A.ts", "* items < T > () { const w = new Writer(); yield w; }")]
    [InlineData("src/A.ts", "* items< T extends Writer>() { const w = make(); yield w; }")]
    [InlineData("src/A.ts", "* items(): Generator<readonly Writer[]>")]
    [InlineData("src/A.ts", "* items(): Generator<{ w: Writer }> { const w = make(); yield w; }")]
    [InlineData("src/A.js", "* items(opts = {}) { const w = new Writer(); yield w; }")]
    [InlineData("src/A.js", "* 'all items'() { const w = new Writer(); yield w; }")]
    [InlineData("src/A.js", "* 'all the \\'items\\''() { const w = new Writer(); yield w; }")]
    [InlineData("src/A.ts", "* 'all items'(): Generator<Writer>")]
    [InlineData("src/A.ts", "* \"all items\"(): Generator<Writer>")]
    [InlineData("src/A.cs", "* Writer")]
    [InlineData("src/A.tsx", "{/* note */ } <Writer/>")]
    [InlineData("src/a.ts", "#writer = new Writer();")]
    [InlineData("src/a.php", "#[Writer]")]
    [InlineData("src/A.PHP", "#[Writer]")]
    [InlineData("src/a.module", "#[Writer]")]
    [InlineData("src/a.install", "#[Writer]")]
    [InlineData("src/a.theme", "#[Writer]")]
    [InlineData("src/a.inc", "#[Writer]")]
    [InlineData("src/a.rs", "#[derive(Writer)]")]
    [InlineData("src/a.h", "#define MAKE Writer()")]
    public void CodeThatOnlyLooksLikeACommentIsAUse(string file, string source) =>
        Assert.Single(Unlinked(new SymbolMention(new SourceLocation(file, 9), source)));

    [Theory]
    [InlineData("[JsonConverter(typeof(Writer))]")]
    [InlineData("[JsonConverter(typeof(Writer))] // converter")]
    [InlineData("[Serializable] // Writer")]
    [InlineData("@attribute [JsonConverter(typeof(Writer))]")]
    [InlineData("[JsonConverter(typeof(Writer),")]
    [InlineData("typeof(Writer))]")]
    [InlineData("typeof(Writer),")]
    [InlineData("nameof(NS.Writer),")]
    [InlineData("typeof(List<Writer>),")]
    [InlineData("typeof(Dictionary<string, Writer>),")]
    [InlineData("[Serializable] /* Writer */")]
    [InlineData("/* json */ [JsonConverter(typeof(Writer))]")]
    [InlineData("Writer.Name,")]
    [InlineData("Justification = \"Writer owns it\",")]
    [InlineData("[Description(\"Writer (\")]")]
    [InlineData("@Component(Writer)")]
    public void AnAttributeThatNamesTheTypeIsNotTakenForItsDeclaration(string source)
    {
        SymbolMention attribute = new(new SourceLocation("src/Writer.cs", 3), source);
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 4), "public sealed class Writer");

        Assert.Equal([attribute], Unlinked(attribute, declaration));
    }

    [Theory]
    [InlineData("[Serializable] public sealed class Writer")]
    [InlineData("[Description(\"(\")] public sealed class Writer")]
    [InlineData("public sealed class Writer // see typeof(Writer)")]
    [InlineData("/* see http://example.test */ public sealed class Writer")]
    [InlineData("/* don't */ public sealed class Writer // it's sealed")]
    [InlineData("@Injectable() export class Writer {")]
    [InlineData("const [Writer, setWriter] = useState();")]
    public void ADeclarationThatSharesItsLineWithBracketsIsStillTheDeclaration(string source)
    {
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 3), source);
        SymbolMention use = new(new SourceLocation("src/Writer.cs", 9), "new Writer();");

        Assert.Equal([use], Unlinked(declaration, use));
    }

    [Theory]
    [InlineData("Writer,", "export class Writer {}")]
    [InlineData("Writer", "export class Writer {}")]
    [InlineData("Writer, // first", "export class Writer {}")]
    [InlineData("Writer,", "export const Writer = create();")]
    [InlineData("Writer,", "static async Writer(options) {")]
    public void ABareNameInsideASplitDecoratorIsNotTakenForTheDeclaration(string source, string declared)
    {
        SymbolMention insideDecorator = new(new SourceLocation("src/Writer.cs", 4), source);
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 6), declared);

        Assert.Equal([insideDecorator], Unlinked(insideDecorator, declaration));
    }

    /// <summary>CodeGraph starts an annotated C#, Java, Kotlin or Scala symbol at its first annotation line.</summary>
    [Theory]
    [InlineData("class Writer")]
    [InlineData("const Writer")]
    [InlineData("def Writer")]
    [InlineData("delegate Writer")]
    [InlineData("enum Writer")]
    [InlineData("fn Writer")]
    [InlineData("fun Writer")]
    [InlineData("func Writer")]
    [InlineData("function Writer")]
    [InlineData("interface Writer")]
    [InlineData("let Writer")]
    [InlineData("object Writer")]
    [InlineData("record Writer")]
    [InlineData("struct Writer")]
    [InlineData("trait Writer")]
    [InlineData("type Writer")]
    [InlineData("val Writer")]
    [InlineData("var Writer")]
    [InlineData("fun <T> Writer")]
    [InlineData("public void Writer(")]
    [InlineData("public Task<int> Writer(")]
    [InlineData("public System.Threading.Tasks.Task<int> Writer(int a,")]
    [InlineData("static Map<String, List<Integer>> Writer(")]
    [InlineData("private int[] Writer(")]
    [InlineData("private int? Writer(")]
    [InlineData("static Sink* Writer(")]
    [InlineData("static Sink& Writer(")]
    [InlineData("static $Sink Writer(")]
    [InlineData("public T Writer<T>(")]
    public void ABareNameInsideASplitAnnotationIsNotTakenForTheDeclaration(string declared)
    {
        SymbolMention insideAnnotation = new(new SourceLocation("src/Writer.cs", 4), "Writer,");
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 6), declared);

        Assert.Equal([insideAnnotation], Unlinked(insideAnnotation, declaration));
    }

    [Theory]
    [InlineData("imports: [Writer],", "export class Writer {")]
    [InlineData("useExisting: forwardRef(() => Writer),", "export class Writer {")]
    [InlineData("useExisting: Writer,", "export class Writer {")]
    [InlineData("imports: [Writer],", "Writer(options) {")]
    [InlineData("useExisting: Writer,", "Writer(options) {")]
    [InlineData("useExisting: Writer,", "export const Writer = create();")]
    [InlineData("useExisting: Writer,", "public readonly Writer = create();")]
    [InlineData("'key': Writer", "Writer: string;")]
    [InlineData("imports: [Writer],", "Writer: string;")]
    [InlineData("useExisting: forwardRef(() => Writer),", "Writer: string;")]
    public void AUseInADecoratorAboveTheDeclarationIsStillAUse(string source, string declared)
    {
        SymbolMention insideDecorator = new(new SourceLocation("src/Writer.cs", 4), source);
        SymbolMention declaration = new(new SourceLocation("src/Writer.cs", 6), declared);

        Assert.Equal([insideDecorator], Unlinked(insideDecorator, declaration));
    }

    [Theory]
    [InlineData(3, "export class Writer {}")]
    [InlineData(4, "case Writer:")]
    [InlineData(4, "return new Writer();")]
    [InlineData(4, "return new Writer(options) {")]
    [InlineData(4, "return Writer(options) {")]
    [InlineData(4, "const other = Writer(1, {")]
    [InlineData(4, "return Writer(")]
    [InlineData(4, "assert Writer(")]
    [InlineData(4, "await Writer(")]
    [InlineData(4, "else return Writer(")]
    [InlineData(4, "or Writer(")]
    [InlineData(4, "Writer(")]
    public void AnEnumMemberIsStillTheDeclaration(int line, string later)
    {
        SymbolMention member = new(new SourceLocation("src/Writer.cs", line), "Writer,");
        SymbolMention use = new(new SourceLocation("src/Writer.cs", 9), later);

        Assert.Equal([use], Unlinked(member, use));
    }

    [Fact]
    public void AUseFarBelowAMissingDeclarationIsKept()
    {
        SymbolMention use = new(new SourceLocation("src/Writer.cs", 90), "new Writer();");

        Assert.Equal([use], Unlinked(use));
    }

    [Fact]
    public void ExtensionsIgnoreLetterCaseAndRepeats()
    {
        Assert.Equal([".GO"], SymbolMentionScanner.Extensions(["a/Foo.GO", "b/other.go"]));
        Assert.Empty(SymbolMentionScanner.Extensions(["bin/tool", string.Empty]));
    }

    [Fact]
    public void ASymbolDefinedInTwoLanguagesIsSearchedForInBoth() =>
        Assert.Equal(
            [".rb", ".rake", ".py", ".pyi", ".pyw", ".go"],
            SymbolMentionScanner.Extensions(["a.rb", "b.py", "c.go", "d.rake"]));

    /// <summary>Whichever file of a family defines the symbol, every file of that family is searched.</summary>
    [Theory]
    [InlineData(".cs,.razor,.cshtml,.xaml,.axaml")]
    [InlineData(".ts,.tsx,.mts,.cts,.js,.jsx,.mjs,.cjs,.vue,.svelte,.astro,.ets,.xsjs,.xsjslib")]
    [InlineData(".py,.pyi,.pyw")]
    [InlineData(".c,.h,.cc,.cpp,.cxx,.hpp,.hxx,.m,.mm,.metal,.cu,.cuh")]
    [InlineData(".java,.kt,.kts,.scala,.sc")]
    [InlineData(".rb,.rake")]
    [InlineData(".php,.module,.install,.theme,.inc")]
    [InlineData(".tf,.tfvars,.tofu")]
    public void LanguagesThatShareTheirSymbolsAreSearchedTogether(string family)
    {
        string[] extensions = family.Split(',');

        Assert.All(extensions, extension => Assert.Equal(extensions, SymbolMentionScanner.Extensions(["a" + extension.ToUpperInvariant()])));
    }

    [Fact]
    public void ADefinitionLineWithASecondUseInCodeIsKept()
    {
        SymbolMention declarationAndUse = new(Definition, "class Writer { static object X = typeof(Writer); }");

        Assert.Equal([declarationAndUse], Unlinked(declarationAndUse));
    }

    [Theory]
    [InlineData("public sealed class Writer")]
    [InlineData("class Writer { } // Writer")]
    [InlineData("class Writer { string s = \"Writer\"; }")]
    public void ADefinitionLineWithOnlyOneUseInCodeIsRemoved(string source)
    {
        SymbolMention declarationOnly = new(Definition, source);

        Assert.Empty(Unlinked(declarationOnly));
    }

    private static IReadOnlyList<SymbolMention> Unlinked(params SymbolMention[] mentions) =>
        SymbolMentionScanner.Unlinked("Writer", mentions, new HashSet<SourceLocation>(), [Definition]);
}
