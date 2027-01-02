namespace ByteBard.AsyncAPI.Readers
{
    using System.Collections.Generic;
    using System.Text.Json;
    using YamlDotNet.Core;
    using YamlDotNet.Core.Events;

    /// <summary>
    /// Passes parser events through unchanged, refusing a mapping key that is not a scalar as soon as it is reached.
    /// </summary>
    /// <remarks>
    /// YamlDotNet hashes every mapping key while it loads a document. A sequence or mapping key is hashed by visiting all
    /// of its content, once for every alias inside it, so a small key built from nested aliases can take practically
    /// forever. JSON has no such keys, so they are refused before YamlDotNet sees them. An alias used as a key must follow
    /// its anchor, as the YAML specification requires, so that it can be checked without reading ahead.
    /// </remarks>
    internal sealed class ScalarKeyParser : IParser
    {
        private readonly IParser inner;
        private readonly Stack<Frame> frames = new Stack<Frame>();
        private readonly Dictionary<string, bool> anchorIsCollection = new Dictionary<string, bool>();

        /// <summary>
        /// Initializes a new instance of the <see cref="ScalarKeyParser"/> class.
        /// </summary>
        /// <param name="inner">The parser to read events from.</param>
        public ScalarKeyParser(IParser inner)
        {
            this.inner = inner;
        }

        /// <inheritdoc/>
        public ParsingEvent Current => this.inner.Current;

        private bool AtKey => this.frames.Count > 0 && this.frames.Peek().ExpectsKey;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            if (!this.inner.MoveNext())
            {
                return false;
            }

            switch (this.inner.Current)
            {
                case Scalar scalar:
                    this.RecordAnchor(scalar.Anchor, false);
                    this.CompleteNode();
                    break;
                case AnchorAlias alias:
                    if (this.AtKey)
                    {
                        if (!this.anchorIsCollection.TryGetValue(alias.Value.Value, out var isCollection))
                        {
                            throw this.Error("A YAML alias used as a mapping key must follow its anchor.");
                        }

                        if (isCollection)
                        {
                            throw this.Error("YAML mapping keys must be scalar values.");
                        }
                    }

                    this.CompleteNode();
                    break;
                case MappingStart mapping:
                    this.StartCollection(mapping.Anchor, true);
                    break;
                case SequenceStart sequence:
                    this.StartCollection(sequence.Anchor, false);
                    break;
                case MappingEnd:
                case SequenceEnd:
                    this.frames.Pop();
                    this.CompleteNode();
                    break;
                case DocumentStart:
                    this.frames.Clear();
                    this.anchorIsCollection.Clear();
                    break;
            }

            return true;
        }

        private void StartCollection(AnchorName anchor, bool isMapping)
        {
            if (this.AtKey)
            {
                throw this.Error("YAML mapping keys must be scalar values.");
            }

            this.RecordAnchor(anchor, true);
            this.frames.Push(new Frame(isMapping));
        }

        private void RecordAnchor(AnchorName anchor, bool isCollection)
        {
            if (!anchor.IsEmpty)
            {
                this.anchorIsCollection[anchor.Value] = isCollection;
            }
        }

        /// <summary>
        /// In a mapping, keys and values alternate, so each complete node switches between them.
        /// </summary>
        private void CompleteNode()
        {
            if (this.frames.Count > 0 && this.frames.Peek().IsMapping)
            {
                var frame = this.frames.Peek();
                frame.ExpectsKey = !frame.ExpectsKey;
            }
        }

        private JsonException Error(string message)
        {
            var start = this.inner.Current.Start;
            return new JsonException(message, null, start.Line, start.Column);
        }

        private sealed class Frame
        {
            public Frame(bool isMapping)
            {
                this.IsMapping = isMapping;
                this.ExpectsKey = isMapping;
            }

            public bool IsMapping { get; }

            public bool ExpectsKey { get; set; }
        }
    }
}
