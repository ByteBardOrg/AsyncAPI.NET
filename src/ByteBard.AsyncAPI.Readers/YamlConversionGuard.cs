namespace ByteBard.AsyncAPI.Readers
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Text.Json;
    using YamlDotNet.RepresentationModel;

    /// <summary>
    /// Tracks YAML aliases while a document is converted to JSON, rejecting cycles and limiting depth and expansion.
    /// </summary>
    internal sealed class YamlConversionGuard
    {
        private const long MaxAliasExpansion = 100_000;
        private const int CharactersPerUnit = 100;
        private const int MaxDepth = 100;

        private readonly List<YamlNode> ancestors = new List<YamlNode>();
        private readonly Dictionary<YamlNode, NodeStats> stats = new Dictionary<YamlNode, NodeStats>(ReferenceComparer.Instance);
        private long aliasExpansion;

        /// <summary>
        /// Creates the size and height accounting for a scalar node.
        /// </summary>
        /// <param name="scalar">The scalar node.</param>
        /// <returns>The node stats.</returns>
        public static NodeStats ScalarStats(YamlScalarNode scalar)
        {
            return new NodeStats(1L + ((scalar.Value?.Length ?? 0) / CharactersPerUnit), 0);
        }

        /// <summary>
        /// Checks whether the node is already an active ancestor of the conversion.
        /// </summary>
        /// <param name="yaml">The node to check.</param>
        /// <returns><c>true</c> when the node contains itself.</returns>
        public bool IsAncestor(YamlNode yaml)
        {
            for (var i = 0; i < this.ancestors.Count; i++)
            {
                if (ReferenceEquals(this.ancestors[i], yaml))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Marks a node as being converted.
        /// </summary>
        /// <param name="yaml">The node to enter.</param>
        public void Enter(YamlNode yaml)
        {
            this.ancestors.Add(yaml);
        }

        /// <summary>
        /// Marks the current node as finished.
        /// </summary>
        public void Exit()
        {
            this.ancestors.RemoveAt(this.ancestors.Count - 1);
        }

        /// <summary>
        /// Throws when a document nests deeper than the supported limit.
        /// </summary>
        /// <param name="depth">The current depth.</param>
        public void ThrowIfTooDeep(int depth)
        {
            if (depth + 1 > MaxDepth)
            {
                throw new JsonException("The document nests too deep.");
            }
        }

        /// <summary>
        /// Gets the stats recorded for a node that was already converted.
        /// </summary>
        /// <param name="yaml">The node to look up.</param>
        /// <param name="knownStats">The recorded stats, when found.</param>
        /// <returns><c>true</c> when the node was already converted.</returns>
        public bool TryGetStats(YamlNode yaml, out NodeStats knownStats)
        {
            return this.stats.TryGetValue(yaml, out knownStats);
        }

        /// <summary>
        /// Records the stats of a converted node.
        /// </summary>
        /// <param name="yaml">The node.</param>
        /// <param name="nodeStats">The stats of the node.</param>
        public void RecordStats(YamlNode yaml, NodeStats nodeStats)
        {
            this.stats[yaml] = nodeStats;
        }

        /// <summary>
        /// Accounts for an alias occurrence and throws when the document exceeds the expansion or depth limits.
        /// </summary>
        /// <param name="nodeStats">The stats of the aliased node.</param>
        /// <param name="depth">The current depth.</param>
        public void CountAliasUse(NodeStats nodeStats, int depth)
        {
            this.aliasExpansion += nodeStats.Size;
            if (this.aliasExpansion > MaxAliasExpansion)
            {
                throw new JsonException("The document's aliases expand to too much content.");
            }

            if (depth + nodeStats.Height > MaxDepth)
            {
                throw new JsonException("The document nests too deep.");
            }
        }

        /// <summary>
        /// Size and height accounting of a YAML node with aliases expanded.
        /// </summary>
        internal readonly struct NodeStats
        {
            public NodeStats(long size, int height)
            {
                this.Size = size;
                this.Height = height;
            }

            public long Size { get; }

            public int Height { get; }
        }

        private sealed class ReferenceComparer : IEqualityComparer<YamlNode>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();

            public bool Equals(YamlNode x, YamlNode y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(YamlNode obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }
    }
}
