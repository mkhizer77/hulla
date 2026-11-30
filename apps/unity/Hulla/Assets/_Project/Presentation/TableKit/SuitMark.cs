using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The suit in a card's corner, drawn as the same vector shape as the pips (<see cref="CardFace"/>)
    /// instead of a font glyph, which came out thin and small and made spades and clubs hard to tell
    /// apart in a fanned hand. It keeps the label's styling: its size follows the USS font size and
    /// its colour the USS colour, so every theme, deck and screen rule that sized the glyph still applies.
    /// </summary>
    public sealed class SuitMark : VisualElement
    {
        /// <summary>The mark's height against the font size that set it; a glyph's ink is about 0.7 of it.</summary>
        private const float Scale = 0.92f;

        private float _size;

        public SuitMark()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(_ => Resize());
            RegisterCallback<GeometryChangedEvent>(_ => Resize());
        }

        /// <summary>S, H, D or C.</summary>
        public char Suit { get; private set; }

        public void Show(char suit)
        {
            Suit = suit;
            MarkDirtyRepaint();
        }

        private void Resize()
        {
            var size = Mathf.Round(resolvedStyle.fontSize * Scale);
            if (size <= 0f || Mathf.Abs(size - _size) < 0.5f)
            {
                return;
            }

            _size = size;
            style.width = size;
            style.height = size;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            var rect = contentRect;
            if (Suit == '\0' || rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            CardFace.Pip(context.painter2D, rect.center, Mathf.Min(rect.width, rect.height), Suit, resolvedStyle.color);
        }
    }
}
