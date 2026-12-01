using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// A bright arrow over the face of the seat whose turn it is (playtest, 30 Nov: players lost track of
    /// whose turn it was). Drawn, so it keeps its colour on any theme; it bobs unless motion is reduced.
    /// </summary>
    public sealed class TurnPointer : VisualElement
    {
        public static readonly Color Fill = TimerRing.Turn;
        private static readonly Color Edge = new Color32(0x1E, 0x3A, 0x12, 0xFF);

        /// <summary>Set by the table from the Reduce motion setting.</summary>
        public static bool Still { get; set; }

        private float _phase;

        public TurnPointer()
        {
            AddToClassList("seat__pointer");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Tick(float deltaSeconds)
        {
            if (resolvedStyle.display == DisplayStyle.None)
            {
                return;
            }

            _phase += deltaSeconds;
            style.translate = new Translate(0, Still ? 0f : Mathf.Sin(_phase * 2f * Mathf.PI * 1.2f) * 8f);
        }

        private void Draw(MeshGenerationContext context)
        {
            var r = contentRect;
            if (r.width <= 0f)
            {
                return;
            }

            var p = context.painter2D;
            p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin + 4f, r.yMin + 4f));
            p.LineTo(new Vector2(r.xMax - 4f, r.yMin + 4f));
            p.LineTo(new Vector2(r.center.x, r.yMax - 4f));
            p.ClosePath();
            p.fillColor = Fill;
            p.Fill();
            p.strokeColor = Edge;
            p.lineWidth = 5f;
            p.Stroke();
        }
    }
}
