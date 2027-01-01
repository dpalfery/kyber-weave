using KyberWeave.Application.Review.Rules;
using KyberWeave.Data.CodeGraph;
using KyberWeave.Domain.Review.Rules;
using Xunit;

namespace KyberWeave.Integration.Tests;

/// <summary>
/// The structure rules over Swift, TypeScript, React and Rust, with an index the real <c>codegraph</c> made. Each language has
/// planted mistakes and a clean twin of each: the same word in a comment, or the same call where the rule allows it.
/// </summary>
public sealed class RulesOverRealCodeGraphTests
{
    private static readonly Dictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["app/Views/HomeView.swift"] =
            """
            import SwiftUI
            import HoursStore

            // URLSession and Date() in a comment are no use of them.
            public struct HomeView: View {
                let clock: Clock
                let opened = Date.now
                public var body: some View { Text("Select a day") }
                func load() {
                    let task = URLSession.shared
                    let now = Date()
                    let later = Date.now
                }
                func at(day: Date) -> Date { day }
            }
            """,
        ["app/Contracts/Clock.swift"] =
            """
            import Foundation

            public protocol Clock { func now() -> Date }
            public final class SystemClock {}
            """,
        ["web/components/Panel.tsx"] =
            """
            import { useState } from "react";
            import { store } from "../data/store";

            // fetch("/api") in a comment is no call.
            export interface PanelProps { title: string }
            export function Panel({ title }: PanelProps) {
              const [at] = useState(Date.now());
              const load = async () => { await fetch("/api/hours"); window.localStorage.setItem("a", "b"); };
              return <button onClick={load}>{title} don't {at} {store.size}</button>;
            }
            """,
        ["web/data/store.ts"] =
            """
            export class StoreTest {}
            export const store = { size: 1 };
            export async function load() { return fetch("/api/hours"); }
            """,
        ["engine/src/main.rs"] =
            """
            use std::{env, fs as files};

            pub struct Engine;

            // files::read_to_string("a").unwrap() in a comment is no call.
            pub fn read() -> String {
                let home = env::var("HOME").unwrap_or_default();
                files::read_to_string(home).unwrap()
            }

            #[cfg(test)]
            mod tests {
                #[test]
                fn reads() {
                    std::fs::read_to_string("b").unwrap();
                }
            }
            """
    };

    [Fact]
    public async Task EveryPlantedMistakeIsFoundInEachLanguageAndCleanCodeIsLeftAlone()
    {
        using TempDirectory temp = new();
        await RealCodeGraph.RequireAsync(temp.Path);
        foreach ((string path, string text) in Sources)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(temp.Path, path))!);
            await File.WriteAllTextAsync(Path.Combine(temp.Path, path), text + "\n", TestContext.Current.CancellationToken);
        }

        await RealCodeGraph.RunAsync(temp.Path, "git", "init", "-q", "-b", "main");
        await RealCodeGraph.RunAsync(temp.Path, "git", "add", "-A");
        await RealCodeGraph.RunAsync(temp.Path, "codegraph", "init", ".");

        ReviewRuleResult result = await new ReviewRuleChecker(DocsPorts.Disk, [], new CodeGraphSourceIndex(DocsPorts.Disk, DocsPorts.Process)).CheckAsync(
            temp.Path,
            [.. Sources.Keys],
            [
                Rule("views-skip-the-store", "app/Views/**") with { ImportsForbidden = ["HoursStore"] },
                Rule("views-skip-the-network", "app/Views/**") with { UsesForbidden = ["URLSession.*", "Date", "Date.now"] },
                Rule("contracts-are-protocols", "app/Contracts/**") with { TypesAllowed = ["protocol"] },
                Rule("components-skip-the-network", "web/components/**") with { UsesForbidden = ["fetch", "Date.now"] },
                Rule("components-store-nothing", "web/components/**") with { UsesForbidden = ["window.localStorage.setItem"] },
                Rule("components-skip-the-data", "web/components/**") with { ImportsForbidden = ["web/data"] },
                Rule("no-test-classes", "web/**") with { TypeNamesForbidden = "Test$" },
                Rule("no-api-paths", "web/components/**") with { TextForbidden = "^/api" },
                Rule("no-unwrap", "engine/**") with { UsesForbidden = ["*.unwrap"] },
                Rule("no-files", "engine/**") with { ImportsForbidden = ["std::fs"] }
            ],
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Remarks);
        Assert.Equal(
            [
                "views-skip-the-store app/Views/HomeView.swift:2",
                "views-skip-the-network app/Views/HomeView.swift:7",
                "views-skip-the-network app/Views/HomeView.swift:10",
                "views-skip-the-network app/Views/HomeView.swift:11",
                "views-skip-the-network app/Views/HomeView.swift:12",
                "contracts-are-protocols app/Contracts/Clock.swift:4",
                "components-skip-the-network web/components/Panel.tsx:7",
                "components-skip-the-network web/components/Panel.tsx:8",
                "components-store-nothing web/components/Panel.tsx:8",
                "components-skip-the-data web/components/Panel.tsx:2",
                "no-test-classes web/data/store.ts:1",
                "no-api-paths web/components/Panel.tsx:8",
                "no-unwrap engine/src/main.rs:8",
                "no-files engine/src/main.rs:1"
            ],
            result.Breaches.Select(one => $"{one.Rule.Id} {one.Path}:{one.Line}"));
    }

    private static ReviewRule Rule(string id, string covers) => new() { Id = id, Why = "Because", In = [covers] };
}
