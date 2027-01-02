namespace ByteBard.AsyncAPI.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using ByteBard.AsyncAPI.Models;
    using ByteBard.AsyncAPI.Readers;
    using ByteBard.AsyncAPI.Readers.Interface;
    using FluentAssertions;
    using NUnit.Framework;

    /// <summary>
    /// A regression in the cyclic cases overflows the stack, which cannot be caught: it shows up as a crashed test host
    /// rather than as a failed assertion.
    /// </summary>
    internal class YamlAliases_Should : TestBase
    {
        private const string Header = "asyncapi: 3.0.0\ninfo: { title: test, version: '1' }\n";

        [TestCaseSource(nameof(UnsafeExtensions))]
        public void Read_ReportsUnsafeYaml(string extension, string expected)
        {
            new AsyncApiStringReader().Read(Header + extension, out var diagnostic);

            diagnostic.Errors.Should().ContainSingle().Which.Message.Should().Contain(expected);
        }

        [Test]
        public async Task ReadAsync_ReportsUnsafeYaml()
        {
            using var input = new StringReader(Header + "x-a: &x [*x]\n");

            var result = await new AsyncApiTextReader().ReadAsync(input, CancellationToken.None);

            result.AsyncApiDiagnostic.Errors.Should().ContainSingle().Which.Message.Should().Contain("contains it");
        }

        [Test]
        public void ReadFragment_ReportsUnsafeYaml()
        {
            new AsyncApiStringReader().ReadFragment<AsyncApiJsonSchema>("type: string\nx-a: &x [*x]\n", AsyncApiVersion.AsyncApi3_0, out var diagnostic);

            diagnostic.Errors.Should().ContainSingle().Which.Message.Should().Contain("contains it");
        }

        [Test]
        public void Read_ReportsUnsafeYamlInAnExternalReference()
        {
            var loader = new SingleDocumentLoader("type: string\nx-a: &x [*x]\n");
            var settings = new AsyncApiReaderSettings
            {
                ReferenceResolution = ReferenceResolutionSetting.ResolveAllReferences,
                ExternalReferenceLoader = loader,
            };
            var yaml = Header +
                """
                channels:
                  test:
                    messages:
                      test:
                        payload:
                          $ref: './payload.yaml'
                """;

            new AsyncApiStringReader(settings).Read(yaml, out var diagnostic);

            loader.Loaded.Should().BeTrue();
            diagnostic.Errors.Should().Contain(error => error.Message.Contains("Unable to deserialize reference"));
        }

        [Test]
        public void Read_FollowsOrdinaryAliases()
        {
            var yaml = Header +
                """
                components:
                  schemas:
                    first: &shared
                      type: string
                    second: *shared
                """;

            var document = new AsyncApiStringReader().Read(yaml, out var diagnostic);

            diagnostic.Errors.Should().BeEmpty();
            document.Components.Schemas.Should().ContainKeys("first", "second");
        }

        [Test]
        public void Read_FollowsAliasesToScalarsAsKeys()
        {
            var yaml = Header + "x-name: &n shared\nx-a:\n  *n : first\nx-b:\n  *n : second\n";

            var document = new AsyncApiStringReader().Read(yaml, out var diagnostic);

            diagnostic.Errors.Should().BeEmpty();
            document.Extensions.Should().ContainKeys("x-name", "x-a", "x-b");
        }

        /// <summary>
        /// Hashing this key would visit about 10^13 nodes, so a regression shows up as a timeout rather than a hang.
        /// </summary>
        [Test]
        public void Read_RefusesAKeyBuiltFromNestedAliasesBeforeHashingIt()
        {
            var yaml = Header + NestedAliases(12) + "x-k:\n  ? *a12\n  : v\n";
            AsyncApiDiagnostic diagnostic = null;

            var read = Task.Run(() => new AsyncApiStringReader().Read(yaml, out diagnostic));

            read.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
            diagnostic.Errors.Should().ContainSingle().Which.Message.Should().Contain("must be scalar");
        }

        [Test]
        public void Read_ReportsACollectionKeyInAnExternalReference()
        {
            var loader = new SingleDocumentLoader("type: string\nx-a: &a [x]\nx-k:\n  ? *a\n  : v\n");
            var settings = new AsyncApiReaderSettings
            {
                ReferenceResolution = ReferenceResolutionSetting.ResolveAllReferences,
                ExternalReferenceLoader = loader,
            };
            var yaml = Header +
                """
                channels:
                  test:
                    messages:
                      test:
                        payload:
                          $ref: './payload.yaml'
                """;

            new AsyncApiStringReader(settings).Read(yaml, out var diagnostic);

            loader.Loaded.Should().BeTrue();
            diagnostic.Errors.Should().Contain(error => error.Message.Contains("Unable to deserialize reference"));
        }

        [Test]
        public void Read_DoesNotLimitContentWithoutAliases()
        {
            var yaml = Header + "x-a:\n" + string.Concat(Enumerable.Repeat("  - x\n", 150_000));

            new AsyncApiStringReader().Read(yaml, out var diagnostic);

            diagnostic.Errors.Should().BeEmpty();
        }

        private static IEnumerable<TestCaseData> UnsafeExtensions()
        {
            yield return new TestCaseData("x-a: &x [*x]\n", "contains it").SetName("{m}(sequence in itself)");
            yield return new TestCaseData("x-a: &x { b: *x }\n", "contains it").SetName("{m}(mapping in itself)");
            yield return new TestCaseData("x-a: &x [*y]\nx-b: &y [*x]\n", "contains it").SetName("{m}(forward cyclic aliases)");
            yield return new TestCaseData(NestedAliases(20), "too much").SetName("{m}(nested aliases)");
            yield return new TestCaseData(DeepAliases(), "too deep").SetName("{m}(nesting built from aliases)");
            yield return new TestCaseData(RepeatedKeyAliases(), "too much").SetName("{m}(aliases as keys)");
            yield return new TestCaseData("x-k:\n  ? [a, b]\n  : v\n", "must be scalar").SetName("{m}(sequence as key)");
            yield return new TestCaseData("x-k: { ? { a: b } : v }\n", "must be scalar").SetName("{m}(mapping as key)");
            yield return new TestCaseData("x-a: &a [x]\nx-k:\n  ? *a\n  : v\n", "must be scalar").SetName("{m}(alias to a collection as key)");
            yield return new TestCaseData("x-k: &a { *a : v }\n", "must be scalar").SetName("{m}(alias to the enclosing mapping as key)");
            yield return new TestCaseData("x-k:\n  ? *f\n  : v\nx-f: &f x\n", "must follow its anchor").SetName("{m}(forward alias as key)");
            yield return new TestCaseData($"x-a: {new string('[', 200)}{new string(']', 200)}\n", "too deep").SetName("{m}(nesting spelled out)");
        }

        /// <summary>Every level holds ten aliases to the one before, so each makes the document ten times larger.</summary>
        private static string NestedAliases(int levels)
        {
            var yaml = new StringBuilder("x-a0: &a0 [x, x, x, x, x, x, x, x, x, x]\n");
            for (var level = 1; level <= levels; level++)
            {
                yaml.Append($"x-a{level}: &a{level} [{string.Join(", ", Enumerable.Repeat($"*a{level - 1}", 10))}]\n");
            }

            return yaml.ToString();
        }

        /// <summary>A 10,000-character key used as the key of 1,000 mappings expands to about ten million characters.</summary>
        private static string RepeatedKeyAliases()
        {
            var yaml = new StringBuilder($"x-key: &k '{new string('k', 10_000)}'\nx-list:\n");
            for (var i = 0; i < 1_000; i++)
            {
                yaml.Append("  - { *k : v }\n");
            }

            return yaml.ToString();
        }

        /// <summary>No node is deeper than 51 levels as written, but each wraps the one before it.</summary>
        private static string DeepAliases()
        {
            var start = new string('[', 50);
            var end = new string(']', 50);
            return $"x-a: &a {start}x{end}\nx-b: &b {start}*a{end}\nx-c: {start}*b{end}\n";
        }

        private sealed class SingleDocumentLoader : IStreamLoader
        {
            private readonly string content;

            public SingleDocumentLoader(string content)
            {
                this.content = content;
            }

            public bool Loaded { get; private set; }

            public Stream Load(Uri baseUri, Uri uri)
            {
                this.Loaded = true;
                return new MemoryStream(Encoding.UTF8.GetBytes(this.content));
            }

            public Task<Stream> LoadAsync(Uri baseUri, Uri uri)
            {
                return Task.FromResult(this.Load(baseUri, uri));
            }
        }
    }
}
