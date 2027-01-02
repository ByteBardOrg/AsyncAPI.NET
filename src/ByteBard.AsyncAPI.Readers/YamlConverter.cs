namespace ByteBard.AsyncAPI.Readers
{
    using System;
    using System.Globalization;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using YamlDotNet.Core;
    using YamlDotNet.RepresentationModel;

    internal static class YamlConverter
    {
        public static JsonNode ToJsonNode(this YamlDocument yamlDocument, CultureInfo cultureInfo)
        {
            return yamlDocument.RootNode.ToJsonNode(cultureInfo);
        }

        public static JsonObject ToJsonObject(this YamlMappingNode yamlMappingNode, CultureInfo cultureInfo)
        {
            return (JsonObject)yamlMappingNode.ToJsonNode(cultureInfo);
        }

        public static JsonArray ToJsonArray(this YamlSequenceNode yaml, CultureInfo cultureInfo)
        {
            return (JsonArray)yaml.ToJsonNode(cultureInfo);
        }

        public static JsonNode ToJsonNode(this YamlNode yaml, CultureInfo cultureInfo)
        {
            return yaml.ConvertNode(cultureInfo, new YamlConversionGuard(), 0, true).Node;
        }

        private static ConversionResult ConvertNode(
            this YamlNode yaml,
            CultureInfo cultureInfo,
            YamlConversionGuard guard,
            int depth,
            bool trackStats)
        {
            if (yaml is YamlScalarNode scalar)
            {
                var scalarStats = YamlConversionGuard.ScalarStats(scalar);
                if (trackStats && guard.TryGetStats(yaml, out var knownScalar))
                {
                    guard.CountAliasUse(knownScalar, depth);
                    return new ConversionResult(scalar.ToJsonValue(cultureInfo), knownScalar);
                }

                var scalarValue = scalar.ToJsonValue(cultureInfo);
                if (trackStats)
                {
                    guard.RecordStats(yaml, scalarStats);
                }

                return new ConversionResult(scalarValue, scalarStats);
            }

            if (guard.IsAncestor(yaml))
            {
                throw new JsonException("The alias refers to a node that contains it.");
            }

            if (trackStats && guard.TryGetStats(yaml, out var known))
            {
                guard.CountAliasUse(known, depth);
                var copy = yaml.ConvertNode(cultureInfo, guard, depth, false).Node;
                return new ConversionResult(copy, known);
            }

            guard.ThrowIfTooDeep(depth);

            guard.Enter(yaml);
            try
            {
                if (yaml is YamlMappingNode mapping)
                {
                    var json = new JsonObject();
                    var size = 1L;
                    var height = 1;
                    foreach (var pair in mapping)
                    {
                        if (pair.Key is not YamlScalarNode key || key.Value is null)
                        {
                            throw new JsonException("YAML mapping keys must be scalar values.");
                        }

                        var keyStats = YamlConversionGuard.ScalarStats(key);
                        if (trackStats)
                        {
                            if (guard.TryGetStats(key, out var knownKey))
                            {
                                guard.CountAliasUse(knownKey, depth + 1);
                            }
                            else
                            {
                                guard.RecordStats(key, keyStats);
                            }
                        }

                        var child = pair.Value.ConvertNode(cultureInfo, guard, depth + 1, trackStats);
                        json[key.Value] = child.Node;
                        size += keyStats.Size + child.Stats.Size;
                        height = Math.Max(height, child.Stats.Height + 1);
                    }

                    var mappingStats = new YamlConversionGuard.NodeStats(size, height);
                    if (trackStats)
                    {
                        guard.RecordStats(yaml, mappingStats);
                    }

                    return new ConversionResult(json, mappingStats);
                }

                if (yaml is YamlSequenceNode sequence)
                {
                    var json = new JsonArray();
                    var size = 1L;
                    var height = 1;
                    foreach (var value in sequence)
                    {
                        var child = value.ConvertNode(cultureInfo, guard, depth + 1, trackStats);
                        json.Add(child.Node);
                        size += child.Stats.Size;
                        height = Math.Max(height, child.Stats.Height + 1);
                    }

                    var sequenceStats = new YamlConversionGuard.NodeStats(size, height);
                    if (trackStats)
                    {
                        guard.RecordStats(yaml, sequenceStats);
                    }

                    return new ConversionResult(json, sequenceStats);
                }

                throw new NotSupportedException("This yaml isn't convertible to JSON");
            }
            finally
            {
                guard.Exit();
            }
        }

        private static JsonValue ToJsonValue(this YamlScalarNode yaml, CultureInfo cultureInfo)
        {
            switch (yaml.Style)
            {
                case ScalarStyle.Plain:
                    return decimal.TryParse(yaml.Value, NumberStyles.Float, cultureInfo, out var d)
                        ? JsonValue.Create(d)
                        : bool.TryParse(yaml.Value, out var b)
                            ? JsonValue.Create(b)
                            : JsonValue.Create(yaml.Value)!;
                case ScalarStyle.SingleQuoted:
                case ScalarStyle.DoubleQuoted:
                case ScalarStyle.Literal:
                case ScalarStyle.Folded:
                case ScalarStyle.Any:
                    return JsonValue.Create(yaml.Value);
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        private readonly struct ConversionResult
        {
            public ConversionResult(JsonNode node, YamlConversionGuard.NodeStats stats)
            {
                this.Node = node;
                this.Stats = stats;
            }

            public JsonNode Node { get; }

            public YamlConversionGuard.NodeStats Stats { get; }
        }
    }
}
