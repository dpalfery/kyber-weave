using System.Text;
using KyberWeave.Core.Squad.Model;
using KyberWeave.Tests.FileSystem;

namespace KyberWeave.Testing.Squad;

/// <summary>
/// A Squad source tree in memory that a test writes document by document. A derived fixture adds the agents, skills,
/// bundle and profiles its cases are about to the documents every tree needs.
/// </summary>
internal abstract class InMemorySquadSourceFixture
{
    private readonly InMemorySquadServices _services;

    private protected InMemorySquadSourceFixture()
    {
        Files = new InMemoryFileSystem();
        _services = new InMemorySquadServices(Files);
        Path = System.IO.Path.Combine(Files.Root, "squad-source");
        Files.CreateDirectory(Path);
    }

    /// <summary>Gets the file system the tree is in.</summary>
    public InMemoryFileSystem Files { get; }

    /// <summary>Gets the root of the tree.</summary>
    public string Path { get; }

    /// <summary>Loads the tree with the product's loader.</summary>
    public SquadSource Load() => _services.Load(Path);

    /// <summary>The absolute path of a file of the tree.</summary>
    public string AbsolutePath(string relativePath) =>
        System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>Writes a file as UTF-8 without a byte order mark.</summary>
    public void Write(string relativePath, string content) =>
        Write(relativePath, content, new UTF8Encoding(false));

    /// <summary>Writes a file in an encoding, with its byte order mark if it has one.</summary>
    public void Write(string relativePath, string content, Encoding encoding) =>
        WriteBytes(relativePath, [.. encoding.GetPreamble(), .. encoding.GetBytes(content)]);

    /// <summary>Writes a file's bytes.</summary>
    public void WriteBytes(string relativePath, byte[] content)
    {
        string path = AbsolutePath(relativePath);
        Files.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        Files.WriteAllBytes(path, content);
    }

    /// <summary>Writes the manifest, the fallback profile, the toolchain contract and the schemas.</summary>
    private protected void WriteCommonDocuments()
    {
        Write("squad.yml", """
            schema: kyber-squad.squad/v1
            name: kyber-squad
            version-source: kyber-weave-assembly
            default-bundle: full
            bundles:
              full: bundles/full.yml
            profiles:
              models: profiles/models.yml
              capabilities: profiles/capabilities.yml
              fallbacks: profiles/fallbacks.yml
            toolchain: toolchain.yml
            mcp: mcp.json
            """);
        Write("profiles/fallbacks.yml", """
            schema: kyber-squad.fallback-profiles/v1
            profiles:
              role-skill:
                no-primary-agent: skill
                no-agent-primitive: skill
            """);
        Write("toolchain.yml", """
            schema: kyber-squad.toolchain/v1
            required-features:
              - agent-ir/v1
            validated-release: null
            """);

        foreach (string schema in new[]
                 {
                     "squad", "bundle", "agent", "model-profiles", "capability-profiles"
                 })
        {
            Write($"schemas/{schema}.schema.json", """
                {
                  "$schema": "https://json-schema.org/draft/2020-12/schema",
                  "type": "object"
                }
                """);
        }
        Write("schemas/fallback-profiles.schema.json", """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://kyber-weave.dev/schemas/kyber-squad/fallback-profiles/v1",
              "type": "object",
              "additionalProperties": false,
              "required": ["schema", "profiles"],
              "properties": {
                "schema": { "const": "kyber-squad.fallback-profiles/v1" },
                "profiles": {
                  "type": "object",
                  "additionalProperties": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["no-primary-agent", "no-agent-primitive"],
                    "properties": {
                      "no-primary-agent": { "enum": ["skill", "omit"] },
                      "no-agent-primitive": { "enum": ["skill", "omit"] },
                      "body-source": { "const": "agent" },
                      "output-identity": {
                        "type": "object",
                        "additionalProperties": false,
                        "required": ["unoccupied", "shared", "collision", "prefix"],
                        "properties": {
                          "unoccupied": { "const": "agent-name" },
                          "shared": { "const": "reuse-skill" },
                          "collision": { "const": "role-prefixed-agent-name" },
                          "prefix": { "const": "role-" }
                        }
                      },
                      "shared-identities": {
                        "type": "array",
                        "uniqueItems": true,
                        "items": { "type": "string", "minLength": 1 }
                      }
                    }
                  }
                }
              }
            }
            """);
    }
}
