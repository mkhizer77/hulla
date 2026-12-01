using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The turn timer (GDD 14.5): a ring that empties as the deadline nears, amber in the last 5 s and
    /// red in the last 2 s (<see cref="TimerPhase"/>). It hugs the face's outline at one thickness for every
    /// seat, with a soft glow under the part that is left; the warning pulse brightens the glow and never
    /// changes the ring's size.
    /// </summary>
    public sealed class TimerRing : VisualElement
    {
        public const float WarnSeconds = TimerPhase.WarnSeconds;
        public const float LineWidth = 10f;
        // A dark track and a vivid green that no theme uses, so the turn stands out from the saffron and
        // pink of the table (playtest, 30 Nov: the old saffron ring melted into the UI); yellow, then red,
        // as time runs out. painter2D cannot read USS variables.
        private static readonly Color Track = new Color32(0x2A, 0x12, 0x08, 0xB0);
        private static readonly Color Outline = new Color32(0x1E, 0x10, 0x06, 0xFF);

        /// <summary>The turn colour, shared with the arrow and the "Your turn" pill.</summary>
        public static readonly Color Turn = new Color32(0x3B, 0xF0, 0x5C, 0xFF);
        private static readonly Color Calm = Turn;
        private static readonly Color Warn = new Color32(0xFF, 0xD0, 0x1A, 0xFF);
        private static readonly Color Critical = new Color32(0xFF, 0x33, 0x2E, 0xFF);
        private float _fraction;
        private TimerPhase.Phase _phase;
        private float _pulse = 1f;

        public TimerRing()
        {
            AddToClassList("timer-ring");
            generateVisualContent += Draw;
        }

        /// <summary>A turn with no timer (the host turned it off): the full ring, breathing gently.</summary>
        public void ShowUntimed(float pulse) => Show(1f, float.MaxValue, pulse);

        /// <param name="fraction">Time left as a share of the turn, 1 at the start.</param>
        /// <param name="pulse">From <see cref="TimerPhase.Pulse"/>: 1 is still, more brightens the glow.</param>
        public void Show(float fraction, float secondsLeft, float pulse = 1f)
        {
            var phase = TimerPhase.For(secondsLeft);
            fraction = Mathf.Clamp01(fraction);
            if (Mathf.Abs(fraction - _fraction) < 0.005f && phase == _phase && Mathf.Abs(pulse - _pulse) < 0.005f)
            {
                return;
            }

            _fraction = fraction;
            _phase = phase;
            _pulse = pulse;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext context)
        {
            var rect = contentRect;
            var radius = Mathf.Min(rect.width, rect.height) * 0.5f - LineWidth * 0.5f;
            if (radius <= 0f)
            {
                return;
            }

            var centre = rect.center;
            var painter = context.painter2D;

            var colour = _phase == TimerPhase.Phase.Critical ? Critical : _phase == TimerPhase.Phase.Warn ? Warn : Calm;

            // A halo in the turn's colour all round, outside the face's dark outline, then a dark track
            // with a dark edge, so the ring reads on sky, rug and felt alike.
            painter.lineCap = LineCap.Butt;
            Stroke(painter, centre, radius + 8f, 0f, 360f, 18f, new Color(colour.r, colour.g, colour.b, 0.28f));
            Stroke(painter, centre, radius, 0f, 360f, LineWidth + 6f, Outline);
            Stroke(painter, centre, radius, 0f, 360f, LineWidth, Track);
            if (_fraction <= 0f)
            {
                return;
            }

            var end = -90f + 360f * _fraction;

            // The time left, with its own glow that brightens at each warning pulse.
            var glow = Mathf.Clamp01(0.3f + (_pulse - 1f) * 4f);
            painter.lineCap = LineCap.Round;
            Stroke(painter, centre, radius, -90f, end, LineWidth + 8f, new Color(colour.r, colour.g, colour.b, glow));
            Stroke(painter, centre, radius, -90f, end, LineWidth, colour);
        }

        private static void Stroke(Painter2D painter, Vector2 centre, float radius, float start, float end, float width, Color colour)
        {
            painter.lineWidth = width;
            painter.strokeColor = colour;
            painter.BeginPath();
            painter.Arc(centre, radius, start, end);
            painter.Stroke();
        }
    }
}
