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
        Clock,
        Card,
        Face,
        Robot,
        Swap,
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
                case ChunkyIconKind.Clock:
                    DrawClock(painter, P, unit);
                    break;
                case ChunkyIconKind.Card:
                    Shape(painter, Paper, unit, P(5, 7), P(14, 4.5f), P(18, 18), P(9, 20.5f));
                    Shape(painter, Paper, unit, P(8, 5), P(17, 3.5f), P(19.5f, 17.5f), P(10.5f, 19));
                    break;
                case ChunkyIconKind.Face:
                    DrawFace(painter, P, unit);
                    break;
                case ChunkyIconKind.Robot:
                    DrawRobot(painter, P, unit);
                    break;
                case ChunkyIconKind.Swap:
                    DrawSwap(painter, P, unit);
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

        /// <summary>A round clock face at ten past, for turn timers.</summary>
        private static void DrawClock(Painter2D painter, System.Func<float, float, Vector2> p, float unit)
        {
            painter.fillColor = Paper;
            painter.BeginPath();
            painter.Arc(p(12, 12), 9f * unit, 0f, 360f);
            painter.Fill();
            painter.strokeColor = Ink;
            painter.lineWidth = 2.4f * unit;
            painter.Stroke();
            painter.BeginPath();
            painter.MoveTo(p(12, 6.5f));
            painter.LineTo(p(12, 12));
            painter.LineTo(p(16, 14));
            painter.Stroke();
        }

        /// <summary>A plain face for "who loses": round, two dots and a small frown.</summary>
        private static void DrawFace(Painter2D painter, System.Func<float, float, Vector2> p, float unit)
        {
            painter.fillColor = Paper;
            painter.BeginPath();
            painter.Arc(p(12, 12), 9f * unit, 0f, 360f);
            painter.Fill();
            painter.strokeColor = Ink;
            painter.lineWidth = 2.2f * unit;
            painter.Stroke();
            painter.fillColor = Ink;
            foreach (var x in new[] { 8.8f, 15.2f })
            {
                painter.BeginPath();
                painter.Arc(p(x, 10), 1.4f * unit, 0f, 360f);
                painter.Fill();
            }

            painter.BeginPath();
            painter.Arc(p(12, 19), 4.2f * unit, 235f, 305f);
            painter.Stroke();
        }

        /// <summary>A small robot head for bots: a rounded box, two eyes and an aerial.</summary>
        private static void DrawRobot(Painter2D painter, System.Func<float, float, Vector2> p, float unit)
        {
            painter.strokeColor = Ink;
            painter.lineWidth = 2f * unit;
            painter.BeginPath();
            painter.MoveTo(p(12, 7));
            painter.LineTo(p(12, 3.5f));
            painter.Stroke();
            painter.fillColor = Ink;
            painter.BeginPath();
            painter.Arc(p(12, 3), 1.6f * unit, 0f, 360f);
            painter.Fill();
            Shape(painter, Paper, unit, p(4, 7), p(20, 7), p(20, 19), p(4, 19));
            Shape(painter, Paper, unit, p(1.5f, 11), p(4, 11), p(4, 15), p(1.5f, 15));
            Shape(painter, Paper, unit, p(20, 11), p(22.5f, 11), p(22.5f, 15), p(20, 15));
            painter.fillColor = new Color32(46, 150, 160, 255);
            foreach (var x in new[] { 9f, 15f })
            {
                painter.BeginPath();
                painter.Arc(p(x, 12), 2f * unit, 0f, 360f);
                painter.Fill();
            }

            painter.strokeColor = Ink;
            painter.lineWidth = 1.8f * unit;
            painter.BeginPath();
            painter.MoveTo(p(9, 16));
            painter.LineTo(p(15, 16));
            painter.Stroke();
        }

        /// <summary>Two arrows passing each other, for swapping partners.</summary>
        private static void DrawSwap(Painter2D painter, System.Func<float, float, Vector2> p, float unit)
        {
            painter.strokeColor = Ink;
            painter.lineWidth = 2.6f * unit;
            painter.BeginPath();
            painter.MoveTo(p(4, 8));
            painter.LineTo(p(18, 8));
            painter.Stroke();
            painter.BeginPath();
            painter.MoveTo(p(20, 16));
            painter.LineTo(p(6, 16));
            painter.Stroke();
            painter.fillColor = Ink;
            painter.BeginPath();
            painter.MoveTo(p(21.5f, 8));
            painter.LineTo(p(16, 3.5f));
            painter.LineTo(p(16, 12.5f));
            painter.ClosePath();
            painter.Fill();
            painter.BeginPath();
            painter.MoveTo(p(2.5f, 16));
            painter.LineTo(p(8, 11.5f));
            painter.LineTo(p(8, 20.5f));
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
