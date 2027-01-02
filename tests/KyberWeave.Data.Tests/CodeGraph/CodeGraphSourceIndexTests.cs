using System.ComponentModel;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Domain.Processes;
using KyberWeave.Domain.Review.Evidence;
using KyberWeave.Domain.Review.Rules;
using KyberWeave.Tests.Fakes;
using KyberWeave.Tests.FileSystem;
using Xunit;

namespace KyberWeave.Tests;

/// <summary>The rows of the index become an outline per file, and an index that cannot be read says why.</summary>
public sealed class CodeGraphSourceIndexTests
{
    private const string Root = "/repo";

    private readonly InMemoryFileSystem _files = new();
    private readonly ScriptedProcessRunner _sqlite = new();

    public CodeGraphSourceIndexTests()
    {
        _files.CreateDirectory($"{Root}/.codegraph");
        _files.WriteAllText($"{Root}/.codegraph/codegraph.db", string.Empty);
    }

    [Fact]
    public async Task EachFileGetsItsTypesImportsAndUses()
    {
        SourceIndexReading reading = await ReadAsync(
            Row("F", "a.ts", "0", "hash-a", ""),
            Row("T", "a.ts", "3", "Store", "class public"),
            Row("M", "a.ts", "4", "save", "9"),
            Row("I", "a.ts", "1", "react", "import React from \"react\";"),
            Row("U", "a.ts", "4", "Date", "new"),
            Row("U", "a.ts", "5", "fetch", ""),
            Row("U", "a.ts", "5", "fetch", ""),
            Row("U", "never-listed.ts", "5", "fetch", ""));

        Assert.Null(reading.Problem);
        IndexedSource source = Assert.Single(reading.Files, one => one.Key == "a.ts").Value;
        Assert.Single(reading.Files);
        Assert.Equal("hash-a", source.ContentHash);
        SourceType type = Assert.Single(source.Outline.Types);
        Assert.Equal(("class", "Store", 3, "public"), (type.Kind, type.Name, type.Line, Assert.Single(type.Modifiers)));
        Assert.Equal([new SourceSpan("save", 4, 9)], source.Methods);
        Assert.Equal([new SourceName("react", 1)], source.Outline.Imports);
        Assert.Equal([new SourceName("new Date", 4), new SourceName("fetch", 5)], source.Outline.Uses);
    }

    [Theory]
    [InlineData("use std::fs;", "std::fs")]
    [InlineData("pub use crate::inner::Thing as Other;", "crate::inner::Thing")]
    [InlineData("use std::{env, path::{self, PathBuf}};", "std::env|std::path|std::path::PathBuf")]
    public async Task ARustImportIsReadFromItsStatement(string statement, string expected)
    {
        SourceIndexReading reading = await ReadAsync(Row("F", "a.rs", "0", "h", ""), Row("I", "a.rs", "1", "std", statement));

        Assert.Equal(expected.Split('|'), reading.Files["a.rs"].Outline.Imports.Select(one => one.Text));
    }

    [Fact]
    public async Task AnIndexThatCannotBeReadSaysWhy()
    {
        _ = _sqlite.Script("sqlite3", new ProcessRunResult(1, string.Empty, TimedOut: false) { StandardOutput = string.Empty, StandardError = "no such table: nodes\n" });
        Assert.Equal("the code index could not be read (no such table: nodes)", (await new CodeGraphSourceIndex(_files, _sqlite).ReadAsync(Root, TestContext.Current.CancellationToken)).Problem);

        ScriptedProcessRunner missing = new();
        _ = missing.Throws("sqlite3", new Win32Exception("not found"));
        Assert.Equal("the code index could not be read (not found)", (await new CodeGraphSourceIndex(_files, missing).ReadAsync(Root, TestContext.Current.CancellationToken)).Problem);

        Assert.Equal("there is no code index. Run `codegraph init`", (await new CodeGraphSourceIndex(_files, _sqlite).ReadAsync("/other", TestContext.Current.CancellationToken)).Problem);
    }

    [Theory]
    [InlineData("T", "three", "class")]
    [InlineData("M", "4", "")]
    [InlineData("M", "4", "99999999999")]
    public async Task ARowThatCannotBeReadIsAProblemAndNoCrash(string kind, string line, string detail)
    {
        SourceIndexReading reading = await ReadAsync(Row("F", "a.ts", "0", "h", ""), Row(kind, "a.ts", line, "save", detail));

        Assert.Empty(reading.Files);
        Assert.StartsWith("the code index holds a row that cannot be read", reading.Problem, StringComparison.Ordinal);
    }

    private static string Row(params string[] fields) => string.Join('\u001f', fields);

    private Task<SourceIndexReading> ReadAsync(params string[] rows)
    {
        string output = string.Join('\n', rows);
        _ = _sqlite.Script("sqlite3", new ProcessRunResult(0, output, TimedOut: false) { StandardOutput = output, StandardError = string.Empty });
        return new CodeGraphSourceIndex(_files, _sqlite).ReadAsync(Root, TestContext.Current.CancellationToken);
    }
}
