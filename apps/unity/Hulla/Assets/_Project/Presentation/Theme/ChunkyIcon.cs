using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Theme
{
    public enum ChunkyIconKind
    {
        Refresh,
        Pencil,
        Book,
        DashedRing,
    }

    /// <summary>
    /// A small icon in Basant's cartoon style, drawn as vectors: thick brown outlines with warm fills,
    /// like the kit's buttons, so a control never needs a thin line icon (UI audit, 1 Dec).
    /// </summary>
    public sealed class ChunkyIcon : VisualElement
    {
        private static readonly Color Ink = new Color32(74, 30, 14, 255);
        private static readonly Color Yellow = new Color32(250, 184, 36, 255);
        private static readonly Color Wood = new Color32(255, 222, 170, 255);
        private static readonly Color Pink = new Color32(236, 112, 140, 255);
        private static readonly Color Paper = new Color32(255, 247, 234, 255);
        private static readonly Color Cover = new Color32(192, 52, 96, 255);

        private readonly ChunkyIconKind _kind;

        public ChunkyIcon(ChunkyIconKind kind)
        {
            _kind = kind;
            AddToClassList("chunky-icon");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext context)
        {
            var rect = contentRect;
            var unit = Mathf.Min(rect.width, rect.height) / 24f;
            if (unit <= 0f)
            {
                return;
            }

            var origin = new Vector2(rect.center.x - 12f * unit, rect.center.y - 12f * unit);
            Vector2 P(float x, float y) => origin + new Vector2(x * unit, y * unit);
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            switch (_kind)
            {
                case ChunkyIconKind.Refresh:
                    DrawRefresh(painter, P(12, 12.5f), unit);
                    break;
                case ChunkyIconKind.Pencil:
                    DrawPencil(painter, P(3.5f, 20.5f), unit);
                    break;
                case ChunkyIconKind.DashedRing:
                    DrawDashes(painter, rect.center, (Mathf.Min(rect.width, rect.height) / 2f) - (1.2f * unit), unit);
                    break;
                default:
                    DrawBook(painter, P, unit);
                    break;
            }
        }

        private static void DrawRefresh(Painter2D painter, Vector2 centre, float unit)
        {
            const float From = -10f;
            const float To = 255f;
            var radius = 7.4f * unit;
            painter.strokeColor = Ink;
            painter.lineWidth = 3.6f * unit;
            painter.BeginPath();
            painter.Arc(centre, radius, From, To);
            painter.Stroke();
            var a = To * Mathf.Deg2Rad;
            var normal = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            var tangent = new Vector2(-normal.y, normal.x);
            var end = centre + normal * radius;
            painter.fillColor = Ink;
            painter.BeginPath();
            painter.MoveTo(end + tangent * 5.2f * unit);
            painter.LineTo(end + normal * 4.4f * unit - tangent * 1.2f * unit);
            painter.LineTo(end - normal * 4.4f * unit - tangent * 1.2f * unit);
            painter.ClosePath();
            painter.Fill();
        }

        private static void DrawPencil(Painter2D painter, Vector2 tip, float unit)
        {
            var axis = new Vector2(1f, -1f).normalized;
            var side = new Vector2(axis.y * -1f, axis.x) * 3.2f * unit;
            Vector2 A(float t) => tip + axis * t * unit;
            Shape(painter, Wood, unit, A(0), A(5.5f) + side, A(5.5f) - side);
            Shape(painter, Yellow, unit, A(5.5f) + side, A(15.5f) + side, A(15.5f) - side, A(5.5f) - side);
            Shape(painter, Pink, unit, A(15.5f) + side, A(20f) + side, A(20f) - side, A(15.5f) - side);
            painter.fillColor = Ink;
            painter.BeginPath();
            painter.MoveTo(A(0));
            painter.LineTo(A(2.2f) + side * 0.4f);
            painter.LineTo(A(2.2f) - side * 0.4f);
            painter.ClosePath();
            painter.Fill();
        }

        /// <summary>An empty seat: a ring of short dashes.</summary>
        private static void DrawDashes(Painter2D painter, Vector2 centre, float radius, float unit)
        {
            const int Dashes = 16;
            painter.strokeColor = new Color(Ink.r, Ink.g, Ink.b, 0.45f);
            painter.lineWidth = 1.2f * unit;
            for (var i = 0; i < Dashes; i++)
            {
                var from = i * 360f / Dashes;
                painter.BeginPath();
                painter.Arc(centre, radius, from, from + (360f / Dashes * 0.55f));
                painter.Stroke();
            }
        }

        private static void DrawBook(Painter2D painter, System.Func<float, float, Vector2> p, float unit)
        {
            Shape(painter, Cover, unit, p(2, 5), p(12, 6.5f), p(22, 5), p(22, 19.5f), p(12, 21), p(2, 19.5f));
            Shape(painter, Paper, unit, p(4, 4), p(12, 5.5f), p(12, 19), p(4, 17.5f));
            Shape(painter, Paper, unit, p(20, 4), p(12, 5.5f), p(12, 19), p(20, 17.5f));
        }

        /// <summary>A filled shape with the chunky brown outline.</summary>
        private static void Shape(Painter2D painter, Color fill, float unit, params Vector2[] points)
        {
            painter.BeginPath();
            painter.MoveTo(points[0]);
            for (var i = 1; i < points.Length; i++)
            {
                painter.LineTo(points[i]);
            }

            painter.ClosePath();
            painter.fillColor = fill;
            painter.Fill();
            painter.strokeColor = Ink;
            painter.lineWidth = 1.9f * unit;
            painter.Stroke();
        }
    }
}
