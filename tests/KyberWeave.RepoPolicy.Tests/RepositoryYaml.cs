using KyberWeave.Tests.Corpus;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace KyberWeave.Tests;

/// <summary>Reads the repository's own YAML files and the keys the policy tests assert on.</summary>
internal static class RepositoryYaml
{
    /// <summary>The product configuration this repository runs under.</summary>
    internal const string ConfigPath = ".kyber-weave/kyber-weave.yml";

    /// <summary>The root mapping of a file's first document.</summary>
    /// <param name="relativePath">The file's path from the repository root.</param>
    /// <returns>The root mapping.</returns>
    internal static YamlMappingNode ReadRoot(string relativePath)
    {
        ICorpusSource corpus = CheckoutCorpusSource.Checkout;
        Assert.True(corpus.Exists(relativePath), $"The file is missing at '{relativePath}'.");

        using StringReader reader = new(corpus.ReadText(relativePath));
        YamlStream stream = new();
        stream.Load(reader);

        Assert.NotEmpty(stream.Documents);
        return Assert.IsType<YamlMappingNode>(stream.Documents[0].RootNode);
    }

    /// <summary>The value of a key, or null when the mapping does not have it.</summary>
    /// <param name="map">The mapping.</param>
    /// <param name="key">The key.</param>
    /// <returns>The value, or null.</returns>
    internal static YamlNode? Child(YamlMappingNode map, string key)
    {
        foreach (KeyValuePair<YamlNode, YamlNode> pair in map.Children)
            if (pair.Key is YamlScalarNode scalar && scalar.Value == key)
                return pair.Value;

        return null;
    }

    /// <summary>The scalar value of a key, or null when it is absent or not a scalar.</summary>
    /// <param name="map">The mapping.</param>
    /// <param name="key">The key.</param>
    /// <returns>The scalar's text, or null.</returns>
    internal static string? Scalar(YamlMappingNode map, string key) => (Child(map, key) as YamlScalarNode)?.Value;

    /// <summary>The value of a key the mapping must have.</summary>
    /// <param name="node">The mapping.</param>
    /// <param name="key">The key.</param>
    /// <param name="where">What the mapping is, named in a failure.</param>
    /// <returns>The value.</returns>
    internal static YamlNode Required(YamlMappingNode node, string key, string where)
    {
        Assert.True(
            node.Children.TryGetValue(new YamlScalarNode(key), out YamlNode? value),
            $"{where} has no '{key}' key.");
        return value!;
    }
}
